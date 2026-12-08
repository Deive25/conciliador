using System.Text;

using Conciliador.Dominio;
using Conciliador.Dominio.Conciliacoes;
using Conciliador.Dominio.Contratos;
using Conciliador.Dominio.Recebiveis;
using Conciliador.Dominio.Vendas;

namespace Conciliador.Testes.Unidade;

/// <summary>
/// Os arquivos de <c>exemplos/</c> (copiados para a saída pelo .csproj) precisam ser lidos sem erro, e o gabarito
/// precisa ser coerente com eles. O teste que compara o gabarito com as divergências de verdade é o
/// <see cref="Exemplos_dao_exatamente_o_gabarito"/>, que roda o casamento do domínio (1.4).
/// </summary>
public class ExemplosTests
{
    private static readonly string Pasta = Path.Combine(AppContext.BaseDirectory, "exemplos");

    private static readonly string[] TiposDeDivergencia =
    [
        "VendaSemPagamento", "PagamentoSemVenda", "DadosDiferentes", "TaxaDiferente", "ForaDoPrazo",
        "PossivelCobrancaEmDobro", "EstornoSemCancelamento", "CanceladaECobrada", "AConferir",
    ];

    internal static async Task<List<Venda>> LerVendas()
    {
        await using var arquivo = File.OpenRead(Path.Combine(Pasta, "vendas.csv"));
        var lidas = new List<Venda>();
        await foreach (var linha in LeitorDeVendas.LerAsync(arquivo, TestContext.Current.CancellationToken))
        {
            Assert.True(linha.Erros.Count == 0, $"Linha {linha.Linha}: {string.Join(" | ", linha.Erros.Select(e => $"{e.Coluna}: {e.Mensagem}"))}");
            lidas.Add(linha.Registro!);
        }

        return lidas;
    }

    internal static async Task<List<Parcela>> LerParcelas()
    {
        await using var arquivo = File.OpenRead(Path.Combine(Pasta, "recebiveis.csv"));
        var lidas = new List<Parcela>();
        await foreach (var linha in LeitorDeRecebiveis.LerAsync(arquivo, TestContext.Current.CancellationToken))
        {
            Assert.True(linha.Erros.Count == 0, $"Linha {linha.Linha}: {string.Join(" | ", linha.Erros.Select(e => $"{e.Coluna}: {e.Mensagem}"))}");
            lidas.Add(linha.Registro!);
        }

        return lidas;
    }

    internal static string[][] LerGabarito()
    {
        var texto = File.ReadAllText(Path.Combine(Pasta, "gabarito.csv"), new UTF8Encoding(true, true));
        return texto.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Skip(1)
            .Select(l => l.Split(';'))
            .ToArray();
    }

    [Fact]
    public async Task Exemplos_sao_lidos_sem_erro()
    {
        var vendas = await LerVendas();
        var parcelas = await LerParcelas();

        Assert.Equal(19, vendas.Count);
        Assert.Equal(27, parcelas.Count);
    }

    [Fact]
    public void Vendas_tem_BOM_e_um_campo_entre_aspas_e_recebiveis_tem_zeros_a_esquerda_sem_BOM()
    {
        var vendas = File.ReadAllBytes(Path.Combine(Pasta, "vendas.csv"));
        var recebiveis = File.ReadAllBytes(Path.Combine(Pasta, "recebiveis.csv"));

        Assert.Equal(Encoding.UTF8.GetPreamble(), vendas.Take(3));
        Assert.Contains("\"1.250,00\"", Encoding.UTF8.GetString(vendas));
        Assert.NotEqual(Encoding.UTF8.GetPreamble(), recebiveis.Take(3));
        Assert.Contains("\n000000100001,", Encoding.UTF8.GetString(recebiveis));
    }

    [Fact]
    public void Gabarito_tem_um_tipo_valido_por_linha()
    {
        var linhas = LerGabarito();

        Assert.Equal(10, linhas.Length);
        Assert.All(linhas, l =>
        {
            Assert.Equal(4, l.Length);
            Assert.Contains(l[0], TiposDeDivergencia);
        });
        // Os nove tipos aparecem, e o AConferir duas vezes (uma por venda do empate).
        Assert.Equal(TiposDeDivergencia.Order(), linhas.Select(l => l[0]).Distinct().Order());
        Assert.Equal(2, linhas.Count(l => l[0] == "AConferir"));
    }

