using System.Diagnostics;
using System.Globalization;
using Conciliador.Medicao.Gerador;
using Testcontainers.PostgreSql;

namespace Conciliador.Medicao.Execucao;

public sealed record OpcoesDaMedicao
{
    /// <summary>As vendas do cenário A por parcela: o arquivo de vendas dele é gerado junto, mas não é importado.</summary>
    private const double VendasPorParcelaDoA = 0.64;

    public int ParcelasDoCenarioA { get; init; } = 1_000_000;

    public int VendasDoCenarioB { get; init; } = 100_000;

    public int ParcelasDoCenarioB { get; init; } = 150_000;

    public int Semente { get; init; } = 42;

    public int Repeticoes { get; init; } = 3;

    public DateOnly MesDoCenarioA { get; init; } = new(2026, 9, 1);

    public DateOnly MesDoCenarioB { get; init; } = new(2026, 11, 1);

    public int VendasDoCenarioA => (int)Math.Round(ParcelasDoCenarioA * VendasPorParcelaDoA);
}

/// <summary>
/// O comando <c>medir</c>: gera os arquivos uma vez (num processo à parte, para a memória da geração não entrar na linha de
/// base), sobe um PostgreSQL novo por repetição, mede e imprime a tabela. Apaga tudo no fim.
/// </summary>
public static class ExecutorDaMedicao
{
    public static async Task<int> ExecutarAsync(OpcoesDaMedicao opcoes, Metas metas, TextWriter saida, TextWriter erros, CancellationToken parada)
    {
        var pasta = Path.Combine(Path.GetTempPath(), "conciliador-medicao-arquivos", Guid.NewGuid().ToString("N"));
        try
        {
            var pastaA = Path.Combine(pasta, "a");
            var pastaB = Path.Combine(pasta, "b");

            await erros.WriteLineAsync($"Gerando os arquivos em {pasta} (uma vez só)...");
            await GerarEmOutroProcessoAsync(pastaA, opcoes.VendasDoCenarioA, opcoes.ParcelasDoCenarioA, opcoes.Semente, opcoes.MesDoCenarioA, parada);
            await GerarEmOutroProcessoAsync(pastaB, opcoes.VendasDoCenarioB, opcoes.ParcelasDoCenarioB, opcoes.Semente, opcoes.MesDoCenarioB, parada);
            var gabarito = Gabarito.LerDaPasta(pastaB);

            var repeticoes = new List<ResultadoDaRepeticao>();
            for (var i = 1; i <= opcoes.Repeticoes; i++)
            {
                await erros.WriteLineAsync($"Repetição {i} de {opcoes.Repeticoes}: subindo um PostgreSQL novo...");
                await using var banco = new PostgreSqlBuilder("postgres:17-alpine").Build();
                await banco.StartAsync(parada);
                var resultado = await Medidor.MedirUmaVezAsync(
                    banco.GetConnectionString(), pastaA, pastaB, gabarito, opcoes.MesDoCenarioB, parada);
                repeticoes.Add(resultado);
                await erros.WriteLineAsync($"Repetição {i}: {string.Join("; ", resultado.Trabalhos.Select(t => $"{t.Nome} em {t.TrabalhoMs / 1000:F1} s"))}.");
            }

            var dados = new DadosDoRelatorio(
                Maquina.Detectar(repeticoes[0].VersaoDoPostgres),
                repeticoes,
                metas,
                opcoes.ParcelasDoCenarioA,
                opcoes.VendasDoCenarioB,
                opcoes.ParcelasDoCenarioB,
                opcoes.Semente);
            await saida.WriteAsync(Relatorio.Markdown(dados));
            await erros.WriteLineAsync("Linhas de log com o tempo por etapa (última repetição):");
            foreach (var trabalho in repeticoes[^1].Trabalhos)
            {
                await erros.WriteLineAsync($"  {trabalho.LinhaDeLog}");
            }

            return Relatorio.CodigoDeSaida(repeticoes, metas);
        }
        catch (MedicaoFalhouException erro)
        {
            await erros.WriteLineAsync($"A medição parou: {erro.Message}");
            return 3;
        }
        finally
        {
            if (Directory.Exists(pasta))
            {
                Directory.Delete(pasta, recursive: true);
            }
        }
    }

    /// <summary>Roda o <c>gerar</c> desta mesma ferramenta como um processo filho.</summary>
    private static async Task GerarEmOutroProcessoAsync(string pasta, int vendas, int parcelas, int semente, DateOnly mes, CancellationToken parada)
    {
        var inicio = new ProcessStartInfo
        {
            FileName = Environment.ProcessPath ?? throw new MedicaoFalhouException("Não foi possível descobrir o executável desta ferramenta."),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        // Com "dotnet run" o executável é o próprio dotnet, e o primeiro argumento é a dll.
        if (Path.GetFileNameWithoutExtension(inicio.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            inicio.ArgumentList.Add(System.Reflection.Assembly.GetEntryAssembly()!.Location);
        }

        foreach (var argumento in new[]
        {
            "gerar", "--pasta", pasta,
            "--vendas", vendas.ToString(CultureInfo.InvariantCulture),
            "--parcelas", parcelas.ToString(CultureInfo.InvariantCulture),
            "--semente", semente.ToString(CultureInfo.InvariantCulture),
            "--mes", mes.ToString("yyyy-MM", CultureInfo.InvariantCulture),
        })
        {
            inicio.ArgumentList.Add(argumento);
        }

        using var processo = Process.Start(inicio) ?? throw new MedicaoFalhouException("Não foi possível iniciar o gerador.");
        var saida = processo.StandardOutput.ReadToEndAsync(parada);
        var erro = processo.StandardError.ReadToEndAsync(parada);
        await processo.WaitForExitAsync(parada);
        await saida;
        if (processo.ExitCode != 0)
        {
            throw new MedicaoFalhouException($"O gerador saiu com código {processo.ExitCode}: {await erro}");
        }
    }
}
