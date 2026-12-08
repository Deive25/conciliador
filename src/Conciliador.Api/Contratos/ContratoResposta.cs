using Conciliador.Dominio.Contratos;

namespace Conciliador.Api.Contratos;

/// <summary>Uma condição como a API a mostra. A bandeira sai como nos arquivos (<c>VISA</c>) e a faixa pelo nome do enum.</summary>
public sealed record CondicaoResposta(string Bandeira, string Faixa, decimal Taxa, int PrazoDias)
{
    public static CondicaoResposta De(CondicaoDoContrato c) =>
        new(c.Bandeira.ToString().ToUpperInvariant(), c.Faixa.ToString(), c.Taxa, c.PrazoDias);
}

public sealed record ContratoResposta(IReadOnlyList<CondicaoResposta> Condicoes)
{
    public static ContratoResposta De(IEnumerable<CondicaoDoContrato> condicoes) =>
        new([.. condicoes.Select(CondicaoResposta.De)]);
}

/// <summary>
/// O corpo do <c>PUT /contrato</c>. Tudo é opcional de propósito: o que falta vira um erro por campo, em português
/// (e não um 400 genérico do framework).
/// </summary>
public sealed record CondicaoRequisicao(string? Bandeira, string? Faixa, decimal? Taxa, int? PrazoDias);

public sealed record ContratoRequisicao(List<CondicaoRequisicao?>? Condicoes);
