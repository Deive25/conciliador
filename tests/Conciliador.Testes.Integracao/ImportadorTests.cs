using Conciliador.Processamento.Dados;
using Conciliador.Processamento.Fila;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Conciliador.Testes.Integracao;

[Collection(ApiCollection.Nome)]
public class ImportadorTests(FabricaDaApi fabrica)
{
    private static CancellationToken Parada => TestContext.Current.CancellationToken;

    private readonly AuxiliarDeFila _fila = new(fabrica);

    [Fact]
    public async Task Arquivo_valido_grava_as_linhas_e_conclui()
    {
        await fabrica.LimparAsync(Parada);
        var vendas = await _fila.EnviarAsync("vendas", Arquivos.Vendas(
            Arquivos.Venda("V-1"),
            Arquivos.Venda("V-2", "\"1.250,00\""),
            "V-3;03/11/2026 09:15;50,00;pix;;1;;concluida"));
        var recebiveis = await _fila.EnviarAsync("recebiveis", Arquivos.Recebiveis(
            Arquivos.Parcela(100, 1, 2, bruto: 20000),
            Arquivos.Parcela(100, 2, 2, bruto: 20000),
            Arquivos.Parcela(200, 1, 1, modalidade: "DEBITO")));

        Assert.True(await _fila.ProcessarAsync());
        Assert.True(await _fila.ProcessarAsync());

        var v = await _fila.ImportacaoAsync(vendas);
        Assert.Equal(SituacaoDoTrabalho.Concluido, v.Trabalho.Situacao);
        Assert.Equal(0, v.Trabalho.Tentativas);
        Assert.False(v.Falhou);
        Assert.Equal((3, 3, 0, 0), (v.Lidas, v.Novas, v.Atualizadas, v.SemMudanca));
        Assert.Equal(3, await _fila.ContarAsync("vendas"));
        Assert.Equal(1250.00m, await _fila.EscalarAsync<decimal>("SELECT valor FROM vendas WHERE id_venda = 'V-2'"));
        Assert.Equal("Visa", await _fila.EscalarAsync<string>("SELECT bandeira FROM vendas WHERE id_venda = 'V-1'"));
        Assert.True(await _fila.EscalarAsync<bool>("SELECT nsu IS NULL AND bandeira IS NULL FROM vendas WHERE id_venda = 'V-3'"));
        Assert.Equal(vendas, await _fila.EscalarAsync<long>("SELECT importacao_id FROM vendas WHERE id_venda = 'V-1'"));

        var r = await _fila.ImportacaoAsync(recebiveis);
        Assert.Equal(SituacaoDoTrabalho.Concluido, r.Trabalho.Situacao);
        Assert.Equal((3, 3, 0, 0), (r.Lidas, r.Novas, r.Atualizadas, r.SemMudanca));
        Assert.Equal(3, await _fila.ContarAsync("parcelas"));
        Assert.Equal(200.00m, await _fila.EscalarAsync<decimal>("SELECT valor_bruto FROM parcelas WHERE nsu = 100 AND parcela = 2"));
        Assert.Equal("Debito", await _fila.EscalarAsync<string>("SELECT modalidade FROM parcelas WHERE nsu = 200"));

        // O arquivo sai da pasta depois do COMMIT.
        Assert.Empty(fabrica.ArquivosNaPasta());
    }

    [Fact]
    public async Task Arquivo_com_erro_de_campo_nao_grava_nada_e_guarda_os_erros()
    {
        await fabrica.LimparAsync(Parada);
        // A linha 4 repete o id da linha 2, mas a regra de conjunto não roda enquanto houver erro de linha.
        var id = await _fila.EnviarAsync("vendas", Arquivos.Vendas(
            Arquivos.Venda("V-1"),
            Arquivos.Venda("V-2", "abc"),
            Arquivos.Venda("V-1")));

        Assert.True(await _fila.ProcessarAsync());

        var importacao = await _fila.ImportacaoAsync(id);
        Assert.Equal(SituacaoDoTrabalho.Falhou, importacao.Trabalho.Situacao);
        Assert.Equal(0, importacao.Trabalho.Tentativas);
        Assert.True(importacao.Falhou);
        Assert.Null(importacao.Lidas);
        Assert.Equal(1, importacao.TotalErros);
        var erro = Assert.Single(importacao.Erros);
        Assert.Equal((3, "valor"), (erro.Linha, erro.Coluna));
        Assert.Equal(0, await _fila.ContarAsync("vendas"));
        Assert.Empty(fabrica.ArquivosNaPasta());
    }

