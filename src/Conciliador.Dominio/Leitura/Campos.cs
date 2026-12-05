using System.Globalization;
using System.Text.RegularExpressions;

namespace Conciliador.Dominio.Leitura;

/// <summary>
/// As conversões de um campo de texto, reaproveitadas pelos dois leitores. Cada uma devolve o valor ou
/// <c>null</c>, e nesse caso já registra o erro (com a mensagem em português) no <see cref="ContextoDaLinha"/>.
/// Tudo usa a <see cref="CultureInfo.InvariantCulture"/>: o resultado não depende do idioma da máquina.
/// </summary>
internal static partial class Campos
{
    public static readonly IReadOnlyDictionary<string, Bandeira> Bandeiras = new Dictionary<string, Bandeira>
    {
        ["VISA"] = Bandeira.Visa,
        ["MASTERCARD"] = Bandeira.Mastercard,
        ["ELO"] = Bandeira.Elo,
        ["AMEX"] = Bandeira.Amex,
        ["HIPERCARD"] = Bandeira.Hipercard,
    };

    // [0-9] e \z, e não \d e $: \d aceita dígitos de outros alfabetos, e $ aceita uma quebra de linha no fim.
    [GeneratedRegex(@"^(?:[0-9]{1,3}(?:\.[0-9]{3})+|[0-9]+),[0-9]{2}\z")]
    private static partial Regex ValorEmReaisComVirgula();

    public static string? Texto(ContextoDaLinha linha, string coluna, string valor, int tamanhoMaximo)
    {
        if (valor.Length >= 1 && valor.Length <= tamanhoMaximo)
        {
            return valor;
        }

        linha.Erro(coluna, $"Use um texto de 1 a {tamanhoMaximo} caracteres, como V-000123.");
        return null;
    }

    public static DateTime? DataHora(ContextoDaLinha linha, string coluna, string valor, string formato, string mensagem)
    {
        if (DateTime.TryParseExact(valor, formato, CultureInfo.InvariantCulture, DateTimeStyles.None, out var resultado))
        {
            return resultado;
        }

        linha.Erro(coluna, mensagem);
        return null;
    }

    public static DateOnly? Data(ContextoDaLinha linha, string coluna, string valor, string formato, string mensagem)
    {
        if (DateOnly.TryParseExact(valor, formato, CultureInfo.InvariantCulture, DateTimeStyles.None, out var resultado))
        {
            return resultado;
        }

        linha.Erro(coluna, mensagem);
        return null;
    }

    /// <summary>Valor em reais, como <c>1.250,00</c> ou <c>12,50</c>: duas casas, o ponto de milhar opcional e bem colocado.</summary>
    public static decimal? ValorEmReais(ContextoDaLinha linha, string coluna, string valor, decimal minimo, decimal maximo)
    {
        if (!ValorEmReaisComVirgula().IsMatch(valor))
        {
            linha.Erro(coluna, "Use o valor com vírgula e duas casas, como 1.250,00 ou 12,50 (o ponto de milhar é opcional).");
            return null;
        }

        var numero = decimal.Parse(valor.Replace(".", "").Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        if (numero < minimo || numero > maximo)
        {
            linha.Erro(coluna, $"O valor deve estar entre {Reais(minimo)} e {Reais(maximo)}.");
            return null;
        }

        return numero;
    }

    /// <summary>Um dos valores fixos do layout, escrito exatamente como nele (com as mesmas maiúsculas e minúsculas).</summary>
    public static T? Opcao<T>(ContextoDaLinha linha, string coluna, string valor, IReadOnlyDictionary<string, T> opcoes)
        where T : struct
    {
        if (opcoes.TryGetValue(valor, out var resultado))
        {
            return resultado;
        }

        linha.Erro(coluna, $"Use um destes valores, escrito assim: {Lista(opcoes.Keys)}.");
        return null;
    }

    public static int? Inteiro(ContextoDaLinha linha, string coluna, string valor, int minimo, int maximo)
    {
        if (int.TryParse(valor, NumberStyles.None, CultureInfo.InvariantCulture, out var resultado)
            && resultado >= minimo && resultado <= maximo)
        {
            return resultado;
        }

        linha.Erro(coluna, $"Use um número inteiro de {minimo} a {maximo}, como {Math.Min(Math.Max(3, minimo), maximo)}.");
        return null;
    }

    /// <summary>Número só de dígitos, de 1 a <paramref name="digitosMaximos"/> (zeros à esquerda são aceitos: <c>004512</c> = 4512).</summary>
    public static long? Numero(ContextoDaLinha linha, string coluna, string valor, int digitosMaximos)
    {
        if (SoDigitos(valor, 1, digitosMaximos))
        {
            return long.Parse(valor, NumberStyles.None, CultureInfo.InvariantCulture);
        }

        linha.Erro(coluna, $"Use só dígitos, de 1 a {digitosMaximos}, como 004512.");
        return null;
    }

    public static bool SoDigitos(string valor, int minimo, int maximo)
        => valor.Length >= minimo && valor.Length <= maximo && valor.All(char.IsAsciiDigit);

    /// <summary>"1, 2 e 3" fica "1, 2 ou 3": a lista de valores aceitos, para as mensagens.</summary>
    public static string Lista(IEnumerable<string> valores)
    {
        var itens = valores.ToArray();
        return itens.Length == 1 ? itens[0] : $"{string.Join(", ", itens[..^1])} ou {itens[^1]}";
    }

    private static string Reais(decimal valor) => valor.ToString("#,##0.00", CultureInfo.InvariantCulture).Replace(',', '_').Replace('.', ',').Replace('_', '.');
}
