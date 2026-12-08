using Conciliador.Dominio.Conciliacoes;
using Conciliador.Dominio.Contratos;


namespace Conciliador.Testes.Unidade.Conciliacoes;

public class PeriodoTests
{
    [Fact]
    public void Periodo_de_um_dia_e_de_31_dias_valem()
    {
        Assert.Empty(new Periodo(new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 10)).Validar());
        Assert.Empty(new Periodo(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)).Validar());
    }

    [Theory]
    [InlineData("2026-11-10", "2026-11-09", "A data final não pode ser anterior à data inicial.")]
    [InlineData("2026-10-01", "2026-11-01", "O período pode ter no máximo 31 dias.")]
    public void Periodo_invalido_devolve_o_erro_do_campo_ate(string de, string ate, string mensagem)
    {
        var periodo = new Periodo(DateOnly.Parse(de), DateOnly.Parse(ate));

        var erro = Assert.Single(periodo.Validar());
        Assert.Equal("ate", erro.Campo);
        Assert.Equal(mensagem, erro.Mensagem);
    }

    [Fact]
    public void Executar_recusa_periodo_invalido()
    {
        var periodo = new Periodo(new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 1));

        Assert.Throws<ArgumentException>(() => Execucao.RodarTudo([], [], periodo));
    }

    [Fact]
    public void Executar_recusa_contrato_invalido()
    {
        var vazio = new Contrato([]);

        Assert.Throws<ArgumentException>(() => Execucao.RodarTudo([], [], contrato: vazio));
    }
}
