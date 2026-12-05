namespace Conciliador.Api.Erros;

/// <summary>Títulos em português dos erros em ProblemDetails, por código HTTP.</summary>
public static class TitulosDeErro
{
    private static readonly Dictionary<int, string> Titulos = new()
    {
        [StatusCodes.Status400BadRequest] = "Requisição inválida",
        [StatusCodes.Status404NotFound] = "Recurso não encontrado",
        [StatusCodes.Status413PayloadTooLarge] = "Arquivo grande demais",
        [StatusCodes.Status429TooManyRequests] = "Muitas tentativas",
        [StatusCodes.Status500InternalServerError] = "Erro interno",
    };

    /// <summary>Devolve o título do código, ou <c>null</c> se ele não tiver um título próprio.</summary>
    public static string? Para(int status) => Titulos.GetValueOrDefault(status);
}
