using System.Text.Json;
using System.Text.Json.Serialization;

using Conciliador.Dominio;
using Conciliador.Dominio.Conciliacoes;
using Conciliador.Dominio.Contratos;
using Conciliador.Dominio.Recebiveis;
using Conciliador.Dominio.Vendas;

using static Conciliador.Testes.Unidade.Conciliacoes.Construtores;
using static Conciliador.Testes.Unidade.Conciliacoes.Execucao;

namespace Conciliador.Testes.Unidade.Conciliacoes;

/// <summary>A mesma entrada, em qualquer ordem, dá o mesmo resultado inteiro (spec §4.5, plano do 1.4, decisão 2).</summary>
public class OrdemDaEntradaTests
{
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    [Fact]
    public async Task Mesma_entrada_em_qualquer_ordem_da_o_mesmo_resultado()
    {
        var exemplos = (await ExemplosTests.LerVendas(), await ExemplosTests.LerParcelas());

        Conferir(exemplos.Item1, exemplos.Item2, Novembro, seed: 20261207);
        Conferir(ConjuntoComEmpates.Vendas(), ConjuntoComEmpates.Parcelas(), Novembro, seed: 7);
    }

    private static void Conferir(List<Venda> vendas, List<Parcela> parcelas, Periodo periodo, int seed)
    {
        var esperado = JsonSerializer.Serialize(RodarTudo(vendas, parcelas, periodo), Json);
        var aleatorio = new Random(seed);

        for (var i = 0; i < 20; i++)
        {
            var embaralhadas = Embaralhar(vendas, aleatorio);
            var embaralhadasP = Embaralhar(parcelas, aleatorio);

            Assert.Equal(esperado, JsonSerializer.Serialize(RodarTudo(embaralhadas, embaralhadasP, periodo), Json));
        }
    }

    private static List<T> Embaralhar<T>(List<T> itens, Random aleatorio)
    {
        var copia = itens.ToList();
        for (var i = copia.Count - 1; i > 0; i--)
        {
            var j = aleatorio.Next(i + 1);
            (copia[i], copia[j]) = (copia[j], copia[i]);
        }

        return copia;
    }

    /// <summary>O conjunto com empates tem o que o resultado teria de diferente se dependesse da ordem.</summary>
    [Fact]
    public void Conjunto_com_empates_tem_pares_divergencias_e_AConferir()
    {
        var resultado = RodarTudo(ConjuntoComEmpates.Vendas(), ConjuntoComEmpates.Parcelas(), Novembro);

        Assert.True(resultado.Pares.Count >= 8);
        Assert.Contains(resultado.Divergencias, d => d.Tipo == TipoDeDivergencia.AConferir);
        Assert.Contains(resultado.Divergencias, d => d.Tipo == TipoDeDivergencia.VendaSemPagamento);
        Assert.Contains(resultado.Divergencias, d => d.Tipo == TipoDeDivergencia.PossivelCobrancaEmDobro);
        Assert.Contains(resultado.Divergencias, d => d.Tipo == TipoDeDivergencia.CanceladaECobrada);
    }

    [Fact]
    public void Resultado_serializa_com_o_detalhe_do_tipo_concreto()
    {
        var resultado = Rodar([Venda("V-1", valor: 120m, nsu: 1)], Parcelas(1, bruto: 102m));

        var json = JsonSerializer.Serialize(resultado.Divergencias[0], Json);

        Assert.Contains("\"Campos\"", json);
        Assert.Contains("\"Adquirente\":\"102.00\"", json);
    }

    private static class ConjuntoComEmpates
    {
        private static readonly DateTime Dia = new(2026, 11, 10, 9, 0, 0);

