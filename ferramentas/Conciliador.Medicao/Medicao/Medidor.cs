using System.Diagnostics;
using System.Text.Json;
using Conciliador.Dominio.Conciliacoes;
using Conciliador.Medicao.Gerador;
using Conciliador.Processamento.Conciliacoes;
using Conciliador.Processamento.Dados;
using Conciliador.Processamento.Fila;
using Conciliador.Processamento.Importacoes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Conciliador.Medicao.Execucao;

/// <summary>
/// Uma repetição da medição, contra o banco da <c>connectionString</c> (que o chamador cria limpo): o cenário A (só os
/// recebíveis) e, no mesmo banco, o B (vendas, recebíveis e a conciliação do mês). Plano do 1.6, decisões 3 e 4.
/// </summary>
public static class Medidor
{
    public const string TrabalhoA = "A: importação dos recebíveis";
    public const string TrabalhoBVendas = "B: importação das vendas";
    public const string TrabalhoBRecebiveis = "B: importação dos recebíveis";
    public const string TrabalhoBConciliacao = "B: conciliação do mês";

    private const double BytesPorMb = 1024.0 * 1024.0;

    /// <param name="pastaDoCenarioA">A pasta com o <c>recebiveis.csv</c> do cenário A (outro mês).</param>
    /// <param name="pastaDoCenarioB">A pasta com os arquivos do cenário B.</param>
    /// <param name="gabaritoDoB">O gabarito do cenário B.</param>
    public static async Task<ResultadoDaRepeticao> MedirUmaVezAsync(
        string connectionString,
        string pastaDoCenarioA,
        string pastaDoCenarioB,
        Gabarito gabaritoDoB,
        DateOnly mesDoB,
        CancellationToken parada)
    {
        await using var ambiente = await AmbienteDeProcessamento.CriarAsync(connectionString, parada);
        var trabalhos = new List<MedidaDoTrabalho>();

        trabalhos.Add(await MedirImportacaoAsync(
            ambiente, TrabalhoA, TipoDeImportacao.Recebiveis, Path.Combine(pastaDoCenarioA, GeradorDeArquivos.NomeDosRecebiveis), parada));
        trabalhos.Add(await MedirImportacaoAsync(
            ambiente, TrabalhoBVendas, TipoDeImportacao.Vendas, Path.Combine(pastaDoCenarioB, GeradorDeArquivos.NomeDasVendas), parada));
        trabalhos.Add(await MedirImportacaoAsync(
            ambiente, TrabalhoBRecebiveis, TipoDeImportacao.Recebiveis, Path.Combine(pastaDoCenarioB, GeradorDeArquivos.NomeDosRecebiveis), parada));

        var ultimoDia = new DateOnly(mesDoB.Year, mesDoB.Month, DateTime.DaysInMonth(mesDoB.Year, mesDoB.Month));
        long conciliacaoId;
        await using (var escopo = ambiente.Servicos.CreateAsyncScope())
        {
            var criador = escopo.ServiceProvider.GetRequiredService<CriadorDeConciliacoes>();
            conciliacaoId = (await criador.CriarAsync(new Periodo(mesDoB, ultimoDia), parada)).Id;
        }

        trabalhos.Add(await ProcessarAsync(
            ambiente,
            TrabalhoBConciliacao,
            envioMs: 0,
            categoria: nameof(ExecutorDeConciliacoes),
            [("LeituraMs", "leitura do retrato"), ("CasamentoMs", "casamento"), ("GravacaoMs", "gravação")],
            async banco =>
            {
                var situacao = await banco.Conciliacoes.AsNoTracking()
                    .Where(c => c.Id == conciliacaoId)
                    .Select(c => new { c.Trabalho.Situacao, c.Trabalho.Erro })
                    .SingleAsync(parada);
                return situacao.Situacao == SituacaoDoTrabalho.Concluido ? null : $"a conciliação {conciliacaoId} terminou como {situacao.Situacao}: {situacao.Erro}";
            },
            parada));

        var (obtidas, resumo, versao) = await LerResultadoAsync(ambiente, conciliacaoId, connectionString, parada);
        return new ResultadoDaRepeticao(
            trabalhos, obtidas, resumo, ComparadorDeGabarito.Comparar(gabaritoDoB, obtidas, resumo), versao);
    }

