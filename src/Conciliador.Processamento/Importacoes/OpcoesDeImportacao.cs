using Microsoft.Extensions.Configuration;

namespace Conciliador.Processamento.Importacoes;

/// <summary>Configuração do envio (seção <c>Importacao</c>).</summary>
public sealed class OpcoesDeImportacao
{
    public const long TamanhoMaximoPadrao = 200L * 1024 * 1024;

    /// <summary>Pasta onde os arquivos esperam o processamento. A API e o Worker precisam enxergar a mesma.</summary>
    public required string PastaDeEntrada { get; init; }

    public required long TamanhoMaximoEmBytes { get; init; }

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
        };
    }
}
