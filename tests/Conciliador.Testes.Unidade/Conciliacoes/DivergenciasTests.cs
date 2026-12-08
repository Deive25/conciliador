using Conciliador.Dominio;
using Conciliador.Dominio.Conciliacoes;
using Conciliador.Dominio.Contratos;
using Conciliador.Dominio.Recebiveis;
using Conciliador.Dominio.Vendas;

using static Conciliador.Testes.Unidade.Conciliacoes.Construtores;
using static Conciliador.Testes.Unidade.Conciliacoes.Execucao;

namespace Conciliador.Testes.Unidade.Conciliacoes;

/// <summary>Um teste por tipo de divergência (spec §4.6), com o valor, a data e o detalhe (plano do 1.4, decisão 5).</summary>
public class DivergenciasTests
{
    private static readonly DateOnly Dia = new(2026, 11, 10);

    [Fact]
    public void VendaSemPagamento()
    {
        var resultado = Rodar([Venda("V-7", valor: 215m, bandeira: Bandeira.Amex, nsu: 100007)]);

        var d = Assert.Single(resultado.Divergencias);
        Assert.Equal(TipoDeDivergencia.VendaSemPagamento, d.Tipo);
        Assert.Equal(Dia, d.Data);
        Assert.Equal("V-7", d.IdVenda);
        Assert.Empty(d.Nsus);
        Assert.Equal(215m, d.Valor);
        Assert.Null(d.Detalhe);
    }

    [Fact]
    public void PagamentoSemVenda()
    {
        var resultado = Rodar([], Parcelas(100008, bruto: 48.30m, bandeira: Bandeira.Hipercard, modalidade: Modalidade.Debito));

        var d = Assert.Single(resultado.Divergencias);
        Assert.Equal(TipoDeDivergencia.PagamentoSemVenda, d.Tipo);
        Assert.Equal(Dia, d.Data);
        Assert.Null(d.IdVenda);
        Assert.Equal([100008L], d.Nsus);
        Assert.Equal(48.30m, d.Valor);
        Assert.Null(d.Detalhe);
    }

    [Fact]
    public void DadosDiferentes_mostra_cada_campo_diferente_com_os_dois_lados()
    {
        var venda = Venda("V-9", valor: 120m, forma: FormaDePagamento.Credito, bandeira: Bandeira.Visa, parcelas: 3, nsu: 9);
        var parcelas = Parcelas(9, bruto: 102m, bandeira: Bandeira.Elo, modalidade: Modalidade.Debito, total: 1);

        var resultado = Rodar([venda], parcelas);

        var d = Assert.Single(resultado.Divergencias);
        Assert.Equal(TipoDeDivergencia.DadosDiferentes, d.Tipo);
        Assert.Equal(Dia, d.Data);
        Assert.Equal("V-9", d.IdVenda);
        Assert.Equal([9L], d.Nsus);
        Assert.Equal(120m, d.Valor);
        var detalhe = Assert.IsType<DetalheDadosDiferentes>(d.Detalhe);
        Assert.Equal(
            [
                new CampoDiferente("Valor", "120.00", "102.00"),
                new CampoDiferente("Parcelas", "3", "1"),
                new CampoDiferente("Bandeira", "VISA", "ELO"),
                new CampoDiferente("Forma", "Credito", "Debito"),
            ],
            detalhe.Campos);
    }

    [Fact]
    public void DadosDiferentes_so_cita_o_campo_que_difere()
    {
        var resultado = Rodar([Venda("V-9", valor: 120m, nsu: 9)], Parcelas(9, bruto: 102m));

        var detalhe = Assert.IsType<DetalheDadosDiferentes>(Assert.Single(resultado.Divergencias).Detalhe);
        Assert.Equal([new CampoDiferente("Valor", "120.00", "102.00")], detalhe.Campos);
    }

