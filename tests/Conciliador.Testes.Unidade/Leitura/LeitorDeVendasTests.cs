using System.Globalization;

using Conciliador.Dominio;
using Conciliador.Dominio.Leitura;
using Conciliador.Dominio.Vendas;

namespace Conciliador.Testes.Unidade.Leitura;

public class LeitorDeVendasTests
{
    /// <summary>Uma linha de vendas; cada argumento troca só o campo que o teste quer estragar.</summary>
    internal static string Linha(
        string id = "V-1",
        string dataHora = "03/11/2026 09:15",
        string valor = "150,00",
        string forma = "credito",
        string? bandeira = null,
        string parcelas = "1",
        string nsu = "100001",
        string situacao = "concluida")
    {
        bandeira ??= forma is "credito" or "debito" ? "VISA" : "";
        return string.Join(';', id, dataHora, valor, forma, bandeira, parcelas, nsu, situacao);
    }

    /// <summary>Lê um arquivo de vendas com o cabeçalho certo e as linhas dadas (a primeira linha de dados é a linha 2).</summary>
    internal static Task<List<LinhaLida<Venda>>> Ler(params string[] linhas)
        => Leituras.Juntar(LeitorDeVendas.LerAsync(Leituras.Fluxo(string.Join('\n', [Leituras.CabecalhoDeVendas, .. linhas]))));

    private static async Task<LinhaLida<Venda>> LerUma(string linha)
    {
        var lidas = await Ler(linha);
        return Assert.Single(lidas);
    }

    private static async Task AssertErroUnico(string linha, string coluna)
    {
        var lida = await LerUma(linha);
        Assert.Null(lida.Registro);
        var erro = Assert.Single(lida.Erros);
        Assert.Equal(2, erro.Linha);
        Assert.Equal(coluna, erro.Coluna);
        Assert.False(string.IsNullOrWhiteSpace(erro.Mensagem));
    }

    [Fact]
    public async Task Linha_valida_vira_venda()
    {
        var lida = await LerUma(Linha(id: "V-000123", valor: "1.250,00", parcelas: "3", nsu: "004512"));

        Assert.Empty(lida.Erros);
        Assert.Equal(2, lida.Linha);
        var venda = lida.Registro!;
        Assert.Equal("V-000123", venda.IdVenda);
        Assert.Equal(new DateTime(2026, 11, 3, 9, 15, 0), venda.DataHora);
        Assert.Equal(DateTimeKind.Unspecified, venda.DataHora.Kind);
        Assert.Equal(1250.00m, venda.Valor);
        Assert.Equal(FormaDePagamento.Credito, venda.Forma);
        Assert.Equal(Bandeira.Visa, venda.Bandeira);
        Assert.Equal(3, venda.Parcelas);
        Assert.Equal(4512L, venda.Nsu);
        Assert.Equal(SituacaoDaVenda.Concluida, venda.Situacao);
    }

    [Fact]
    public async Task Pix_sem_bandeira_e_sem_nsu_vira_venda()
    {
        var lida = await LerUma(Linha(forma: "pix", valor: "12,50", nsu: ""));

        Assert.Empty(lida.Erros);
        Assert.Null(lida.Registro!.Bandeira);
        Assert.Null(lida.Registro.Nsu);
        Assert.Equal(FormaDePagamento.Pix, lida.Registro.Forma);
    }

