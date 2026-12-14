using System.Globalization;

namespace Conciliador.Medicao;

/// <summary>Os argumentos da linha de comando, lidos à mão: um comando (<c>gerar</c> ou <c>medir</c>) e opções <c>--nome valor</c> ou <c>--nome=valor</c>.</summary>
public sealed class Argumentos
{
    private readonly Dictionary<string, string> _opcoes;

    private Argumentos(string comando, Dictionary<string, string> opcoes)
    {
        Comando = comando;
        _opcoes = opcoes;
    }

    /// <summary>O comando. Sem nenhum, é <c>medir</c>.</summary>
    public string Comando { get; }

    /// <exception cref="ArgumentException">Uma opção sem valor, repetida ou fora do formato.</exception>
    public static Argumentos Ler(IReadOnlyList<string> argumentos)
    {
        var comando = "medir";
        var inicio = 0;
        if (argumentos.Count > 0 && !argumentos[0].StartsWith("--", StringComparison.Ordinal))
        {
            comando = argumentos[0];
            inicio = 1;
        }

        var opcoes = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = inicio; i < argumentos.Count; i++)
        {
            var argumento = argumentos[i];
            if (!argumento.StartsWith("--", StringComparison.Ordinal) || argumento.Length == 2)
            {
                throw new ArgumentException($"Argumento inesperado: {argumento}. As opções têm a forma --nome valor.");
            }

            string nome;
            string valor;
            var igual = argumento.IndexOf('=', StringComparison.Ordinal);
            if (igual > 0)
            {
                nome = argumento[2..igual];
                valor = argumento[(igual + 1)..];
            }
            else if (i + 1 < argumentos.Count && !argumentos[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                nome = argumento[2..];
                valor = argumentos[++i];
            }
            else
            {
                throw new ArgumentException($"A opção {argumento} precisa de um valor.");
            }

            if (!opcoes.TryAdd(nome, valor))
            {
                throw new ArgumentException($"A opção --{nome} foi informada duas vezes.");
            }
        }

        return new Argumentos(comando, opcoes);
    }

    /// <summary>Recusa as opções que o comando não conhece, para um erro de digitação não passar em silêncio.</summary>
    public void ExigirSoConhecidas(params string[] nomes)
    {
        var desconhecida = _opcoes.Keys.FirstOrDefault(k => !nomes.Contains(k));
        if (desconhecida is not null)
        {
            throw new ArgumentException($"Opção desconhecida para o comando {Comando}: --{desconhecida}. Opções: {string.Join(", ", nomes.Select(n => "--" + n))}.");
        }
    }

    public string? Texto(string nome) => _opcoes.GetValueOrDefault(nome);

    public string Obrigatorio(string nome) =>
        Texto(nome) ?? throw new ArgumentException($"Informe --{nome}.");

    public int Inteiro(string nome, int padrao)
    {
        if (Texto(nome) is not { } texto)
        {
            return padrao;
        }

        return int.TryParse(texto, NumberStyles.None, CultureInfo.InvariantCulture, out var valor)
            ? valor
            : throw new ArgumentException($"--{nome} deve ser um número inteiro, mas veio '{texto}'.");
    }

    /// <summary>O mês no formato <c>aaaa-MM</c>, devolvido como o dia 1.</summary>
    public DateOnly Mes(string nome, DateOnly padrao)
    {
        if (Texto(nome) is not { } texto)
        {
            return padrao;
        }

        return DateOnly.TryParseExact(texto + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var mes)
            ? mes
            : throw new ArgumentException($"--{nome} deve ser um mês no formato aaaa-MM, como 2026-11, mas veio '{texto}'.");
    }
}