    [Fact]
    public void TaxaDiferente_guarda_a_taxa_esperada_e_a_cobrada_e_leva_o_id_da_venda_do_par()
    {
        var venda = Venda("V-10", valor: 300m, bandeira: Bandeira.Mastercard, nsu: 10);
        var parcelas = Parcelas(10, bruto: 300m, bandeira: Bandeira.Mastercard, ajuste: p => p with { Taxa = 10.47m });

        var resultado = Rodar([venda], parcelas);

        var d = Assert.Single(resultado.Divergencias);
        Assert.Equal(TipoDeDivergencia.TaxaDiferente, d.Tipo);
        Assert.Equal(Dia, d.Data);
        Assert.Equal("V-10", d.IdVenda);
        Assert.Equal([10L], d.Nsus);
        Assert.Equal(1.50m, d.Valor);
        var detalhe = Assert.IsType<DetalheTaxaDiferente>(d.Detalhe);
        Assert.Equal(2.99m, detalhe.TaxaContratada);
        Assert.Equal([new ParcelaComTaxaDiferente(1, 8.97m, 10.47m)], detalhe.Parcelas);
    }

    [Fact]
    public void TaxaDiferente_sem_venda_vai_sem_id_e_o_valor_leva_o_sinal()
    {
        var resultado = Rodar([], Parcelas(10, bruto: 300m, ajuste: p => p with { Taxa = 8m }));

        var d = Assert.Single(resultado.Divergencias, x => x.Tipo == TipoDeDivergencia.TaxaDiferente);
        Assert.Null(d.IdVenda);
        Assert.Equal(-0.97m, d.Valor);
    }

    [Fact]
    public void TaxaDiferente_lista_so_as_parcelas_fora_da_folga_e_soma_a_diferenca_de_todas()
    {
        // 3 parcelas de 100,00 a 2,99% (esperado 2,99 cada): +0,02 (fora), +0,01 (dentro) e -0,01 (dentro).
        var parcelas = Parcelas(1, bruto: 300m, total: 3, ajuste: p => p with
        {
            Taxa = p.Numero switch { 1 => 3.01m, 2 => 3.00m, _ => 2.98m },
        });
        var contrato = new Contrato([new CondicaoDoContrato(Bandeira.Visa, Faixa.Parcelado2a6, 2.99m, 30)]);

        var resultado = RodarTudo([], parcelas, contrato: contrato);

        var d = Assert.Single(resultado.Divergencias, x => x.Tipo == TipoDeDivergencia.TaxaDiferente);
        Assert.Equal([new ParcelaComTaxaDiferente(1, 2.99m, 3.01m)], Assert.IsType<DetalheTaxaDiferente>(d.Detalhe).Parcelas);
        Assert.Equal(0.02m, d.Valor);
    }

    [Fact]
    public void Folga_de_um_centavo_e_aceita_e_de_dois_nao()
    {
        var dentro = Rodar([], Parcelas(1, bruto: 150m, ajuste: p => p with { Taxa = 4.50m }));
        var fora = Rodar([], Parcelas(1, bruto: 150m, ajuste: p => p with { Taxa = 4.51m }));

        // 150,00 a 2,99% = 4,485, que arredonda para 4,49 (meio para cima).
        Assert.DoesNotContain(dentro.Divergencias, d => d.Tipo == TipoDeDivergencia.TaxaDiferente);
        Assert.Contains(fora.Divergencias, d => d.Tipo == TipoDeDivergencia.TaxaDiferente);
        var detalhe = Assert.IsType<DetalheTaxaDiferente>(fora.Divergencias.Single(d => d.Tipo == TipoDeDivergencia.TaxaDiferente).Detalhe);
        Assert.Equal(4.49m, detalhe.Parcelas[0].Esperada);
    }

