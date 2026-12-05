namespace Conciliador.Dominio.Vendas;

/// <summary>Como a venda foi paga. Só <see cref="Credito"/> e <see cref="Debito"/> entram no casamento.</summary>
public enum FormaDePagamento
{
    Credito,
    Debito,
    Pix,
    Dinheiro,
}
