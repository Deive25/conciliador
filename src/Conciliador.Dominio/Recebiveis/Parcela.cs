namespace Conciliador.Dominio.Recebiveis;

/// <summary>
/// Uma linha do extrato de recebíveis da adquirente (spec §4.2). Os valores chegam em centavos e ficam em reais.
/// O <see cref="FinalCartao"/> é texto, porque <c>0042</c> é um identificador, e não um número.
/// </summary>
public sealed record Parcela(
    long Nsu,
    string Autorizacao,
    DateTime DataHoraVenda,
    Bandeira Bandeira,
    Modalidade Modalidade,
    int Numero,
    int TotalParcelas,
    string FinalCartao,
    decimal ValorBruto,
    decimal Taxa,
    decimal ValorLiquido,
    DateOnly DataPagamento,
    SituacaoDaParcela Situacao);