    [Fact]
    public async Task Gabarito_so_cita_vendas_e_nsus_que_existem_nos_exemplos()
    {
        var idsDeVenda = (await LerVendas()).Select(v => v.IdVenda).ToHashSet();
        var nsusDoExtrato = (await LerParcelas()).Select(p => p.Nsu).ToHashSet();

        foreach (var linha in LerGabarito())
        {
            if (linha[1].Length > 0)
            {
                Assert.Contains(linha[1], idsDeVenda);
            }

            foreach (var nsu in linha[2].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                Assert.Contains(long.Parse(nsu), nsusDoExtrato);
            }
        }
    }

    [Fact]
    public async Task Cada_transacao_tem_todas_as_parcelas_e_as_parcelas_concordam()
    {
        foreach (var transacao in (await LerParcelas()).GroupBy(p => p.Nsu))
        {
            var parcelas = transacao.OrderBy(p => p.Numero).ToList();
            var primeira = parcelas[0];

            Assert.Equal(Enumerable.Range(1, primeira.TotalParcelas), parcelas.Select(p => p.Numero));
            Assert.All(parcelas, p =>
            {
                Assert.Equal((primeira.Autorizacao, primeira.DataHoraVenda, primeira.Bandeira, primeira.Modalidade, primeira.TotalParcelas, primeira.FinalCartao),
                    (p.Autorizacao, p.DataHoraVenda, p.Bandeira, p.Modalidade, p.TotalParcelas, p.FinalCartao));
            });
        }
    }

    /// <summary>
    /// A taxa fica dentro da folga de R$ 0,01 e o pagamento sai até o vencimento em toda parcela que não foi estornada,
    /// salvo na transação 100010 (taxa acima do contrato) e na 100011 (paga depois do prazo). Confere o contrato de exemplo
    /// do plano do 1.2 contra os números escritos no extrato, com o <see cref="CalendarioDePagamento"/> do domínio.
    /// </summary>
    [Fact]
    public async Task Parcelas_respeitam_o_contrato_de_exemplo_salvo_nos_casos_10_e_11()
    {
        const long taxaAcimaDoContrato = 100010;
        const long pagaForaDoPrazo = 100011;

        foreach (var p in (await LerParcelas()).Where(p => p.Situacao != SituacaoDaParcela.Estornada))
        {
            var (taxa, prazo) = ContratoDeExemplo(p.Bandeira, p.Modalidade, p.TotalParcelas);
            var taxaEsperada = Math.Round(p.ValorBruto * taxa / 100m, 2, MidpointRounding.AwayFromZero);
            var vencimento = CalendarioDePagamento.Vencimento(DateOnly.FromDateTime(p.DataHoraVenda), prazo, p.Numero);

            if (p.Nsu == taxaAcimaDoContrato)
            {
                Assert.True(Math.Abs(p.Taxa - taxaEsperada) > 0.01m, $"NSU {p.Nsu} devia ter a taxa fora da folga.");
            }
            else
            {
                Assert.True(Math.Abs(p.Taxa - taxaEsperada) <= 0.01m, $"NSU {p.Nsu} parcela {p.Numero}: taxa {p.Taxa}, esperada {taxaEsperada}.");
            }

            if (p.Nsu == pagaForaDoPrazo)
            {
                Assert.Equal(5, p.DataPagamento.DayNumber - vencimento.DayNumber);
            }
            else
            {
                Assert.True(p.DataPagamento <= vencimento, $"NSU {p.Nsu} parcela {p.Numero}: pago em {p.DataPagamento}, vencimento {vencimento}.");
            }
        }
    }

