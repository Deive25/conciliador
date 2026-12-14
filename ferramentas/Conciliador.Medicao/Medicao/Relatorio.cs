using System.Globalization;
using System.Text;

namespace Conciliador.Medicao.Execucao;

/// <summary>Os números do que foi medido, para o relatório não saber nada de como a medição foi feita.</summary>
public sealed record DadosDoRelatorio(
    Maquina Maquina,
    IReadOnlyList<ResultadoDaRepeticao> Repeticoes,
    Metas Metas,
    int ParcelasDoCenarioA,
    int VendasDoCenarioB,
    int ParcelasDoCenarioB,
    int Semente);

/// <summary>A tabela em markdown (a do README) e o código de saída.</summary>
public static class Relatorio
{
    private sealed record Linha(string Medida, string Meta, string Pior, string Mediana, bool Passou);

    /// <summary>0 se todas as metas passaram e o gabarito conferiu em todas as repetições; 1 se não.</summary>
    public static int CodigoDeSaida(IReadOnlyList<ResultadoDaRepeticao> repeticoes, Metas metas) =>
        repeticoes.All(r => r.Conferencia.Confere) && Metas(repeticoes, metas).All(l => l.Passou) ? 0 : 1;

    public static string Markdown(DadosDoRelatorio dados)
    {
        var repeticoes = dados.Repeticoes;
        var m = dados.Maquina;
        var texto = new StringBuilder();
        texto.AppendLine("## Medição de desempenho");
        texto.AppendLine();
        texto.AppendLine(CultureInfo.InvariantCulture, $"- Máquina: {m.Processador}, {m.NucleosLogicos} núcleos lógicos, {Numero(m.MemoriaEmGb, 1)} GB de memória, {m.Sistema}");
        texto.AppendLine(CultureInfo.InvariantCulture, $"- Software: {m.DotNet}, PostgreSQL {m.PostgreSql} (imagem postgres:17-alpine, um container novo por repetição)");
        texto.AppendLine(CultureInfo.InvariantCulture, $"- Cenário A: {Milhar(dados.ParcelasDoCenarioA)} parcelas de um mês, só a importação dos recebíveis.");
        texto.AppendLine(CultureInfo.InvariantCulture, $"- Cenário B: depois do A, no mesmo banco, {Milhar(dados.VendasDoCenarioB)} vendas e {Milhar(dados.ParcelasDoCenarioB)} parcelas de outro mês, e a conciliação desse mês.");
        texto.AppendLine(CultureInfo.InvariantCulture, $"- Semente {dados.Semente}; {repeticoes.Count} repetições, cada uma num banco novo. A meta vale para o pior. MB = 1.048.576 bytes.");
        texto.AppendLine();

        texto.AppendLine("### Metas");
        texto.AppendLine();
        texto.AppendLine("| Medida | Meta | Pior | Mediana | Resultado |");
        texto.AppendLine("|---|---|---|---|---|");
        foreach (var l in Metas(repeticoes, dados.Metas))
        {
            texto.AppendLine(CultureInfo.InvariantCulture, $"| {l.Medida} | {l.Meta} | {l.Pior} | {l.Mediana} | {(l.Passou ? "passou" : "FALHOU")} |");
        }

        texto.AppendLine();
        texto.AppendLine("### Por trabalho (pior / mediana)");
        texto.AppendLine();
        texto.AppendLine("| Trabalho | Envio | Trabalho | Pico do working set | Base do working set | Alocado |");
        texto.AppendLine("|---|---|---|---|---|---|");
        var nomes = repeticoes[0].Trabalhos.Select(t => t.Nome).ToList();
        foreach (var nome in nomes)
        {
            var medidas = repeticoes.Select(r => r.Trabalhos.First(t => t.Nome == nome)).ToList();
            texto.AppendLine(CultureInfo.InvariantCulture,
                $"| {nome} | {Duplo(medidas.Select(x => x.EnvioMs), Segundos)} | {Duplo(medidas.Select(x => x.TrabalhoMs), Segundos)} "
                + $"| {Duplo(medidas.Select(x => x.PicoDoWorkingSetMb), Mb)} | {Duplo(medidas.Select(x => x.BaseDoWorkingSetMb), Mb)} "
                + $"| {Duplo(medidas.Select(x => x.AlocadoMb), Mb)} |");
        }

        texto.AppendLine();
        texto.AppendLine("### Tempo por etapa (pior / mediana)");
        texto.AppendLine();
        texto.AppendLine("| Trabalho | Etapa | Tempo |");
        texto.AppendLine("|---|---|---|");
        foreach (var nome in nomes)
        {
            var medidas = repeticoes.Select(r => r.Trabalhos.First(t => t.Nome == nome)).ToList();
            foreach (var etapa in medidas[0].Etapas.Select(e => e.Nome))
            {
                var tempos = medidas.Select(x => (double)x.Etapas.First(e => e.Nome == etapa).Milissegundos);
                texto.AppendLine(CultureInfo.InvariantCulture, $"| {nome} | {etapa} | {Duplo(tempos, Segundos)} |");
            }
        }

        var reprovadas = repeticoes.Select((r, i) => (r, i)).Where(x => !x.r.Conferencia.Confere).ToList();
        foreach (var (r, i) in reprovadas)
        {
            var c = r.Conferencia;
            texto.AppendLine();
            texto.AppendLine(CultureInfo.InvariantCulture, $"### O gabarito não conferiu na repetição {i + 1}: esperadas {c.Esperadas}, obtidas {c.Obtidas}");
            Listar(texto, "A conciliação trouxe a mais", c.AMais);
            Listar(texto, "A conciliação deixou de trazer", c.AMenos);
            Listar(texto, "Resumo diferente", c.DiferencasDoResumo);
        }

        return texto.ToString();
    }