    private static async Task<MedidaDoTrabalho> MedirImportacaoAsync(
        AmbienteDeProcessamento ambiente, string nome, TipoDeImportacao tipo, string caminho, CancellationToken parada)
    {
        // O envio: o arquivo vai para a pasta de entrada e o SHA-256 sai na mesma leitura.
        long importacaoId;
        double envioMs;
        await using (var escopo = ambiente.Servicos.CreateAsyncScope())
        {
            var receptor = escopo.ServiceProvider.GetRequiredService<ReceptorDeImportacoes>();
            await using var arquivo = new FileStream(
                caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var cronometro = Stopwatch.StartNew();
            var envio = await receptor.ReceberAsync(tipo, Path.GetFileName(caminho), arquivo, parada);
            cronometro.Stop();
            if (envio.Desfecho != DesfechoDoEnvio.Nova)
            {
                throw new MedicaoFalhouException($"{nome}: o envio de {caminho} não criou uma importação ({envio.Desfecho}).");
            }

            importacaoId = envio.Importacao!.Id;
            envioMs = cronometro.Elapsed.TotalMilliseconds;
        }

        return await ProcessarAsync(
            ambiente,
            nome,
            envioMs,
            categoria: nameof(ImportadorDeArquivos),
            [("LeituraMs", "leitura e COPY"), ("RegrasMs", "regras de conjunto"), ("GravacaoMs", "gravação")],
            async banco =>
            {
                var importacao = await banco.Importacoes.AsNoTracking()
                    .Include(i => i.Trabalho)
                    .SingleAsync(i => i.Id == importacaoId, parada);
                if (importacao.Trabalho.Situacao == SituacaoDoTrabalho.Concluido && !importacao.Falhou)
                {
                    return null;
                }

                var erros = string.Join(" | ", importacao.Erros.Take(3).Select(e => $"linha {e.Linha}: {e.Mensagem}"));
                return $"a importação {importacaoId} terminou como {importacao.Trabalho.Situacao} (falhou: {importacao.Falhou}). {importacao.Trabalho.Erro} {erros}".TrimEnd();
            },
            parada);
    }

    /// <summary>Chama a fila uma vez, medindo o tempo, a memória e as alocações, e confere que o trabalho concluiu.</summary>
    private static async Task<MedidaDoTrabalho> ProcessarAsync(
        AmbienteDeProcessamento ambiente,
        string nome,
        double envioMs,
        string categoria,
        (string Campo, string Etapa)[] etapas,
        Func<ConciliadorDbContext, Task<string?>> conferirDesfecho,
        CancellationToken parada)
    {
        var fila = ambiente.Servicos.GetRequiredService<FilaDeTrabalhos>();
        ambiente.Log.Limpar();

        // A linha de base: o que o processo já ocupa antes do trabalho, depois de uma coleta completa.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var processo = Process.GetCurrentProcess();
        processo.Refresh();
        var baseDaMemoria = processo.WorkingSet64;
        var pico = baseDaMemoria;

        using var fimDaAmostragem = new CancellationTokenSource();
        var amostrador = Task.Run(async () =>
        {
            using var relogio = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
            try
            {
                while (await relogio.WaitForNextTickAsync(fimDaAmostragem.Token))
                {
                    processo.Refresh();
                    pico = Math.Max(pico, processo.WorkingSet64);
                }
            }
            catch (OperationCanceledException)
            {
            }
        });

        var alocadoAntes = GC.GetTotalAllocatedBytes(precise: true);
        var cronometro = Stopwatch.StartNew();
        bool processou;
        try
        {
            processou = await fila.ProcessarProximoAsync(parada);
        }
        finally
        {
            cronometro.Stop();
            await fimDaAmostragem.CancelAsync();
            await amostrador;
        }

        var alocado = GC.GetTotalAllocatedBytes(precise: true) - alocadoAntes;
        processo.Refresh();
        pico = Math.Max(pico, processo.WorkingSet64);

        if (!processou)
        {
            throw new MedicaoFalhouException($"{nome}: a fila não tinha nenhum trabalho pendente.");
        }

        await using (var escopo = ambiente.Servicos.CreateAsyncScope())
        {
            var motivo = await conferirDesfecho(escopo.ServiceProvider.GetRequiredService<ConciliadorDbContext>());
            if (motivo is not null)
            {
                throw new MedicaoFalhouException($"{nome}: {motivo}");
            }
        }

        var linha = ambiente.Log.Registros.LastOrDefault(r => r.Categoria.EndsWith(categoria, StringComparison.Ordinal) && r.Numero(etapas[0].Campo) is not null)
            ?? throw new MedicaoFalhouException($"{nome}: o log não trouxe a linha de tempo por etapa de {categoria}.");

        return new MedidaDoTrabalho(
            nome,
            envioMs,
            cronometro.Elapsed.TotalMilliseconds,
            pico / BytesPorMb,
            baseDaMemoria / BytesPorMb,
            alocado / BytesPorMb,
            [.. etapas.Select(e => new EtapaMedida(e.Etapa, linha.Numero(e.Campo) ?? 0))],
            linha.Mensagem);
    }

    private static async Task<(IReadOnlyList<string> Divergencias, ResumoDaConciliacao Resumo, string Versao)> LerResultadoAsync(
        AmbienteDeProcessamento ambiente, long conciliacaoId, string connectionString, CancellationToken parada)
    {
        await using var escopo = ambiente.Servicos.CreateAsyncScope();
        var banco = escopo.ServiceProvider.GetRequiredService<ConciliadorDbContext>();

        var divergencias = await banco.Divergencias.AsNoTracking()
            .Where(d => d.ConciliacaoId == conciliacaoId)
            .Select(d => new { d.Tipo, d.Data, d.IdVenda, d.Nsus, d.Valor })
            .ToListAsync(parada);
        var textoDoResumo = await banco.Conciliacoes.AsNoTracking()
            .Where(c => c.Id == conciliacaoId)
            .Select(c => c.Resumo)
            .SingleAsync(parada)
            ?? throw new MedicaoFalhouException("A conciliação concluiu sem resumo.");
        var resumo = JsonSerializer.Deserialize<ResumoDaConciliacao>(textoDoResumo, ExecutorDeConciliacoes.OpcoesDoJson)
            ?? throw new MedicaoFalhouException("O resumo da conciliação está vazio.");

        await using var conexao = new NpgsqlConnection(connectionString);
        await conexao.OpenAsync(parada);
        await using var comando = new NpgsqlCommand("SHOW server_version", conexao);
        var versao = Convert.ToString(await comando.ExecuteScalarAsync(parada), System.Globalization.CultureInfo.InvariantCulture) ?? "?";

        return (
            [.. divergencias.Select(d => LinhaDoGabarito.Formatar(d.Tipo, d.Data, d.IdVenda, d.Nsus, d.Valor))],
            resumo,
            versao);
    }
}
