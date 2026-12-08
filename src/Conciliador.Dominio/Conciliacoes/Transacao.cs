using Conciliador.Dominio.Contratos;
using Conciliador.Dominio.Recebiveis;

namespace Conciliador.Dominio.Conciliacoes;

/// <summary>
/// As parcelas de um mesmo NSU (spec §4.1). O bruto, a taxa e o líquido são a soma das parcelas. Ela está
/// <see cref="Estornada"/> quando qualquer parcela vem estornada, e <see cref="Inconsistente"/> quando as parcelas
/// não são exatamente 1..total ou discordam entre si. Nesse caso, os atributos vêm da primeira parcela e a
/// <see cref="DataHora"/> é a mais cedo entre as parcelas.
/// </summary>
public sealed record Transacao(
    long Nsu,
    DateTime DataHora,
    Bandeira Bandeira,
    Modalidade Modalidade,
    int TotalParcelas,
    string FinalCartao,
    decimal ValorBruto,
    decimal Taxa,
    decimal ValorLiquido,
    bool Estornada,
    bool Inconsistente,
    IReadOnlyList<Parcela> Parcelas)
{
    /// <summary>Data da venda do lado da adquirente, a que decide o período.</summary>
    public DateOnly Data => DateOnly.FromDateTime(DataHora);

    /// <summary>Faixa do contrato. Só faz sentido numa transação consistente.</summary>
    public Faixa Faixa => Faixas.Da(Modalidade, TotalParcelas);

    /// <summary>Monta a transação de um NSU. Todas as parcelas precisam ser do mesmo NSU.</summary>
    public static Transacao Montar(IEnumerable<Parcela> parcelas)
    {
        // A ordem total (número, data, autorização, bruto) faz o resultado não depender da ordem da entrada.
        var ordenadas = parcelas
            .OrderBy(p => p.Numero)
            .ThenBy(p => p.DataHoraVenda)
            .ThenBy(p => p.Autorizacao, StringComparer.Ordinal)
            .ThenBy(p => p.ValorBruto)
            .ToArray();
        if (ordenadas.Length == 0)
        {
            throw new ArgumentException("A transação precisa de ao menos uma parcela.", nameof(parcelas));
        }

        var primeira = ordenadas[0];
        if (ordenadas.Any(p => p.Nsu != primeira.Nsu))
        {
            throw new ArgumentException("As parcelas precisam ser do mesmo NSU.", nameof(parcelas));
        }

        var inconsistente =
            primeira.TotalParcelas < 1
            || !ordenadas.Select(p => p.Numero).SequenceEqual(Enumerable.Range(1, primeira.TotalParcelas))
            || ordenadas.Any(p =>
                p.Autorizacao != primeira.Autorizacao
                || p.DataHoraVenda != primeira.DataHoraVenda
                || p.Bandeira != primeira.Bandeira
                || p.Modalidade != primeira.Modalidade
                || p.TotalParcelas != primeira.TotalParcelas
                || p.FinalCartao != primeira.FinalCartao);

        return new Transacao(
            primeira.Nsu,
            ordenadas.Min(p => p.DataHoraVenda),
            primeira.Bandeira,
            primeira.Modalidade,
            primeira.TotalParcelas,
            primeira.FinalCartao,
            ordenadas.Sum(p => p.ValorBruto),
            ordenadas.Sum(p => p.Taxa),
            ordenadas.Sum(p => p.ValorLiquido),
            ordenadas.Any(p => p.Situacao == SituacaoDaParcela.Estornada),
            inconsistente,
            ordenadas);
    }

    /// <summary>Agrupa as parcelas por NSU. A ordem do resultado é a do NSU.</summary>
    public static IReadOnlyList<Transacao> Agrupar(IEnumerable<Parcela> parcelas) =>
        parcelas.GroupBy(p => p.Nsu).OrderBy(g => g.Key).Select(Montar).ToArray();
}
