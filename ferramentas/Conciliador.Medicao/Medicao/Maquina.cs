using System.Runtime.InteropServices;

namespace Conciliador.Medicao.Execucao;

/// <summary>Onde a medição rodou: sem isto, um número não quer dizer nada.</summary>
public sealed record Maquina(string Processador, int NucleosLogicos, double MemoriaEmGb, string Sistema, string DotNet, string PostgreSql)
{
    public static Maquina Detectar(string versaoDoPostgres) => new(
        NomeDoProcessador(),
        Environment.ProcessorCount,
        GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024.0 * 1024 * 1024),
        RuntimeInformation.OSDescription,
        RuntimeInformation.FrameworkDescription,
        versaoDoPostgres);

    private static string NomeDoProcessador()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var chave = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                if (chave?.GetValue("ProcessorNameString") is string nome)
                {
                    return nome.Trim();
                }
            }
            else if (File.Exists("/proc/cpuinfo"))
            {
                var linha = File.ReadLines("/proc/cpuinfo").FirstOrDefault(l => l.StartsWith("model name", StringComparison.Ordinal));
                if (linha is not null)
                {
                    return linha[(linha.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim();
                }
            }
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Sem permissão para ler: segue sem o nome.
        }

        return "desconhecido";
    }
}