    public static TheoryData<string, string, string, int, string, string> CasosDeConjunto() => new()
    {
        {
            "id_venda repetido", "vendas",
            Arquivos.Vendas(Arquivos.Venda("V-1"), Arquivos.Venda("V-2"), Arquivos.Venda("V-1")),
            4, "id_venda", "na linha 2"
        },
        {
            "(nsu, parcela) repetido", "recebiveis",
            Arquivos.Recebiveis(Arquivos.Parcela(100, 1, 2), Arquivos.Parcela(100, 2, 2), Arquivos.Parcela(100, 1, 2)),
            4, "parcela", "na linha 2"
        },
        {
            "NSU sem todas as parcelas", "recebiveis",
            Arquivos.Recebiveis(Arquivos.Parcela(100, 1, 3), Arquivos.Parcela(100, 3, 3)),
            2, "parcela", "faltam: 2"
        },
        {
            "autorizacao discorda", "recebiveis",
            Arquivos.Recebiveis(Arquivos.Parcela(100, 1, 2), Arquivos.Parcela(100, 2, 2, autorizacao: "AUT999")),
            3, "autorizacao", "linha 2"
        },
        {
            "data_hora_venda discorda", "recebiveis",
            Arquivos.Recebiveis(Arquivos.Parcela(100, 1, 2), Arquivos.Parcela(100, 2, 2, dataHora: "2026-11-04T10:00:00")),
            3, "data_hora_venda", "2026-11-03T09:15:42"
        },
        {
            "bandeira discorda", "recebiveis",
            Arquivos.Recebiveis(Arquivos.Parcela(100, 1, 2), Arquivos.Parcela(100, 2, 2, bandeira: "ELO")),
            3, "bandeira", "linha 2"
        },
        {
            "modalidade discorda", "recebiveis",
            Arquivos.Recebiveis(Arquivos.Parcela(100, 1, 1, modalidade: "DEBITO"), Arquivos.Parcela(100, 2, 2)),
            3, "modalidade", "linha 2"
        },
        {
            "total_parcelas discorda", "recebiveis",
            Arquivos.Recebiveis(Arquivos.Parcela(100, 1, 2), Arquivos.Parcela(100, 2, 3)),
            3, "total_parcelas", "linha 2"
        },
        {
            "final_cartao discorda", "recebiveis",
            Arquivos.Recebiveis(Arquivos.Parcela(100, 1, 2), Arquivos.Parcela(100, 2, 2, final: "1111")),
            3, "final_cartao", "linha 2"
        },
    };

    [Theory]
    [MemberData(nameof(CasosDeConjunto))]
    public async Task Regra_de_conjunto_recusa_o_arquivo(
        string caso, string tipo, string conteudo, int linha, string coluna, string trechoDaMensagem)
    {
        Assert.NotEmpty(caso);
        await fabrica.LimparAsync(Parada);
        var id = await _fila.EnviarAsync(tipo, conteudo);

        Assert.True(await _fila.ProcessarAsync());

        var importacao = await _fila.ImportacaoAsync(id);
        Assert.Equal(SituacaoDoTrabalho.Falhou, importacao.Trabalho.Situacao);
        Assert.Equal(0, importacao.Trabalho.Tentativas);
        Assert.True(importacao.Falhou);
        Assert.True(importacao.TotalErros >= 1);
        var erro = Assert.Single(importacao.Erros, e => e.Linha == linha && e.Coluna == coluna);
        Assert.Contains(trechoDaMensagem, erro.Mensagem);
        Assert.Equal(0, await _fila.ContarAsync("vendas"));
        Assert.Equal(0, await _fila.ContarAsync("parcelas"));
    }

