using System.Globalization;
using Conciliador.Api.Erros;
using Conciliador.Dominio.Conciliacoes;
using Conciliador.Processamento.Conciliacoes;
using Conciliador.Processamento.Dados;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Conciliador.Api.Conciliacoes;

public static class RotasDeConciliacoes
{
    private const string FormatoDaData = "yyyy-MM-dd";

    public static IEndpointRouteBuilder MapConciliacoes(this IEndpointRouteBuilder rotas)
    {
        var grupo = rotas.MapGroup("/conciliacoes").WithTags("Conciliações");

        grupo.MapPost("/", Criar)
            .WithSummary("Pede a conciliação de um período (no máximo 31 dias). Ela roda na fila.")
            .ComCorpoJson("""{ "de": "2026-11-01", "ate": "2026-11-30" }""")
            .Produces<ConciliacaoResposta>(StatusCodes.Status202Accepted)
            .ProducesValidationProblem();

        grupo.MapGet("/", Listar)
            .WithSummary("As 50 conciliações mais recentes, da mais nova para a mais antiga.")
            .Produces<ConciliacaoResposta[]>();

        grupo.MapGet("/{id:long}", Consultar)
            .WithSummary("Uma conciliação, com a situação e, quando concluída, o resumo.")
            .Produces<ConciliacaoResposta>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        grupo.MapDivergencias();
        grupo.MapCsvDeDivergencias();

        return rotas;
    }

    private static async Task<IResult> Criar(
        HttpContext contexto, CriadorDeConciliacoes criador, CancellationToken parada)
    {
        var (corpo, erroDoCorpo) = await RespostasDeErro.LerCorpoAsync<PeriodoRequisicao>(contexto.Request, parada);
        if (erroDoCorpo is not null)
        {
            return erroDoCorpo;
        }

        var erros = new List<(string Campo, string Mensagem)>();
        var de = LerData(corpo!.De, "de", "inicial", erros);
        var ate = LerData(corpo.Ate, "ate", "final", erros);
        if (erros.Count > 0)
        {
            return RespostasDeErro.Invalido(erros);
        }

        var periodo = new Periodo(de!.Value, ate!.Value);
        erros.AddRange(periodo.Validar().Select(e => (e.Campo, e.Mensagem)));
        if (erros.Count > 0)
        {
            return RespostasDeErro.Invalido(erros);
        }

        var conciliacao = await criador.CriarAsync(periodo, parada);
        return TypedResults.Accepted($"/conciliacoes/{conciliacao.Id}", ConciliacaoResposta.Da(conciliacao));
    }

    private static async Task<Ok<ConciliacaoResposta[]>> Listar(ConciliadorDbContext banco, CancellationToken parada)
    {
        var conciliacoes = await banco.Conciliacoes
            .AsNoTracking()
            .Include(c => c.Trabalho)
            .OrderByDescending(c => c.Id)
            .Take(50)
            .ToListAsync(parada);

        return TypedResults.Ok(conciliacoes.Select(ConciliacaoResposta.Da).ToArray());
    }

    private static async Task<IResult> Consultar(long id, ConciliadorDbContext banco, CancellationToken parada)
    {
        var conciliacao = await banco.Conciliacoes
            .AsNoTracking()
            .Include(c => c.Trabalho)
            .FirstOrDefaultAsync(c => c.Id == id, parada);

        return conciliacao is null
            ? TypedResults.Problem(
                detail: "Conciliação não encontrada.",
                statusCode: StatusCodes.Status404NotFound,
                title: TitulosDeErro.Para(StatusCodes.Status404NotFound))
            : TypedResults.Ok(ConciliacaoResposta.Da(conciliacao));
    }

    /// <summary>Só <c>yyyy-MM-dd</c>, com a cultura invariante: a data não depende do idioma da máquina.</summary>
    private static DateOnly? LerData(string? texto, string campo, string nome, List<(string, string)> erros)
    {
        if (string.IsNullOrWhiteSpace(texto))
        {
            erros.Add((campo, $"Informe a data {nome} (aaaa-mm-dd)."));
            return null;
        }

        if (DateOnly.TryParseExact(texto, FormatoDaData, CultureInfo.InvariantCulture, DateTimeStyles.None, out var data))
        {
            return data;
        }

        erros.Add((campo, $"A data {nome} deve estar no formato aaaa-mm-dd (por exemplo, 2026-11-01)."));
        return null;
    }
}