        public static List<Venda> Vendas() =>
        [
            // Quatro cafés iguais no mesmo minuto e três transações (sobra uma venda).
            Venda("C-1", Dia, 5m, FormaDePagamento.Debito, Bandeira.Elo),
            Venda("C-2", Dia, 5m, FormaDePagamento.Debito, Bandeira.Elo),
            Venda("C-3", Dia, 5m, FormaDePagamento.Debito, Bandeira.Elo),
            Venda("C-4", Dia, 5m, FormaDePagamento.Debito, Bandeira.Elo),
            // Grupo misto: concluída e cancelada, duas transações pagas.
            Venda("M-1", Dia.AddHours(1), 23.5m, FormaDePagamento.Debito, Bandeira.Visa),
            Venda("M-2", Dia.AddHours(1), 23.5m, FormaDePagamento.Debito, Bandeira.Visa, situacao: SituacaoDaVenda.Cancelada),
            // Rodadas: o par claro libera o seguinte.
            Venda("R-1", Dia.AddHours(2), 77m),
            Venda("R-2", Dia.AddHours(2).AddMinutes(10), 77m, situacao: SituacaoDaVenda.Cancelada),
            // Mesmo NSU em duas vendas.
            Venda("N-1", Dia.AddHours(3), 31m, nsu: 600),
            Venda("N-2", Dia.AddHours(3).AddMinutes(1), 31m, nsu: 600),
            // Cobrança em dobro, venda sem pagamento, cancelada cobrada, dados diferentes, borda de 24 h.
            Venda("D-1", Dia.AddHours(4), 89.9m, nsu: 700),
            Venda("S-1", Dia.AddHours(5), 215m, bandeira: Bandeira.Amex, nsu: 701),
            Venda("X-1", Dia.AddHours(6), 156m, forma: FormaDePagamento.Debito, bandeira: Bandeira.Amex, nsu: 702, situacao: SituacaoDaVenda.Cancelada),
            Venda("Y-1", Dia.AddHours(7), 120m, nsu: 703),
            Venda("L-1", Dia.AddHours(8), 44m),
            Venda("P-1", Dia, 10m, FormaDePagamento.Pix, null),
        ];

        public static List<Parcela> Parcelas() =>
        [
            .. Parcelas(101, Dia.AddSeconds(10), 5m, Bandeira.Elo, Modalidade.Debito),
            .. Parcelas(102, Dia.AddSeconds(40), 5m, Bandeira.Elo, Modalidade.Debito),
            .. Parcelas(103, Dia.AddSeconds(70), 5m, Bandeira.Elo, Modalidade.Debito),
            .. Parcelas(201, Dia.AddHours(1).AddSeconds(8), 23.5m, Bandeira.Visa, Modalidade.Debito),
            .. Parcelas(202, Dia.AddHours(1).AddSeconds(51), 23.5m, Bandeira.Visa, Modalidade.Debito),
            .. Parcelas(301, Dia.AddHours(2).AddMinutes(1), 77m),
            .. Parcelas(302, Dia.AddHours(2).AddMinutes(5), 77m),
            .. Parcelas(600, Dia.AddHours(3), 31m),
            .. Parcelas(601, Dia.AddHours(3).AddSeconds(30), 31m),
            .. Parcelas(700, Dia.AddHours(4), 89.9m, finalCartao: "7777"),
            .. Parcelas(800, Dia.AddHours(4).AddMinutes(3), 89.9m, finalCartao: "7777"),
            .. Parcelas(702, Dia.AddHours(6), 156m, Bandeira.Amex, Modalidade.Debito),
            .. Parcelas(703, Dia.AddHours(7), 102m),
            .. Parcelas(900, Dia.AddHours(8).AddHours(24), 44m),
            .. Parcelas(901, Dia.AddHours(9), 12m, estornada: true),
            .. Parcelas(902, Dia.AddHours(9), 13m).Take(0),
            .. Parcelas(903, Dia.AddHours(10), 100m, total: 2).Take(1),
        ];

        private static Parcela[] Parcelas(
            long nsu, DateTime dataHora, decimal bruto,
            Bandeira bandeira = Bandeira.Visa, Modalidade modalidade = Modalidade.Credito,
            string finalCartao = "4242", bool estornada = false, int total = 1) =>
            Construtores.Parcelas(nsu, dataHora, bruto, bandeira, modalidade, total, finalCartao, estornada);
    }
}
