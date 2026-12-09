using System.Globalization;
using Conciliador.Api.Erros;
using Conciliador.Processamento.Dados;
using Conciliador.Processamento.Importacoes;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using Microsoft.OpenApi;

namespace Conciliador.Api.Importacoes;

public static class RotasDeImportacoes
{
    private const string CampoDoArquivo = "arquivo";

    /// <summary>Folga sobre o limite do arquivo para o limite do Kestrel: o multipart tem cabeçalhos e a fronteira.</summary>
    private const long FolgaDoMultipart = 1024 * 1024;

    public static IEndpointRouteBuilder MapImportacoes(this IEndpointRouteBuilder rotas)
    {
        var grupo = rotas.MapGroup("/importacoes").WithTags("Importações");

        grupo.MapPost("/", Enviar)
            .WithSummary("Envia um arquivo (multipart, campo arquivo).")
            .Produces<ImportacaoResposta>(StatusCodes.Status202Accepted)
            .Produces<ImportacaoResposta>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            // O corpo é lido à mão (MultipartReader), então o ASP.NET não o enxerga; o OpenAPI é descrito aqui.
            .AddOpenApiOperationTransformer((operacao, _, _) =>
            {
                operacao.RequestBody = new OpenApiRequestBody
                {
                    Required = true,
                    Content = new Dictionary<string, OpenApiMediaType>
                    {
                        ["multipart/form-data"] = new()
                        {
                            Schema = new OpenApiSchema
                            {
                                Type = JsonSchemaType.Object,
                                Required = new HashSet<string> { CampoDoArquivo },
                                Properties = new Dictionary<string, IOpenApiSchema>
                                {
                                    [CampoDoArquivo] = new OpenApiSchema
                                    {
                                        Type = JsonSchemaType.String,
                                        Format = "binary",
                                        Description = "O arquivo CSV.",
                                    },
                                },
                            },
                        },
                    },
                };
                return Task.CompletedTask;
            });

        grupo.MapGet("/", Listar)
            .WithSummary("As 50 importações mais recentes, da mais nova para a mais antiga.")
            .Produces<ImportacaoResposta[]>();

        grupo.MapGet("/{id:long}", Consultar)
            .WithSummary("Uma importação, com a situação, as contagens e os erros.")
            .Produces<ImportacaoResposta>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return rotas;
    }

    /// <param name="tipo">Texto, validado à mão: o <c>binding</c> de enum daria um 400 genérico em inglês.</param>
    private static async Task<IResult> Enviar(
        HttpContext contexto,
        string? tipo,
        ReceptorDeImportacoes receptor,
        OpcoesDeImportacao opcoes,
        CancellationToken parada)
    {
        if (!TentarLerTipo(tipo, out var tipoLido))
        {
            return Invalido("tipo", "Informe o tipo: vendas ou recebiveis (em minúsculas).");
        }

        // O Kestrel corta o corpo em 30 MB por padrão. O limite que vale é o nosso, contado durante a cópia;
        // o do Kestrel sobe só para não cortar antes (e deixa de existir nos hosts que não o têm, como o TestServer).
        var limiteDoCorpo = contexto.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (limiteDoCorpo is { IsReadOnly: false })
        {
            limiteDoCorpo.MaxRequestBodySize = opcoes.TamanhoMaximoEmBytes + FolgaDoMultipart;
        }

        if (!MediaTypeHeaderValue.TryParse(contexto.Request.ContentType, out var tipoDoConteudo)
            || !string.Equals(tipoDoConteudo.MediaType.Value, "multipart/form-data", StringComparison.OrdinalIgnoreCase)
            || HeaderUtilities.RemoveQuotes(tipoDoConteudo.Boundary).Length == 0)
        {
            return Invalido(CampoDoArquivo, "Envie o corpo como multipart/form-data, com o arquivo no campo \"arquivo\".");
        }

        try
        {
            var leitor = new MultipartReader(HeaderUtilities.RemoveQuotes(tipoDoConteudo.Boundary).Value!, contexto.Request.Body);

            // As seções que não são o arquivo são lidas e descartadas: o leitor só anda para a frente.
            while (await LerSecaoAsync(leitor, parada) is { } secao)
            {
                var disposicao = secao.GetContentDispositionHeader();
                if (disposicao is null
                    || !string.Equals(HeaderUtilities.RemoveQuotes(disposicao.Name).Value, CampoDoArquivo, StringComparison.Ordinal))
                {
                    continue;
                }

                var nome = HeaderUtilities.RemoveQuotes(
                    disposicao.FileNameStar.HasValue ? disposicao.FileNameStar : disposicao.FileName).Value;

                var resultado = await receptor.ReceberAsync(tipoLido, nome, secao.Body, parada);
                return resultado.Desfecho switch
                {
                    DesfechoDoEnvio.Nova => TypedResults.Accepted(
                        $"/importacoes/{resultado.Importacao!.Id}", ImportacaoResposta.De(resultado.Importacao)),
                    DesfechoDoEnvio.JaExistia => TypedResults.Ok(ImportacaoResposta.De(resultado.Importacao!)),
                    DesfechoDoEnvio.Vazio => Invalido(CampoDoArquivo, "O arquivo está vazio."),
                    _ => GrandeDemais(opcoes.TamanhoMaximoEmBytes),
                };
            }

            return Invalido(CampoDoArquivo, "Envie o arquivo no campo \"arquivo\" do multipart/form-data.");
        }
        catch (EnvioInterrompidoException erro)
        {
            return ErroDeLeitura(erro.InnerException!, opcoes);
        }
    }

