using Conciliador.Dominio;
using Conciliador.Dominio.Contratos;
using Conciliador.Dominio.Recebiveis;
using Conciliador.Dominio.Vendas;

namespace Conciliador.Testes.Unidade.Conciliacoes;

/// <summary>Montadores de vendas e de transações para os testes do casamento, com padrões que não geram divergência.</summary>
internal static class Construtores
{
    /// <summary>10/11/2026, uma terça-feira, ao meio-dia.</summary>
    public static readonly DateTime Base = new(2026, 11, 10, 12, 0, 0);

    public static Venda Venda(
        string id = "V-1",
        DateTime? dataHora = null,
        decimal valor = 100m,
        FormaDePagamento forma = FormaDePagamento.Credito,
        Bandeira? bandeira = Bandeira.Visa,
        int parcelas = 1,
        long? nsu = null,
        SituacaoDaVenda situacao = SituacaoDaVenda.Concluida) =>
        new(id, dataHora ?? Base, valor, forma, bandeira, parcelas, nsu, situacao);

    /// <summary>
    /// As parcelas de uma transação. O bruto se divide em partes iguais (os centavos que sobram vão para as primeiras),
    /// a taxa vem do contrato de exemplo e o pagamento é no vencimento, de modo que o padrão não tem divergência.
    /// O <paramref name="ajuste"/> mexe em cada parcela.
    /// </summary>
    public static Parcela[] Parcelas(
        long nsu,
        DateTime? dataHora = null,
        decimal bruto = 100m,
        Bandeira bandeira = Bandeira.Visa,
        Modalidade modalidade = Modalidade.Credito,
        int total = 1,
        string finalCartao = "4242",
        bool estornada = false,
        Func<Parcela, Parcela>? ajuste = null)
    {
        var data = dataHora ?? Base;
        var centavos = decimal.ToInt64(bruto * 100m);
        var condicao = Contrato.Exemplo.Condicao(bandeira, Faixas.Da(modalidade, total))!;
        var parcelas = new Parcela[total];
        for (var i = 1; i <= total; i++)
        {
            var parte = (centavos / total) + (i <= centavos % total ? 1 : 0);
            var valor = parte / 100m;
            var pagamento = CalendarioDePagamento.Vencimento(DateOnly.FromDateTime(data), condicao.PrazoDias, i);
            var parcela = new Parcela(
                nsu, $"AUT{nsu}", data, bandeira, modalidade, i, total, finalCartao,
                valor, condicao.TaxaEsperada(valor), valor - condicao.TaxaEsperada(valor), pagamento,
                estornada ? SituacaoDaParcela.Estornada : SituacaoDaParcela.Paga);
            parcelas[i - 1] = ajuste?.Invoke(parcela) ?? parcela;
        }

        return parcelas;
    }
}
