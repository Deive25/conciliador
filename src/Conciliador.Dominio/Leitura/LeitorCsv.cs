using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

using CsvHelper;
using CsvHelper.Configuration;

namespace Conciliador.Dominio.Leitura;

/// <summary>Como é um dos dois arquivos: o separador, as colunas (na ordem) e os nomes usados nas mensagens.</summary>
/// <param name="NomeDoArquivo">Sem artigo, como em "arquivo de vendas".</param>
/// <param name="NomeDoRegistro">Uma linha de dados, como em "venda".</param>
internal sealed record LayoutCsv(char Separador, IReadOnlyList<string> Colunas, string NomeDoArquivo, string NomeDoRegistro);

/// <summary>
/// A parte comum aos dois leitores: separa as linhas e os campos com o CsvHelper (só o <see cref="CsvParser"/>,
/// que devolve texto) e entrega uma linha por vez. Cada campo é validado por código nosso, no <c>montar</c> de
/// cada leitor, para as mensagens saírem em português e para um erro não parar a leitura.
/// </summary>
internal static class LeitorCsv
{
    /// <summary>Um campo maior que isto é lido como erro: protege contra um arquivo sem quebra de linha (ou com aspas abertas).</summary>
    private const int TamanhoMaximoDoCampo = 1000;

    /// <summary>Valida os campos de uma linha. Registra os erros no contexto e devolve o registro, ou <c>null</c> se houve erro.</summary>
    internal delegate T? Montar<T>(string[] campos, ContextoDaLinha linha)
        where T : class;

    public static async IAsyncEnumerable<LinhaLida<T>> LerAsync<T>(
        Stream arquivo,
        LayoutCsv layout,
        Montar<T> montar,
        [EnumeratorCancellation] CancellationToken cancelamento = default)
        where T : class
    {
        // UTF-8 estrito: byte inválido lança exceção, em vez de virar "�" sem avisar. Com
        // detectEncodingFromByteOrderMarks desligado, só o BOM do UTF-8 é aceito (e descartado);
        // um arquivo em UTF-16 cai na mensagem de "não está em UTF-8".
        var utf8Estrito = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);
        using var texto = new StreamReader(arquivo, utf8Estrito, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);

