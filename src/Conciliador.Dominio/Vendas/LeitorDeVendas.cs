using Conciliador.Dominio.Leitura;

namespace Conciliador.Dominio.Vendas;

/// <summary>Lê o arquivo de vendas da loja (spec §4.2), uma linha por vez.</summary>
public static class LeitorDeVendas
{
    private static readonly LayoutCsv Layout = new(
        ';',
        ["id_venda", "data_hora", "valor", "forma", "bandeira", "parcelas", "nsu", "situacao"],
        "arquivo de vendas",
        "venda");

    private static readonly Dictionary<string, FormaDePagamento> Formas = new()
    {
        ["credito"] = FormaDePagamento.Credito,
        ["debito"] = FormaDePagamento.Debito,
        ["pix"] = FormaDePagamento.Pix,
        ["dinheiro"] = FormaDePagamento.Dinheiro,
    };

    private static readonly Dictionary<string, SituacaoDaVenda> Situacoes = new()
    {
        ["concluida"] = SituacaoDaVenda.Concluida,
        ["cancelada"] = SituacaoDaVenda.Cancelada,
    };

    /// <summary>
    /// Lê as vendas do <paramref name="arquivo"/> (UTF-8, com ou sem BOM), uma por vez, sem guardar o arquivo na memória.
    /// Cada <see cref="LinhaLida{T}"/> traz a venda ou os erros da linha; o leitor não para num erro de linha,
    /// só quando não dá para continuar (cabeçalho errado, bytes que não são UTF-8 ou campo gigante).
    /// O <paramref name="arquivo"/> não é fechado.
    /// </summary>
    public static IAsyncEnumerable<LinhaLida<Venda>> LerAsync(Stream arquivo, CancellationToken cancelamento = default)
    {
        ArgumentNullException.ThrowIfNull(arquivo);
        return LeitorCsv.LerAsync<Venda>(arquivo, Layout, Montar, cancelamento);
    }

    private static Venda? Montar(string[] campos, ContextoDaLinha linha)
    {
        var id = Campos.Texto(linha, "id_venda", campos[0], 40);
        var dataHora = Campos.DataHora(
            linha, "data_hora", campos[1], "dd/MM/yyyy HH:mm", "Use o formato dd/MM/aaaa HH:mm, como 03/11/2026 09:15.");
        var valor = Campos.ValorEmReais(linha, "valor", campos[2], 0.01m, 999_999.99m);
        var forma = Campos.Opcao(linha, "forma", campos[3], Formas);
        var (temBandeira, bandeira) = LerBandeira(linha, campos[4], forma);
        var parcelas = LerParcelas(linha, campos[5], forma);
        var nsu = campos[6].Length == 0
            ? (long?)null
            : Campos.Numero(linha, "nsu", campos[6], 12);
        var nsuValido = campos[6].Length == 0 || nsu is not null;
        var situacao = Campos.Opcao(linha, "situacao", campos[7], Situacoes);

        if (linha.Erros.Count > 0
            || id is null || dataHora is null || valor is null || forma is null || !temBandeira
            || parcelas is null || !nsuValido || situacao is null)
        {
            return null;
        }

        return new Venda(id, dataHora.Value, valor.Value, forma.Value, bandeira, parcelas.Value, nsu, situacao.Value);
    }

    /// <summary>Obrigatória e válida no cartão, vazia em pix e dinheiro. Com a forma inválida, só confere o valor, se houver.</summary>
    private static (bool Ok, Bandeira? Bandeira) LerBandeira(ContextoDaLinha linha, string texto, FormaDePagamento? forma)
    {
        var cartao = forma is FormaDePagamento.Credito or FormaDePagamento.Debito;
        var semCartao = forma is FormaDePagamento.Pix or FormaDePagamento.Dinheiro;
        var opcoes = Campos.Lista(Campos.Bandeiras.Keys);

        if (texto.Length == 0)
        {
            if (cartao)
            {
                linha.Erro("bandeira", $"A bandeira é obrigatória no cartão. Use {opcoes}.");
                return (false, null);
            }

            return (forma is not null, null);
        }

        if (semCartao)
        {
            linha.Erro("bandeira", "Pix e dinheiro não têm bandeira: deixe a coluna vazia.");
            return (false, null);
        }

        var bandeira = Campos.Opcao(linha, "bandeira", texto, Campos.Bandeiras);
        return (bandeira is not null, bandeira);
    }

    /// <summary>De 1 a 12, e sempre 1 fora do crédito.</summary>
    private static int? LerParcelas(ContextoDaLinha linha, string texto, FormaDePagamento? forma)
    {
        var parcelas = Campos.Inteiro(linha, "parcelas", texto, 1, 12);
        if (parcelas is not null && forma is not null and not FormaDePagamento.Credito && parcelas != 1)
        {
            linha.Erro("parcelas", "Fora do crédito, as parcelas devem ser 1.");
            return null;
        }

        return parcelas;
    }
}
