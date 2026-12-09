using System.Globalization;
using Conciliador.Dominio.Conciliacoes;

namespace Conciliador.Testes.Unidade.Conciliacoes;

public class DescricaoDaDivergenciaTests
{
    private static readonly DateOnly Dia = new(2026, 11, 10);

    private static Divergencia D(TipoDeDivergencia tipo, decimal valor, long[] nsus, DetalheDaDivergencia? detalhe = null) =>
        new(tipo, Dia, "V-1", nsus, valor, detalhe);

    public static TheoryData<Divergencia, string> Casos => new()
    {
        { D(TipoDeDivergencia.VendaSemPagamento, 215m, []), "Venda de R$ 215,00 sem transação correspondente no extrato da adquirente." },
        { D(TipoDeDivergencia.VendaSemPagamento, 1250m, []), "Venda de R$ 1.250,00 sem transação correspondente no extrato da adquirente." },
        { D(TipoDeDivergencia.PagamentoSemVenda, 48.30m, [100008]), "Transação de R$ 48,30 sem venda correspondente na loja." },
        {
            D(TipoDeDivergencia.DadosDiferentes, 120m, [100009], new DetalheDadosDiferentes(
                [new CampoDiferente("Valor", "120.00", "102.00"), new CampoDiferente("Parcelas", "1", "3")])),
            "Casadas, mas diferem em: Valor (loja R$ 120,00, adquirente R$ 102,00); Parcelas (loja 1, adquirente 3)."
        },
        {
            D(TipoDeDivergencia.TaxaDiferente, 1.50m, [100010], new DetalheTaxaDiferente(2.99m, [new ParcelaComTaxaDiferente(1, 8.97m, 10.47m)])),
            "Taxa contratada de 2,99%. Parcela 1: esperada R$ 8,97, cobrada R$ 10,47."
        },
        {
            D(TipoDeDivergencia.TaxaDiferente, 1000m, [1], new DetalheTaxaDiferente(2.99m, [new ParcelaComTaxaDiferente(1, 1000.50m, 1250m), new ParcelaComTaxaDiferente(2, 8.97m, 10.47m)])),
            "Taxa contratada de 2,99%. Parcela 1: esperada R$ 1.000,50, cobrada R$ 1.250,00; Parcela 2: esperada R$ 8,97, cobrada R$ 10,47."
        },
        {
            D(TipoDeDivergencia.ForaDoPrazo, 100m, [100011], new DetalheForaDoPrazo(30, [new ParcelaForaDoPrazo(1, new DateOnly(2026, 12, 3), new DateOnly(2026, 12, 8), 5, 100m)])),
            "Vencia em 03/12/2026 e foi paga em 08/12/2026 (5 dias de atraso)."
        },
        {
            D(TipoDeDivergencia.ForaDoPrazo, 200m, [100011], new DetalheForaDoPrazo(30, [
                new ParcelaForaDoPrazo(1, new DateOnly(2026, 12, 3), new DateOnly(2026, 12, 4), 1, 100m),
                new ParcelaForaDoPrazo(2, new DateOnly(2027, 1, 3), new DateOnly(2027, 1, 8), 5, 100m)])),
            "Parcela 1 vencia em 03/12/2026 e foi paga em 04/12/2026 (1 dia de atraso). Parcela 2 vencia em 03/01/2027 e foi paga em 08/01/2027 (5 dias de atraso)."
        },
        {
            D(TipoDeDivergencia.PossivelCobrancaEmDobro, 89.90m, [100012, 200012], new DetalheCobrancaEmDobro(100012)),
            "Possível cobrança em dobro: a mesma venda de R$ 89,90 aparece nas transações 100012 e 200012."
        },
        { D(TipoDeDivergencia.EstornoSemCancelamento, 300m, [100013]), "A transação foi estornada, mas a venda continua concluída na loja." },
        { D(TipoDeDivergencia.CanceladaECobrada, 75m, [100014]), "A venda está cancelada na loja, mas a transação de R$ 75,00 foi paga." },
        {
            D(TipoDeDivergencia.AConferir, 50m, [100015, 200015], new DetalheAConferir("empate entre transações candidatas")),
            "A conferir: empate entre transações candidatas."
        },
    };

    [Theory]
    [MemberData(nameof(Casos))]
    public void Descricao_de_cada_tipo(Divergencia divergencia, string esperado) =>
        Assert.Equal(esperado, DescricaoDaDivergencia.Para(divergencia));

    [Fact]
    public void Os_nove_tipos_tem_descricao()
    {
        foreach (var tipo in Enum.GetValues<TipoDeDivergencia>())
        {
            Assert.Contains(Casos, c => c.Data.Item1.Tipo == tipo);
        }
    }

    [Fact]
    public void Descricao_nao_depende_da_cultura_da_maquina()
    {
        var antes = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal(
                "Venda de R$ 1.250,00 sem transação correspondente no extrato da adquirente.",
                DescricaoDaDivergencia.Para(D(TipoDeDivergencia.VendaSemPagamento, 1250m, [])));
        }
        finally
        {
            CultureInfo.CurrentCulture = antes;
        }
    }
}
