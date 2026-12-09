using System.Text.Json;
using Conciliador.Dominio.Conciliacoes;
using Conciliador.Processamento.Conciliacoes;

namespace Conciliador.Api.Conciliacoes;

/// <summary>
/// Uma divergência como a API a mostra. A <see cref="Descricao"/> é o texto em português do domínio, e o
/// <see cref="Detalhe"/> é o JSON que o domínio gravou (varia por tipo), ou <c>null</c> nos tipos sem detalhe.
/// </summary>
public sealed record DivergenciaResposta(
    string Tipo,
    DateOnly Data,
    string? IdVenda,
    long[] Nsus,
    decimal Valor,
    string Descricao,
    JsonElement? Detalhe)
{
    public static DivergenciaResposta Da(TipoDeDivergencia tipo, DateOnly data, string? idVenda, long[] nsus, decimal valor, string? detalhe) =>
        new(
            tipo.ToString(),
            data,
            idVenda,
            nsus,
            valor,
            DescricaoDaDivergencia.Para(DivergenciaLida.ParaODominio(tipo, data, idVenda, nsus, valor, detalhe)),
            detalhe is null ? null : JsonSerializer.Deserialize<JsonElement>(detalhe));
}

/// <summary>Uma página da lista: <c>TotalDePaginas</c> é 0 quando não há divergência.</summary>
public sealed record PaginaDeDivergencias(int Pagina, int Tamanho, long Total, int TotalDePaginas, DivergenciaResposta[] Itens);
