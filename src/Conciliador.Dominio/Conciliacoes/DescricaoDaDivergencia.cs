using System.Globalization;

namespace Conciliador.Dominio.Conciliacoes;

/// <summary>
/// O texto em português de uma divergência, para quem lê o relatório. É uma função pura dos dados da divergência.
/// Os números saem no formato brasileiro (vírgula decimal e ponto de milhar) com um <see cref="NumberFormatInfo"/>
/// próprio: assim o texto não muda com a cultura da máquina nem depende do ICU da imagem Docker.
/// </summary>
public static class DescricaoDaDivergencia
{
    private static readonly NumberFormatInfo Brasileiro = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = ".",
        NumberGroupSizes = [3],
        NegativeSign = "-",
    };

    public static string Para(Divergencia d) => d.Tipo switch
    {
        TipoDeDivergencia.VendaSemPagamento =>
            $"Venda de {Reais(d.Valor)} sem transação correspondente no extrato da adquirente.",
        TipoDeDivergencia.PagamentoSemVenda =>
            $"Transação de {Reais(d.Valor)} sem venda correspondente na loja.",
        TipoDeDivergencia.DadosDiferentes => DadosDiferentes(d.Detalhe as DetalheDadosDiferentes),
        TipoDeDivergencia.TaxaDiferente => TaxaDiferente(d.Detalhe as DetalheTaxaDiferente, d.Valor),
        TipoDeDivergencia.ForaDoPrazo => ForaDoPrazo(d.Detalhe as DetalheForaDoPrazo),
        TipoDeDivergencia.PossivelCobrancaEmDobro =>
            $"Possível cobrança em dobro: a mesma venda de {Reais(d.Valor)} aparece nas transações {string.Join(" e ", d.Nsus)}.",
        TipoDeDivergencia.EstornoSemCancelamento =>
            "A transação foi estornada, mas a venda continua concluída na loja.",
        TipoDeDivergencia.CanceladaECobrada =>
            $"A venda está cancelada na loja, mas a transação de {Reais(d.Valor)} foi paga.",
        TipoDeDivergencia.AConferir =>
            $"A conferir: {(d.Detalhe as DetalheAConferir)?.Motivo ?? "o resultado não é conclusivo"}.",
        _ => throw new ArgumentOutOfRangeException(nameof(d), d.Tipo, "Tipo de divergência desconhecido."),
    };

    private static string Reais(decimal valor) => "R$ " + valor.ToString("N2", Brasileiro);

    private static string Data(DateOnly data) => data.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static string DadosDiferentes(DetalheDadosDiferentes? detalhe)
    {
        if (detalhe is null || detalhe.Campos.Count == 0)
        {
            return "A venda e a transação foram casadas, mas têm dados diferentes.";
        }

        var campos = detalhe.Campos.Select(c => c.Campo == "Valor"
            ? $"Valor (loja {Reais(Decimal(c.Venda))}, adquirente {Reais(Decimal(c.Adquirente))})"
            : $"{c.Campo} (loja {c.Venda}, adquirente {c.Adquirente})");
        return $"Casadas, mas diferem em: {string.Join("; ", campos)}.";
    }

    // O detalhe grava o dinheiro em texto invariante ("120.00").
    private static decimal Decimal(string texto) => decimal.Parse(texto, CultureInfo.InvariantCulture);

    private static string TaxaDiferente(DetalheTaxaDiferente? detalhe, decimal diferenca)
    {
        if (detalhe is null)
        {
            return $"A taxa cobrada difere da contratada em {Reais(diferenca)}.";
        }

        var parcelas = detalhe.Parcelas.Select(p => $"Parcela {p.Numero}: esperada {Reais(p.Esperada)}, cobrada {Reais(p.Cobrada)}");
        return $"Taxa contratada de {detalhe.TaxaContratada.ToString("N2", Brasileiro)}%. {string.Join("; ", parcelas)}.";
    }

    private static string ForaDoPrazo(DetalheForaDoPrazo? detalhe)
    {
        if (detalhe is null || detalhe.Parcelas.Count == 0)
        {
            return "Pagamento fora do prazo contratado.";
        }

        // Com uma parcela só, o texto dispensa o número dela.
        var unica = detalhe.Parcelas.Count == 1;
        return string.Join(" ", detalhe.Parcelas.Select(p =>
        {
            var dias = p.DiasDeAtraso == 1 ? "1 dia de atraso" : $"{p.DiasDeAtraso} dias de atraso";
            var inicio = unica ? "Vencia" : $"Parcela {p.Numero} vencia";
            return $"{inicio} em {Data(p.Vencimento)} e foi paga em {Data(p.Pagamento)} ({dias}).";
        }));
    }
}
