namespace Conciliador.Dominio.Contratos;

/// <summary>
/// O contrato com a adquirente (spec §4.4): uma condição por bandeira e faixa. O construtor não valida, para que
/// <see cref="Validar"/> possa devolver todos os erros de uma vez, sem exceção.
/// </summary>
public sealed class Contrato
{
    public const decimal TaxaMaxima = 20m;
    public const int PrazoMaximoEmDias = 365;

    private static readonly Faixa[] TodasAsFaixas = Enum.GetValues<Faixa>();
    private static readonly Bandeira[] TodasAsBandeiras = Enum.GetValues<Bandeira>();

    private readonly Dictionary<(Bandeira, Faixa), CondicaoDoContrato> _porChave = [];

    public Contrato(IEnumerable<CondicaoDoContrato> condicoes)
    {
        Condicoes = condicoes.ToArray();
        foreach (var condicao in Condicoes)
        {
            _porChave.TryAdd((condicao.Bandeira, condicao.Faixa), condicao);
        }
    }

    public IReadOnlyList<CondicaoDoContrato> Condicoes { get; }

    /// <summary>
    /// O contrato de exemplo de <c>docs/formatos.md</c> (ADR 0003), com as 5 bandeiras e as 4 faixas.
    /// VISA e MASTERCARD têm uma taxa, e ELO, AMEX e HIPERCARD, outra.
    /// </summary>
    public static Contrato Exemplo { get; } = new(
        from bandeira in TodasAsBandeiras
        from faixa in TodasAsFaixas
        select new CondicaoDoContrato(bandeira, faixa, TaxaDoExemplo(bandeira, faixa), faixa == Faixa.Debito ? 1 : 30));

    /// <summary>A condição da bandeira e da faixa, ou <c>null</c> se o contrato não tem.</summary>
    public CondicaoDoContrato? Condicao(Bandeira bandeira, Faixa faixa) =>
        _porChave.GetValueOrDefault((bandeira, faixa));

    /// <summary>
    /// Devolve todos os erros, cada um com o caminho do campo que a API usa no 400 (<c>condicoes[2].taxa</c>,
    /// <c>condicoes[0].prazoDias</c>, <c>condicoes[3]</c> para o par repetido, <c>condicoes</c> para a lista vazia).
    /// </summary>
    public IReadOnlyList<ErroDeValidacao> Validar()
    {
        var erros = new List<ErroDeValidacao>();

        if (Condicoes.Count == 0)
        {
            erros.Add(new("condicoes", "O contrato precisa de ao menos uma condição."));
            return erros;
        }

        var vistos = new HashSet<(Bandeira, Faixa)>();
        for (var i = 0; i < Condicoes.Count; i++)
        {
            var c = Condicoes[i];

            if (c.Taxa is < 0m or > TaxaMaxima)
            {
                erros.Add(new($"condicoes[{i}].taxa", "A taxa deve ficar entre 0 e 20."));
            }
            else if (decimal.Round(c.Taxa, 2) != c.Taxa)
            {
                erros.Add(new($"condicoes[{i}].taxa", "A taxa deve ter no máximo 2 casas decimais."));
            }

            if (c.PrazoDias is < 0 or > PrazoMaximoEmDias)
            {
                erros.Add(new($"condicoes[{i}].prazoDias", "O prazo deve ficar entre 0 e 365 dias."));
            }

            if (!vistos.Add((c.Bandeira, c.Faixa)))
            {
                erros.Add(new($"condicoes[{i}]", $"A condição de {c.Bandeira.ToString().ToUpperInvariant()} em {c.Faixa} está repetida."));
            }
        }

        return erros;
    }

    private static decimal TaxaDoExemplo(Bandeira bandeira, Faixa faixa)
    {
        var principal = bandeira is Bandeira.Visa or Bandeira.Mastercard;
        return faixa switch
        {
            Faixa.Debito => principal ? 1.49m : 1.99m,
            Faixa.CreditoAVista => principal ? 2.99m : 3.49m,
            Faixa.Parcelado2a6 => principal ? 3.49m : 3.99m,
            _ => principal ? 3.99m : 4.49m,
        };
    }
}
