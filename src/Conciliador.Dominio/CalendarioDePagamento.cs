namespace Conciliador.Dominio;

/// <summary>Regras de data do contrato com a adquirente (spec §4.4).</summary>
public static class CalendarioDePagamento
{
    private const int DiasEntreParcelas = 30;

    /// <summary>
    /// Vencimento da parcela: data da venda + prazo + 30 dias por parcela anterior, em dias corridos.
    /// Se cair no sábado ou no domingo, passa para a segunda-feira. Os feriados ficam de fora.
    /// </summary>
    /// <param name="dataDaVenda">Data da venda, do lado da adquirente.</param>
    /// <param name="prazoDias">Prazo do contrato, de 0 a 365 dias.</param>
    /// <param name="parcela">Número da parcela, de 1 a 12.</param>
    public static DateOnly Vencimento(DateOnly dataDaVenda, int prazoDias, int parcela)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(prazoDias, 0, nameof(prazoDias));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(prazoDias, 365, nameof(prazoDias));
        ArgumentOutOfRangeException.ThrowIfLessThan(parcela, 1, nameof(parcela));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(parcela, 12, nameof(parcela));

        var vencimento = dataDaVenda.AddDays(prazoDias + (DiasEntreParcelas * (parcela - 1)));

        return vencimento.DayOfWeek switch
        {
            DayOfWeek.Saturday => vencimento.AddDays(2),
            DayOfWeek.Sunday => vencimento.AddDays(1),
            _ => vencimento,
        };
    }
}
