using System.Globalization;

namespace Conciliador.Medicao.Gerador;

/// <summary>Os parâmetros do gerador. Os padrões são os da meta de conciliação da spec (§7): 100 mil vendas e 150 mil parcelas.</summary>
public sealed record OpcoesDoGerador
{
    /// <summary>Menos que isto não dá para ter um caso de cada tipo, e o gabarito perde o sentido.</summary>
    public const int MinimoDeVendas = 100;

    /// <summary>O <c>id_venda</c> e o NSU têm seis dígitos de sequência dentro do mês.</summary>
    public const int MaximoPorMes = 999_999;

    /// <summary>Quantas linhas o arquivo de vendas tem (todas as formas de pagamento).</summary>
    public int Vendas { get; init; } = 100_000;

    /// <summary>Quantas linhas o extrato tem (uma por parcela).</summary>
    public int Parcelas { get; init; } = 150_000;

    public int Semente { get; init; } = 42;

    /// <summary>O mês dos dados, sempre o dia 1.</summary>
    public DateOnly Mes { get; init; } = new(2026, 11, 1);

    /// <summary>Os problemas das opções, em português. Vazia quando dá para gerar.</summary>
    public IReadOnlyList<string> Validar()
    {
        var erros = new List<string>();
        if (Mes.Day != 1)
        {
            erros.Add("O mês deve ser informado como aaaa-MM (o dia 1).");
        }

        if (Vendas is < MinimoDeVendas or > MaximoPorMes)
        {
            erros.Add($"O número de vendas deve ficar entre {Milhar(MinimoDeVendas)} e {Milhar(MaximoPorMes)} (o id_venda tem seis dígitos de sequência por mês).");
            return erros;
        }

        var plano = PlanoDaGeracao.De(Vendas);
        if (plano.Comuns < 0)
        {
            erros.Add($"Com {Milhar(Vendas)} vendas não sobra nenhuma venda comum depois dos casos especiais.");
            return erros;
        }

        if (plano.NsusNecessarios > MaximoPorMes)
        {
            erros.Add(
                $"O mês só comporta {Milhar(MaximoPorMes)} NSUs (seis dígitos de sequência), e {Milhar(Vendas)} vendas precisariam de {Milhar(plano.NsusNecessarios)}.");
        }
        else if (Parcelas < plano.MinimoDeParcelas || Parcelas > plano.MaximoDeParcelas)
        {
            erros.Add(
                $"O número de parcelas deve ficar entre {Milhar(plano.MinimoDeParcelas)} e {Milhar(plano.MaximoDeParcelas)} "
                + $"para {Milhar(Vendas)} vendas (cada transação tem de 1 a 12 parcelas).");
        }

        return erros;
    }

    internal static string Milhar(int numero) => numero.ToString("N0", CultureInfo.InvariantCulture).Replace(',', '.');
}
