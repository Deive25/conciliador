using System.Text.Json;
using Conciliador.Dominio.Conciliacoes;

namespace Conciliador.Processamento.Conciliacoes;

/// <summary>
/// A volta do detalhe gravado em <c>jsonb</c> para o record do domínio. O JSON não guarda o tipo concreto, então o tipo da
/// divergência decide qual record ler, com as mesmas opções que o gravaram (<see cref="ExecutorDeConciliacoes.OpcoesDoJson"/>).
/// </summary>
public static class DivergenciaLida
{
    public static DetalheDaDivergencia? LerDetalhe(TipoDeDivergencia tipo, string? json)
    {
        if (json is null)
        {
            return null;
        }

        var opcoes = ExecutorDeConciliacoes.OpcoesDoJson;
        return tipo switch
        {
            TipoDeDivergencia.DadosDiferentes => JsonSerializer.Deserialize<DetalheDadosDiferentes>(json, opcoes),
            TipoDeDivergencia.TaxaDiferente => JsonSerializer.Deserialize<DetalheTaxaDiferente>(json, opcoes),
            TipoDeDivergencia.ForaDoPrazo => JsonSerializer.Deserialize<DetalheForaDoPrazo>(json, opcoes),
            TipoDeDivergencia.PossivelCobrancaEmDobro => JsonSerializer.Deserialize<DetalheCobrancaEmDobro>(json, opcoes),
            TipoDeDivergencia.AConferir => JsonSerializer.Deserialize<DetalheAConferir>(json, opcoes),
            _ => null,
        };
    }

    public static Divergencia ParaODominio(TipoDeDivergencia tipo, DateOnly data, string? idVenda, long[] nsus, decimal valor, string? detalhe) =>
        new(tipo, data, idVenda, nsus, valor, LerDetalhe(tipo, detalhe));
}
