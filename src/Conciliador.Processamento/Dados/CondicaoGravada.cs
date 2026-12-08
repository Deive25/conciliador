using Conciliador.Dominio;
using Conciliador.Dominio.Contratos;

namespace Conciliador.Processamento.Dados;

/// <summary>Uma condição do contrato gravada (tabela <c>condicoes_contrato</c>, chave bandeira + faixa).</summary>
public class CondicaoGravada
{
    public Bandeira Bandeira { get; set; }
    public Faixa Faixa { get; set; }

    /// <summary>Em %, por exemplo 2,99.</summary>
    public decimal Taxa { get; set; }

    public int PrazoDias { get; set; }
}
