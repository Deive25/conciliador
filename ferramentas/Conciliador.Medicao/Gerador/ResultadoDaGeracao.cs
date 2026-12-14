namespace Conciliador.Medicao.Gerador;

/// <summary>Os arquivos escritos pelo gerador e o gabarito deles.</summary>
public sealed record ResultadoDaGeracao(
    string Pasta,
    string CaminhoDasVendas,
    string CaminhoDosRecebiveis,
    string CaminhoDoGabarito,
    string CaminhoDoResumo,
    Gabarito Gabarito);