    private static void Listar(StringBuilder texto, string titulo, IReadOnlyList<string> linhas)
    {
        if (linhas.Count == 0)
        {
            return;
        }

        texto.AppendLine();
        texto.AppendLine(CultureInfo.InvariantCulture, $"{titulo} ({linhas.Count}), as primeiras:");
        foreach (var linha in ComparadorDeGabarito.Primeiras(linhas))
        {
            texto.AppendLine(CultureInfo.InvariantCulture, $"- `{linha}`");
        }
    }

    private static List<Linha> Metas(IReadOnlyList<ResultadoDaRepeticao> repeticoes, Metas metas)
    {
        double[] Serie(string trabalho, Func<MedidaDoTrabalho, double> campo) =>
            [.. repeticoes.Select(r => campo(r.Trabalhos.First(t => t.Nome == trabalho)))];

        var importacao = Serie(Medidor.TrabalhoA, t => t.TrabalhoMs);
        var memoria = Serie(Medidor.TrabalhoA, t => t.PicoDoWorkingSetMb);
        var conciliacao = Serie(Medidor.TrabalhoBConciliacao, t => t.TrabalhoMs);
        var divergencias = repeticoes.Select(r => r.Conferencia.Esperadas).Max();
        var confere = repeticoes.All(r => r.Conferencia.Confere);

        return
        [
            new("Importação dos recebíveis do cenário A: tempo do trabalho", $"≤ {Segundos(metas.Importacao.TotalMilliseconds)}", Segundos(importacao.Max()), Segundos(Mediana(importacao)), importacao.Max() <= metas.Importacao.TotalMilliseconds),
            new("Importação dos recebíveis do cenário A: pico de memória", $"< {Mb(metas.MemoriaEmMb)}", Mb(memoria.Max()), Mb(Mediana(memoria)), memoria.Max() < metas.MemoriaEmMb),
            new("Conciliação do mês do cenário B: tempo do trabalho", $"≤ {Segundos(metas.Conciliacao.TotalMilliseconds)}", Segundos(conciliacao.Max()), Segundos(Mediana(conciliacao)), conciliacao.Max() <= metas.Conciliacao.TotalMilliseconds),
            new("Gabarito do cenário B", "confere", confere ? $"confere, {divergencias} divergências" : "NÃO confere", "-", confere),
        ];
    }

    private static double Mediana(IEnumerable<double> valores)
    {
        var ordenados = valores.Order().ToList();
        var meio = ordenados.Count / 2;
        return ordenados.Count % 2 == 1 ? ordenados[meio] : (ordenados[meio - 1] + ordenados[meio]) / 2;
    }

    private static string Duplo(IEnumerable<double> valores, Func<double, string> formatar)
    {
        var lista = valores.ToList();
        return $"{formatar(lista.Max())} / {formatar(Mediana(lista))}";
    }

    /// <summary>De milissegundos para texto: "ms" abaixo de 1 s e "s" com uma casa acima.</summary>
    private static string Segundos(double milissegundos)
    {
        if (milissegundos >= TimeSpan.MaxValue.TotalMilliseconds)
        {
            return "sem limite";
        }

        return milissegundos < 1000 ? $"{Numero(milissegundos, 0)} ms" : $"{Numero(milissegundos / 1000, 1)} s";
    }

    private static string Mb(double mb) => mb >= double.MaxValue ? "sem limite" : $"{Numero(mb, 1)} MB";

    private static string Numero(double valor, int casas) =>
        valor.ToString("F" + casas, CultureInfo.InvariantCulture).Replace('.', ',');

    private static string Milhar(int valor) => valor.ToString("N0", CultureInfo.InvariantCulture).Replace(',', '.');
}
