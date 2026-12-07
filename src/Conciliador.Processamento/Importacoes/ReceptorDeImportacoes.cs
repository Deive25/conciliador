using System.Buffers;
using System.Security.Cryptography;
using Conciliador.Processamento.Dados;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Conciliador.Processamento.Importacoes;

public enum DesfechoDoEnvio
{
    /// <summary>Importação nova: o arquivo ficou na pasta e o trabalho está na fila.</summary>
    Nova,

    /// <summary>O mesmo arquivo (tipo e conteúdo) já tinha uma importação, devolvida no lugar.</summary>
    JaExistia,

    Vazio,
    GrandeDemais,
}

public sealed record ResultadoDoEnvio(DesfechoDoEnvio Desfecho, Importacao? Importacao = null);

/// <summary>
/// Recebe o conteúdo de um arquivo: grava na pasta de entrada, calcula o SHA-256 na mesma leitura,
/// reconhece o arquivo repetido e cria a importação com o trabalho na fila (ADR 0004).
/// </summary>
public sealed class ReceptorDeImportacoes(
    ConciliadorDbContext banco,
    OpcoesDeImportacao opcoes,
    TimeProvider relogio)
{
    private const int TamanhoMaximoDoNome = 255;
    private const int TamanhoDoBloco = 81920;

    public async Task<ResultadoDoEnvio> ReceberAsync(
        TipoDeImportacao tipo,
        string? nomeOriginal,
        Stream conteudo,
        CancellationToken parada)
    {
        Directory.CreateDirectory(opcoes.PastaDeEntrada);
        var nomeNaPasta = $"{Guid.NewGuid():N}.csv";
        var caminho = Path.Combine(opcoes.PastaDeEntrada, nomeNaPasta);

        // Regra do sistema (spec §10): nunca existe trabalho sem arquivo. O arquivo é gravado inteiro antes de qualquer
        // INSERT; qualquer saída que não crie a importação apaga o arquivo.
        var manterArquivo = false;
        try
        {
            var (tamanho, sha256) = await GravarAsync(conteudo, caminho, parada);

            if (tamanho == null)
            {
                return new ResultadoDoEnvio(DesfechoDoEnvio.GrandeDemais);
            }

            if (tamanho == 0)
            {
                return new ResultadoDoEnvio(DesfechoDoEnvio.Vazio);
            }

            // O caso comum: o arquivo já foi enviado. Conferir antes evita a exceção do índice.
            var existente = await BuscarVivaAsync(tipo, sha256!, parada);
            if (existente is not null)
            {
                return new ResultadoDoEnvio(DesfechoDoEnvio.JaExistia, existente);
            }

            var agora = relogio.GetUtcNow();
            var importacao = new Importacao
            {
                Trabalho = new Trabalho
                {
                    Tipo = TipoDeTrabalho.Importacao,
                    Situacao = SituacaoDoTrabalho.Pendente,
                    CriadoEm = agora,
                    AtualizadoEm = agora,
                },
                Tipo = tipo,
                NomeOriginal = NormalizarNome(nomeOriginal),
                Arquivo = nomeNaPasta,
                TamanhoBytes = tamanho.Value,
                Sha256 = sha256!,
                RecebidaEm = agora,
            };

            try
            {
                // Um SaveChanges só: o trabalho e a importação entram na mesma transação.
                banco.Importacoes.Add(importacao);
                await banco.SaveChangesAsync(parada);
                manterArquivo = true;
                return new ResultadoDoEnvio(DesfechoDoEnvio.Nova, importacao);
            }
            catch (DbUpdateException erro) when (EhArquivoRepetido(erro))
            {
                // Envio simultâneo: outro pedido gravou o mesmo arquivo entre a conferência e o INSERT.
                // O contexto ainda guarda as entidades que falharam, então limpa antes de buscar a vencedora.
                banco.ChangeTracker.Clear();
                var vencedora = await BuscarVivaAsync(tipo, sha256!, parada)
                    ?? throw new InvalidOperationException("O índice acusou o arquivo repetido, mas a importação não foi encontrada.", erro);
                return new ResultadoDoEnvio(DesfechoDoEnvio.JaExistia, vencedora);
            }
        }
        finally
        {
            if (!manterArquivo)
            {
                ApagarSilenciosamente(caminho);
            }
        }
    }

    private Task<Importacao?> BuscarVivaAsync(TipoDeImportacao tipo, string sha256, CancellationToken parada) =>
        banco.Importacoes
            .AsNoTracking()
            .Include(i => i.Trabalho)
            .FirstOrDefaultAsync(i => i.Tipo == tipo && i.Sha256 == sha256 && !i.Falhou, parada);

    private static bool EhArquivoRepetido(DbUpdateException erro) =>
        erro.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: ConciliadorDbContext.IndiceDoArquivo,
        };

    /// <summary>
    /// Copia o conteúdo para o arquivo, bloco a bloco, calculando o hash na mesma passada.
    /// Devolve <c>(null, null)</c> se passar do limite. Nunca guarda mais que um bloco na memória.
    /// </summary>
    private async Task<(long? Tamanho, string? Sha256)> GravarAsync(Stream conteudo, string caminho, CancellationToken parada)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var bloco = ArrayPool<byte>.Shared.Rent(TamanhoDoBloco);
        try
        {
            await using var saida = new FileStream(
                caminho, FileMode.CreateNew, FileAccess.Write, FileShare.None, TamanhoDoBloco, FileOptions.Asynchronous);

            long total = 0;
            int lidos;
            while ((lidos = await LerAsync(conteudo, bloco, parada)) > 0)
            {
                total += lidos;
                if (total > opcoes.TamanhoMaximoEmBytes)
                {
                    return (null, null);
                }

                hash.AppendData(bloco, 0, lidos);
                await saida.WriteAsync(bloco.AsMemory(0, lidos), parada);
            }

            return (total, Convert.ToHexStringLower(hash.GetHashAndReset()));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(bloco);
        }
    }

    /// <summary>Só a leitura do conteúdo vira <see cref="EnvioInterrompidoException"/>; a gravação no disco segue como IOException.</summary>
    private static async Task<int> LerAsync(Stream conteudo, byte[] bloco, CancellationToken parada)
    {
        try
        {
            return await conteudo.ReadAsync(bloco.AsMemory(0, TamanhoDoBloco), parada);
        }
        catch (Exception erro) when (erro is IOException or InvalidDataException)
        {
            throw new EnvioInterrompidoException(erro);
        }
    }

    /// <summary>
    /// O nome vem do cliente: fica só o último trecho (sem pastas), sem caracteres de controle
    /// (o PostgreSQL recusa o NUL) e com até 255 caracteres. Nunca é usado como caminho.
    /// </summary>
    internal static string? NormalizarNome(string? nome)
    {
        if (string.IsNullOrWhiteSpace(nome))
        {
            return null;
        }

        var semControle = new string(nome.Where(c => !char.IsControl(c)).ToArray());
        var ultimoTrecho = semControle[(semControle.LastIndexOfAny(['/', '\\']) + 1)..].Trim();
        if (ultimoTrecho.Length == 0)
        {
            return null;
        }

        return ultimoTrecho.Length > TamanhoMaximoDoNome ? ultimoTrecho[..TamanhoMaximoDoNome] : ultimoTrecho;
    }

    private static void ApagarSilenciosamente(string caminho)
    {
        try
        {
            File.Delete(caminho);
        }
        catch (IOException)
        {
            // Sobrou um arquivo órfão; a limpeza de órfãos fica fora do 1.3.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
