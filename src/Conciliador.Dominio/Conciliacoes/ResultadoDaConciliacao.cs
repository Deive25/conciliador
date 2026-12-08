namespace Conciliador.Dominio.Conciliacoes;

/// <summary>Como o par foi formado: pelo NSU (1ª passada) ou pelos atributos (2ª passada).</summary>
public enum OrigemDoPar
{
    PeloNsu,
    PelosAtributos,
}

/// <summary>Uma venda casada com uma transação.</summary>
public sealed record ParConciliado(string IdVenda, long Nsu, OrigemDoPar Origem);

/// <summary>Vendas no cartão do período, com as canceladas.</summary>
public sealed record TotalDeVendas(int Quantidade, decimal Valor);

/// <summary>Transações do período (com as estornadas e as inconsistentes): bruto, taxa e líquido somados.</summary>
public sealed record TotalDeTransacoes(int Quantidade, decimal Bruto, decimal Taxa, decimal Liquido);

public sealed record TotalPorTipo(TipoDeDivergencia Tipo, int Quantidade, decimal Valor);

/// <summary>O resumo da conciliação (spec §4.7), só com o que é do período pela regra das datas.</summary>
/// <param name="ParesPeloNsu">Pares pelo NSU, contados pela data da venda.</param>
/// <param name="ParesPelosAtributos">Pares pelos atributos, contados pela data da venda.</param>
/// <param name="Divergencias">Os nove tipos, nesta ordem, inclusive os que deram zero.</param>
/// <param name="TransacoesSemCondicao">Transações não estornadas e consistentes que o contrato não cobre.</param>
public sealed record ResumoDaConciliacao(
    TotalDeVendas Vendas,
    TotalDeTransacoes Transacoes,
    int ParesPeloNsu,
    int ParesPelosAtributos,
    IReadOnlyList<TotalPorTipo> Divergencias,
    int TransacoesSemCondicao);

/// <summary>
/// O resultado da conciliação. Os <see cref="Pares"/> são todos os formados, inclusive os das bordas (de − 1 e
/// ate + 1), na ordem das vendas. As <see cref="Divergencias"/> são só as do período, ordenadas por
/// (data, tipo, id_venda, NSUs).
/// </summary>
public sealed record ResultadoDaConciliacao(
    IReadOnlyList<ParConciliado> Pares,
    IReadOnlyList<Divergencia> Divergencias,
    ResumoDaConciliacao Resumo);
