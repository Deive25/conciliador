using Conciliador.Medicao;

namespace Conciliador.Testes.Integracao.Medicao;

/// <summary>A leitura dos argumentos da ferramenta, sem container.</summary>
public sealed class ArgumentosTests
{
    [Fact]
    public void Argumentos_aceitam_as_duas_formas_e_recusam_o_que_nao_conhecem()
    {
        var lidos = Argumentos.Ler(["gerar", "--pasta", "x", "--vendas=500", "--mes", "2026-09"]);
        Assert.Equal("gerar", lidos.Comando);
        Assert.Equal("x", lidos.Obrigatorio("pasta"));
        Assert.Equal(500, lidos.Inteiro("vendas", 1));
        Assert.Equal(42, lidos.Inteiro("semente", 42));
        Assert.Equal(new DateOnly(2026, 9, 1), lidos.Mes("mes", default));

        Assert.Equal("medir", Argumentos.Ler([]).Comando);
        Assert.Equal("medir", Argumentos.Ler(["--repeticoes", "1"]).Comando);
        Assert.Throws<ArgumentException>(() => Argumentos.Ler(["gerar", "--pasta"]));
        Assert.Throws<ArgumentException>(() => Argumentos.Ler(["gerar", "--pasta", "a", "--pasta", "b"]));
        Assert.Throws<ArgumentException>(() => lidos.ExigirSoConhecidas("pasta"));
        Assert.Throws<ArgumentException>(() => Argumentos.Ler(["gerar", "--vendas", "abc"]).Inteiro("vendas", 1));
        Assert.Throws<ArgumentException>(() => Argumentos.Ler(["gerar", "--mes", "2026-13"]).Mes("mes", default));
    }
}
