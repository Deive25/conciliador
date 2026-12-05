using Conciliador.Dominio;
using Conciliador.Dominio.Leitura;
using Conciliador.Dominio.Recebiveis;

namespace Conciliador.Testes.Unidade.Leitura;

public class LeitorDeRecebiveisTests
{
    /// <summary>
    /// Uma linha do extrato; cada argumento troca só o campo que o teste quer estragar.
    /// O líquido sai de bruto − taxa, a menos que o teste o informe.
    /// </summary>
    internal static string Linha(
        string nsu = "004512",
        string autorizacao = "A1B2C3",
        string dataHoraVenda = "2026-11-03T09:15:42",
        string bandeira = "VISA",
        string modalidade = "CREDITO",
        string parcela = "1",
        string total = "3",
        string finalCartao = "4242",
        string bruto = "41668",
        string taxa = "1250",
        string? liquido = null,
        string dataPagamento = "2026-12-03",
        string situacao = "PAGA")
    {
        if (liquido is null)
        {
            liquido = bruto.Length <= 12 && long.TryParse(bruto, out var b) && long.TryParse(taxa, out var t) && b >= t ? (b - t).ToString() : "0";
        }

        string[] campos = [nsu, autorizacao, dataHoraVenda, bandeira, modalidade, parcela, total, finalCartao, bruto, taxa, liquido, dataPagamento, situacao];
        return string.Join(',', campos.Select(c => c.Contains(',') ? $"\"{c}\"" : c));
    }

    /// <summary>Lê um extrato com o cabeçalho certo e as linhas dadas (a primeira linha de dados é a linha 2).</summary>
    internal static Task<List<LinhaLida<Parcela>>> Ler(params string[] linhas)
        => Leituras.Juntar(LeitorDeRecebiveis.LerAsync(
            Leituras.Fluxo(string.Join('\n', [Leituras.CabecalhoDeRecebiveis, .. linhas])),
            TestContext.Current.CancellationToken));

    private static async Task<LinhaLida<Parcela>> LerUma(string linha)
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
    public async Task Linha_valida_vira_parcela_com_os_valores_em_reais()
    {
        var lida = await LerUma(Linha(nsu: "000000100001", finalCartao: "0042"));

        Assert.Empty(lida.Erros);
        Assert.Equal(2, lida.Linha);
        var p = lida.Registro!;
        Assert.Equal(100001L, p.Nsu);
        Assert.Equal("A1B2C3", p.Autorizacao);
        Assert.Equal(new DateTime(2026, 11, 3, 9, 15, 42), p.DataHoraVenda);
        Assert.Equal(DateTimeKind.Unspecified, p.DataHoraVenda.Kind);
        Assert.Equal(Bandeira.Visa, p.Bandeira);
        Assert.Equal(Modalidade.Credito, p.Modalidade);
        Assert.Equal(1, p.Numero);
        Assert.Equal(3, p.TotalParcelas);
        Assert.Equal("0042", p.FinalCartao);
        Assert.Equal(416.68m, p.ValorBruto);
        Assert.Equal(12.50m, p.Taxa);
        Assert.Equal(404.18m, p.ValorLiquido);
        Assert.Equal(new DateOnly(2026, 12, 3), p.DataPagamento);
        Assert.Equal(SituacaoDaParcela.Paga, p.Situacao);
    }

