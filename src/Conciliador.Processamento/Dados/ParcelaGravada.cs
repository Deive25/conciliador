using Conciliador.Dominio;
using Conciliador.Dominio.Recebiveis;

namespace Conciliador.Processamento.Dados;

/// <summary>
/// Uma parcela do extrato gravada (tabela <c>parcelas</c>, chave <c>nsu</c> + <c>parcela</c>).
/// O <see cref="ImportacaoId"/> é o da importação que gravou a linha por último (ADR 0005).
/// </summary>
public class ParcelaGravada
{
    public long Nsu { get; set; }
    public int Parcela { get; set; }
    public string Autorizacao { get; set; } = "";
    public DateTime DataHoraVenda { get; set; }
    public Bandeira Bandeira { get; set; }
    public Modalidade Modalidade { get; set; }
    public int TotalParcelas { get; set; }
    public string FinalCartao { get; set; } = "";
    public decimal ValorBruto { get; set; }
    public decimal Taxa { get; set; }
    public decimal ValorLiquido { get; set; }
    public DateOnly DataPagamento { get; set; }
    public SituacaoDaParcela Situacao { get; set; }
    public long ImportacaoId { get; set; }
}
