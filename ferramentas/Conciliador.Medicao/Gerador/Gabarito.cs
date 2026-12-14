using System.Globalization;
using System.Text.Json;
using Conciliador.Dominio.Conciliacoes;
using Conciliador.Processamento.Conciliacoes;

namespace Conciliador.Medicao.Gerador;

/// <summary>
/// Uma divergência que os arquivos gerados devem produzir, no formato do CSV da API (<c>tipo;data;id_venda;nsus;valor</c>,
/// sem a descrição): data <c>dd/MM/aaaa</c>, valor <c>1250,00</c> e NSUs separados por espaço.
/// </summary>
public sealed record LinhaDoGabarito(TipoDeDivergencia Tipo, DateOnly Data, string? IdVenda, IReadOnlyList<long> Nsus, decimal Valor)
{
    public const string Cabecalho = "tipo;data;id_venda;nsus;valor";

    public string ComoTexto() => Formatar(Tipo, Data, IdVenda, Nsus, Valor);

    public static string Formatar(TipoDeDivergencia tipo, DateOnly data, string? idVenda, IEnumerable<long> nsus, decimal valor) =>
        string.Join(
            ';',
            tipo.ToString(),
            data.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            idVenda ?? "",
            string.Join(' ', nsus),
            valor.ToString("F2", CultureInfo.InvariantCulture).Replace('.', ','));

    public static LinhaDoGabarito Ler(string texto)
    {
        var campos = texto.Split(';');
        if (campos.Length != 5)
        {
            throw new FormatException($"Linha do gabarito com {campos.Length} campos (esperado 5): {texto}");
        }

        return new LinhaDoGabarito(
            Enum.Parse<TipoDeDivergencia>(campos[0]),
            DateOnly.ParseExact(campos[1], "dd/MM/yyyy", CultureInfo.InvariantCulture),
            campos[2].Length == 0 ? null : campos[2],
            [.. campos[3].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => long.Parse(n, CultureInfo.InvariantCulture))],
            decimal.Parse(campos[4].Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture));
    }
}

/// <summary>O que os arquivos gerados devem dar: as divergências e o resumo da conciliação do mês inteiro.</summary>
public sealed record Gabarito(IReadOnlyList<LinhaDoGabarito> Linhas, ResumoDaConciliacao Resumo)
{
    /// <summary>As opções do JSON do resumo esperado: as mesmas do resumo gravado pela conciliação, e indentadas para leitura.</summary>
    internal static JsonSerializerOptions OpcoesDoResumo { get; } = new(ExecutorDeConciliacoes.OpcoesDoJson) { WriteIndented = true };

    /// <summary>Lê o gabarito que o <c>gerar</c> deixou numa pasta (<c>gabarito.csv</c> e <c>resumo-esperado.json</c>).</summary>
    public static Gabarito LerDaPasta(string pasta)
    {
        var linhas = File.ReadAllLines(Path.Combine(pasta, GeradorDeArquivos.NomeDoGabarito))
            .Skip(1)
            .Where(l => l.Length > 0)
            .Select(LinhaDoGabarito.Ler)
            .ToList();
        var resumo = JsonSerializer.Deserialize<ResumoDaConciliacao>(
            File.ReadAllText(Path.Combine(pasta, GeradorDeArquivos.NomeDoResumo)), OpcoesDoResumo)
            ?? throw new InvalidDataException("O resumo esperado está vazio.");
        return new Gabarito(linhas, resumo);
    }
}