    [Theory]
    [InlineData("004512", 4512L)]
    [InlineData("1", 1L)]
    [InlineData("000000100001", 100001L)]
    [InlineData("999999999999", 999999999999L)]
    public async Task Nsu_de_1_a_12_digitos_e_lido_como_numero(string texto, long esperado)
    {
        var lida = await LerUma(Linha(nsu: texto));

        Assert.Empty(lida.Erros);
        Assert.Equal(esperado, lida.Registro!.Nsu);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1234567890123")] // 13 dígitos
    [InlineData("12a")]
    [InlineData("-1")]
    [InlineData("1,5")]
    public async Task Nsu_vazio_nao_numerico_ou_com_mais_de_12_digitos_da_erro(string texto)
        => await AssertErroUnico(Linha(nsu: texto), "nsu");

    [Theory]
    [InlineData("A1B2C3")]
    [InlineData("abc123")]
    [InlineData("123456")]
    public async Task Autorizacao_de_6_letras_ou_digitos_e_aceita(string texto)
    {
        var lida = await LerUma(Linha(autorizacao: texto));

        Assert.Empty(lida.Erros);
        Assert.Equal(texto, lida.Registro!.Autorizacao);
    }

    [Theory]
    [InlineData("")]
    [InlineData("A1B2C")]
    [InlineData("A1B2C34")]
    [InlineData("A1B2C-")]
    [InlineData("ÁÁÁÁÁÁ")]
    public async Task Autorizacao_que_nao_tem_6_letras_ou_digitos_da_erro(string texto)
        => await AssertErroUnico(Linha(autorizacao: texto), "autorizacao");

    [Theory]
    [InlineData("2026-11-03 09:15:42")]
    [InlineData("2026-11-03T09:15")]
    [InlineData("2026-11-03T09:15:42Z")]
    [InlineData("03/11/2026 09:15:42")]
    [InlineData("2026-02-31T10:00:00")]
    [InlineData("2026-11-03T24:00:00")]
    [InlineData("")]
    public async Task DataHoraVenda_fora_do_formato_ou_inexistente_da_erro(string texto)
    {
        var lida = await LerUma(Linha(dataHoraVenda: texto));

        var erro = Assert.Single(lida.Erros);
        Assert.Equal("data_hora_venda", erro.Coluna);
        Assert.Equal("Use o formato aaaa-MM-ddTHH:mm:ss, como 2026-11-03T09:15:42.", erro.Mensagem);
    }

    [Theory]
    [InlineData("VISA", Bandeira.Visa)]
    [InlineData("MASTERCARD", Bandeira.Mastercard)]
    [InlineData("ELO", Bandeira.Elo)]
    [InlineData("AMEX", Bandeira.Amex)]
    [InlineData("HIPERCARD", Bandeira.Hipercard)]
    public async Task Bandeira_valida_e_aceita(string texto, Bandeira esperada)
    {
        var lida = await LerUma(Linha(bandeira: texto));

        Assert.Empty(lida.Erros);
        Assert.Equal(esperada, lida.Registro!.Bandeira);
    }

    [Theory]
    [InlineData("visa")]
    [InlineData("Visa")]
    [InlineData("DINERS")]
    [InlineData("")]
    public async Task Bandeira_invalida_da_erro(string texto)
        => await AssertErroUnico(Linha(bandeira: texto), "bandeira");

    [Theory]
    [InlineData("CREDITO", Modalidade.Credito)]
    [InlineData("DEBITO", Modalidade.Debito)]
    public async Task Modalidade_valida_e_aceita(string texto, Modalidade esperada)
    {
        var lida = await LerUma(Linha(modalidade: texto, total: "1"));

        Assert.Empty(lida.Erros);
        Assert.Equal(esperada, lida.Registro!.Modalidade);
    }

    [Theory]
    [InlineData("credito")]
    [InlineData("Debito")]
    [InlineData("VOUCHER")]
    [InlineData("")]
    public async Task Modalidade_invalida_da_erro(string texto)
        => await AssertErroUnico(Linha(modalidade: texto, total: "1"), "modalidade");

    [Theory]
    [InlineData("CREDITO", "1", "1")]
    [InlineData("CREDITO", "1", "3")]
    [InlineData("CREDITO", "3", "3")]
    [InlineData("CREDITO", "12", "12")]
    [InlineData("DEBITO", "1", "1")]
    public async Task Parcela_e_total_dentro_das_regras_sao_aceitos(string modalidade, string parcela, string total)
    {
        var lida = await LerUma(Linha(modalidade: modalidade, parcela: parcela, total: total));

        Assert.Empty(lida.Erros);
        Assert.Equal(int.Parse(parcela), lida.Registro!.Numero);
        Assert.Equal(int.Parse(total), lida.Registro.TotalParcelas);
    }

    [Theory]
    [InlineData("CREDITO", "0", "3", "parcela")]
    [InlineData("CREDITO", "4", "3", "parcela")]
    [InlineData("CREDITO", "", "3", "parcela")]
    [InlineData("CREDITO", "abc", "3", "parcela")]
    [InlineData("CREDITO", "-1", "3", "parcela")]
    [InlineData("CREDITO", "1", "13", "total_parcelas")]
    [InlineData("CREDITO", "1", "0", "total_parcelas")]
    [InlineData("CREDITO", "1", "abc", "total_parcelas")]
    [InlineData("DEBITO", "1", "2", "total_parcelas")]
    [InlineData("DEBITO", "2", "2", "total_parcelas")]
    public async Task Parcela_e_total_fora_das_regras_dao_erro(string modalidade, string parcela, string total, string colunaDoErro)
    {
        var lida = await LerUma(Linha(modalidade: modalidade, parcela: parcela, total: total));

        Assert.Null(lida.Registro);
        var colunas = lida.Erros.Select(e => e.Coluna).ToList();
        Assert.Contains(colunaDoErro, colunas);
        Assert.All(colunas, c => Assert.Contains(c, new[] { "parcela", "total_parcelas" }));
    }

    [Theory]
    [InlineData("4242")]
    [InlineData("0042")]
    [InlineData("0000")]
    public async Task FinalCartao_de_4_digitos_e_aceito_como_texto(string texto)
    {
        var lida = await LerUma(Linha(finalCartao: texto));

        Assert.Empty(lida.Erros);
        Assert.Equal(texto, lida.Registro!.FinalCartao);
    }

    [Theory]
    [InlineData("")]
    [InlineData("424")]
    [InlineData("42424")]
    [InlineData("42a2")]
    [InlineData("4 24")]
    [InlineData("-123")]
    public async Task FinalCartao_que_nao_tem_4_digitos_da_erro(string texto)
        => await AssertErroUnico(Linha(finalCartao: texto), "final_cartao");

    [Theory]
    [InlineData("0", "0", "0")]
    [InlineData("41668", "1250", "40418")]
    [InlineData("999999999999", "0", "999999999999")]
    [InlineData("100", "100", "0")]
    public async Task Valores_inteiros_e_nao_negativos_sao_aceitos_em_centavos(string bruto, string taxa, string liquido)
    {
        var lida = await LerUma(Linha(bruto: bruto, taxa: taxa, liquido: liquido));

        Assert.Empty(lida.Erros);
        Assert.Equal(long.Parse(bruto) / 100m, lida.Registro!.ValorBruto);
        Assert.Equal(long.Parse(taxa) / 100m, lida.Registro.Taxa);
        Assert.Equal(long.Parse(liquido) / 100m, lida.Registro.ValorLiquido);
    }

    [Theory]
    [InlineData("valor_bruto_centavos", "-1")]
    [InlineData("valor_bruto_centavos", "416,68")]
    [InlineData("valor_bruto_centavos", "416.68")]
    [InlineData("valor_bruto_centavos", "1234567890123")] // 13 dígitos
    [InlineData("valor_bruto_centavos", "")]
    [InlineData("valor_bruto_centavos", "abc")]
    [InlineData("taxa_centavos", "-1")]
    [InlineData("taxa_centavos", "12,5")]
    [InlineData("taxa_centavos", "1234567890123")]
    [InlineData("taxa_centavos", "")]
    [InlineData("valor_liquido_centavos", "-1")]
    [InlineData("valor_liquido_centavos", "404,18")]
    [InlineData("valor_liquido_centavos", "1234567890123")]
    [InlineData("valor_liquido_centavos", "")]
    public async Task Valores_negativos_com_virgula_ou_com_13_digitos_dao_erro(string coluna, string texto)
    {
        var linha = coluna switch
        {
            "valor_bruto_centavos" => Linha(bruto: texto),
            "taxa_centavos" => Linha(taxa: texto),
            _ => Linha(liquido: texto),
        };

        await AssertErroUnico(linha, coluna);
    }

    [Fact]
    public async Task Liquido_diferente_de_bruto_menos_taxa_da_erro_com_o_valor_esperado()
    {
        var lida = await LerUma(Linha(bruto: "41668", taxa: "1250", liquido: "40419"));

        Assert.Null(lida.Registro);
        var erro = Assert.Single(lida.Erros);
        Assert.Equal("valor_liquido_centavos", erro.Coluna);
        Assert.Equal("O líquido deve ser o bruto menos a taxa: esperado 40418 centavos (41668 − 1250), mas veio 40419.", erro.Mensagem);
    }

    [Theory]
    [InlineData("100", "200", "0")] // a taxa passa do bruto: o líquido não fecha
    [InlineData("100", "0", "99")]
    [InlineData("0", "0", "1")]
    public async Task Liquido_diferente_de_bruto_menos_taxa_da_erro(string bruto, string taxa, string liquido)
        => await AssertErroUnico(Linha(bruto: bruto, taxa: taxa, liquido: liquido), "valor_liquido_centavos");

    [Theory]
    [InlineData("2026-12-03")]
    [InlineData("2026-01-31")]
    public async Task DataPagamento_no_formato_iso_e_aceita(string texto)
    {
        var lida = await LerUma(Linha(dataPagamento: texto));

        Assert.Empty(lida.Erros);
        Assert.Equal(DateOnly.Parse(texto, System.Globalization.CultureInfo.InvariantCulture), lida.Registro!.DataPagamento);
    }

    [Theory]
    [InlineData("03/12/2026")]
    [InlineData("2026-12-3")]
    [InlineData("2026-02-30")]
    [InlineData("2026-12-03T00:00:00")]
    [InlineData("")]
    public async Task DataPagamento_fora_do_formato_ou_inexistente_da_erro(string texto)
    {
        var lida = await LerUma(Linha(dataPagamento: texto));

        var erro = Assert.Single(lida.Erros);
        Assert.Equal("data_pagamento", erro.Coluna);
        Assert.Equal("Use o formato aaaa-MM-dd, como 2026-12-03.", erro.Mensagem);
    }

    [Theory]
    [InlineData("PAGA", SituacaoDaParcela.Paga)]
    [InlineData("PREVISTA", SituacaoDaParcela.Prevista)]
    [InlineData("ESTORNADA", SituacaoDaParcela.Estornada)]
    public async Task Situacao_valida_e_aceita(string texto, SituacaoDaParcela esperada)
    {
        var lida = await LerUma(Linha(situacao: texto));

        Assert.Empty(lida.Erros);
        Assert.Equal(esperada, lida.Registro!.Situacao);
    }

    [Theory]
    [InlineData("paga")]
    [InlineData("Paga")]
    [InlineData("CANCELADA")]
    [InlineData("")]
    public async Task Situacao_invalida_da_erro(string texto)
        => await AssertErroUnico(Linha(situacao: texto), "situacao");

    [Fact]
    public async Task Linha_com_varios_erros_reporta_todos()
    {
        var lidas = await Ler(
            Linha(),
            "12a,A1B2,2026-11-03 09:15,visa,DEBITO,2,13,42,-5,12,10,03/12/2026,paga",
            Linha(nsu: "3"));

        Assert.Equal(3, lidas.Count);
        Assert.Empty(lidas[0].Erros);
        Assert.Empty(lidas[2].Erros);

        var ruim = lidas[1];
        Assert.Null(ruim.Registro);
        Assert.Equal(
            [
                "nsu", "autorizacao", "data_hora_venda", "bandeira", "total_parcelas", "final_cartao",
                "valor_bruto_centavos", "data_pagamento", "situacao",
            ],
            ruim.Erros.Select(e => e.Coluna));
        Assert.All(ruim.Erros, e => Assert.Equal(3, e.Linha));
    }

    [Fact]
    public async Task Extrato_com_ponto_e_virgula_da_uma_mensagem_so_no_cabecalho()
    {
        var comPontoEVirgula = Leituras.CabecalhoDeRecebiveis.Replace(',', ';');
        var lidas = await Leituras.Juntar(LeitorDeRecebiveis.LerAsync(
            Leituras.Fluxo($"{comPontoEVirgula}\n{Linha().Replace(',', ';')}\n"),
            TestContext.Current.CancellationToken));

        var erro = Assert.Single(Assert.Single(lidas).Erros);
        Assert.Equal(1, erro.Linha);
        Assert.Equal("O separador deste arquivo é ponto e vírgula, mas o extrato de recebíveis usa a vírgula (,). Salve o arquivo com , entre as colunas.", erro.Mensagem);
    }

    [Fact]
    public async Task Arquivo_de_vendas_enviado_como_extrato_da_cabecalho_invalido_com_o_esperado()
    {
        var lidas = await Leituras.Juntar(LeitorDeRecebiveis.LerAsync(
            Leituras.Fluxo($"{Leituras.CabecalhoDeVendas}\n{LeitorDeVendasTests.Linha()}\n"),
            TestContext.Current.CancellationToken));

        var erro = Assert.Single(Assert.Single(lidas).Erros);
        Assert.Equal(1, erro.Linha);
        Assert.Equal(
            $"Cabeçalho inválido. Esperado: {Leituras.CabecalhoDeRecebiveis}. Confira se este é o extrato de recebíveis e se o separador é ,.",
            erro.Mensagem);
    }

    [Fact]
    public async Task Campo_entre_aspas_com_virgula_dentro_e_aceito()
    {
        var lidas = await Ler(Linha(), "\"4512\",A1B2C3,2026-11-03T09:15:42,VISA,CREDITO,1,3,4242,41668,1250,40418,2026-12-03,PAGA");

        Assert.All(lidas, l => Assert.Empty(l.Erros));
        Assert.Equal(2, lidas.Count);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("tr-TR")]
    [InlineData("pt-BR")]
    public async Task Leitura_nao_depende_da_cultura_da_maquina(string cultura)
        => await Leituras.ComCultura(cultura, async () =>
        {
            var lidas = await Ler(Linha(), Linha(parcela: "2", dataPagamento: "2027-01-04", situacao: "PREVISTA"));

            Assert.All(lidas, l => Assert.Empty(l.Erros));
            Assert.Equal(new DateTime(2026, 11, 3, 9, 15, 42), lidas[0].Registro!.DataHoraVenda);
            Assert.Equal(416.68m, lidas[0].Registro!.ValorBruto);
            Assert.Equal(new DateOnly(2027, 1, 4), lidas[1].Registro!.DataPagamento);
        });

    [Fact(Timeout = 5000)]
    public async Task Devolve_a_primeira_linha_de_um_fluxo_sem_fim()
    {
        var fluxo = new FluxoSemFim(Leituras.CabecalhoDeRecebiveis + "\n", Linha() + "\n");

        await foreach (var lida in LeitorDeRecebiveis.LerAsync(fluxo, TestContext.Current.CancellationToken))
        {
            Assert.Empty(lida.Erros);
            Assert.Equal(4512L, lida.Registro!.Nsu);
            break;
        }

        Assert.True(fluxo.BytesLidos < 1_000_000, $"Leu {fluxo.BytesLidos} bytes para devolver uma linha.");
    }
}
