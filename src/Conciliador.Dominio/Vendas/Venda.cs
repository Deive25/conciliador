namespace Conciliador.Dominio.Vendas;

/// <summary>Uma linha do arquivo de vendas da loja (spec §4.2). A data e a hora ficam como vieram, sem fuso.</summary>
public sealed record Venda(
    string IdVenda,
    DateTime DataHora,
    decimal Valor,
    FormaDePagamento Forma,
    Bandeira? Bandeira,
    int Parcelas,
    long? Nsu,
    SituacaoDaVenda Situacao);
