using Conciliador.Dominio.Conciliacoes;
using Conciliador.Medicao.Execucao;
using Conciliador.Medicao.Gerador;
using Conciliador.Processamento.Conciliacoes;
using Conciliador.Processamento.Dados;
using Conciliador.Processamento.Fila;
using Conciliador.Processamento.Importacoes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Conciliador.Testes.Integracao.Medicao;

/// <summary>
/// A medição (plano do 1.6, tarefa 2), em escala pequena: 2.000 vendas e 3.000 parcelas. Cada teste usa um banco novo
/// (<c>CREATE DATABASE</c>) no container dos testes, porque o banco da coleção tem dados de novembro de outros testes.
/// </summary>
[Collection(ApiCollection.Nome)]
public sealed class MedicaoTests(FabricaDaApi fabrica)
{
    private static readonly OpcoesDoGerador CenarioB = new() { Vendas = 2000, Parcelas = 3000 };
    private static readonly OpcoesDoGerador CenarioA = new() { Vendas = 3200, Parcelas = 5000, Mes = new DateOnly(2026, 9, 1) };

    private static readonly SemaphoreSlim Trava = new(1, 1);
    private static MedicaoPequena? _medicao;

    private static CancellationToken Parada => TestContext.Current.CancellationToken;

    private sealed record MedicaoPequena(ResultadoDaRepeticao Resultado, Gabarito Gabarito);

    private async Task<string> CriarBancoNovoAsync()
    {
        var nome = "medicao_" + Guid.NewGuid().ToString("N");
        await using (var conexao = new NpgsqlConnection(fabrica.ConnectionString))
        {
            await conexao.OpenAsync(Parada);
            await using var comando = new NpgsqlCommand($"CREATE DATABASE {nome}", conexao);
            await comando.ExecuteNonQueryAsync(Parada);
        }

        return new NpgsqlConnectionStringBuilder(fabrica.ConnectionString) { Database = nome, Pooling = false }.ConnectionString;
    }

    /// <summary>A medição inteira roda uma vez só, e os testes que olham o resultado a dividem.</summary>
    private async Task<MedicaoPequena> MedicaoPequenaAsync()
    {
        await Trava.WaitAsync(Parada);
        try
        {
            if (_medicao is not null)
            {
                return _medicao;
            }

            using var pasta = new PastaTemporaria();
            GeradorDeArquivos.Gerar(CenarioA, pasta.Subpasta("a"));
            var geracaoB = GeradorDeArquivos.Gerar(CenarioB, pasta.Subpasta("b"));

            var resultado = await Medidor.MedirUmaVezAsync(
                await CriarBancoNovoAsync(), pasta.Subpasta("a"), pasta.Subpasta("b"), geracaoB.Gabarito, CenarioB.Mes, Parada);
            return _medicao = new MedicaoPequena(resultado, geracaoB.Gabarito);
        }
        finally
        {
            Trava.Release();
        }
    }

