namespace Conciliador.Dominio.Leitura;

/// <summary>
/// O resultado de ler uma linha de dados: ou o registro (sem erros), ou ao menos um erro (sem registro).
/// </summary>
/// <param name="Linha">Linha física do arquivo onde o registro começa.</param>
public sealed record LinhaLida<T>(int Linha, T? Registro, IReadOnlyList<ErroDeLeitura> Erros)
    where T : class;
