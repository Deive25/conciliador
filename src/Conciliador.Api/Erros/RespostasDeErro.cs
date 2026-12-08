using System.Text.Json;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Conciliador.Api.Erros;

/// <summary>O 400 em ProblemDetails com os erros por campo, e a leitura do corpo JSON que devolve esse 400.</summary>
public static class RespostasDeErro
{
    public const string CampoDoCorpo = "corpo";

    public static IResult Invalido(string campo, string mensagem) =>
        Invalido(new Dictionary<string, string[]> { [campo] = [mensagem] });

    public static IResult Invalido(IEnumerable<(string Campo, string Mensagem)> erros) =>
        Invalido(erros.GroupBy(e => e.Campo).ToDictionary(g => g.Key, g => g.Select(e => e.Mensagem).ToArray()));

    public static IResult Invalido(Dictionary<string, string[]> erros) =>
        TypedResults.ValidationProblem(erros, title: TitulosDeErro.Para(StatusCodes.Status400BadRequest));

    /// <summary>
    /// Lê o corpo como JSON. Sem corpo, sem JSON, JSON quebrado ou com o tipo errado num campo, o 400 sai em português
    /// no campo <c>corpo</c>: o do framework seria genérico e em inglês.
    /// </summary>
    public static async Task<(T? Corpo, IResult? Erro)> LerCorpoAsync<T>(HttpRequest requisicao, CancellationToken parada)
        where T : class
    {
        if (!requisicao.HasJsonContentType())
        {
            return (null, Invalido(CampoDoCorpo, "Envie o corpo como JSON (Content-Type: application/json)."));
        }

        try
        {
            var corpo = await requisicao.ReadFromJsonAsync<T>(parada);
            return corpo is null
                ? (null, Invalido(CampoDoCorpo, "O corpo está vazio."))
                : (corpo, null);
        }
        catch (JsonException)
        {
            return (null, Invalido(CampoDoCorpo, "O corpo não é um JSON válido para esta rota."));
        }
    }
    /// <summary>
    /// Descreve o corpo JSON no OpenAPI. O <c>Accepts</c> não serve: ele faz o framework responder 415 em inglês a quem
    /// manda outro tipo de conteúdo, e aqui o corpo errado dá o 400 em português, no campo <c>corpo</c>.
    /// </summary>
    public static TBuilder ComCorpoJson<TBuilder>(this TBuilder rota, string descricao)
        where TBuilder : IEndpointConventionBuilder =>
        rota.AddOpenApiOperationTransformer((operacao, _, _) =>
        {
            operacao.RequestBody = new OpenApiRequestBody
            {
                Required = true,
                Description = descricao,
                Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/json"] = new() { Schema = new OpenApiSchema { Type = JsonSchemaType.Object } },
                },
            };
            return Task.CompletedTask;
        });
}
