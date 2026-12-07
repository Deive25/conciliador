using Conciliador.Processamento.Importacoes;
using Microsoft.Extensions.Configuration;

namespace Conciliador.Testes.Integracao;

public class OpcoesDeImportacaoTests
{
    private static TimeSpan Limite(string? valor)
    {
        var dados = valor is null
            ? new Dictionary<string, string?>()
            : new Dictionary<string, string?> { ["Importacao:TempoLimiteDoComando"] = valor };
        var configuracao = new ConfigurationBuilder().AddInMemoryCollection(dados).Build();
        return OpcoesDeImportacao.De(configuracao).TempoLimiteDoComando;
    }

    [Fact]
    public void Sem_configuracao_o_padrao_e_10_minutos() =>
        Assert.Equal(TimeSpan.FromMinutes(10), Limite(null));

    [Fact]
    public void Valor_valido_e_usado() =>
        Assert.Equal(TimeSpan.FromSeconds(90), Limite("00:01:30"));

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("00:00:00")]
    [InlineData("-00:00:05")]
    public void Valor_invalido_ou_nao_positivo_volta_ao_padrao(string valor) =>
        Assert.Equal(TimeSpan.FromMinutes(10), Limite(valor));
}
