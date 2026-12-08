using Conciliador.Dominio;
using Conciliador.Dominio.Conciliacoes;
using Conciliador.Dominio.Recebiveis;

using static Conciliador.Testes.Unidade.Conciliacoes.Construtores;

namespace Conciliador.Testes.Unidade.Conciliacoes;

public class TransacaoTests
{
    [Fact]
    public void Transacao_soma_o_bruto_e_fica_estornada_com_qualquer_parcela_estornada()
    {
        var parcelas = Parcelas(1, bruto: 1250m, total: 3);
        Assert.Equal([416.67m, 416.67m, 416.66m], parcelas.Select(p => p.ValorBruto));

        var normal = Transacao.Montar(parcelas);

        Assert.Equal(1250m, normal.ValorBruto);
        Assert.Equal(parcelas.Sum(p => p.Taxa), normal.Taxa);
        Assert.Equal(parcelas.Sum(p => p.ValorLiquido), normal.ValorLiquido);
        Assert.False(normal.Estornada);
        Assert.False(normal.Inconsistente);

        parcelas[1] = parcelas[1] with { Situacao = SituacaoDaParcela.Estornada };
        Assert.True(Transacao.Montar(parcelas).Estornada);
    }

    [Fact]
    public void Transacao_nao_depende_da_ordem_das_parcelas()
    {
        var parcelas = Parcelas(1, bruto: 300m, total: 3);

        var a = Transacao.Montar(parcelas);
        var b = Transacao.Montar(parcelas.Reverse());

        Assert.Equal(a.Parcelas.Select(p => p.Numero), b.Parcelas.Select(p => p.Numero));
        Assert.Equal((a.ValorBruto, a.Inconsistente, a.DataHora), (b.ValorBruto, b.Inconsistente, b.DataHora));
    }

    public static TheoryData<string, Func<Parcela[], Parcela[]>> Inconsistencias => new()
    {
        { "falta uma parcela", p => [p[0], p[2]] },
        { "falta a primeira", p => [p[1], p[2]] },
        { "uma parcela passa do total", p => [p[0], p[1], p[2] with { Numero = 4 }] },
        { "parcela repetida", p => [p[0], p[1], p[1]] },
        { "autorização diferente", p => [p[0], p[1] with { Autorizacao = "OUTRA" }, p[2]] },
        { "data e hora diferentes", p => [p[0], p[1] with { DataHoraVenda = p[1].DataHoraVenda.AddMinutes(1) }, p[2]] },
        { "bandeira diferente", p => [p[0], p[1] with { Bandeira = Bandeira.Elo }, p[2]] },
        { "modalidade diferente", p => [p[0], p[1] with { Modalidade = Modalidade.Debito }, p[2]] },
        { "total diferente", p => [p[0], p[1] with { TotalParcelas = 4 }, p[2]] },
        { "final do cartão diferente", p => [p[0], p[1] with { FinalCartao = "9999" }, p[2]] },
    };

    [Theory]
    [MemberData(nameof(Inconsistencias))]
    public void Transacao_inconsistente(string caso, Func<Parcela[], Parcela[]> estraga)
    {
        var parcelas = estraga(Parcelas(1, bruto: 300m, total: 3));

        Assert.True(Transacao.Montar(parcelas).Inconsistente, caso);
    }

    [Fact]
    public void Data_da_inconsistente_e_a_mais_cedo()
    {
        var parcelas = Parcelas(1, bruto: 300m, total: 3);
        var cedo = Base.AddHours(-5);
        parcelas[2] = parcelas[2] with { DataHoraVenda = cedo };

        var transacao = Transacao.Montar(parcelas);

        Assert.True(transacao.Inconsistente);
        Assert.Equal(cedo, transacao.DataHora);
    }

    [Fact]
    public void Agrupar_junta_as_parcelas_pelo_nsu()
    {
        var parcelas = Parcelas(2, bruto: 100m, total: 2).Concat(Parcelas(1, bruto: 50m)).Reverse().ToArray();

        var transacoes = Transacao.Agrupar(parcelas);

        Assert.Equal([1L, 2L], transacoes.Select(t => t.Nsu));
        Assert.Equal([50m, 100m], transacoes.Select(t => t.ValorBruto));
    }
}