    [Theory]
    [InlineData("vendas", "ao menos uma venda")]
    [InlineData("recebiveis", "ao menos uma parcela")]
    public async Task Arquivo_so_com_cabecalho_falha(string tipo, string trecho)
    {
        await fabrica.LimparAsync(Parada);
        var id = await _fila.EnviarAsync(tipo, tipo == "vendas" ? Arquivos.Vendas() : Arquivos.Recebiveis());

        Assert.True(await _fila.ProcessarAsync());

        var importacao = await _fila.ImportacaoAsync(id);
        Assert.Equal(SituacaoDoTrabalho.Falhou, importacao.Trabalho.Situacao);
        Assert.True(importacao.Falhou);
        Assert.Equal(1, importacao.TotalErros);
        var erro = Assert.Single(importacao.Erros);
        Assert.Equal(1, erro.Linha);
        Assert.Null(erro.Coluna);
        Assert.Contains(trecho, erro.Mensagem);
    }

    [Fact]
    public async Task Guarda_os_100_primeiros_erros_e_o_total()
    {
        await fabrica.LimparAsync(Parada);
        var linhas = Enumerable.Range(1, 250).Select(i => Arquivos.Venda($"V-{i}", "abc")).ToArray();
        var id = await _fila.EnviarAsync("vendas", Arquivos.Vendas(linhas));

        Assert.True(await _fila.ProcessarAsync());

        var importacao = await _fila.ImportacaoAsync(id);
        Assert.Equal(250, importacao.TotalErros);
        Assert.Equal(100, importacao.Erros.Count);
        Assert.Equal(Enumerable.Range(2, 100), importacao.Erros.Select(e => e.Linha));
        Assert.All(importacao.Erros, e => Assert.Equal("valor", e.Coluna));
        Assert.Equal(0, await _fila.ContarAsync("vendas"));
    }

    // Os arquivos A, B e C: o C tem os mesmos dados do A, mas bytes diferentes (uma linha em branco a mais),
    // senão o hash devolveria a importação A.
    private static string Arquivo(string tipo, string valor, bool linhaEmBranco = false) =>
        (tipo == "vendas"
            ? Arquivos.Vendas(Arquivos.Venda("V-1", valor))
            : Arquivos.Recebiveis(Arquivos.Parcela(100, 1, 1, bruto: long.Parse(valor)))) + (linhaEmBranco ? "\n" : "");

    private static string ValorA(string tipo) => tipo == "vendas" ? "100,00" : "10000";

    private static string ValorB(string tipo) => tipo == "vendas" ? "200,00" : "20000";

    [Theory]
    [InlineData("vendas", "AB")]
    [InlineData("vendas", "BA")]
    [InlineData("vendas", "ACB")]
    [InlineData("recebiveis", "BA")]
    [InlineData("recebiveis", "ACB")]
    public async Task Mais_nova_vence_em_qualquer_ordem(string tipo, string ordemDeProcessamento)
    {
        await fabrica.LimparAsync(Parada);
        var a = await _fila.EnviarAsync(tipo, Arquivo(tipo, ValorA(tipo)));
        var b = await _fila.EnviarAsync(tipo, Arquivo(tipo, ValorB(tipo)));
        var c = ordemDeProcessamento == "ACB" ? await _fila.EnviarAsync(tipo, Arquivo(tipo, ValorA(tipo), linhaEmBranco: true)) : 0;

        switch (ordemDeProcessamento)
        {
            case "AB":
                Assert.True(await _fila.ProcessarAsync());
                Assert.True(await _fila.ProcessarAsync());
                break;
            case "BA":
                // O A fica travado por outro "processador": o B é o primeiro a ser processado.
                await using (await _fila.TravarAsync(a))
                {
                    Assert.True(await _fila.ProcessarAsync());
                    Assert.Equal(SituacaoDoTrabalho.Pendente, (await _fila.ImportacaoAsync(a)).Trabalho.Situacao);
                }

                Assert.True(await _fila.ProcessarAsync());
                break;
            default:
                // A, C e só então B: o B fica travado até o fim.
                await using (await _fila.TravarAsync(b))
                {
                    Assert.True(await _fila.ProcessarAsync());
                    Assert.True(await _fila.ProcessarAsync());
                }

                Assert.True(await _fila.ProcessarAsync());
                break;
        }

        Assert.False(await _fila.ProcessarAsync());

        // A mais nova (maior id) vence: o B em "AB" e "BA"; o C, que repete os dados do A, em "ACB".
        var (reaisEsperados, donoEsperado) = ordemDeProcessamento == "ACB" ? (100m, c) : (200m, b);
        var (reais, dono) = tipo == "vendas"
            ? (await _fila.EscalarAsync<decimal>("SELECT valor FROM vendas WHERE id_venda = 'V-1'"),
               await _fila.EscalarAsync<long>("SELECT importacao_id FROM vendas WHERE id_venda = 'V-1'"))
            : (await _fila.EscalarAsync<decimal>("SELECT valor_bruto FROM parcelas WHERE nsu = 100 AND parcela = 1"),
               await _fila.EscalarAsync<long>("SELECT importacao_id FROM parcelas WHERE nsu = 100 AND parcela = 1"));
        Assert.Equal(reaisEsperados, reais);
        Assert.Equal(donoEsperado, dono);
        foreach (var id in new[] { a, b, c }.Where(id => id != 0))
        {
            Assert.Equal(SituacaoDoTrabalho.Concluido, (await _fila.ImportacaoAsync(id)).Trabalho.Situacao);
        }
    }

