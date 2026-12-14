using Conciliador.Medicao.Gerador;
using Conciliador.Dominio.Conciliacoes;

namespace Conciliador.Medicao;

/// <summary>
/// A ferramenta de desempenho do C2 (plano do 1.6). Dois comandos: <c>gerar</c>, que escreve os arquivos e o gabarito numa
/// pasta, e <c>medir</c> (o padrão), que mede as duas metas da spec (§7) num banco limpo.
/// Códigos de saída: 0 tudo certo; 1 uma meta falhou ou o gabarito não bateu; 2 compilado em Debug; 3 erro de uso ou de execução.
/// </summary>
internal static class Programa
{
    private const string Ajuda = """
        Uso:
          gerar --pasta P [--vendas 100000] [--parcelas 150000] [--semente 42] [--mes 2026-11]
              Escreve vendas.csv, recebiveis.csv, gabarito.csv e resumo-esperado.json em P.
        """;

    private static Task<int> Main(string[] args)
    {
        try
        {
            var argumentos = Argumentos.Ler(args);
            return Task.FromResult(argumentos.Comando switch
            {
                "gerar" => Gerar(argumentos),
                "ajuda" => Mostrar(Ajuda),
                _ => throw new ArgumentException($"Comando desconhecido: {argumentos.Comando}.\n{Ajuda}"),
            });
        }
        catch (ArgumentException erro)
        {
            Console.Error.WriteLine(erro.Message);
            return Task.FromResult(3);
        }
    }

    private static int Mostrar(string texto)
    {
        Console.WriteLine(texto);
        return 0;
    }

    private static int Gerar(Argumentos argumentos)
    {
        argumentos.ExigirSoConhecidas("pasta", "vendas", "parcelas", "semente", "mes");
        var padrao = new OpcoesDoGerador();
        var opcoes = new OpcoesDoGerador
        {
            Vendas = argumentos.Inteiro("vendas", padrao.Vendas),
            Parcelas = argumentos.Inteiro("parcelas", padrao.Parcelas),
            Semente = argumentos.Inteiro("semente", padrao.Semente),
            Mes = argumentos.Mes("mes", padrao.Mes),
        };

        var resultado = GeradorDeArquivos.Gerar(opcoes, Path.GetFullPath(argumentos.Obrigatorio("pasta")));
        Console.WriteLine($"Arquivos escritos em {resultado.Pasta}:");
        Console.WriteLine($"  {GeradorDeArquivos.NomeDasVendas}: {opcoes.Vendas:N0} vendas");
        Console.WriteLine($"  {GeradorDeArquivos.NomeDosRecebiveis}: {opcoes.Parcelas:N0} parcelas em {resultado.Gabarito.Resumo.Transacoes.Quantidade:N0} transações");
        Console.WriteLine($"  {GeradorDeArquivos.NomeDoGabarito}: {resultado.Gabarito.Linhas.Count:N0} divergências esperadas");
        foreach (var tipo in resultado.Gabarito.Resumo.Divergencias.Where(t => t.Quantidade > 0))
        {
            Console.WriteLine($"    {tipo.Tipo}: {tipo.Quantidade:N0}");
        }

        return 0;
    }
}