    [Fact]
    public void ForaDoPrazo_guarda_vencimento_pagamento_e_dias_de_atraso()
    {
        var venda = Venda("V-11", new DateTime(2026, 11, 3, 13, 20, 0), valor: 410m, bandeira: Bandeira.Elo, nsu: 11);
        var parcelas = Parcelas(11, new DateTime(2026, 11, 3, 13, 20, 5), bruto: 410m, bandeira: Bandeira.Elo,
            ajuste: p => p with { DataPagamento = new DateOnly(2026, 12, 8) });

        var resultado = Rodar([venda], parcelas);

        var d = Assert.Single(resultado.Divergencias);
        Assert.Equal(TipoDeDivergencia.ForaDoPrazo, d.Tipo);
        Assert.Equal(new DateOnly(2026, 11, 3), d.Data);
        Assert.Equal("V-11", d.IdVenda);
        Assert.Equal([11L], d.Nsus);
        Assert.Equal(parcelas[0].ValorLiquido, d.Valor);
        var detalhe = Assert.IsType<DetalheForaDoPrazo>(d.Detalhe);
        Assert.Equal(30, detalhe.PrazoContratadoDias);
        Assert.Equal(
            [new ParcelaForaDoPrazo(1, new DateOnly(2026, 12, 3), new DateOnly(2026, 12, 8), 5, parcelas[0].ValorLiquido)],
            detalhe.Parcelas);
    }

    [Fact]
    public void ForaDoPrazo_no_vencimento_nao_e_atraso_e_a_prevista_conta_com_a_data_que_veio()
    {
        var noDia = Rodar([], Parcelas(1, ajuste: p => p with { DataPagamento = new DateOnly(2026, 12, 10) }));
        var umDiaDepois = Rodar([], Parcelas(1, ajuste: p => p with { DataPagamento = new DateOnly(2026, 12, 11), Situacao = SituacaoDaParcela.Prevista }));

        Assert.DoesNotContain(noDia.Divergencias, d => d.Tipo == TipoDeDivergencia.ForaDoPrazo);
        Assert.Equal(1, Assert.IsType<DetalheForaDoPrazo>(umDiaDepois.Divergencias.Single(d => d.Tipo == TipoDeDivergencia.ForaDoPrazo).Detalhe).Parcelas[0].DiasDeAtraso);
    }

    [Fact]
    public void PossivelCobrancaEmDobro_cita_os_dois_nsus_e_o_casado_mais_proximo()
    {
        var venda = Venda("V-12", Base, valor: 89.90m, nsu: 12);
        var original = Parcelas(12, Base.AddSeconds(20), bruto: 89.90m, finalCartao: "7777");
        var repetida = Parcelas(2, Base.AddSeconds(20).AddMinutes(2).AddSeconds(45), bruto: 89.90m, finalCartao: "7777");

        var resultado = Rodar([venda], original, repetida);

        var d = Assert.Single(resultado.Divergencias);
        Assert.Equal(TipoDeDivergencia.PossivelCobrancaEmDobro, d.Tipo);
        Assert.Equal(Dia, d.Data);
        Assert.Null(d.IdVenda);
        Assert.Equal([2L, 12L], d.Nsus);
        Assert.Equal(89.90m, d.Valor);
        Assert.Equal(12, Assert.IsType<DetalheCobrancaEmDobro>(d.Detalhe).NsuCasado);
    }

    [Theory]
    [InlineData(10, 0, "4242", true)]
    [InlineData(10, 1, "4242", false)]
    [InlineData(2, 0, "9999", false)]
    public void PossivelCobrancaEmDobro_limite_de_10_minutos_e_final_do_cartao(int minutos, int segundos, string finalCartao, bool dobro)
    {
        var venda = Venda("V-1", valor: 50m, nsu: 1);
        var repetida = Parcelas(2, Base.AddMinutes(minutos).AddSeconds(segundos), bruto: 50m, finalCartao: finalCartao);

        var resultado = Rodar([venda], Parcelas(1, bruto: 50m), repetida);

        var d = Assert.Single(resultado.Divergencias);
        Assert.Equal(dobro ? TipoDeDivergencia.PossivelCobrancaEmDobro : TipoDeDivergencia.PagamentoSemVenda, d.Tipo);
    }

    [Fact]
    public void Duas_cobrancas_sem_nenhuma_venda_sao_dois_PagamentoSemVenda()
    {
        var resultado = Rodar([], Parcelas(1, bruto: 50m), Parcelas(2, Base.AddMinutes(1), bruto: 50m));

        Assert.Equal(["PagamentoSemVenda;;1", "PagamentoSemVenda;;2"], Resumida(resultado));
    }

