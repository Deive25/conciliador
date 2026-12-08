using Conciliador.Dominio;
using Conciliador.Dominio.Conciliacoes;
using Conciliador.Dominio.Recebiveis;
using Conciliador.Dominio.Vendas;

using static Conciliador.Testes.Unidade.Conciliacoes.Construtores;
using static Conciliador.Testes.Unidade.Conciliacoes.Execucao;

namespace Conciliador.Testes.Unidade.Conciliacoes;

/// <summary>As passadas do casamento (spec §4.5) e as bordas que nenhum critério da spec cobre.</summary>
public class CasamentoTests
{
    private static readonly Periodo DiaDez = new(new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 10));

    // ---- Quem entra ----

    [Fact]
    public void So_credito_e_debito_entram_e_pix_e_dinheiro_ficam_de_fora()
    {
        Venda[] vendas =
        [
            Venda("V-1", forma: FormaDePagamento.Pix, bandeira: null, valor: 10m),
            Venda("V-2", forma: FormaDePagamento.Dinheiro, bandeira: null, valor: 20m),
            Venda("V-3", forma: FormaDePagamento.Debito, valor: 30m),
        ];

        var resultado = Rodar(vendas, []);

        Assert.Equal(1, resultado.Resumo.Vendas.Quantidade);
        Assert.Equal(30m, resultado.Resumo.Vendas.Valor);
        Assert.Equal(["VendaSemPagamento;V-3;"], Resumida(resultado));
    }

    [Fact]
    public void Candidatas_vao_de_de_menos_1_a_ate_mais_1()
    {
        Venda[] vendas =
        [
            Venda("V-ontem2", Base.AddDays(-2)),
            Venda("V-ontem", Base.AddDays(-1), valor: 11m),
            Venda("V-amanha", Base.AddDays(1), valor: 12m),
            Venda("V-depois", Base.AddDays(2), valor: 13m),
            Venda("V-par", Base.AddDays(-1).AddHours(1), valor: 14m, nsu: 1),
        ];

        var resultado = Rodar(vendas, DiaDez, Parcelas(1, Base.AddDays(-1).AddHours(1), bruto: 14m));

        // As vendas das bordas entram como candidatas (o par se forma), mas só o dia 10 é reportado.
        Assert.Equal(new ParConciliado("V-par", 1, OrigemDoPar.PeloNsu), Assert.Single(resultado.Pares));
        Assert.Empty(resultado.Divergencias);
        Assert.Equal(0, resultado.Resumo.Vendas.Quantidade);
    }

    [Fact]
    public void Par_com_a_venda_em_de_menos_1_e_a_transacao_em_de_nao_aparece_mas_a_taxa_e_conferida()
    {
        var venda = Venda("V-1", new DateTime(2026, 11, 9, 23, 58, 0), nsu: 1, situacao: SituacaoDaVenda.Cancelada);
        var parcelas = Parcelas(1, new DateTime(2026, 11, 10, 0, 3, 0), ajuste: p => p with { Taxa = 5m });

        var resultado = Rodar([venda], DiaDez, parcelas);

        Assert.Single(resultado.Pares);
        // CanceladaECobrada seria da venda (dia 9, fora do período). A taxa é da transação (dia 10).
        var divergencia = Assert.Single(resultado.Divergencias);
        Assert.Equal(TipoDeDivergencia.TaxaDiferente, divergencia.Tipo);
        Assert.Equal(new DateOnly(2026, 11, 10), divergencia.Data);
        Assert.Equal("V-1", divergencia.IdVenda);
        Assert.Equal(0, resultado.Resumo.ParesPeloNsu);
        Assert.Equal(1, resultado.Resumo.Transacoes.Quantidade);
        Assert.Equal(0, resultado.Resumo.Vendas.Quantidade);
    }

    [Fact]
    public void Par_com_a_venda_em_de_e_a_transacao_em_de_menos_1_aparece_pela_venda_e_a_taxa_nao()
    {
        var venda = Venda("V-1", new DateTime(2026, 11, 10, 0, 1, 0), nsu: 1, situacao: SituacaoDaVenda.Cancelada);
        var parcelas = Parcelas(1, new DateTime(2026, 11, 9, 23, 59, 0), ajuste: p => p with { Taxa = 5m });

        var resultado = Rodar([venda], DiaDez, parcelas);

        var divergencia = Assert.Single(resultado.Divergencias);
        Assert.Equal(TipoDeDivergencia.CanceladaECobrada, divergencia.Tipo);
        Assert.Equal(new DateOnly(2026, 11, 10), divergencia.Data);
        Assert.Equal(1, resultado.Resumo.ParesPeloNsu);
    }

    [Fact]
    public void Venda_e_transacao_nas_bordas_sem_par_nao_sao_reportadas()
    {
        var resultado = Rodar(
            [Venda("V-1", Base.AddDays(1), valor: 11m)],
            DiaDez,
            Parcelas(2, Base.AddDays(-1), bruto: 22m));

        Assert.Empty(resultado.Divergencias);
    }

    // ---- Transação inconsistente ----

    [Fact]
    public void Transacao_inconsistente_vira_AConferir_e_nao_casa_nem_confere_a_taxa()
    {
        var inconsistente = Parcelas(7, bruto: 100m, total: 2, ajuste: p => p with { Taxa = 50m }).Take(1).ToArray();

        var resultado = Rodar([Venda("V-1", nsu: 7)], inconsistente);

        Assert.Empty(resultado.Pares);
        Assert.Equal(["AConferir;;7", "VendaSemPagamento;V-1;"], Resumida(resultado).Order());
        var aConferir = resultado.Divergencias.Single(d => d.Tipo == TipoDeDivergencia.AConferir);
        Assert.Equal(new DateOnly(2026, 11, 10), aConferir.Data);
        Assert.Equal(50m, aConferir.Valor);
        Assert.Equal("parcelas inconsistentes entre importações", Assert.IsType<DetalheAConferir>(aConferir.Detalhe).Motivo);
        Assert.Equal(1, resultado.Resumo.Transacoes.Quantidade);
        Assert.Equal(0, resultado.Resumo.TransacoesSemCondicao);
    }

    [Fact]
    public void Venda_com_o_nsu_de_uma_transacao_inconsistente_segue_para_a_segunda_passada()
    {
        var inconsistente = Parcelas(7, bruto: 100m, total: 2).Take(1).ToArray();
        var consistente = Parcelas(8, Base.AddSeconds(20), bruto: 100m, total: 1);

        var resultado = Rodar([Venda("V-1", nsu: 7)], inconsistente, consistente);

        Assert.Equal(new ParConciliado("V-1", 8, OrigemDoPar.PelosAtributos), Assert.Single(resultado.Pares));
        Assert.Equal(["AConferir;;7"], Resumida(resultado));
    }

    // ---- 1ª passada: o NSU ----

    [Fact]
    public async Task Nsu_com_e_sem_zeros_a_esquerda_e_o_mesmo()
    {
        const string vendasCsv = "id_venda;data_hora;valor;forma;bandeira;parcelas;nsu;situacao\nV-1;10/11/2026 12:00;100,00;credito;VISA;1;4512;concluida\n";
        const string recebiveisCsv = "nsu,autorizacao,data_hora_venda,bandeira,modalidade,parcela,total_parcelas,final_cartao,valor_bruto_centavos,taxa_centavos,valor_liquido_centavos,data_pagamento,situacao\n"
            + "004512,AUT004,2026-11-10T12:00:10,VISA,CREDITO,1,1,4242,10000,299,9701,2026-12-10,PAGA\n";

        var vendas = new List<Venda>();
        await foreach (var l in LeitorDeVendas.LerAsync(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(vendasCsv)), TestContext.Current.CancellationToken))
        {
            Assert.True(l.Erros.Count == 0, string.Join(" | ", l.Erros.Select(e => e.Mensagem)));
            vendas.Add(l.Registro!);
        }

        var parcelas = new List<Parcela>();
        await foreach (var l in LeitorDeRecebiveis.LerAsync(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(recebiveisCsv)), TestContext.Current.CancellationToken))
        {
            Assert.True(l.Erros.Count == 0, string.Join(" | ", l.Erros.Select(e => e.Mensagem)));
            parcelas.Add(l.Registro!);
        }

        var resultado = RodarTudo(vendas, parcelas);

        Assert.Equal(new ParConciliado("V-1", 4512, OrigemDoPar.PeloNsu), Assert.Single(resultado.Pares));
    }

    [Fact]
    public void Duas_vendas_com_o_mesmo_nsu_a_primeira_em_ordem_casa_e_a_outra_vai_para_a_segunda_passada()
    {
        // V-B é a primeira em ordem (horário mais cedo), apesar de vir depois na entrada.
        Venda[] vendas = [Venda("V-A", Base, nsu: 5), Venda("V-B", Base.AddMinutes(-1), nsu: 5)];

        var semOutraTransacao = Rodar(vendas, Parcelas(5, Base));
        Assert.Equal(new ParConciliado("V-B", 5, OrigemDoPar.PeloNsu), Assert.Single(semOutraTransacao.Pares));
        Assert.Equal(["VendaSemPagamento;V-A;"], Resumida(semOutraTransacao));

        var comOutra = Rodar(vendas, Parcelas(5, Base), Parcelas(6, Base.AddSeconds(30)));
        Assert.Equal(
            [new ParConciliado("V-B", 5, OrigemDoPar.PeloNsu), new ParConciliado("V-A", 6, OrigemDoPar.PelosAtributos)],
            comOutra.Pares);
        Assert.Empty(comOutra.Divergencias);
    }

    [Fact]
    public void Nsu_fora_das_candidatas_vai_para_a_segunda_passada()
    {
        var resultado = Rodar([Venda("V-1", nsu: 999)], Parcelas(1, Base.AddSeconds(25)));

        Assert.Equal(new ParConciliado("V-1", 1, OrigemDoPar.PelosAtributos), Assert.Single(resultado.Pares));
        Assert.Empty(resultado.Divergencias);
    }

    [Fact]
    public void Par_pelo_nsu_nao_exige_que_os_atributos_batam()
    {
        var resultado = Rodar([Venda("V-1", nsu: 1, valor: 120m)], Parcelas(1, bruto: 102m));

        Assert.Equal(OrigemDoPar.PeloNsu, Assert.Single(resultado.Pares).Origem);
        Assert.Equal(["DadosDiferentes;V-1;1"], Resumida(resultado));
    }

    // ---- 2ª passada: os atributos ----

    [Fact]
    public void Par_claro_casa_pelos_atributos_com_a_mais_proxima()
    {
        var resultado = Rodar(
            [Venda("V-1")],
            Parcelas(1, Base.AddMinutes(30)),
            Parcelas(2, Base.AddSeconds(25)));

        Assert.Equal(new ParConciliado("V-1", 2, OrigemDoPar.PelosAtributos), Assert.Single(resultado.Pares));
        // A outra, mais distante e dentro das 24 h, sobra sem venda.
        Assert.Equal(["PagamentoSemVenda;;1"], Resumida(resultado));
    }

    [Theory]
    [InlineData("valor")]
    [InlineData("bandeira")]
    [InlineData("forma")]
    [InlineData("parcelas")]
    public void Atributos_diferentes_da_chave_nao_casam(string campo)
    {
        var venda = Venda("V-1");
        var parcelas = campo switch
        {
            "valor" => Parcelas(1, bruto: 100.01m),
            "bandeira" => Parcelas(1, bandeira: Bandeira.Elo),
            "forma" => Parcelas(1, modalidade: Modalidade.Debito),
            _ => Parcelas(1, total: 2),
        };

        var resultado = Rodar([venda], parcelas);

        Assert.Empty(resultado.Pares);
        Assert.Equal(2, resultado.Divergencias.Count);
    }

    [Fact]
    public void Faixa_igual_com_parcelas_diferentes_nao_casa()
    {
        // 2x e 3x são a mesma faixa (2 a 6), mas a chave exige o mesmo número de parcelas.
        var resultado = Rodar([Venda("V-1", parcelas: 2)], Parcelas(1, total: 3));

        Assert.Empty(resultado.Pares);
    }

    [Fact]
    public void Limite_de_24_horas_e_inclusivo()
    {
        var noLimite = Rodar([Venda("V-1")], Parcelas(1, Base.AddHours(24)));
        var passou = Rodar([Venda("V-1")], Parcelas(1, Base.AddHours(24).AddSeconds(1)));
        var antes = Rodar([Venda("V-1")], Parcelas(1, Base.AddHours(-24)));
        var antesPassou = Rodar([Venda("V-1")], Parcelas(1, Base.AddHours(-24).AddSeconds(-1)));

        Assert.Single(noLimite.Pares);
        Assert.Empty(passou.Pares);
        Assert.Single(antes.Pares);
        Assert.Empty(antesPassou.Pares);
        Assert.Equal(["PagamentoSemVenda;;1", "VendaSemPagamento;V-1;"], Resumida(passou).Order());
    }

    [Fact]
    public void Venda_e_transacao_no_mesmo_segundo_casam()
    {
        var resultado = Rodar([Venda("V-1")], Parcelas(1, Base));

        Assert.Equal(OrigemDoPar.PelosAtributos, Assert.Single(resultado.Pares).Origem);
    }

    /// <summary>
    /// A venda tem a transação 1 (estornada) a 1 min e a transação 2 (paga) a 3 min (ou 3 min 1 s). Com 2 min
    /// exatos de diferença é empate: o grupo é misto (estorno diferente) e vira AConferir. Com 1 s a mais, a 1 é
    /// a mais próxima sem empate e casa.
    /// </summary>
    [Fact]
    public void Limite_de_2_minutos_e_inclusivo_no_empate()
    {
        var empate = Rodar([Venda("V-1")], Parcelas(1, Base.AddMinutes(1), estornada: true), Parcelas(2, Base.AddMinutes(3)));
        var semEmpate = Rodar([Venda("V-1")], Parcelas(1, Base.AddMinutes(1), estornada: true), Parcelas(2, Base.AddMinutes(3).AddSeconds(1), finalCartao: "1111"));

        Assert.Empty(empate.Pares);
        Assert.Equal(["AConferir;V-1;1 2"], Resumida(empate));
        Assert.Equal(new ParConciliado("V-1", 1, OrigemDoPar.PelosAtributos), Assert.Single(semEmpate.Pares));
        Assert.Equal(["PagamentoSemVenda;;2", "EstornoSemCancelamento;V-1;1"], Resumida(semEmpate));
    }

    [Fact]
    public void Candidatas_a_distancias_iguais_dos_dois_lados_empatam()
    {
        var resultado = Rodar(
            [Venda("V-1", situacao: SituacaoDaVenda.Cancelada)],
            Parcelas(1, Base.AddSeconds(-30), estornada: true),
            Parcelas(2, Base.AddSeconds(30)));

        Assert.Equal(["AConferir;V-1;1 2"], Resumida(resultado));
    }

    /// <summary>
    /// S1 (12:00) e S2 (12:10, cancelada); T1 (12:01) e T2 (12:05). Na rodada 1 só S1-T1 é par claro (T2 está a 5 min
    /// de S1 e de S2: empate). Na rodada 2, S2-T2 passa a ser claro. Sem as rodadas, o grupo seria misto (uma venda
    /// cancelada) e viraria AConferir.
    /// </summary>
    [Fact]
    public void Pares_claros_saem_em_rodadas()
    {
        Venda[] vendas = [Venda("S1", Base), Venda("S2", Base.AddMinutes(10), situacao: SituacaoDaVenda.Cancelada)];

        var resultado = Rodar(vendas, Parcelas(1, Base.AddMinutes(1)), Parcelas(2, Base.AddMinutes(5)));

        Assert.Equal(
            [new ParConciliado("S1", 1, OrigemDoPar.PelosAtributos), new ParConciliado("S2", 2, OrigemDoPar.PelosAtributos)],
            resultado.Pares);
        Assert.Equal(["CanceladaECobrada;S2;2"], Resumida(resultado));
    }

    [Fact]
    public void Grupo_homogeneo_casa_em_ordem_com_a_candidata_livre_mais_cedo()
    {
        Venda[] vendas = [Venda("V-B", Base), Venda("V-A", Base)];

        var resultado = Rodar(vendas, Parcelas(20, Base.AddSeconds(40)), Parcelas(10, Base.AddSeconds(5)));

        // V-A vem antes de V-B (mesmo horário, id em ordem ordinal) e leva a transação mais cedo.
        Assert.Equal(
            [new ParConciliado("V-A", 10, OrigemDoPar.PelosAtributos), new ParConciliado("V-B", 20, OrigemDoPar.PelosAtributos)],
            resultado.Pares);
        Assert.Empty(resultado.Divergencias);
    }

    [Fact]
    public void Grupo_homogeneo_com_mais_vendas_que_transacoes_deixa_sempre_a_mesma_venda_sem_pagamento()
    {
        Venda[] vendas = [Venda("V-1", Base), Venda("V-2", Base), Venda("V-3", Base)];
        Parcela[][] transacoes = [Parcelas(11, Base.AddSeconds(10)), Parcelas(12, Base.AddSeconds(20))];

        foreach (var ordemDasVendas in Permutacoes(vendas))
        {
            foreach (var ordemDasTransacoes in Permutacoes(transacoes))
            {
                var resultado = RodarTudo(ordemDasVendas, ordemDasTransacoes.SelectMany(t => t));

                Assert.Equal(
                    [new ParConciliado("V-1", 11, OrigemDoPar.PelosAtributos), new ParConciliado("V-2", 12, OrigemDoPar.PelosAtributos)],
                    resultado.Pares);
                Assert.Equal(["VendaSemPagamento;V-3;"], Resumida(resultado));
            }
        }
    }

    [Fact]
    public void Grupo_homogeneo_com_mais_transacoes_que_vendas_deixa_a_mais_tarde_sem_venda()
    {
        var resultado = Rodar([Venda("V-1", Base)], Parcelas(11, Base.AddSeconds(10)), Parcelas(12, Base.AddSeconds(20), finalCartao: "1111"));

        Assert.Equal(new ParConciliado("V-1", 11, OrigemDoPar.PelosAtributos), Assert.Single(resultado.Pares));
        Assert.Equal(["PagamentoSemVenda;;12"], Resumida(resultado));
    }

    [Fact]
    public void Grupo_misto_por_situacao_da_venda_vira_AConferir_com_as_candidatas_e_nada_casa()
    {
        Venda[] vendas = [Venda("V-A", Base), Venda("V-B", Base, situacao: SituacaoDaVenda.Cancelada)];

        var resultado = Rodar(vendas, Parcelas(20, Base.AddSeconds(40)), Parcelas(10, Base.AddSeconds(5)));

        Assert.Empty(resultado.Pares);
        Assert.Equal(["AConferir;V-A;10 20", "AConferir;V-B;10 20"], Resumida(resultado));
        Assert.All(resultado.Divergencias, d =>
        {
            Assert.Equal(100m, d.Valor);
            Assert.Equal(new DateOnly(2026, 11, 10), d.Data);
            Assert.False(string.IsNullOrWhiteSpace(Assert.IsType<DetalheAConferir>(d.Detalhe).Motivo));
        });
    }

    [Fact]
    public void Grupo_misto_por_estorno_da_transacao_vira_AConferir()
    {
        Venda[] vendas = [Venda("V-A", Base), Venda("V-B", Base)];

        var resultado = Rodar(vendas, Parcelas(10, Base.AddSeconds(5), estornada: true), Parcelas(20, Base.AddSeconds(40)));

        Assert.Empty(resultado.Pares);
        Assert.Equal(["AConferir;V-A;10 20", "AConferir;V-B;10 20"], Resumida(resultado));
    }

    private static IEnumerable<T[]> Permutacoes<T>(T[] itens)
    {
        if (itens.Length <= 1)
        {
            yield return itens;
            yield break;
        }

        for (var i = 0; i < itens.Length; i++)
        {
            var resto = itens.Where((_, j) => j != i).ToArray();
            foreach (var cauda in Permutacoes(resto))
            {
                yield return [itens[i], .. cauda];
            }
        }
    }
}
