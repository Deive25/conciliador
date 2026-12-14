using Conciliador.Dominio;
using Conciliador.Dominio.Contratos;

namespace Conciliador.Medicao.Gerador;

/// <summary>
/// A taxa e o vencimento, calculados à parte do domínio para o gabarito ser independente do casamento. Só os números do
/// <see cref="Contrato.Exemplo"/> (taxa e prazo por bandeira e faixa) são lidos; as contas são estas.
/// </summary>
internal sealed class ContasDoContrato
{
    private readonly Dictionary<(Bandeira, Faixa), (int Centesimos, int Prazo)> _condicoes = [];

    public ContasDoContrato()
    {
        foreach (var condicao in Contrato.Exemplo.Condicoes)
        {
            // 2,99 % vira 299 centésimos de ponto percentual.
            _condicoes[(condicao.Bandeira, condicao.Faixa)] = ((int)(condicao.Taxa * 100m), condicao.PrazoDias);
        }
    }

    public static Faixa FaixaDa(bool debito, int totalDeParcelas) =>
        debito ? Faixa.Debito
        : totalDeParcelas == 1 ? Faixa.CreditoAVista
        : totalDeParcelas <= 6 ? Faixa.Parcelado2a6
        : Faixa.Parcelado7a12;

    /// <summary><c>bruto × taxa / 100</c> em centavos, com o meio para cima. Tudo em inteiros: 15000 × 299 / 10000 = 448,5, que vira 449.</summary>
    public long TaxaEsperadaCent(Bandeira bandeira, Faixa faixa, long brutoDaParcelaCent) =>
        ((brutoDaParcelaCent * _condicoes[(bandeira, faixa)].Centesimos) + 5_000) / 10_000;

    /// <summary>Data da venda + prazo + 30 dias por parcela anterior; sábado e domingo passam para a segunda-feira.</summary>
    public DateOnly Vencimento(Bandeira bandeira, Faixa faixa, DateOnly dataDaVenda, int numeroDaParcela)
    {
        var data = dataDaVenda.AddDays(_condicoes[(bandeira, faixa)].Prazo + (30 * (numeroDaParcela - 1)));
        return data.DayOfWeek switch
        {
            DayOfWeek.Saturday => data.AddDays(2),
            DayOfWeek.Sunday => data.AddDays(1),
            _ => data,
        };
    }

    /// <summary>
    /// As parcelas da transação. O bruto é dividido em centavos, com o resto na 1ª; a taxa é a esperada (mais o desvio injetado na 1ª);
    /// paga no vencimento (mais o atraso injetado na 1ª). É <c>PAGA</c> até a data de corte, e <c>PREVISTA</c> depois.
    /// </summary>
    public ParcelaGerada[] Parcelas(TransacaoGerada transacao, DateOnly corte)
    {
        var faixa = FaixaDa(transacao.Debito, transacao.Total);
        var dataDaVenda = DateOnly.FromDateTime(transacao.DataHora);
        var basePorParcela = transacao.BrutoCent / transacao.Total;
        var resto = transacao.BrutoCent - (basePorParcela * transacao.Total);

        var parcelas = new ParcelaGerada[transacao.Total];
        for (var n = 1; n <= transacao.Total; n++)
        {
            var bruto = basePorParcela + (n == 1 ? resto : 0);
            var esperada = TaxaEsperadaCent(transacao.Bandeira, faixa, bruto);
            var taxa = esperada + (n == 1 ? transacao.DeltaDaTaxaCent : 0);
            var vencimento = Vencimento(transacao.Bandeira, faixa, dataDaVenda, n);
            var pagamento = n == 1 ? vencimento.AddDays(transacao.DiasDeAtraso) : vencimento;
            var situacao = transacao.Estornada ? "ESTORNADA" : pagamento <= corte ? "PAGA" : "PREVISTA";
            parcelas[n - 1] = new ParcelaGerada(n, bruto, taxa, esperada, bruto - taxa, vencimento, pagamento, situacao);
        }

        return parcelas;
    }
}
