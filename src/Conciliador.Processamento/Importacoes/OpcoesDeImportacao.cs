using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace Conciliador.Processamento.Importacoes;

/// <summary>Configuração do envio (seção <c>Importacao</c>).</summary>
public sealed class OpcoesDeImportacao
{
    public const long TamanhoMaximoPadrao = 200L * 1024 * 1024;

    public static readonly TimeSpan TempoLimiteDoComandoPadrao = TimeSpan.FromMinutes(10);

    /// <summary>Pasta onde os arquivos esperam o processamento. A API e o Worker precisam enxergar a mesma.</summary>
    public required string PastaDeEntrada { get; init; }

    public required long TamanhoMaximoEmBytes { get; init; }

    /// <summary>Quanto cada comando da importação (e cada <c>COPY</c>) pode esperar o banco. A seção <c>Importacao:TempoLimiteDoComando</c>.</summary>
    public required TimeSpan TempoLimiteDoComando { get; init; }

    public static OpcoesDeImportacao De(IConfiguration configuracao)
    {
        var secao = configuracao.GetSection("Importacao");
        var pasta = secao["PastaDeEntrada"];
        return new OpcoesDeImportacao
        {
            PastaDeEntrada = string.IsNullOrWhiteSpace(pasta)
                ? Path.Combine(Path.GetTempPath(), "conciliador", "entrada")
                : pasta,
            TamanhoMaximoEmBytes = long.TryParse(secao["TamanhoMaximoEmBytes"], out var tamanho) && tamanho > 0
                ? tamanho
                : TamanhoMaximoPadrao,
            TempoLimiteDoComando = TimeSpan.TryParse(secao["TempoLimiteDoComando"], CultureInfo.InvariantCulture, out var limite) && limite > TimeSpan.Zero
                ? limite
                : TempoLimiteDoComandoPadrao,
        };
    }
}
