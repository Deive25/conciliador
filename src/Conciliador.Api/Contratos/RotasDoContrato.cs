using System.Text.RegularExpressions;
using Conciliador.Api.Erros;
using Conciliador.Dominio;
using Conciliador.Dominio.Contratos;
using Conciliador.Processamento.Contratos;

namespace Conciliador.Api.Contratos;

public static partial class RotasDoContrato
{
    public static IEndpointRouteBuilder MapContrato(this IEndpointRouteBuilder rotas)
    {
        var grupo = rotas.MapGroup("/contrato").WithTags("Contrato");

        grupo.MapGet("/", Consultar)
            .WithSummary("O contrato de taxa e prazo, em ordem de bandeira e faixa.")
            .Produces<ContratoResposta>();

        grupo.MapPut("/", Substituir)
            .WithSummary("Substitui o contrato inteiro (todas as condições de uma vez).")
            .ComCorpoJson("""{ "condicoes": [ { "bandeira": "VISA", "faixa": "CreditoAVista", "taxa": 2.99, "prazoDias": 30 } ] }""")
            .Produces<ContratoResposta>()
            .ProducesValidationProblem();

        return rotas;
    }

    private static async Task<IResult> Consultar(ServicoDoContrato servico, CancellationToken parada) =>
        TypedResults.Ok(ContratoResposta.De(await servico.LerAsync(parada)));

    private static async Task<IResult> Substituir(
        HttpContext contexto, ServicoDoContrato servico, CancellationToken parada)
    {
        var (corpo, erroDoCorpo) = await RespostasDeErro.LerCorpoAsync<ContratoRequisicao>(contexto.Request, parada);
        if (erroDoCorpo is not null)
        {
            return erroDoCorpo;
        }

        var (condicoes, erros) = Validar(corpo!);
        if (erros.Count > 0)
        {
            return RespostasDeErro.Invalido(erros);
        }

        await servico.SubstituirAsync(condicoes, parada);
        return TypedResults.Ok(ContratoResposta.De(await servico.LerAsync(parada)));
    }

    /// <summary>
    /// Valida tudo antes de gravar e devolve todos os erros. O que falta ou não é reconhecido num item vira erro aqui;
    /// o resto (faixa de valores, par repetido, lista vazia) é do <see cref="Contrato.Validar"/>, que só vê os itens
    /// completos. Por isso os índices dos erros dele são trazidos de volta para a posição no corpo.
    /// </summary>
    private static (List<CondicaoDoContrato> Condicoes, List<(string Campo, string Mensagem)> Erros) Validar(ContratoRequisicao corpo)
    {
        var erros = new List<(string, string)>();
        var completas = new List<CondicaoDoContrato>();
        var posicoes = new List<int>();

        var itens = corpo.Condicoes ?? [];
        for (var i = 0; i < itens.Count; i++)
        {
            var item = itens[i];
            if (item is null)
            {
                erros.Add(($"condicoes[{i}]", "Informe a condição (bandeira, faixa, taxa e prazoDias)."));
                continue;
            }

            var bandeira = LerBandeira(item.Bandeira);
            if (bandeira is null)
            {
                erros.Add(($"condicoes[{i}].bandeira", "Bandeira desconhecida. Use VISA, MASTERCARD, ELO, AMEX ou HIPERCARD."));
            }

            var faixa = LerFaixa(item.Faixa);
            if (faixa is null)
            {
                erros.Add(($"condicoes[{i}].faixa", "Faixa desconhecida. Use Debito, CreditoAVista, Parcelado2a6 ou Parcelado7a12."));
            }

            if (item.Taxa is null)
            {
                erros.Add(($"condicoes[{i}].taxa", "Informe a taxa."));
            }

            if (item.PrazoDias is null)
            {
                erros.Add(($"condicoes[{i}].prazoDias", "Informe o prazo em dias."));
            }

            if (bandeira is { } b && faixa is { } f && item.Taxa is { } taxa && item.PrazoDias is { } prazo)
            {
                completas.Add(new CondicaoDoContrato(b, f, taxa, prazo));
                posicoes.Add(i);
            }
        }

        // Lista vazia ou ausente é erro do contrato. Se há itens e nenhum está completo, os erros acima já dizem tudo.
        if (itens.Count == 0 || completas.Count > 0)
        {
            foreach (var erro in new Contrato(completas).Validar())
            {
                erros.Add((IndiceDoCorpo().Replace(erro.Campo, m => $"condicoes[{posicoes[int.Parse(m.Groups[1].Value)]}]"), erro.Mensagem));
            }
        }

        return (completas, erros);
    }

    /// <summary>Só as grafias exatas dos arquivos (<c>VISA</c>): o <c>Enum.TryParse</c> aceitaria números e minúsculas.</summary>
    private static Bandeira? LerBandeira(string? texto) =>
        Enum.GetValues<Bandeira>().Cast<Bandeira?>().FirstOrDefault(b => b!.Value.ToString().ToUpperInvariant() == texto);

    private static Faixa? LerFaixa(string? texto) =>
        Enum.GetValues<Faixa>().Cast<Faixa?>().FirstOrDefault(f => f!.Value.ToString() == texto);

    [GeneratedRegex(@"^condicoes\[(\d+)\]")]
    private static partial Regex IndiceDoCorpo();
}
