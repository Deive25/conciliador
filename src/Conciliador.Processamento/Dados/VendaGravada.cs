using Conciliador.Dominio;
using Conciliador.Dominio.Vendas;

namespace Conciliador.Processamento.Dados;

/// <summary>
/// Uma venda gravada (tabela <c>vendas</c>, chave <c>id_venda</c>). O <see cref="ImportacaoId"/> é o da importação
/// que gravou a linha por último: é ele que decide "a mais nova vence" (ADR 0005).
/// </summary>
public class VendaGravada
{
    public string IdVenda { get; set; } = "";
    public DateTime DataHora { get; set; }
    public decimal Valor { get; set; }
    public FormaDePagamento Forma { get; set; }
    public Bandeira? Bandeira { get; set; }
    public int Parcelas { get; set; }
    public long? Nsu { get; set; }
    public SituacaoDaVenda Situacao { get; set; }
    public long ImportacaoId { get; set; }
}