        var aspasRuins = false;
        string? campoComAspasRuins = null;
        var configuracao = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            Delimiter = layout.Separador.ToString(),
            TrimOptions = TrimOptions.Trim,
            IgnoreBlankLines = true,
            MaxFieldSize = TamanhoMaximoDoCampo,
            BadDataFound = dados =>
            {
                aspasRuins = true;
                campoComAspasRuins ??= dados.Field;
            },
        };
        using var parser = new CsvParser(texto, configuracao);

        var cabecalhoLido = false;
        var ultimaLinha = 0;

        while (true)
        {
            cancelamento.ThrowIfCancellationRequested();
            aspasRuins = false;
            campoComAspasRuins = null;

            var leu = false;
            ErroDeLeitura? erroFatal = null;
            try
            {
                leu = await parser.ReadAsync();
            }
            catch (MaxFieldSizeException)
            {
                erroFatal = new ErroDeLeitura(
                    ultimaLinha + 1, // onde o registro começou: o RawRow aqui seria a linha onde o limite estourou
                    null,
                    $"A partir desta linha, há um campo com mais de 1.000 caracteres. Confira as aspas (podem estar abertas e sem fechamento), o separador ({layout.Separador}) e se o arquivo tem uma linha por {layout.NomeDoRegistro}.");
            }
            catch (DecoderFallbackException)
            {
                erroFatal = new ErroDeLeitura(
                    ultimaLinha + 1,
                    null,
                    "O arquivo não está em UTF-8. No Excel, salve como \"CSV UTF-8\".");
            }

            if (erroFatal is not null)
            {
                yield return new LinhaLida<T>(erroFatal.Linha, null, [erroFatal]);
                yield break;
            }

            if (!leu)
            {
                if (!cabecalhoLido)
                {
                    var vazio = new ErroDeLeitura(1, null, $"O arquivo está vazio. Ele precisa ter o cabeçalho e ao menos uma {layout.NomeDoRegistro}.");
                    yield return new LinhaLida<T>(1, null, [vazio]);
                }

                yield break;
            }

            var campos = parser.Record!;
            // Aspas abertas e nunca fechadas engolem o resto do arquivo, inclusive a última quebra de linha:
            // o registro então não termina numa quebra.
            var terminaEmQuebra = campoComAspasRuins?.EndsWith('\n') != true;
            var primeiraLinha = PrimeiraLinhaDoRegistro(parser.RawRow, parser.RawRecord, terminaEmQuebra);
            ultimaLinha = parser.RawRow;

            // O CsvHelper ignora as linhas vazias, mas não as que só têm espaços: viram um registro de um campo vazio.
            if (campos.Length == 1 && campos[0].Length == 0)
            {
                continue;
            }

            if (!cabecalhoLido)
            {
                cabecalhoLido = true;
                if (!aspasRuins && campos.SequenceEqual(layout.Colunas))
                {
                    continue;
                }

                var erro = new ErroDeLeitura(primeiraLinha, null, MensagemDoCabecalho(layout, parser.RawRecord));
                yield return new LinhaLida<T>(primeiraLinha, null, [erro]);
                yield break;
            }

            var contexto = new ContextoDaLinha(primeiraLinha);
            T? registro = null;
            if (aspasRuins)
            {
                contexto.Erro(null, "Aspas mal colocadas ou não fechadas. Use aspas só em volta do campo inteiro, como \"Café; grande\", e feche-as.");
            }
            else if (campos.Length != layout.Colunas.Count)
            {
                contexto.Erro(null, $"A linha tem {campos.Length} colunas, mas o layout tem {layout.Colunas.Count} colunas. Confira o separador ({layout.Separador}) e as aspas.");
            }
            else
            {
                registro = montar(campos, contexto);
            }

            yield return contexto.Erros.Count == 0 && registro is not null
                ? new LinhaLida<T>(primeiraLinha, registro, [])
                : new LinhaLida<T>(primeiraLinha, null, contexto.Erros);
        }
    }

    /// <summary>
    /// O <c>RawRow</c> do CsvHelper é a linha física onde o registro <b>termina</b>. Um campo entre aspas pode ter
    /// quebras de linha, então a linha onde ele começa é o <c>RawRow</c> menos as quebras de dentro do registro
    /// (a quebra do fim, que o <c>RawRecord</c> traz, não conta). O <c>Row</c> não serve: ignora as linhas em branco.
    /// </summary>
    private static int PrimeiraLinhaDoRegistro(int linhaFinal, string? registroBruto, bool terminaEmQuebra)
    {
        if (string.IsNullOrEmpty(registroBruto))
        {
            return linhaFinal;
        }

        var quebras = registroBruto.Count(c => c == '\n');
        if (terminaEmQuebra && registroBruto[^1] == '\n')
        {
            quebras--;
        }

        return linhaFinal - quebras;
    }

    private static string MensagemDoCabecalho(LayoutCsv layout, string? cabecalhoBruto)
    {
        var separadorTrocado = layout.Separador == ';' ? ',' : ';';
        if (cabecalhoBruto?.Trim() == string.Join(separadorTrocado, layout.Colunas))
        {
            return $"O separador deste arquivo é {Nome(separadorTrocado)}, mas o {layout.NomeDoArquivo} usa {Nome(layout.Separador)} ({layout.Separador}). Salve o arquivo com {layout.Separador} entre as colunas.";
        }

        return $"Cabeçalho inválido. Esperado: {string.Join(layout.Separador, layout.Colunas)}. Confira se este é o {layout.NomeDoArquivo} e se o separador é {layout.Separador}.";
    }

    private static string Nome(char separador) => separador == ';' ? "ponto e vírgula" : "a vírgula";
}