    [Fact]
    public async Task Espacos_em_volta_dos_campos_sao_ignorados()
    {
        var lida = await LerUma(" V-1 ; 03/11/2026 09:15 ; 150,00 ;credito; VISA ;1; 100001 ;concluida ");

        Assert.Empty(lida.Erros);
        Assert.Equal("V-1", lida.Registro!.IdVenda);
        Assert.Equal(100001L, lida.Registro.Nsu);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0123456789012345678901234567890123456789X")] // 41 caracteres
    public async Task IdVenda_vazio_ou_maior_que_40_da_erro(string id)
        => await AssertErroUnico(Linha(id: id), "id_venda");

    [Theory]
    [InlineData("V")]
    [InlineData("0123456789012345678901234567890123456789")] // 40 caracteres
    public async Task IdVenda_de_1_a_40_caracteres_e_aceito(string id)
    {
        var lida = await LerUma(Linha(id: id));

        Assert.Empty(lida.Erros);
        Assert.Equal(id, lida.Registro!.IdVenda);
    }

    [Theory]
    [InlineData("31/02/2026 10:00")]
    [InlineData("2026-11-03 09:15")]
    [InlineData("3/11/2026 9:15")]
    [InlineData("03/11/2026")]
    [InlineData("03/11/2026 24:00")]
    [InlineData("03/11/2026 09:15:30")]
    [InlineData("")]
    public async Task DataHora_fora_do_formato_ou_inexistente_da_erro(string dataHora)
    {
        var lida = await LerUma(Linha(dataHora: dataHora));

        var erro = Assert.Single(lida.Erros);
        Assert.Equal("data_hora", erro.Coluna);
        Assert.Equal("Use o formato dd/MM/aaaa HH:mm, como 03/11/2026 09:15.", erro.Mensagem);
    }

    [Theory]
    [InlineData("1.250,00", "1250.00")]
    [InlineData("1250,00", "1250.00")]
    [InlineData("0,01", "0.01")]
    [InlineData("12,50", "12.50")]
    [InlineData("999.999,99", "999999.99")]
    [InlineData("999999,99", "999999.99")]
    public async Task Valor_aceita_com_e_sem_milhar(string texto, string esperado)
    {
        var lida = await LerUma(Linha(valor: texto));

        Assert.Empty(lida.Erros);
        Assert.Equal(decimal.Parse(esperado, CultureInfo.InvariantCulture), lida.Registro!.Valor);
    }

    [Theory]
    [InlineData("0,00")]
    [InlineData("1.000.000,00")]
    [InlineData("12,5")]
    [InlineData("12.50")]
    [InlineData("1.25,00")]
    [InlineData("-5,00")]
    [InlineData("R$ 5,00")]
    [InlineData("12")]
    [InlineData("abc")]
    [InlineData("")]
    public async Task Valor_invalido_da_erro(string texto)
        => await AssertErroUnico(Linha(valor: texto), "valor");

    [Theory]
    [InlineData("credito", FormaDePagamento.Credito)]
    [InlineData("debito", FormaDePagamento.Debito)]
    [InlineData("pix", FormaDePagamento.Pix)]
    [InlineData("dinheiro", FormaDePagamento.Dinheiro)]
    public async Task Forma_valida_e_aceita(string texto, FormaDePagamento esperada)
    {
        var lida = await LerUma(Linha(forma: texto));

        Assert.Empty(lida.Erros);
        Assert.Equal(esperada, lida.Registro!.Forma);
    }

    [Theory]
    [InlineData("Credito")]
    [InlineData("CREDITO")]
    [InlineData("crédito")]
    [InlineData("boleto")]
    [InlineData("")]
    public async Task Forma_invalida_da_erro(string texto)
        => await AssertErroUnico(Linha(forma: texto), "forma");

    [Theory]
    [InlineData("credito", "VISA", null)]
    [InlineData("credito", "MASTERCARD", null)]
    [InlineData("debito", "ELO", null)]
    [InlineData("debito", "AMEX", null)]
    [InlineData("credito", "HIPERCARD", null)]
    [InlineData("pix", "", null)]
    [InlineData("dinheiro", "", null)]
    [InlineData("credito", "", "bandeira")]
    [InlineData("debito", "", "bandeira")]
    [InlineData("credito", "visa", "bandeira")]
    [InlineData("credito", "DINERS", "bandeira")]
    [InlineData("pix", "VISA", "bandeira")]
    [InlineData("dinheiro", "ELO", "bandeira")]
    public async Task Bandeira_conforme_a_forma(string forma, string bandeira, string? colunaDoErro)
    {
        var lida = await LerUma(Linha(forma: forma, bandeira: bandeira));

        if (colunaDoErro is null)
        {
            Assert.Empty(lida.Erros);
            Assert.Equal(bandeira != "", lida.Registro!.Bandeira.HasValue);
        }
        else
        {
            Assert.Null(lida.Registro);
            Assert.Equal(colunaDoErro, Assert.Single(lida.Erros).Coluna);
        }
    }

    [Theory]
    [InlineData("credito", "1")]
    [InlineData("credito", "6")]
    [InlineData("credito", "12")]
    [InlineData("debito", "1")]
    [InlineData("pix", "1")]
    [InlineData("dinheiro", "1")]
    public async Task Parcelas_dentro_da_faixa_sao_aceitas(string forma, string parcelas)
    {
        var lida = await LerUma(Linha(forma: forma, parcelas: parcelas));

        Assert.Empty(lida.Erros);
        Assert.Equal(int.Parse(parcelas), lida.Registro!.Parcelas);
    }

    [Theory]
    [InlineData("credito", "0")]
    [InlineData("credito", "13")]
    [InlineData("credito", "-1")]
    [InlineData("credito", "abc")]
    [InlineData("credito", "2,5")]
    [InlineData("credito", "")]
    [InlineData("debito", "2")]
    [InlineData("pix", "3")]
    [InlineData("dinheiro", "2")]
    public async Task Parcelas_fora_da_faixa_ou_fora_do_credito_da_erro(string forma, string parcelas)
        => await AssertErroUnico(Linha(forma: forma, parcelas: parcelas), "parcelas");

    [Theory]
    [InlineData("", null)]
    [InlineData("004512", 4512L)]
    [InlineData("1", 1L)]
    [InlineData("999999999999", 999999999999L)]
    public async Task Nsu_opcional_e_numerico(string texto, long? esperado)
    {
        var lida = await LerUma(Linha(nsu: texto));

        Assert.Empty(lida.Erros);
        Assert.Equal(esperado, lida.Registro!.Nsu);
    }

    [Theory]
    [InlineData("1234567890123")] // 13 dígitos
    [InlineData("12a")]
    [InlineData("-1")]
    [InlineData("12 34")]
    [InlineData("1,5")]
    public async Task Nsu_com_mais_de_12_digitos_ou_nao_numerico_da_erro(string texto)
        => await AssertErroUnico(Linha(nsu: texto), "nsu");

    [Theory]
    [InlineData("concluida", SituacaoDaVenda.Concluida)]
    [InlineData("cancelada", SituacaoDaVenda.Cancelada)]
    public async Task Situacao_valida_e_aceita(string texto, SituacaoDaVenda esperada)
    {
        var lida = await LerUma(Linha(situacao: texto));

        Assert.Empty(lida.Erros);
        Assert.Equal(esperada, lida.Registro!.Situacao);
    }

    [Theory]
    [InlineData("Concluida")]
    [InlineData("CONCLUIDA")]
    [InlineData("concluída")]
    [InlineData("pendente")]
    [InlineData("")]
    public async Task Situacao_invalida_da_erro(string texto)
        => await AssertErroUnico(Linha(situacao: texto), "situacao");

    [Fact]
    public async Task Linha_com_varios_erros_reporta_todos()
    {
        var lidas = await Ler(
            Linha(),
            ";31/02/2026 10:00;0,00;boleto;VISA;0;12a;ok",
            Linha(id: "V-3"));

        Assert.Equal(3, lidas.Count);
        Assert.Empty(lidas[0].Erros);
        Assert.Empty(lidas[2].Erros);

        var ruim = lidas[1];
        Assert.Null(ruim.Registro);
        Assert.Equal(3, ruim.Linha);
        Assert.Equal(
            ["id_venda", "data_hora", "valor", "forma", "parcelas", "nsu", "situacao"],
            ruim.Erros.Select(e => e.Coluna));
        Assert.All(ruim.Erros, e =>
        {
            Assert.Equal(3, e.Linha);
            Assert.False(string.IsNullOrWhiteSpace(e.Mensagem));
        });
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("tr-TR")]
    [InlineData("pt-BR")]
    public async Task Leitura_nao_depende_da_cultura_da_maquina(string cultura)
        => await Leituras.ComCultura(cultura, async () =>
        {
            var lidas = await Ler(
                Linha(id: "V-1", valor: "1.250,00", parcelas: "3", nsu: "004512"),
                Linha(id: "V-2", dataHora: "15/12/2026 23:59", valor: "0,01", forma: "pix"));

            Assert.All(lidas, l => Assert.Empty(l.Erros));
            Assert.Equal(1250.00m, lidas[0].Registro!.Valor);
            Assert.Equal(new DateTime(2026, 11, 3, 9, 15, 0), lidas[0].Registro!.DataHora);
            Assert.Equal(0.01m, lidas[1].Registro!.Valor);
            Assert.Equal(new DateTime(2026, 12, 15, 23, 59, 0), lidas[1].Registro!.DataHora);
        });

    [Fact(Timeout = 5000)]
    public async Task Devolve_a_primeira_linha_de_um_fluxo_sem_fim()
    {
        var fluxo = new FluxoSemFim(Leituras.CabecalhoDeVendas + "\n", Linha() + "\n");

        await foreach (var lida in LeitorDeVendas.LerAsync(fluxo, TestContext.Current.CancellationToken))
        {
            Assert.Empty(lida.Erros);
            Assert.Equal("V-1", lida.Registro!.IdVenda);
            break;
        }

        // Leu só o começo: nada perto do limite do fluxo.
        Assert.True(fluxo.BytesLidos < 1_000_000, $"Leu {fluxo.BytesLidos} bytes para devolver uma linha.");
    }
}
