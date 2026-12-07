using Conciliador.Processamento.Dados;

namespace Conciliador.Testes.Integracao;

[Collection(ApiCollection.Nome)]
public class FilaTests(FabricaDaApi fabrica)
{
    private static CancellationToken Parada => TestContext.Current.CancellationToken;

    private readonly AuxiliarDeFila _fila = new(fabrica);

    private async Task<long> EnviarVendaAsync(string id) =>
        await _fila.EnviarAsync("vendas", Arquivos.Vendas(Arquivos.Venda(id)));

    [Fact]
    public async Task Sem_trabalho_devolve_false()
    {
        await fabrica.LimparAsync(Parada);

        Assert.False(await _fila.ProcessarAsync());
    }

    [Fact]
    public async Task Trabalho_travado_e_pulado()
    {
        await fabrica.LimparAsync(Parada);
        var primeira = await EnviarVendaAsync("V-1");
        var segunda = await EnviarVendaAsync("V-2");

        // Se o processador esperasse a trava, estas chamadas só voltariam com o token cancelado.
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(Parada);
        limite.CancelAfter(TimeSpan.FromSeconds(10));

        await using (await _fila.TravarAsync(primeira))
        {
            Assert.True(await _fila.Fila.ProcessarProximoAsync(limite.Token));
            Assert.Equal(SituacaoDoTrabalho.Concluido, (await _fila.ImportacaoAsync(segunda)).Trabalho.Situacao);

            // Só sobrou o trabalho travado: volta sem trabalho, e sem esperar.
            Assert.False(await _fila.Fila.ProcessarProximoAsync(limite.Token));
            Assert.Equal(SituacaoDoTrabalho.Pendente, (await _fila.ImportacaoAsync(primeira)).Trabalho.Situacao);
        }

        Assert.True(await _fila.Fila.ProcessarProximoAsync(limite.Token));
        Assert.Equal(SituacaoDoTrabalho.Concluido, (await _fila.ImportacaoAsync(primeira)).Trabalho.Situacao);
    }

    [Fact]
    public async Task Varios_processadores_em_paralelo_processam_cada_trabalho_uma_vez()
    {
        await fabrica.LimparAsync(Parada);
        var ids = new List<long>();
        for (var i = 1; i <= 10; i++)
        {
            ids.Add(await EnviarVendaAsync($"V-{i}"));
        }

        // Um trigger de teste anota cada UPDATE de importação: processar duas vezes a mesma deixaria duas anotações.
        await _fila.EscalarAsync<object?>(
            """
            CREATE TABLE anotacoes_teste (importacao_id bigint NOT NULL);
            CREATE FUNCTION anota_teste() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN INSERT INTO anotacoes_teste VALUES (NEW.id); RETURN NEW; END $$;
            CREATE TRIGGER anota_teste BEFORE UPDATE ON importacoes FOR EACH ROW EXECUTE FUNCTION anota_teste();
            SELECT NULL::int
            """);
        try
        {
            var laços = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
            {
                var processados = 0;
                while (await _fila.ProcessarAsync())
                {
                    processados++;
                }

                return processados;
            }, Parada)).ToArray();
            var total = (await Task.WhenAll(laços)).Sum();

            Assert.Equal(10, total);
            foreach (var id in ids)
            {
                var importacao = await _fila.ImportacaoAsync(id);
                Assert.Equal(SituacaoDoTrabalho.Concluido, importacao.Trabalho.Situacao);
                Assert.Equal(0, importacao.Trabalho.Tentativas);
                Assert.Equal(1, await _fila.EscalarAsync<long>($"SELECT count(*) FROM anotacoes_teste WHERE importacao_id = {id}"));
            }

