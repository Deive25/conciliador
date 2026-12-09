using Conciliador.Dominio.Conciliacoes;
using Conciliador.Dominio.Contratos;
using Conciliador.Dominio.Recebiveis;
using Conciliador.Dominio.Vendas;

namespace Conciliador.Testes.Integracao;

/// <summary>
/// Os exemplos conciliados direto no domínio, de 01 a 30/11/2026 com o contrato de exemplo. Serve de referência para a
/// ordem das divergências na API: a ordem do domínio é (data, tipo, id_venda, NSUs), e não a do gabarito.
/// </summary>
internal static class ExemplosNoDominio
{
    private static string Pasta => Path.Combine(AppContext.BaseDirectory, "exemplos");

    /// <summary>O tipo, o id_venda e os NSUs de cada divergência, na ordem em que o domínio as entrega.</summary>
    public static async Task<string[]> DivergenciasEmOrdemAsync(CancellationToken parada)
    {
        var vendas = new List<Venda>();
        await using (var arquivo = File.OpenRead(Path.Combine(Pasta, "vendas.csv")))
        {
            await foreach (var linha in LeitorDeVendas.LerAsync(arquivo, parada))
            {
                vendas.Add(linha.Registro!);
            }
        }

        var parcelas = new List<Parcela>();
        await using (var arquivo = File.OpenRead(Path.Combine(Pasta, "recebiveis.csv")))
        {
            await foreach (var linha in LeitorDeRecebiveis.LerAsync(arquivo, parada))
            {
                parcelas.Add(linha.Registro!);
            }
        }

        var resultado = Conciliacao.Executar(
            new Periodo(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)),
            vendas,
            parcelas,
            Contrato.Exemplo,
            ToleranciasDoCasamento.Padrao);

        return [.. resultado.Divergencias.Select(d => $"{d.Tipo};{d.IdVenda};{string.Join(' ', d.Nsus)}")];
    }
}
