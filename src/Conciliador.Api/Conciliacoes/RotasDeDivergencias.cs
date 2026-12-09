using System.Globalization;
using Conciliador.Api.Erros;
using Conciliador.Dominio.Conciliacoes;
using Conciliador.Processamento.Dados;
using Microsoft.EntityFrameworkCore;

namespace Conciliador.Api.Conciliacoes;

/// <summary>As divergências de uma conciliação: a lista paginada e o CSV (plano do 1.5, decisões 1 a 7).</summary>
public static class RotasDeDivergencias
{
    private const int TamanhoPadrao = 50;
    private const int TamanhoMaximo = 200;

    public static RouteGroupBuilder MapDivergencias(this RouteGroupBuilder grupo)
    {
        grupo.MapGet("/{id:long}/divergencias", Listar)
            .WithSummary("As divergências de uma conciliação, paginadas, na ordem do relatório. Filtro opcional por tipo.")
            .Produces<PaginaDeDivergencias>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return grupo;
    }

    /// <param name="tipo">Texto, validado à mão (como o do 1.3): o <i>binding</i> daria um 400 genérico em inglês.</param>
    private static async Task<IResult> Listar(
        long id, string? tipo, string? pagina, string? tamanho, ConciliadorDbContext banco, CancellationToken parada)
    {
        var erros = new List<(string Campo, string Mensagem)>();
        var tipoLido = LerTipo(tipo, erros);
        var paginaLida = LerInteiro(pagina, "pagina", padrao: 1, minimo: 1, maximo: int.MaxValue, "A página deve ser um número inteiro maior ou igual a 1.", erros);
        var tamanhoLido = LerInteiro(tamanho, "tamanho", TamanhoPadrao, 1, TamanhoMaximo, $"O tamanho deve ser um número inteiro de 1 a {TamanhoMaximo}.", erros);
        if (erros.Count > 0)
        {
            return RespostasDeErro.Invalido(erros);
        }

        if (!await banco.Conciliacoes.AnyAsync(c => c.Id == id, parada))
        {
            return NaoEncontrada();
        }

        var consulta = banco.Divergencias.AsNoTracking().Where(d => d.ConciliacaoId == id);
        if (tipoLido is { } t)
        {
            consulta = consulta.Where(d => d.Tipo == t);
        }

        var total = await consulta.LongCountAsync(parada);
        var linhas = await consulta
            .OrderBy(d => d.Id)
            .Skip((int)Math.Min((long)(paginaLida - 1) * tamanhoLido, int.MaxValue))
            .Take(tamanhoLido)
            .Select(d => new { d.Tipo, d.Data, d.IdVenda, d.Nsus, d.Valor, d.Detalhe })
            .ToListAsync(parada);

        var itens = linhas.Select(l => DivergenciaResposta.Da(l.Tipo, l.Data, l.IdVenda, l.Nsus, l.Valor, l.Detalhe)).ToArray();
        var totalDePaginas = (int)((total + tamanhoLido - 1) / tamanhoLido);
        return TypedResults.Ok(new PaginaDeDivergencias(paginaLida, tamanhoLido, total, totalDePaginas, itens));
    }

    internal static IResult NaoEncontrada() =>
        TypedResults.Problem(
            detail: "Conciliação não encontrada.",
            statusCode: StatusCodes.Status404NotFound,
            title: TitulosDeErro.Para(StatusCodes.Status404NotFound));

    /// <summary>Só a grafia exata da spec (<c>TaxaDiferente</c>); vazio quer dizer todos.</summary>
    internal static TipoDeDivergencia? LerTipo(string? texto, List<(string, string)> erros)
    {
        if (string.IsNullOrEmpty(texto))
        {
            return null;
        }

        var nomes = Enum.GetNames<TipoDeDivergencia>();
        if (nomes.Contains(texto, StringComparer.Ordinal))
        {
            return Enum.Parse<TipoDeDivergencia>(texto);
        }

        erros.Add(("tipo", $"Tipo desconhecido. Use um destes: {string.Join(", ", nomes)}."));
        return null;
    }

    /// <summary>Só dígitos (sem sinal, ponto nem espaço), dentro dos limites; vazio usa o padrão.</summary>
    private static int LerInteiro(string? texto, string campo, int padrao, int minimo, int maximo, string mensagem, List<(string, string)> erros)
    {
        if (string.IsNullOrEmpty(texto))
        {
            return padrao;
        }

        if (int.TryParse(texto, NumberStyles.None, CultureInfo.InvariantCulture, out var valor) && valor >= minimo && valor <= maximo)
        {
            return valor;
        }

        erros.Add((campo, mensagem));
        return padrao;
    }
}
