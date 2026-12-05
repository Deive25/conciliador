using Conciliador.Dominio.Leitura;

namespace Conciliador.Dominio.Recebiveis;

/// <summary>Lê o extrato de recebíveis da adquirente (spec §4.2), uma parcela por vez.</summary>
public static class LeitorDeRecebiveis
{
    private const string FormatoDataHora = "yyyy-MM-dd'T'HH:mm:ss";
    private const string FormatoData = "yyyy-MM-dd";

    private static readonly LayoutCsv Layout = new(
        ',',
        [
            "nsu", "autorizacao", "data_hora_venda", "bandeira", "modalidade", "parcela", "total_parcelas",
            "final_cartao", "valor_bruto_centavos", "taxa_centavos", "valor_liquido_centavos", "data_pagamento", "situacao",
        ],
        "extrato de recebíveis",
        "parcela");

    private static readonly Dictionary<string, Modalidade> Modalidades = new()
    {
        ["DEBITO"] = Modalidade.Debito,
        ["CREDITO"] = Modalidade.Credito,
    };

    private static readonly Dictionary<string, SituacaoDaParcela> Situacoes = new()
    {
        ["PAGA"] = SituacaoDaParcela.Paga,
        ["PREVISTA"] = SituacaoDaParcela.Prevista,
        ["ESTORNADA"] = SituacaoDaParcela.Estornada,
    };

    /// <summary>
    /// Lê as parcelas do <paramref name="arquivo"/> (UTF-8, com ou sem BOM), uma por vez, sem guardar o arquivo na memória.
    /// Cada <see cref="LinhaLida{T}"/> traz a parcela ou os erros da linha; o leitor não para num erro de linha,
    /// só quando não dá para continuar (cabeçalho errado, bytes que não são UTF-8 ou campo gigante).
    /// O <paramref name="arquivo"/> não é fechado.
    /// </summary>
    public static IAsyncEnumerable<LinhaLida<Parcela>> LerAsync(Stream arquivo, CancellationToken cancelamento = default)
    {
        ArgumentNullException.ThrowIfNull(arquivo);
        return LeitorCsv.LerAsync<Parcela>(arquivo, Layout, Montar, cancelamento);
    }

    private static Parcela? Montar(string[] campos, ContextoDaLinha linha)
    {
        var nsu = Campos.Numero(linha, "nsu", campos[0], 12);
        var autorizacao = LerAutorizacao(linha, campos[1]);
        var dataHoraVenda = Campos.DataHora(
            linha, "data_hora_venda", campos[2], FormatoDataHora, "Use o formato aaaa-MM-ddTHH:mm:ss, como 2026-11-03T09:15:42.");
        var bandeira = Campos.Opcao(linha, "bandeira", campos[3], Campos.Bandeiras);
        var modalidade = Campos.Opcao(linha, "modalidade", campos[4], Modalidades);
        var (parcela, total) = LerParcelaETotal(linha, campos[5], campos[6], modalidade);
        var finalCartao = LerFinalDoCartao(linha, campos[7]);
        var bruto = LerCentavos(linha, "valor_bruto_centavos", campos[8]);
        var taxa = LerCentavos(linha, "taxa_centavos", campos[9]);
        var liquido = LerCentavos(linha, "valor_liquido_centavos", campos[10]);
        ConferirLiquido(linha, bruto, taxa, liquido);
        var dataPagamento = Campos.Data(linha, "data_pagamento", campos[11], FormatoData, "Use o formato aaaa-MM-dd, como 2026-12-03.");
        var situacao = Campos.Opcao(linha, "situacao", campos[12], Situacoes);

        if (linha.Erros.Count > 0)
        {
            return null;
        }

        return new Parcela(
            nsu!.Value, autorizacao!, dataHoraVenda!.Value, bandeira!.Value, modalidade!.Value, parcela!.Value, total!.Value,
            finalCartao!, bruto!.Value / 100m, taxa!.Value / 100m, liquido!.Value / 100m, dataPagamento!.Value, situacao!.Value);
    }

    private static string? LerAutorizacao(ContextoDaLinha linha, string texto)
    {
        if (texto.Length == 6 && texto.All(char.IsAsciiLetterOrDigit))
        {
            return texto;
        }

        linha.Erro("autorizacao", "Use 6 letras ou dígitos, sem acentos nem símbolos, como A1B2C3.");
        return null;
    }

    private static string? LerFinalDoCartao(ContextoDaLinha linha, string texto)
    {
        if (Campos.SoDigitos(texto, 4, 4))
        {
            return texto;
        }

        linha.Erro("final_cartao", "Use os 4 últimos dígitos do cartão, como 4242 (ou 0042, com o zero).");
        return null;
    }

    /// <summary>1 ≤ parcela ≤ total ≤ 12, e o débito só com uma parcela.</summary>
    private static (int? Parcela, int? Total) LerParcelaETotal(ContextoDaLinha linha, string textoParcela, string textoTotal, Modalidade? modalidade)
    {
        var parcela = Campos.Inteiro(linha, "parcela", textoParcela, 1, 12);
        var total = Campos.Inteiro(linha, "total_parcelas", textoTotal, 1, 12);

        if (parcela is not null && total is not null)
        {
            if (parcela > total)
            {
                linha.Erro("parcela", $"A parcela ({parcela}) não pode passar do total de parcelas ({total}).");
                return (null, null);
            }

            if (modalidade == Modalidade.Debito && total != 1)
            {
                linha.Erro("total_parcelas", "O débito tem uma parcela só: use 1 em total_parcelas.");
                return (null, null);
            }
        }

        return (parcela, total);
    }

    /// <summary>Centavos inteiros, não negativos, com até 12 dígitos (cabe no <c>numeric(14,2)</c> do banco).</summary>
    private static long? LerCentavos(ContextoDaLinha linha, string coluna, string texto)
    {
        if (Campos.SoDigitos(texto, 1, 12))
        {
            return long.Parse(texto, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture);
        }

        linha.Erro(coluna, "Use centavos inteiros, só com dígitos (até 12), como 41668 para R$ 416,68.");
        return null;
    }

    /// <summary>liquido = bruto − taxa. Só confere quando os três valores estão bem escritos.</summary>
    private static void ConferirLiquido(ContextoDaLinha linha, long? bruto, long? taxa, long? liquido)
    {
        if (bruto is null || taxa is null || liquido is null)
        {
            return;
        }

        var esperado = bruto.Value - taxa.Value;
        if (liquido.Value != esperado)
        {
            linha.Erro(
                "valor_liquido_centavos",
                $"O líquido deve ser o bruto menos a taxa: esperado {esperado} centavos ({bruto} − {taxa}), mas veio {liquido}.");
        }
    }
}
