using System.Diagnostics;

namespace Conciliador.Testes.Integracao;

public class SubidaTests
{
    private const string Mensagem = "Configure a connection string ConnectionStrings__Conciliador.";

    [Fact]
    public void Api_sem_connection_string_falha_com_mensagem_clara()
    {
        using var fabrica = new FabricaSemBanco(new Dictionary<string, string?>());

        var erro = Assert.ThrowsAny<Exception>(() => fabrica.CreateClient());

        Assert.Contains(Mensagem, TodasAsMensagens(erro));
    }

    [Fact]
    public async Task Worker_sem_connection_string_falha_com_mensagem_clara()
    {
        var ct = TestContext.Current.CancellationToken;
        var dll = CaminhoDoWorker();
        Assert.True(File.Exists(dll), $"O Worker não foi compilado em {dll}.");

        var inicio = new ProcessStartInfo("dotnet", $"\"{dll}\"")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        inicio.Environment.Remove("ConnectionStrings__Conciliador");
        using var processo = Process.Start(inicio)!;
        var erroPadrao = processo.StandardError.ReadToEndAsync(ct);
        var saidaPadrao = processo.StandardOutput.ReadToEndAsync(ct);
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(TimeSpan.FromSeconds(30));
        await processo.WaitForExitAsync(limite.Token);

        Assert.NotEqual(0, processo.ExitCode);
        Assert.Contains(Mensagem, await erroPadrao + await saidaPadrao);
    }

    private static string TodasAsMensagens(Exception? erro)
    {
        var mensagens = new List<string>();
        for (; erro is not null; erro = erro.InnerException)
        {
            mensagens.Add(erro.Message);
        }

        return string.Join(Environment.NewLine, mensagens);
    }

    /// <summary>
    /// O Worker é compilado antes dos testes (ProjectReference sem assembly) e fica em
    /// src/Conciliador.Worker/bin/&lt;configuração&gt;/net10.0, com a mesma configuração do teste.
    /// </summary>
    private static string CaminhoDoWorker()
    {
        var pastaDoTeste = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var framework = pastaDoTeste.Name;
        var configuracao = pastaDoTeste.Parent!.Name;
        var raiz = pastaDoTeste.Parent.Parent!.Parent!.Parent!.Parent!.FullName;
        return Path.Combine(raiz, "src", "Conciliador.Worker", "bin", configuracao, framework, "Conciliador.Worker.dll");
    }
}
