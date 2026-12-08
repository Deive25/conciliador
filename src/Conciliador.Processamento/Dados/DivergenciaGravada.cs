using Conciliador.Dominio.Conciliacoes;

namespace Conciliador.Processamento.Dados;

/// <summary>
/// Uma divergência gravada (tabela <c>divergencias</c>). O <see cref="Detalhe"/> guarda, em JSON, o que o domínio
/// calculou na hora (a taxa esperada, o vencimento): o contrato pode mudar depois, e a divergência não muda com ele.
/// </summary>
public class DivergenciaGravada
{
    public long Id { get; set; }
    public long ConciliacaoId { get; set; }
    public TipoDeDivergencia Tipo { get; set; }
    public DateOnly Data { get; set; }
    public string? IdVenda { get; set; }
    public long[] Nsus { get; set; } = [];
    public decimal Valor { get; set; }

    /// <summary>JSON (<c>jsonb</c>) do detalhe do tipo, ou <c>null</c> nos tipos sem detalhe.</summary>
    public string? Detalhe { get; set; }
}