    [Fact]
    public void Cobranca_em_dobro_toma_a_casada_mais_proxima_e_no_empate_o_menor_nsu()
    {
        // As casadas 5 (12:00) e 3 (12:04) estão a 2 min da repetida 9 (12:02): empate, vale o NSU 3.
        Venda[] vendas = [Venda("V-5", Base, valor: 50m, nsu: 5), Venda("V-3", Base.AddMinutes(4), valor: 50m, nsu: 3)];

        var resultado = Rodar(vendas, Parcelas(5, Base, bruto: 50m), Parcelas(3, Base.AddMinutes(4), bruto: 50m), Parcelas(9, Base.AddMinutes(2), bruto: 50m));

        var d = Assert.Single(resultado.Divergencias);
        Assert.Equal([3L, 9L], d.Nsus);
        Assert.Equal(3, Assert.IsType<DetalheCobrancaEmDobro>(d.Detalhe).NsuCasado);
    }

    [Fact]
    public void Cobranca_em_dobro_aceita_a_casada_pela_segunda_passada()
    {
        var resultado = Rodar([Venda("V-1", valor: 50m)], Parcelas(1, Base.AddSeconds(10), bruto: 50m), Parcelas(2, Base.AddMinutes(1), bruto: 50m));

        Assert.Equal(["PossivelCobrancaEmDobro;;1 2"], Resumida(resultado));
    }

    [Fact]
    public void EstornoSemCancelamento()
    {
        var venda = Venda("V-13", valor: 330m, bandeira: Bandeira.Hipercard, parcelas: 2, nsu: 13);

        var resultado = Rodar([venda], Parcelas(13, bruto: 330m, bandeira: Bandeira.Hipercard, total: 2, estornada: true));

        var d = Assert.Single(resultado.Divergencias);
        Assert.Equal(TipoDeDivergencia.EstornoSemCancelamento, d.Tipo);
        Assert.Equal(Dia, d.Data);
        Assert.Equal("V-13", d.IdVenda);
        Assert.Equal([13L], d.Nsus);
        Assert.Equal(330m, d.Valor);
        Assert.Null(d.Detalhe);
    }

    [Fact]
    public void CanceladaECobrada_leva_o_bruto_da_transacao()
    {
        var venda = Venda("V-14", valor: 120m, situacao: SituacaoDaVenda.Cancelada, nsu: 14);

        var resultado = Rodar([venda], Parcelas(14, bruto: 102m));

        var d = Assert.Single(resultado.Divergencias, x => x.Tipo == TipoDeDivergencia.CanceladaECobrada);
        Assert.Equal(Dia, d.Data);
        Assert.Equal("V-14", d.IdVenda);
        Assert.Equal([14L], d.Nsus);
        Assert.Equal(102m, d.Valor);
        Assert.Null(d.Detalhe);
    }

    [Fact]
    public void Venda_cancelada_e_transacao_estornada_casadas_estao_certas()
    {
        var resultado = Rodar([Venda("V-1", situacao: SituacaoDaVenda.Cancelada, nsu: 1)], Parcelas(1, estornada: true));

        Assert.Single(resultado.Pares);
        Assert.Empty(resultado.Divergencias);
    }

    [Fact]
    public void Venda_cancelada_sem_transacao_e_transacao_estornada_sem_venda_nao_sao_divergencia()
    {
        var resultado = Rodar([Venda("V-1", situacao: SituacaoDaVenda.Cancelada, valor: 55m)], Parcelas(1, bruto: 66.60m, estornada: true));

        Assert.Empty(resultado.Divergencias);
        Assert.Equal(1, resultado.Resumo.Vendas.Quantidade);
        Assert.Equal(1, resultado.Resumo.Transacoes.Quantidade);
    }

    [Fact]
    public void Transacao_estornada_nao_tem_taxa_nem_prazo_conferidos()
    {
        var parcelas = Parcelas(1, estornada: true, ajuste: p => p with { Taxa = 50m, DataPagamento = new DateOnly(2027, 5, 5) });

        Assert.Empty(Rodar([], parcelas).Divergencias);
    }