    [Fact]
    public async Task Contagens_de_novas_atualizadas_e_sem_mudanca()
    {
        await fabrica.LimparAsync(Parada);

        // A: tudo novo.
        var a = await _fila.EnviarAsync("vendas", Arquivos.Vendas(
            Arquivos.Venda("V-1", "10,00"), Arquivos.Venda("V-2", "20,00"), Arquivos.Venda("V-3", "30,00")));
        // B: o V-2 igual ao do A, o V-3 com outro valor e o V-4 novo.
        var b = await _fila.EnviarAsync("vendas", Arquivos.Vendas(
            Arquivos.Venda("V-2", "20,00"), Arquivos.Venda("V-3", "33,00"), Arquivos.Venda("V-4", "40,00")));
        Assert.True(await _fila.ProcessarAsync());
        Assert.True(await _fila.ProcessarAsync());

        var ia = await _fila.ImportacaoAsync(a);
        var ib = await _fila.ImportacaoAsync(b);
        Assert.Equal((3, 3, 0, 0), (ia.Lidas, ia.Novas, ia.Atualizadas, ia.SemMudanca));
        Assert.Equal((3, 1, 1, 1), (ib.Lidas, ib.Novas, ib.Atualizadas, ib.SemMudanca));
        // O V-2 igual também passou a ser do B: a mais nova é a dona, mesmo sem mudar nada.
        Assert.Equal(b, await _fila.EscalarAsync<long>("SELECT importacao_id FROM vendas WHERE id_venda = 'V-2'"));

        // E e F mexem no V-1, e o F chega depois do E, mas é processado antes: o arquivo mais antigo é ignorado.
        var e = await _fila.EnviarAsync("vendas", Arquivos.Vendas(Arquivos.Venda("V-1", "11,00"), Arquivos.Venda("V-5", "50,00")));
        var f = await _fila.EnviarAsync("vendas", Arquivos.Vendas(Arquivos.Venda("V-1", "12,00")));
        await using (await _fila.TravarAsync(e))
        {
            Assert.True(await _fila.ProcessarAsync());
        }

        Assert.True(await _fila.ProcessarAsync());

        var @if = await _fila.ImportacaoAsync(f);
        var ie = await _fila.ImportacaoAsync(e);
        Assert.Equal((1, 0, 1, 0), (@if.Lidas, @if.Novas, @if.Atualizadas, @if.SemMudanca));
        Assert.Equal((2, 1, 0, 1), (ie.Lidas, ie.Novas, ie.Atualizadas, ie.SemMudanca));
        Assert.Equal(12.00m, await _fila.EscalarAsync<decimal>("SELECT valor FROM vendas WHERE id_venda = 'V-1'"));
        Assert.Equal(f, await _fila.EscalarAsync<long>("SELECT importacao_id FROM vendas WHERE id_venda = 'V-1'"));
        Assert.Equal(5, await _fila.ContarAsync("vendas"));
    }

