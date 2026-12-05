namespace Conciliador.Dominio.Leitura;

/// <summary>
/// Um problema encontrado ao ler um arquivo.
/// </summary>
/// <param name="Linha">Linha física do arquivo, como no editor de texto: o cabeçalho é a 1, e as linhas em branco contam.</param>
/// <param name="Coluna">Nome da coluna do layout, ou <c>null</c> quando o erro é da linha inteira ou do arquivo.</param>
/// <param name="Mensagem">O que está errado e, quando cabe, um exemplo certo, em português.</param>
public sealed record ErroDeLeitura(int Linha, string? Coluna, string Mensagem);
