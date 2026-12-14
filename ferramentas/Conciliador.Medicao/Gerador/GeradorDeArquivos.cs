using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Conciliador.Medicao.Gerador;

/// <summary>
/// Gera os arquivos de um mês: <c>vendas.csv</c> e <c>recebiveis.csv</c> nos formatos de <c>docs/formatos.md</c>, o
/// <c>gabarito.csv</c> (as divergências esperadas) e o <c>resumo-esperado.json</c>. A mesma semente dá os mesmos bytes.
/// </summary>
public static class GeradorDeArquivos
{
    public const string NomeDasVendas = "vendas.csv";
    public const string NomeDosRecebiveis = "recebiveis.csv";
    public const string NomeDoGabarito = "gabarito.csv";
    public const string NomeDoResumo = "resumo-esperado.json";

    private const string CabecalhoDasVendas = "id_venda;data_hora;valor;forma;bandeira;parcelas;nsu;situacao";

    private const string CabecalhoDosRecebiveis =
        "nsu,autorizacao,data_hora_venda,bandeira,modalidade,parcela,total_parcelas,final_cartao,valor_bruto_centavos,taxa_centavos,valor_liquido_centavos,data_pagamento,situacao";

    /// <exception cref="ArgumentException">As opções não dão para gerar (a mensagem diz o que ajustar).</exception>
    public static ResultadoDaGeracao Gerar(OpcoesDoGerador opcoes, string pasta)
    {
        ArgumentNullException.ThrowIfNull(opcoes);
        var erros = opcoes.Validar();
        if (erros.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", erros), nameof(opcoes));
        }

        var montador = new Montador(opcoes);
        var modelo = montador.Montar();

        Directory.CreateDirectory(pasta);
        var resultado = new ResultadoDaGeracao(
            pasta,
            Path.Combine(pasta, NomeDasVendas),
            Path.Combine(pasta, NomeDosRecebiveis),
            Path.Combine(pasta, NomeDoGabarito),
            Path.Combine(pasta, NomeDoResumo),
            modelo.Gabarito);

        EscreverVendas(resultado.CaminhoDasVendas, modelo);
        EscreverRecebiveis(resultado.CaminhoDosRecebiveis, modelo, montador);
        EscreverGabarito(resultado.CaminhoDoGabarito, modelo.Gabarito);
        File.WriteAllText(resultado.CaminhoDoResumo, JsonSerializer.Serialize(modelo.Gabarito.Resumo, Gabarito.OpcoesDoResumo), new UTF8Encoding(false));
        return resultado;
    }

    private static StreamWriter Abrir(string caminho, bool comBom, string quebraDeLinha) =>
        new(caminho, append: false, new UTF8Encoding(comBom), bufferSize: 1 << 16) { NewLine = quebraDeLinha };

    private static void EscreverVendas(string caminho, ModeloMontado modelo)
    {
        using var escritor = Abrir(caminho, comBom: false, "\n");
        escritor.WriteLine(CabecalhoDasVendas);
        foreach (var venda in modelo.Vendas)
        {
            var transacao = venda.Transacao;
            escritor.Write(venda.Id);
            escritor.Write(';');
            escritor.Write(venda.Minuto.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture));
            escritor.Write(';');
            escritor.Write(Valor(venda.ValorCent));
            escritor.Write(';');
            escritor.Write(venda.FormaSemCartao ?? (transacao!.Debito ? "debito" : "credito"));
            escritor.Write(';');
            escritor.Write(transacao is null ? "" : transacao.Bandeira.ToString().ToUpperInvariant());
            escritor.Write(';');
            escritor.Write((transacao?.Total ?? 1).ToString(CultureInfo.InvariantCulture));
            escritor.Write(';');
            escritor.Write(venda.ComNsu ? transacao!.Nsu.ToString(CultureInfo.InvariantCulture) : "");
            escritor.Write(';');
            escritor.WriteLine(venda.Cancelada ? "cancelada" : "concluida");
        }
    }

    private static void EscreverRecebiveis(string caminho, ModeloMontado modelo, Montador montador)
    {
        using var escritor = Abrir(caminho, comBom: false, "\n");
        escritor.WriteLine(CabecalhoDosRecebiveis);
        foreach (var transacao in modelo.TransacoesNoExtrato)
        {
            var nsu = transacao.Nsu.ToString(CultureInfo.InvariantCulture);
            var cabecalho = string.Join(
                ',',
                nsu,
                transacao.Autorizacao,
                transacao.DataHora.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
                transacao.Bandeira.ToString().ToUpperInvariant(),
                transacao.Debito ? "DEBITO" : "CREDITO");

            foreach (var parcela in montador.Parcelas(transacao))
            {
                escritor.Write(cabecalho);
                escritor.Write(',');
                escritor.Write(parcela.Numero.ToString(CultureInfo.InvariantCulture));
                escritor.Write(',');
                escritor.Write(transacao.Total.ToString(CultureInfo.InvariantCulture));
                escritor.Write(',');
                escritor.Write(transacao.FinalDoCartao);
                escritor.Write(',');
                escritor.Write(parcela.BrutoCent.ToString(CultureInfo.InvariantCulture));
                escritor.Write(',');
                escritor.Write(parcela.TaxaCent.ToString(CultureInfo.InvariantCulture));
                escritor.Write(',');
                escritor.Write(parcela.LiquidoCent.ToString(CultureInfo.InvariantCulture));
                escritor.Write(',');
                escritor.Write(parcela.DataDePagamento.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                escritor.Write(',');
                escritor.WriteLine(parcela.Situacao);
            }
        }
    }

    /// <summary>No formato do CSV da API: UTF-8 com BOM (para o Excel), <c>;</c> e <c>\r\n</c>.</summary>
    private static void EscreverGabarito(string caminho, Gabarito gabarito)
    {
        using var escritor = Abrir(caminho, comBom: true, "\r\n");
        escritor.WriteLine(LinhaDoGabarito.Cabecalho);
        foreach (var linha in gabarito.Linhas)
        {
            escritor.WriteLine(linha.ComoTexto());
        }
    }

    /// <summary>Reais com vírgula e duas casas, sem separador de milhar: <c>1250,00</c>.</summary>
    private static string Valor(long centavos) =>
        string.Create(CultureInfo.InvariantCulture, $"{centavos / 100},{centavos % 100:00}");
}
