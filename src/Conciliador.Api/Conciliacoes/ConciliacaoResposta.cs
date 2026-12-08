using System.Text.Json;
using Conciliador.Processamento.Dados;

namespace Conciliador.Api.Conciliacoes;

/// <summary>
/// O corpo do <c>POST /conciliacoes</c>. As datas chegam como texto e são lidas à mão: o <c>DateOnly</c> do JSON
/// aceitaria só o formato do framework, e o erro sairia genérico.
/// </summary>
public sealed record PeriodoRequisicao(string? De, string? Ate);

/// <summary>
/// A conciliação como a API a mostra. O <see cref="Resumo"/> é o JSON que o domínio gravou (tipos de divergência
/// pelos nomes da spec, dinheiro como número), ou <c>null</c> até concluir.
/// </summary>
public sealed record ConciliacaoResposta(
    long Id,
    DateOnly De,
    DateOnly Ate,
    string Situacao,
    int Tentativas,
    string? Erro,
    DateTimeOffset CriadaEm,
    JsonElement? Resumo)
{
    public static ConciliacaoResposta Da(ConciliacaoGravada c) => new(
        c.Id,
        c.De,
        c.Ate,
        c.Trabalho.Situacao.ToString().ToLowerInvariant(),
        c.Trabalho.Tentativas,
        c.Trabalho.Erro,
        c.CriadaEm,
        c.Resumo is null ? null : JsonSerializer.Deserialize<JsonElement>(c.Resumo));
}
