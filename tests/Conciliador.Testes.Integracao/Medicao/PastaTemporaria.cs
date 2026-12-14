namespace Conciliador.Testes.Integracao.Medicao;

/// <summary>Uma pasta só do teste, apagada no fim.</summary>
internal sealed class PastaTemporaria : IDisposable
{
    public string Caminho { get; } = Path.Combine(Path.GetTempPath(), "conciliador-testes-medicao", Guid.NewGuid().ToString("N"));

    public PastaTemporaria() => Directory.CreateDirectory(Caminho);

    public string Subpasta(string nome) => Path.Combine(Caminho, nome);

    public void Dispose()
    {
        if (Directory.Exists(Caminho))
        {
            Directory.Delete(Caminho, recursive: true);
        }
    }
}
