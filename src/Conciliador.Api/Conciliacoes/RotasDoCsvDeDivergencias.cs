using System.Text;
using Conciliador.Api.Erros;
using Conciliador.Dominio.Conciliacoes;
using Conciliador.Processamento.Dados;
using Microsoft.EntityFrameworkCore;

namespace Conciliador.Api.Conciliacoes;

/// <summary>O CSV das divergências de uma conciliação (plano do 1.5, decisões 5 a 7).</summary>
public static class RotasDoCsvDeDivergencias
{
    public static RouteGroupBuilder MapCsvDeDivergencias(this RouteGroupBuilder grupo)
    {
        grupo.MapGet("/{id:long}/divergencias.csv", BaixarCsv)
            .WithSummary("As divergências em CSV para o Excel (UTF-8 com BOM, ponto e vírgula), por streaming. Filtro opcional por tipo.")
            .Produces<string>(StatusCodes.Status200OK, "text/csv")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return grupo;
    }


    /// <summary>
    /// O tipo e a conciliação são conferidos antes do primeiro byte: um erro depois dele não muda mais o código da
    /// resposta. As divergências são lidas uma a uma e escritas direto no corpo, então a memória não cresce com o relatório.
    /// </summary>
    private static async Task<IResult> BaixarCsv(
        long id, string? tipo, HttpContext contexto, ConciliadorDbContext banco, CancellationToken parada)
    {
        var erros = new List<(string Campo, string Mensagem)>();
        var tipoLido = RotasDeDivergencias.LerTipo(tipo, erros);
        if (erros.Count > 0)
        {
            return RespostasDeErro.Invalido(erros);
        }

        if (!await banco.Conciliacoes.AnyAsync(c => c.Id == id, parada))
        {
            return RotasDeDivergencias.NaoEncontrada();
        }

        var nome = $"conciliacao-{id}-divergencias{(tipoLido is { } t ? "-" + t : "")}.csv";
        contexto.Response.Headers.ContentDisposition = $"attachment; filename=\"{nome}\"";

        return TypedResults.Stream(
            async corpo =>
            {
                // await using: o Kestrel proíbe IO síncrono, e o Dispose síncrono do StreamWriter faria Flush síncrono.
                // O UTF8Encoding(true) escreve o BOM, que o Excel precisa para ler os acentos.
                await using var escritor = new StreamWriter(corpo, new UTF8Encoding(true), 64 * 1024, leaveOpen: true);
                await escritor.WriteAsync(EscritorDeCsv.Linha("tipo", "data", "id_venda", "nsus", "valor", "descricao"));

                var consulta = banco.Divergencias.AsNoTracking().Where(d => d.ConciliacaoId == id);
                if (tipoLido is { } filtro)
                {
                    consulta = consulta.Where(d => d.Tipo == filtro);
                }

                var linhas = consulta
                    .OrderBy(d => d.Id)
                    .Select(d => new { d.Tipo, d.Data, d.IdVenda, d.Nsus, d.Valor, d.Detalhe })
                    .AsAsyncEnumerable();
                await foreach (var l in linhas.WithCancellation(contexto.RequestAborted))
                {
                    var descricao = DivergenciaResposta.Da(l.Tipo, l.Data, l.IdVenda, l.Nsus, l.Valor, l.Detalhe).Descricao;
                    await escritor.WriteAsync(EscritorDeCsv.Linha(
                        l.Tipo.ToString(),
                        EscritorDeCsv.Data(l.Data),
                        EscritorDeCsv.Texto(l.IdVenda),
                        string.Join(' ', l.Nsus),
                        EscritorDeCsv.Numero(l.Valor),
                        EscritorDeCsv.Texto(descricao)));
                }

                await escritor.FlushAsync();
            },
            "text/csv; charset=utf-8");
    }
}
