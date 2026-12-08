using Conciliador.Dominio.Recebiveis;
using Conciliador.Dominio.Vendas;

namespace Conciliador.Dominio.Contratos;

/// <summary>Faixa de taxa e prazo do contrato (spec §4.1), calculada da modalidade e do número de parcelas.</summary>
public enum Faixa
{
    Debito,
    CreditoAVista,
    Parcelado2a6,
    Parcelado7a12,
}

/// <summary>Calcula a <see cref="Faixa"/> do lado da adquirente (modalidade) e do lado da loja (forma).</summary>
public static class Faixas
{
    /// <summary>Faixa de uma transação: débito, ou crédito em 1x, de 2 a 6 ou de 7 a 12 parcelas.</summary>
    public static Faixa Da(Modalidade modalidade, int parcelas) => modalidade switch
    {
        Modalidade.Debito => Faixa.Debito,
        Modalidade.Credito => DoCredito(parcelas),
        _ => throw new ArgumentOutOfRangeException(nameof(modalidade)),
    };

    /// <summary>A mesma regra para a venda da loja. Só crédito e débito têm faixa.</summary>
    public static Faixa Da(FormaDePagamento forma, int parcelas) => forma switch
    {
        FormaDePagamento.Debito => Faixa.Debito,
        FormaDePagamento.Credito => DoCredito(parcelas),
        _ => throw new ArgumentOutOfRangeException(nameof(forma), forma, "Só crédito e débito têm faixa."),
    };

    private static Faixa DoCredito(int parcelas) => parcelas switch
    {
        < 1 => throw new ArgumentOutOfRangeException(nameof(parcelas), parcelas, "O número de parcelas começa em 1."),
        1 => Faixa.CreditoAVista,
        <= 6 => Faixa.Parcelado2a6,
        _ => Faixa.Parcelado7a12,
    };
}