    [Fact]
    public async Task Medicao_pequena_confere_o_gabarito()
    {
        var medicao = await MedicaoPequenaAsync();
        var resultado = medicao.Resultado;

        Assert.True(
            resultado.Conferencia.Confere,
            $"A mais: {string.Join(" | ", resultado.Conferencia.AMais.Take(5))}. A menos: {string.Join(" | ", resultado.Conferencia.AMenos.Take(5))}. "
            + $"Resumo: {string.Join(" | ", resultado.Conferencia.DiferencasDoResumo)}");
        Assert.Equal(medicao.Gabarito.Linhas.Count, resultado.DivergenciasObtidas.Count);

        // Os quatro trabalhos, com os números que o relatório usa.
        Assert.Equal(
            [Medidor.TrabalhoA, Medidor.TrabalhoBVendas, Medidor.TrabalhoBRecebiveis, Medidor.TrabalhoBConciliacao],
            resultado.Trabalhos.Select(t => t.Nome));
        Assert.All(resultado.Trabalhos, t =>
        {
            Assert.True(t.TrabalhoMs > 0);
            Assert.True(t.PicoDoWorkingSetMb >= t.BaseDoWorkingSetMb);
            Assert.True(t.AlocadoMb > 0);
            Assert.Equal(3, t.Etapas.Count);
        });
        Assert.All(resultado.Trabalhos.Take(3), t => Assert.True(t.EnvioMs > 0));
        Assert.StartsWith("17.", resultado.VersaoDoPostgres, StringComparison.Ordinal);

        // Sem limites, só o gabarito reprova: aqui ele confere, e a saída é 0. O processo do xUnit não é o do Worker.
        Assert.Equal(0, Relatorio.CodigoDeSaida([resultado], Metas.SemLimites));
        var tabela = Relatorio.Markdown(new DadosDoRelatorio(
            Maquina.Detectar(resultado.VersaoDoPostgres), [resultado], Metas.Padrao, 5000, 2000, 3000, 42));
        Assert.Contains("confere,", tabela, StringComparison.Ordinal);
        Assert.Contains("leitura e COPY", tabela, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Log_traz_o_tempo_de_cada_etapa()
    {
        using var pasta = new PastaTemporaria();
        var geracao = GeradorDeArquivos.Gerar(CenarioB, pasta.Caminho);
        await using var ambiente = await AmbienteDeProcessamento.CriarAsync(await CriarBancoNovoAsync(), Parada);
        var fila = ambiente.Servicos.GetRequiredService<FilaDeTrabalhos>();

        await EnviarAsync(ambiente, TipoDeImportacao.Vendas, geracao.CaminhoDasVendas);
        await EnviarAsync(ambiente, TipoDeImportacao.Recebiveis, geracao.CaminhoDosRecebiveis);
        Assert.True(await fila.ProcessarProximoAsync(Parada));
        Assert.True(await fila.ProcessarProximoAsync(Parada));

        // Uma linha por importação, com os campos estruturados (e não só o texto).
        var importacoes = ambiente.Log.Registros.Where(r => r.Categoria.EndsWith(nameof(ImportadorDeArquivos), StringComparison.Ordinal)).ToList();
        Assert.Equal(2, importacoes.Count);
        Assert.All(importacoes, r =>
        {
            Assert.Equal(LogLevel.Information, r.Nivel);
            foreach (var campo in new[] { "ImportacaoId", "Linhas", "LeituraMs", "RegrasMs", "GravacaoMs" })
            {
                Assert.True(r.Numero(campo) >= 0, $"Faltou o campo {campo} em: {r.Mensagem}");
            }
        });
        Assert.Equal([2000L, 3000L], importacoes.Select(r => r.Numero("Linhas")!.Value));

        // A conciliação: a leitura do retrato, o casamento e a gravação.
        await using (var escopo = ambiente.Servicos.CreateAsyncScope())
        {
            await escopo.ServiceProvider.GetRequiredService<CriadorDeConciliacoes>()
                .CriarAsync(new Periodo(CenarioB.Mes, new DateOnly(2026, 11, 30)), Parada);
        }

        Assert.True(await fila.ProcessarProximoAsync(Parada));
        var conciliacao = Assert.Single(ambiente.Log.Registros, r => r.Categoria.EndsWith(nameof(ExecutorDeConciliacoes), StringComparison.Ordinal));
        Assert.Equal(LogLevel.Information, conciliacao.Nivel);
        foreach (var campo in new[] { "ConciliacaoId", "Vendas", "Parcelas", "Divergencias", "LeituraMs", "CasamentoMs", "GravacaoMs" })
        {
            Assert.True(conciliacao.Numero(campo) >= 0, $"Faltou o campo {campo} em: {conciliacao.Mensagem}");
        }

        Assert.Equal(geracao.Gabarito.Linhas.Count, conciliacao.Numero("Divergencias"));
    }

    [Fact]
    public async Task Gabarito_diferente_sai_com_erro()
    {
        var medicao = await MedicaoPequenaAsync();
        var linhaRetirada = medicao.Gabarito.Linhas.First(l => l.Tipo == TipoDeDivergencia.ForaDoPrazo);
        var semUma = medicao.Gabarito with { Linhas = [.. medicao.Gabarito.Linhas.Where(l => l != linhaRetirada)] };

        var comparacao = ComparadorDeGabarito.Comparar(semUma, medicao.Resultado.DivergenciasObtidas, medicao.Resultado.ResumoObtido);

        // A comparação aponta a linha que a conciliação trouxe e o gabarito não tem.
        Assert.False(comparacao.Confere);
        Assert.Equal([linhaRetirada.ComoTexto()], comparacao.AMais);
        Assert.Empty(comparacao.AMenos);

        var reprovada = medicao.Resultado with { Conferencia = comparacao };
        Assert.Equal(1, Relatorio.CodigoDeSaida([reprovada], Metas.SemLimites));
        var tabela = Relatorio.Markdown(new DadosDoRelatorio(
            Maquina.Detectar(reprovada.VersaoDoPostgres), [reprovada], Metas.SemLimites, 5000, 2000, 3000, 42));
        Assert.Contains("NÃO confere", tabela, StringComparison.Ordinal);
        Assert.Contains(linhaRetirada.ComoTexto(), tabela, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Meta_estourada_sai_com_codigo_1_mesmo_com_o_gabarito_certo()
    {
        var resultado = (await MedicaoPequenaAsync()).Resultado;

        // Uma meta de importação de 1 milissegundo e de memória de 1 MB não passa.
        var apertada = new Metas(TimeSpan.FromMilliseconds(1), 1, TimeSpan.FromMilliseconds(1));
        Assert.Equal(1, Relatorio.CodigoDeSaida([resultado], apertada));
    }

    private static async Task EnviarAsync(AmbienteDeProcessamento ambiente, TipoDeImportacao tipo, string caminho)
    {
        await using var escopo = ambiente.Servicos.CreateAsyncScope();
        await using var arquivo = File.OpenRead(caminho);
        var envio = await escopo.ServiceProvider.GetRequiredService<ReceptorDeImportacoes>()
            .ReceberAsync(tipo, Path.GetFileName(caminho), arquivo, Parada);
        Assert.Equal(DesfechoDoEnvio.Nova, envio.Desfecho);
    }
}
