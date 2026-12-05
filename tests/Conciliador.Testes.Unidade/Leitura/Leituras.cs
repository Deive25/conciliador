using System.Text;

using Conciliador.Dominio.Leitura;

namespace Conciliador.Testes.Unidade.Leitura;

/// <summary>Atalhos dos testes de leitura: montar um fluxo na memória e juntar as linhas lidas numa lista.</summary>
internal static class Leituras
{
    public const string CabecalhoDeVendas = "id_venda;data_hora;valor;forma;bandeira;parcelas;nsu;situacao";

    public const string CabecalhoDeRecebiveis =
        "nsu,autorizacao,data_hora_venda,bandeira,modalidade,parcela,total_parcelas,final_cartao,valor_bruto_centavos,taxa_centavos,valor_liquido_centavos,data_pagamento,situacao";

    public static MemoryStream Fluxo(string texto, bool comBom = false)
    {
        var bytes = Encoding.UTF8.GetBytes(texto);
        return new MemoryStream(comBom ? [.. Encoding.UTF8.GetPreamble(), .. bytes] : bytes);
    }

    public static async Task<List<LinhaLida<T>>> Juntar<T>(IAsyncEnumerable<LinhaLida<T>> linhas)
        where T : class
    {
        var resultado = new List<LinhaLida<T>>();
        await foreach (var linha in linhas)
        {
            resultado.Add(linha);
        }

        return resultado;
    }

    /// <summary>Roda o teste com a cultura da máquina trocada (Foco 7: máquina em inglês, alemão etc.).</summary>
    public static async Task ComCultura(string nome, Func<Task> teste)
    {
        var anterior = System.Globalization.CultureInfo.CurrentCulture;
        var anteriorUi = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(nome);
            System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo(nome);
            await teste();
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = anterior;
            System.Globalization.CultureInfo.CurrentUICulture = anteriorUi;
        }
    }
}
