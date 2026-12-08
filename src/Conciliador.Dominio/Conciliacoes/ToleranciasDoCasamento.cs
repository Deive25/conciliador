namespace Conciliador.Dominio.Conciliacoes;

/// <summary>
/// As tolerâncias do casamento (spec §4.5 e §4.6). Todos os limites são inclusivos: 24 h ainda é candidata,
/// e 2 min ainda é empate.
/// </summary>
/// <param name="JanelaDeCandidatas">Distância máxima de horário entre a venda e a transação na 2ª passada.</param>
/// <param name="Empate">Duas distâncias empatam quando diferem em até isto, porque a loja grava só os minutos.</param>
/// <param name="FolgaDaTaxa">Diferença aceita entre a taxa cobrada e a esperada, por parcela.</param>
/// <param name="CobrancaEmDobro">Distância máxima entre as transações para suspeitar de cobrança em dobro.</param>
public sealed record ToleranciasDoCasamento(
    TimeSpan JanelaDeCandidatas,
    TimeSpan Empate,
    decimal FolgaDaTaxa,
    TimeSpan CobrancaEmDobro)
{
    /// <summary>Os padrões da spec: 24 h, 2 min, R$ 0,01 e 10 min.</summary>
    public static ToleranciasDoCasamento Padrao { get; } =
        new(TimeSpan.FromHours(24), TimeSpan.FromMinutes(2), 0.01m, TimeSpan.FromMinutes(10));

    /// <summary>A taxa cobrada é aceita quando difere da esperada em até a folga (inclusive).</summary>
    public bool TaxaAceita(decimal esperada, decimal cobrada) => Math.Abs(cobrada - esperada) <= FolgaDaTaxa;
}