    [Fact]
    public async Task Estouro_do_tempo_limite_do_comando_falha_com_mensagem_clara_e_nao_grava_nada()
    {
        await fabrica.LimparAsync(Parada);
        var id = await _fila.EnviarAsync("vendas", Arquivos.Vendas(Arquivos.Venda("V-1")));

        // O tempo limite é 1 s e o INSERT final espera 4 s: estoura sem precisar de um arquivo grande.
        // A fábrica derivada só vale neste teste; a compartilhada segue com o padrão.
        await using var curta = fabrica.WithWebHostBuilder(
            construtor => construtor.UseSetting("Importacao:TempoLimiteDoComando", "00:00:01"));
        var fila = curta.Services.GetRequiredService<FilaDeTrabalhos>();

        await using (await GatilhoDeTeste.CriarAsync(
            fabrica.ConnectionString, "vendas", "INSERT", "PERFORM pg_sleep(4);", quando: null, Parada))
        {
            Assert.True(await fila.ProcessarProximoAsync(Parada));
        }

        var importacao = await _fila.ImportacaoAsync(id);
        Assert.Equal(SituacaoDoTrabalho.Pendente, importacao.Trabalho.Situacao);
        Assert.Equal(1, importacao.Trabalho.Tentativas);
        Assert.Equal(
            "A importação passou do tempo limite de 1 s por comando (Importacao:TempoLimiteDoComando).",
            importacao.Trabalho.Erro);
        Assert.Equal(0, await _fila.ContarAsync("vendas"));
        Assert.Single(fabrica.ArquivosNaPasta());
    }

    /// <summary>
    /// Duas importações do mesmo tipo, com uma chave em comum, processadas ao mesmo tempo. Um gatilho de teste segura por 1,5 s
    /// o <c>INSERT</c> da chave comum, para as duas gravações se sobreporem de verdade. Sem a trava consultiva, as duas veem a chave
    /// como nova, a segunda estoura a unicidade e o trabalho ganha uma tentativa; com a trava, a segunda espera, vê a chave
    /// gravada e a atualiza.
    /// </summary>
    [Theory]
    [InlineData("vendas")]
    [InlineData("recebiveis")]
    public async Task Duas_importacoes_em_paralelo_com_chave_em_comum_concluem_sem_tentativa_e_a_mais_nova_vence(string tipo)
    {
        await fabrica.LimparAsync(Parada);
        var a = await _fila.EnviarAsync(tipo, tipo == "vendas"
            ? Arquivos.Vendas(Arquivos.Venda("V-1", "10,00"), Arquivos.Venda("V-2", "20,00"))
            : Arquivos.Recebiveis(Arquivos.Parcela(100, 1, 1, bruto: 1000), Arquivos.Parcela(101, 1, 1, bruto: 2000)));
        var b = await _fila.EnviarAsync(tipo, tipo == "vendas"
            ? Arquivos.Vendas(Arquivos.Venda("V-1", "11,00"), Arquivos.Venda("V-3", "30,00"))
            : Arquivos.Recebiveis(Arquivos.Parcela(100, 1, 1, bruto: 1100), Arquivos.Parcela(102, 1, 1, bruto: 3000)));

        var (tabela, condicao) = tipo == "vendas" ? ("vendas", "NEW.id_venda = 'V-1'") : ("parcelas", "NEW.nsu = 100");
        await using (await GatilhoDeTeste.CriarAsync(
            fabrica.ConnectionString, tabela, "INSERT", "PERFORM pg_sleep(1.5);", condicao, Parada))
        {
            var processamentos = await Task.WhenAll(
                Task.Run(() => _fila.ProcessarAsync(), Parada),
                Task.Run(() => _fila.ProcessarAsync(), Parada));
            Assert.All(processamentos, Assert.True);
        }

        foreach (var id in new[] { a, b })
        {
            var importacao = await _fila.ImportacaoAsync(id);
            Assert.Equal(SituacaoDoTrabalho.Concluido, importacao.Trabalho.Situacao);
            Assert.Equal(0, importacao.Trabalho.Tentativas);
        }

        Assert.Equal(3, await _fila.ContarAsync(tabela));
        var (valor, dono) = tipo == "vendas"
            ? (await _fila.EscalarAsync<decimal>("SELECT valor FROM vendas WHERE id_venda = 'V-1'"),
               await _fila.EscalarAsync<long>("SELECT importacao_id FROM vendas WHERE id_venda = 'V-1'"))
            : (await _fila.EscalarAsync<decimal>("SELECT valor_bruto FROM parcelas WHERE nsu = 100 AND parcela = 1"),
               await _fila.EscalarAsync<long>("SELECT importacao_id FROM parcelas WHERE nsu = 100 AND parcela = 1"));
        Assert.Equal(11.00m, valor);
        Assert.Equal(b, dono);
    }
}
