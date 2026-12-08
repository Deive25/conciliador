namespace Conciliador.Dominio.Contratos;

/// <summary>A condição do contrato para uma bandeira e uma faixa: a taxa (em %, por exemplo 2,99) e o prazo em dias.</summary>
public sealed record CondicaoDoContrato(Bandeira Bandeira, Faixa Faixa, decimal Taxa, int PrazoDias)
{
    /// <summary>
    /// Taxa esperada de uma parcela (spec §4.4): <c>bruto × taxa / 100</c> arredondado a 2 casas, meio para cima.
    /// Para valores positivos, <see cref="MidpointRounding.AwayFromZero"/> é o "meio para cima".
    /// </summary>
    public decimal TaxaEsperada(decimal valorBruto) =>
        Math.Round(valorBruto * Taxa / 100m, 2, MidpointRounding.AwayFromZero);
}