            Assert.Equal(10, await _fila.ContarAsync("vendas"));
        }
        finally
        {
            await _fila.EscalarAsync<object?>(
                "DROP TRIGGER anota_teste ON importacoes; DROP FUNCTION anota_teste(); DROP TABLE anotacoes_teste; SELECT NULL::int");
        }
    }

    [Fact]
    public async Task Falha_no_meio_nao_grava_nada_e_tenta_de_novo()
    {
        await fabrica.LimparAsync(Parada);
        var vendas = await _fila.EnviarAsync("vendas", Arquivos.Vendas(Arquivos.Venda("V-1"), Arquivos.Venda("V-2")));
        var recebiveis = await _fila.EnviarAsync("recebiveis", Arquivos.Recebiveis(Arquivos.Parcela(100, 1, 1)));

        // Falha uma vez só: a 1ª chamada falha no último passo (o UPDATE da importação), depois de gravar as linhas.
        await using (await FalhaForcada.CriarAsync(fabrica.ConnectionString, falhasAntesDeFuncionar: 1, Parada))
        {
            Assert.True(await _fila.ProcessarAsync());

            var depoisDaFalha = await _fila.ImportacaoAsync(vendas);
            Assert.Equal(SituacaoDoTrabalho.Pendente, depoisDaFalha.Trabalho.Situacao);
            Assert.Equal(1, depoisDaFalha.Trabalho.Tentativas);
            Assert.Contains("falha forçada pelo teste", depoisDaFalha.Trabalho.Erro);
            Assert.False(depoisDaFalha.Falhou);
            Assert.Null(depoisDaFalha.Lidas);
            Assert.Equal(0, await _fila.ContarAsync("vendas"));
            Assert.Equal(0, await _fila.ContarAsync("parcelas"));
            Assert.Equal(2, fabrica.ArquivosNaPasta().Length);

            // Na 2ª chamada o mesmo trabalho (o mais antigo) é pego de novo e conclui.
            Assert.True(await _fila.ProcessarAsync());
        }

        var concluida = await _fila.ImportacaoAsync(vendas);
        Assert.Equal(SituacaoDoTrabalho.Concluido, concluida.Trabalho.Situacao);
        Assert.Equal(1, concluida.Trabalho.Tentativas);
        Assert.Equal(2, concluida.Lidas);
        Assert.Equal(2, await _fila.ContarAsync("vendas"));
        Assert.Single(fabrica.ArquivosNaPasta());

        Assert.True(await _fila.ProcessarAsync());
        Assert.Equal(SituacaoDoTrabalho.Concluido, (await _fila.ImportacaoAsync(recebiveis)).Trabalho.Situacao);
    }

    [Fact]
    public async Task Tres_falhas_marcam_falhou_e_liberam_o_reenvio()
    {
        await fabrica.LimparAsync(Parada);
        var conteudo = Arquivos.Vendas(Arquivos.Venda("V-1"));
        var id = await _fila.EnviarAsync("vendas", conteudo);

        await using (await FalhaForcada.CriarAsync(fabrica.ConnectionString, falhasAntesDeFuncionar: 1_000_000, Parada))
        {
            for (var tentativa = 1; tentativa <= 3; tentativa++)
            {
                Assert.True(await _fila.ProcessarAsync());
                var meio = await _fila.ImportacaoAsync(id);
                Assert.Equal(tentativa, meio.Trabalho.Tentativas);
                Assert.Equal(tentativa == 3 ? SituacaoDoTrabalho.Falhou : SituacaoDoTrabalho.Pendente, meio.Trabalho.Situacao);
            }

            Assert.False(await _fila.ProcessarAsync());
        }

        var importacao = await _fila.ImportacaoAsync(id);
        Assert.Equal(SituacaoDoTrabalho.Falhou, importacao.Trabalho.Situacao);
        Assert.Equal(3, importacao.Trabalho.Tentativas);
        Assert.Contains("falha forçada pelo teste", importacao.Trabalho.Erro);
        Assert.True(importacao.Falhou);
        Assert.Equal(0, await _fila.ContarAsync("vendas"));
        Assert.Empty(fabrica.ArquivosNaPasta());

        // A importação que falhou não bloqueia o reenvio do mesmo arquivo.
        var novoId = await _fila.EnviarAsync("vendas", conteudo);
        Assert.NotEqual(id, novoId);
    }

    [Fact]
    public async Task Arquivo_apagado_da_pasta_falha_com_mensagem_clara_depois_de_3_tentativas()
    {
        await fabrica.LimparAsync(Parada);
        var id = await _fila.EnviarAsync("vendas", Arquivos.Vendas(Arquivos.Venda("V-1")));
        var nome = (await _fila.ImportacaoAsync(id)).Arquivo;
        File.Delete(Path.Combine(fabrica.PastaDeEntrada, nome));

        for (var i = 0; i < 3; i++)
        {
            Assert.True(await _fila.ProcessarAsync());
        }

        Assert.False(await _fila.ProcessarAsync());
        var importacao = await _fila.ImportacaoAsync(id);
        Assert.Equal(SituacaoDoTrabalho.Falhou, importacao.Trabalho.Situacao);
        Assert.Equal(3, importacao.Trabalho.Tentativas);
        Assert.Equal($"O arquivo {nome} não está na pasta de entrada.", importacao.Trabalho.Erro);
        Assert.True(importacao.Falhou);
    }

    [Fact]
    public async Task Queda_da_conexao_no_meio_nao_gasta_tentativa_e_mostra_o_motivo()
    {
        await fabrica.LimparAsync(Parada);
        var id = await _fila.EnviarAsync("vendas", Arquivos.Vendas(Arquivos.Venda("V-1")));

        // O trigger do UPDATE final da importação derruba a própria conexão do processador (o sleep dá tempo de o aviso chegar).
        await using (await GatilhoDeTeste.CriarAsync(
            fabrica.ConnectionString, "importacoes", "UPDATE",
            "PERFORM pg_terminate_backend(pg_backend_pid()); PERFORM pg_sleep(5);", quando: "NOT NEW.falhou", Parada))
        {
            var erro = await Assert.ThrowsAnyAsync<Exception>(() => _fila.ProcessarAsync());

            var motivo = erro.GetBaseException().Message;
            Assert.True(
                motivo.Contains("57P01") || motivo.Contains("terminating connection"),
                $"Era esperado o motivo da queda, mas veio: {motivo}");
            Assert.DoesNotContain("already completed", motivo);
        }

        var depois = await _fila.ImportacaoAsync(id);
        Assert.Equal(SituacaoDoTrabalho.Pendente, depois.Trabalho.Situacao);
        Assert.Equal(0, depois.Trabalho.Tentativas);
        Assert.Null(depois.Trabalho.Erro);
        Assert.Equal(0, await _fila.ContarAsync("vendas"));
        Assert.Single(fabrica.ArquivosNaPasta());

        // Sem o trigger, o mesmo trabalho conclui.
        Assert.True(await _fila.ProcessarAsync());
        Assert.Equal(SituacaoDoTrabalho.Concluido, (await _fila.ImportacaoAsync(id)).Trabalho.Situacao);
    }
}
