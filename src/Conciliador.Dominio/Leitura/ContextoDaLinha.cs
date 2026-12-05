namespace Conciliador.Dominio.Leitura;

/// <summary>Acumula os erros de uma linha, para o leitor reportar todos de uma vez (e não só o primeiro).</summary>
internal sealed class ContextoDaLinha(int numero)
{
    public int Numero { get; } = numero;

    public List<ErroDeLeitura> Erros { get; } = [];

    public void Erro(string? coluna, string mensagem) => Erros.Add(new ErroDeLeitura(Numero, coluna, mensagem));
}
