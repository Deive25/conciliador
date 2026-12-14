using Conciliador.Medicao.Execucao;
using Conciliador.Medicao.Gerador;
using System.Text;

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
          medir [--repeticoes 3] [--semente 42] [--parcelas-a 1000000] [--vendas-b 100000] [--parcelas-b 150000]
              Mede a importação de 1 milhão de parcelas (A) e a conciliação do mês (B), cada repetição num PostgreSQL novo.
              Precisa de Docker e de compilação em Release: dotnet run -c Release --project ferramentas/Conciliador.Medicao
          gerar --pasta P [--vendas 100000] [--parcelas 150000] [--semente 42] [--mes 2026-11]
              Escreve vendas.csv, recebiveis.csv, gabarito.csv e resumo-esperado.json em P.
        """;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
            var argumentos = Argumentos.Ler(args);
            return argumentos.Comando switch
            {
                "gerar" => Gerar(argumentos),
                "medir" => await Medir(argumentos),
                "ajuda" => Mostrar(Ajuda),
                _ => throw new ArgumentException($"Comando desconhecido: {argumentos.Comando}.\n{Ajuda}"),
            };
        }
        catch (ArgumentException erro)
        {
            Console.Error.WriteLine(erro.Message);
            return 3;
        }
    }

    private static int Mostrar(string texto)
    {
        Console.WriteLine(texto);
        return 0;
    }

    private static async Task<int> Medir(Argumentos argumentos)
    {
#if DEBUG
        _ = argumentos;
        await Console.Error.WriteLineAsync("Esta compilação é Debug, e os números não valem. Rode com -c Release: dotnet run -c Release --project ferramentas/Conciliador.Medicao");
        return 2;
#else
        argumentos.ExigirSoConhecidas("repeticoes", "semente", "parcelas-a", "vendas-b", "parcelas-b");
        var padrao = new OpcoesDaMedicao();
        var opcoes = new OpcoesDaMedicao
        {
            Repeticoes = argumentos.Inteiro("repeticoes", padrao.Repeticoes),
            Semente = argumentos.Inteiro("semente", padrao.Semente),
            ParcelasDoCenarioA = argumentos.Inteiro("parcelas-a", padrao.ParcelasDoCenarioA),
            VendasDoCenarioB = argumentos.Inteiro("vendas-b", padrao.VendasDoCenarioB),
            ParcelasDoCenarioB = argumentos.Inteiro("parcelas-b", padrao.ParcelasDoCenarioB),
        };
        if (opcoes.Repeticoes < 1)
        {
            throw new ArgumentException("--repeticoes deve ser ao menos 1.");
        }

        return await ExecutorDaMedicao.ExecutarAsync(opcoes, Metas.Padrao, Console.Out, Console.Error, CancellationToken.None);
#endif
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
