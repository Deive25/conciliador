using Conciliador.Dominio;

namespace Conciliador.Testes.Unidade;

public class CalendarioDePagamentoTests
{
    [Fact]
    public void Debito_D1_na_sexta_vence_na_segunda()
    {
        // Sexta 06/11/2026 + 1 dia = sábado, que passa para a segunda 09/11/2026.
        var vencimento = CalendarioDePagamento.Vencimento(new DateOnly(2026, 11, 6), prazoDias: 1, parcela: 1);

        Assert.Equal(new DateOnly(2026, 11, 9), vencimento);
    }

    [Fact]
    public void Dia_util_nao_muda()
    {
        // Terça 03/11/2026 + 30 dias = quinta 03/12/2026.
        var vencimento = CalendarioDePagamento.Vencimento(new DateOnly(2026, 11, 3), prazoDias: 30, parcela: 1);

        Assert.Equal(new DateOnly(2026, 12, 3), vencimento);
    }

    [Fact]
    public void Domingo_passa_para_segunda()
    {
        // Quarta 04/11/2026 + 4 dias = domingo 08/11/2026, que passa para a segunda 09/11/2026.
        var vencimento = CalendarioDePagamento.Vencimento(new DateOnly(2026, 11, 4), prazoDias: 4, parcela: 1);

        Assert.Equal(DayOfWeek.Sunday, new DateOnly(2026, 11, 8).DayOfWeek);
        Assert.Equal(new DateOnly(2026, 11, 9), vencimento);
    }

    [Fact]
    public void Parcela_soma_30_dias_por_parcela()
    {
        // Terça 03/11/2026 + 30 + 60 = 03/11 + 90 dias = segunda 01/02/2027: dia útil, não muda.
        var dia = CalendarioDePagamento.Vencimento(new DateOnly(2026, 11, 3), prazoDias: 30, parcela: 3);
        Assert.Equal(new DateOnly(2027, 2, 1), dia);
        Assert.Equal(new DateOnly(2026, 11, 3).AddDays(90), dia);

        // Com prazo 29, a parcela 3 cai em domingo 31/01/2027 e passa para a segunda 01/02/2027.
        var domingo = CalendarioDePagamento.Vencimento(new DateOnly(2026, 11, 3), prazoDias: 29, parcela: 3);
        Assert.Equal(new DateOnly(2027, 2, 1), domingo);
    }

    [Fact]
    public void Prazo_zero_no_sabado_vence_na_segunda()
    {
        // Sábado 07/11/2026, prazo 0: vence na segunda 09/11/2026.
        var vencimento = CalendarioDePagamento.Vencimento(new DateOnly(2026, 11, 7), prazoDias: 0, parcela: 1);

        Assert.Equal(new DateOnly(2026, 11, 9), vencimento);
    }

    [Fact]
    public void Virada_de_ano()
    {
        // Quarta 16/12/2026 + 30 dias = sexta 15/01/2027.
        var vencimento = CalendarioDePagamento.Vencimento(new DateOnly(2026, 12, 16), prazoDias: 30, parcela: 1);

        Assert.Equal(new DateOnly(2027, 1, 15), vencimento);
    }

    [Theory]
    [InlineData(-1, 1, "prazoDias")]
    [InlineData(366, 1, "prazoDias")]
    [InlineData(30, 0, "parcela")]
    [InlineData(30, 13, "parcela")]
    public void Parametros_fora_da_faixa_lancam(int prazoDias, int parcela, string parametro)
    {
        var erro = Assert.Throws<ArgumentOutOfRangeException>(
            () => CalendarioDePagamento.Vencimento(new DateOnly(2026, 11, 3), prazoDias, parcela));

        Assert.Equal(parametro, erro.ParamName);
    }
}