    [Fact]
    public void Cada_transacao_gera_no_maximo_uma_divergencia_de_cada_tipo()
    {
        var parcelas = Parcelas(1, bruto: 300m, total: 3, ajuste: p => p with { Taxa = 20m, DataPagamento = new DateOnly(2030, 1, 1) });

        var resultado = Rodar([], parcelas);

        Assert.Equal(["ForaDoPrazo;;1", "PagamentoSemVenda;;1", "TaxaDiferente;;1"], Resumida(resultado).Order());
        var prazo = Assert.IsType<DetalheForaDoPrazo>(resultado.Divergencias.Single(d => d.Tipo == TipoDeDivergencia.ForaDoPrazo).Detalhe);
        Assert.Equal(3, prazo.Parcelas.Count);
    }

    [Fact]
    public void Transacao_sem_condicao_no_contrato_fica_sem_taxa_e_prazo_conferidos_e_entra_no_resumo()
    {
        var contrato = new Contrato([new CondicaoDoContrato(Bandeira.Elo, Faixa.Debito, 1.99m, 1)]);
        var parcelas = Parcelas(1, ajuste: p => p with { Taxa = 50m, DataPagamento = new DateOnly(2030, 1, 1) });

        var resultado = RodarTudo([Venda("V-1", nsu: 1)], parcelas, contrato: contrato);

        Assert.Empty(resultado.Divergencias);
        Assert.Equal(1, resultado.Resumo.TransacoesSemCondicao);
    }

    [Fact]
    public void AConferir_de_grupo_leva_a_data_e_o_valor_da_venda()
    {
        Venda[] vendas = [Venda("V-A", Base, valor: 23.50m), Venda("V-B", Base, valor: 23.50m, situacao: SituacaoDaVenda.Cancelada)];

        var resultado = Rodar(vendas, Parcelas(1, Base.AddSeconds(8), bruto: 23.50m), Parcelas(2, Base.AddSeconds(51), bruto: 23.50m));

        Assert.All(resultado.Divergencias, d =>
        {
            Assert.Equal(TipoDeDivergencia.AConferir, d.Tipo);
            Assert.Equal(23.50m, d.Valor);
            Assert.Equal(Dia, d.Data);
            Assert.Equal([1L, 2L], d.Nsus);
        });
        Assert.Equal(["V-A", "V-B"], resultado.Divergencias.Select(d => d.IdVenda));
    }

    [Fact]
    public void Divergencias_saem_ordenadas_por_data_tipo_id_e_nsus()
    {
        Venda[] vendas =
        [
            Venda("V-2", Base.AddDays(2), valor: 22m),
            Venda("V-1", Base.AddDays(2), valor: 21m),
            Venda("V-3", Base, valor: 23m),
        ];

        var resultado = Rodar(vendas, Parcelas(9, Base.AddDays(1), bruto: 99m), Parcelas(8, Base.AddDays(1), bruto: 88m));

        Assert.Equal(
            ["VendaSemPagamento;V-3;", "PagamentoSemVenda;;8", "PagamentoSemVenda;;9", "VendaSemPagamento;V-1;", "VendaSemPagamento;V-2;"],
            Resumida(resultado));
    }

    [Fact]
    public void Resumo_conta_por_tipo_com_quantidade_e_valor_e_traz_os_nove_tipos()
    {
        var resultado = Rodar([Venda("V-1", valor: 10m), Venda("V-2", valor: 20m)], Parcelas(5, bruto: 48.30m));

        Assert.Equal(Enum.GetValues<TipoDeDivergencia>(), resultado.Resumo.Divergencias.Select(t => t.Tipo));
        Assert.Equal(new TotalPorTipo(TipoDeDivergencia.VendaSemPagamento, 2, 30m), resultado.Resumo.Divergencias[0]);
        Assert.Equal(new TotalPorTipo(TipoDeDivergencia.PagamentoSemVenda, 1, 48.30m), resultado.Resumo.Divergencias[1]);
        Assert.Equal(new TotalPorTipo(TipoDeDivergencia.AConferir, 0, 0m), resultado.Resumo.Divergencias[8]);
    }
}