    /// <summary>A soma dos brutos das parcelas é o valor da venda, e os centavos que sobram ficam nas primeiras parcelas.</summary>
    [Fact]
    public async Task Parcelas_somam_o_valor_da_venda_salvo_no_caso_9()
    {
        const long valorTrocado = 100009;
        var vendasPorNsu = (await LerVendas()).Where(v => v.Nsu is not null).ToDictionary(v => v.Nsu!.Value);

        foreach (var transacao in (await LerParcelas()).GroupBy(p => p.Nsu).Where(t => vendasPorNsu.ContainsKey(t.Key)))
        {
            var venda = vendasPorNsu[transacao.Key];
            var brutos = transacao.OrderBy(p => p.Numero).Select(p => p.ValorBruto).ToList();

            if (transacao.Key == valorTrocado)
            {
                Assert.Equal(120.00m, venda.Valor);
                Assert.Equal([102.00m], brutos);
                continue;
            }

            Assert.Equal(venda.Valor, brutos.Sum());
            Assert.Equal(brutos.OrderByDescending(b => b), brutos);
            Assert.True(brutos.Max() - brutos.Min() <= 0.01m);
        }
    }

    /// <summary>
    /// O casamento do domínio, de 01 a 30/11/2026 com o contrato de exemplo, dá exatamente as 10 linhas do gabarito
    /// (comparadas por tipo, id_venda e NSUs) e o resumo esperado.
    /// </summary>
    [Fact]
    public async Task Exemplos_dao_exatamente_o_gabarito()
    {
        var resultado = Conciliacao.Executar(
            new Periodo(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)),
            await LerVendas(),
            await LerParcelas(),
            Contrato.Exemplo,
            ToleranciasDoCasamento.Padrao);

        var esperado = LerGabarito().Select(l => $"{l[0]};{l[1]};{l[2]}").Order(StringComparer.Ordinal);
        var obtido = resultado.Divergencias.Select(d => $"{d.Tipo};{d.IdVenda};{string.Join(' ', d.Nsus)}").Order(StringComparer.Ordinal);
        Assert.Equal(esperado, obtido);

        var resumo = resultado.Resumo;
        Assert.Equal(new TotalDeVendas(17, 3985.20m), resumo.Vendas);
        Assert.Equal(new TotalDeTransacoes(18, 3902.00m, 131.97m, 3770.03m), resumo.Transacoes);
        Assert.Equal(10, resumo.ParesPeloNsu);
        Assert.Equal(3, resumo.ParesPelosAtributos);
        Assert.Equal(0, resumo.TransacoesSemCondicao);
        Assert.Equal(
            [
                new TotalPorTipo(TipoDeDivergencia.VendaSemPagamento, 1, 215.00m),
                new TotalPorTipo(TipoDeDivergencia.PagamentoSemVenda, 1, 48.30m),
                new TotalPorTipo(TipoDeDivergencia.DadosDiferentes, 1, 120.00m),
                new TotalPorTipo(TipoDeDivergencia.TaxaDiferente, 1, 1.50m),
                new TotalPorTipo(TipoDeDivergencia.ForaDoPrazo, 1, 395.69m),
                new TotalPorTipo(TipoDeDivergencia.PossivelCobrancaEmDobro, 1, 89.90m),
                new TotalPorTipo(TipoDeDivergencia.EstornoSemCancelamento, 1, 330.00m),
                new TotalPorTipo(TipoDeDivergencia.CanceladaECobrada, 1, 156.00m),
                new TotalPorTipo(TipoDeDivergencia.AConferir, 2, 47.00m),
            ],
            resumo.Divergencias);

        Assert.Equal(
            ["V-001", "V-002", "V-004", "V-006", "V-009", "V-010", "V-011", "V-012", "V-013", "V-014"],
            resultado.Pares.Where(p => p.Origem == OrigemDoPar.PeloNsu).Select(p => p.IdVenda).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["V-003", "V-005A", "V-005B"],
            resultado.Pares.Where(p => p.Origem == OrigemDoPar.PelosAtributos).Select(p => p.IdVenda).Order(StringComparer.Ordinal));
    }

    private static (decimal Taxa, int Prazo) ContratoDeExemplo(Bandeira bandeira, Modalidade modalidade, int parcelas)
    {
        var principal = bandeira is Bandeira.Visa or Bandeira.Mastercard;
        return (modalidade, parcelas) switch
        {
            (Modalidade.Debito, _) => (principal ? 1.49m : 1.99m, 1),
            (_, 1) => (principal ? 2.99m : 3.49m, 30),
            (_, <= 6) => (principal ? 3.49m : 3.99m, 30),
            _ => (principal ? 3.99m : 4.49m, 30),
        };
    }
}