    /// <summary>Só a leitura do corpo vira EnvioInterrompido: um IOException da gravação na pasta continua sendo 500.</summary>
    private static async Task<MultipartSection?> LerSecaoAsync(MultipartReader leitor, CancellationToken parada)
    {
        try
        {
            return await leitor.ReadNextSectionAsync(parada);
        }
        catch (Exception erro) when (erro is IOException or InvalidDataException)
        {
            throw new EnvioInterrompidoException(erro);
        }
    }

    /// <summary>
    /// O <see cref="BadHttpRequestException"/> herda de <see cref="IOException"/>: o 413 do Kestrel continua 413,
    /// e o resto é erro de quem enviou o corpo.
    /// </summary>
    private static IResult ErroDeLeitura(Exception erro, OpcoesDeImportacao opcoes) =>
        erro is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge }
            ? GrandeDemais(opcoes.TamanhoMaximoEmBytes)
            : Invalido(CampoDoArquivo, "O envio terminou antes do fim do arquivo ou não é um multipart/form-data válido. Envie de novo.");

    private static async Task<Ok<ImportacaoResposta[]>> Listar(ConciliadorDbContext banco, CancellationToken parada)
    {
        var importacoes = await banco.Importacoes
            .AsNoTracking()
            .Include(i => i.Trabalho)
            .OrderByDescending(i => i.Id)
            .Take(50)
            .ToListAsync(parada);

        return TypedResults.Ok(importacoes.Select(ImportacaoResposta.De).ToArray());
    }

    private static async Task<IResult> Consultar(long id, ConciliadorDbContext banco, CancellationToken parada)
    {
        var importacao = await banco.Importacoes
            .AsNoTracking()
            .Include(i => i.Trabalho)
            .FirstOrDefaultAsync(i => i.Id == id, parada);

        return importacao is null
            ? TypedResults.Problem(
                detail: "Importação não encontrada.",
                statusCode: StatusCodes.Status404NotFound,
                title: TitulosDeErro.Para(StatusCodes.Status404NotFound))
            : TypedResults.Ok(ImportacaoResposta.De(importacao));
    }

    private static bool TentarLerTipo(string? texto, out TipoDeImportacao tipo)
    {
        // Só as duas grafias exatas (minúsculas): Enum.TryParse aceitaria números e "Vendas".
        switch (texto)
        {
            case "vendas":
                tipo = TipoDeImportacao.Vendas;
                return true;
            case "recebiveis":
                tipo = TipoDeImportacao.Recebiveis;
                return true;
            default:
                tipo = default;
                return false;
        }
    }

    private static IResult Invalido(string campo, string mensagem) =>
        TypedResults.ValidationProblem(
            new Dictionary<string, string[]> { [campo] = [mensagem] },
            title: TitulosDeErro.Para(StatusCodes.Status400BadRequest));

    private static IResult GrandeDemais(long limite) =>
        TypedResults.Problem(
            detail: $"O arquivo passa do limite de {FormatarTamanho(limite)}.",
            statusCode: StatusCodes.Status413PayloadTooLarge,
            title: TitulosDeErro.Para(StatusCodes.Status413PayloadTooLarge));

    private static string FormatarTamanho(long bytes)
    {
        var (valor, unidade) = bytes >= 1024 * 1024 ? (bytes / 1048576.0, "MB") : (bytes / 1024.0, "KB");
        return valor.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',') + " " + unidade;
    }
}
