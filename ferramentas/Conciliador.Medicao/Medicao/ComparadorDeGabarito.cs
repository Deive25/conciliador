using Conciliador.Dominio.Conciliacoes;
using Conciliador.Medicao.Gerador;

namespace Conciliador.Medicao.Execucao;

/// <summary>O resultado de comparar o gabarito com o que a conciliação achou.</summary>
public sealed record ResultadoDaComparacao(
    int Esperadas,
    int Obtidas,
    IReadOnlyList<string> AMais,
    IReadOnlyList<string> AMenos,
    IReadOnlyList<string> DiferencasDoResumo)
{
    public bool Confere => AMais.Count == 0 && AMenos.Count == 0 && DiferencasDoResumo.Count == 0;
}

public static class ComparadorDeGabarito
{
    private const int MaximoDeLinhasMostradas = 10;

    /// <summary>
    /// Compara as divergências como conjuntos de linhas (a ordem não conta, e uma linha repetida conta as vezes que repete) e
    /// o resumo. <c>AMais</c> são as linhas que a conciliação trouxe e o gabarito não tem; <c>AMenos</c>, o contrário.
    /// Só as primeiras de cada lado ficam na lista, mas as contagens são as totais.
    /// </summary>
    public static ResultadoDaComparacao Comparar(Gabarito esperado, IReadOnlyList<string> obtidas, ResumoDaConciliacao resumoObtido)
    {
        var contagem = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var linha in esperado.Linhas)
        {
            var texto = linha.ComoTexto();
            contagem[texto] = contagem.GetValueOrDefault(texto) + 1;
        }

        var aMais = new List<string>();
        foreach (var linha in obtidas)
        {
            if (contagem.TryGetValue(linha, out var restantes) && restantes > 0)
            {
                contagem[linha] = restantes - 1;
            }
            else
            {
                aMais.Add(linha);
            }
        }

        var aMenos = contagem
            .Where(par => par.Value > 0)
            .SelectMany(par => Enumerable.Repeat(par.Key, par.Value))
            .Order(StringComparer.Ordinal)
            .ToList();

        return new ResultadoDaComparacao(
            esperado.Linhas.Count,
            obtidas.Count,
            [.. aMais.Order(StringComparer.Ordinal)],
            aMenos,
            ConferenciaDoResumo.Diferencas(esperado.Resumo, resumoObtido));
    }

    public static IReadOnlyList<string> Primeiras(IReadOnlyList<string> linhas) => [.. linhas.Take(MaximoDeLinhasMostradas)];
}
