using System.Text.Json.Serialization;

namespace Conciliador.Dominio.Conciliacoes;

/// <summary>Os nove tipos de divergência (spec §4.6), na ordem usada para ordenar o resultado.</summary>
public enum TipoDeDivergencia
{
    VendaSemPagamento,
    PagamentoSemVenda,
    DadosDiferentes,
    TaxaDiferente,
    ForaDoPrazo,
    PossivelCobrancaEmDobro,
    EstornoSemCancelamento,
    CanceladaECobrada,
    AConferir,
}

/// <summary>
/// Um problema que a conciliação encontrou. A <see cref="Data"/> é a que decide o período (spec §4.5), o
/// <see cref="IdVenda"/> vem vazio nas divergências só de transação e o <see cref="Valor"/> depende do tipo
/// (plano do 1.4, decisão 5). Os <see cref="Nsus"/> saem em ordem crescente.
/// </summary>
public sealed record Divergencia(
    TipoDeDivergencia Tipo,
    DateOnly Data,
    string? IdVenda,
    IReadOnlyList<long> Nsus,
    decimal Valor,
    DetalheDaDivergencia? Detalhe);

/// <summary>
/// O detalhe próprio de cada tipo. São records simples, para a API gravar em <c>jsonb</c> com System.Text.Json
/// (o <c>JsonDerivedType</c> faz a serialização usar o tipo concreto).
/// </summary>
[JsonDerivedType(typeof(DetalheDadosDiferentes))]
[JsonDerivedType(typeof(DetalheTaxaDiferente))]
[JsonDerivedType(typeof(DetalheForaDoPrazo))]
[JsonDerivedType(typeof(DetalheCobrancaEmDobro))]
[JsonDerivedType(typeof(DetalheAConferir))]
public abstract record DetalheDaDivergencia;

/// <summary>Um campo que difere entre a venda e a transação, com os dois lados em texto.</summary>
public sealed record CampoDiferente(string Campo, string Venda, string Adquirente);

public sealed record DetalheDadosDiferentes(IReadOnlyList<CampoDiferente> Campos) : DetalheDaDivergencia;

/// <summary>Uma parcela fora da folga da taxa, com a esperada e a cobrada.</summary>
public sealed record ParcelaComTaxaDiferente(int Numero, decimal Esperada, decimal Cobrada);

/// <summary>A taxa contratada (%) e as parcelas fora da folga. A esperada fica gravada, e não recalculada.</summary>
public sealed record DetalheTaxaDiferente(decimal TaxaContratada, IReadOnlyList<ParcelaComTaxaDiferente> Parcelas)
    : DetalheDaDivergencia;

/// <summary>Uma parcela paga depois do vencimento.</summary>
public sealed record ParcelaForaDoPrazo(int Numero, DateOnly Vencimento, DateOnly Pagamento, int DiasDeAtraso, decimal ValorLiquido);

public sealed record DetalheForaDoPrazo(int PrazoContratadoDias, IReadOnlyList<ParcelaForaDoPrazo> Parcelas)
    : DetalheDaDivergencia;

/// <summary>O NSU da transação casada mais próxima no tempo (no empate, o menor).</summary>
public sealed record DetalheCobrancaEmDobro(long NsuCasado) : DetalheDaDivergencia;

public sealed record DetalheAConferir(string Motivo) : DetalheDaDivergencia;
