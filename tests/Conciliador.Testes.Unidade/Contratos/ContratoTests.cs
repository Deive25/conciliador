using Conciliador.Dominio;
using Conciliador.Dominio.Conciliacoes;
using Conciliador.Dominio.Contratos;
using Conciliador.Dominio.Recebiveis;
using Conciliador.Dominio.Vendas;

namespace Conciliador.Testes.Unidade.Contratos;

public class ContratoTests
{
    [Theory]
    [InlineData(Modalidade.Debito, 1, Faixa.Debito)]
    [InlineData(Modalidade.Credito, 1, Faixa.CreditoAVista)]
    [InlineData(Modalidade.Credito, 2, Faixa.Parcelado2a6)]
    [InlineData(Modalidade.Credito, 6, Faixa.Parcelado2a6)]
    [InlineData(Modalidade.Credito, 7, Faixa.Parcelado7a12)]
    [InlineData(Modalidade.Credito, 12, Faixa.Parcelado7a12)]
    public void Faixa_sai_da_modalidade_e_das_parcelas(Modalidade modalidade, int parcelas, Faixa esperada)
    {
        Assert.Equal(esperada, Faixas.Da(modalidade, parcelas));

        // O lado da loja usa a mesma regra, com a forma de pagamento.
        var forma = modalidade == Modalidade.Debito ? FormaDePagamento.Debito : FormaDePagamento.Credito;
        Assert.Equal(esperada, Faixas.Da(forma, parcelas));
    }

    [Theory]
    [InlineData(FormaDePagamento.Pix)]
    [InlineData(FormaDePagamento.Dinheiro)]
    public void Pix_e_dinheiro_nao_tem_faixa(FormaDePagamento forma)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Faixas.Da(forma, 1));
    }

    [Theory]
    [InlineData(150.00, 2.99, 4.49)]
    [InlineData(416.67, 3.49, 14.54)]
    [InlineData(416.66, 3.49, 14.54)]
    public void Taxa_esperada_arredonda_meio_para_cima(double bruto, double taxa, double esperada)
    {
        var condicao = new CondicaoDoContrato(Bandeira.Visa, Faixa.CreditoAVista, (decimal)taxa, 30);

        Assert.Equal((decimal)esperada, condicao.TaxaEsperada((decimal)bruto));
    }

    [Theory]
    [InlineData("4.49", "4.50", true)]
    [InlineData("4.49", "4.48", true)]
    [InlineData("4.49", "4.51", false)]
    [InlineData("4.49", "4.47", false)]
    public void Folga_da_taxa_e_de_um_centavo(string esperada, string cobrada, bool aceita)
    {
        var tolerancias = ToleranciasDoCasamento.Padrao;

        Assert.Equal(aceita, tolerancias.TaxaAceita(decimal.Parse(esperada, System.Globalization.CultureInfo.InvariantCulture), decimal.Parse(cobrada, System.Globalization.CultureInfo.InvariantCulture)));
    }

    private static CondicaoDoContrato Cond(Bandeira b = Bandeira.Visa, Faixa f = Faixa.Debito, decimal taxa = 1.49m, int prazo = 1) =>
        new(b, f, taxa, prazo);

    public static TheoryData<string, CondicaoDoContrato[], string, string> ContratosInvalidos => new()
    {
        { "taxa negativa", [Cond(taxa: -0.01m)], "condicoes[0].taxa", "A taxa deve ficar entre 0 e 20." },
        { "taxa acima de 20", [Cond(taxa: 20.01m)], "condicoes[0].taxa", "A taxa deve ficar entre 0 e 20." },
        { "taxa com 3 casas", [Cond(taxa: 1.495m)], "condicoes[0].taxa", "A taxa deve ter no máximo 2 casas decimais." },
        { "prazo negativo", [Cond(prazo: -1)], "condicoes[0].prazoDias", "O prazo deve ficar entre 0 e 365 dias." },
        { "prazo de 366", [Cond(prazo: 366)], "condicoes[0].prazoDias", "O prazo deve ficar entre 0 e 365 dias." },
        {
            "par repetido",
            [Cond(), Cond(Bandeira.Elo), Cond(Bandeira.Elo, Faixa.Debito, 2m, 5), Cond(Bandeira.Visa)],
            "condicoes[3]", "A condição de VISA em Debito está repetida."
        },
        { "nenhuma condição", [], "condicoes", "O contrato precisa de ao menos uma condição." },
    };

    [Theory]
    [MemberData(nameof(ContratosInvalidos))]
    public void Contrato_invalido(string caso, CondicaoDoContrato[] condicoes, string campo, string mensagem)
    {
        var erros = new Contrato(condicoes).Validar();

        var erro = Assert.Single(erros, e => e.Campo == campo);
        Assert.Equal(mensagem, erro.Mensagem);
        _ = caso;
    }

    [Theory]
    [InlineData("0")]
    [InlineData("20")]
    [InlineData("20.00")]
    [InlineData("0.01")]
    public void Taxa_nos_limites_e_valida(string taxa)
    {
        var condicao = Cond(taxa: decimal.Parse(taxa, System.Globalization.CultureInfo.InvariantCulture), prazo: 365);

        Assert.Empty(new Contrato([condicao]).Validar());
        Assert.Empty(new Contrato([Cond(prazo: 0)]).Validar());
    }

    [Fact]
    public void Validacao_devolve_todos_os_erros_de_uma_vez()
    {
        var contrato = new Contrato([Cond(taxa: 25m, prazo: 400), Cond(Bandeira.Elo, taxa: -1m), Cond(taxa: 1m, prazo: 1)]);

        var campos = contrato.Validar().Select(e => e.Campo).ToArray();

        Assert.Equal(["condicoes[0].taxa", "condicoes[0].prazoDias", "condicoes[1].taxa", "condicoes[2]"], campos);
    }

    [Fact]
    public void Exemplo_tem_as_20_condicoes_da_tabela()
    {
        var exemplo = Contrato.Exemplo;

        Assert.Empty(exemplo.Validar());
        Assert.Equal(20, exemplo.Condicoes.Count);
        Assert.Equal(20, exemplo.Condicoes.Select(c => (c.Bandeira, c.Faixa)).Distinct().Count());

        // A tabela de docs/formatos.md: taxa de VISA e MASTERCARD, taxa das outras três e prazo da faixa.
        (Faixa Faixa, decimal Principais, decimal Outras, int Prazo)[] tabela =
        [
            (Faixa.Debito, 1.49m, 1.99m, 1),
            (Faixa.CreditoAVista, 2.99m, 3.49m, 30),
            (Faixa.Parcelado2a6, 3.49m, 3.99m, 30),
            (Faixa.Parcelado7a12, 3.99m, 4.49m, 30),
        ];
        foreach (var bandeira in Enum.GetValues<Bandeira>())
        {
            foreach (var linha in tabela)
            {
                var condicao = exemplo.Condicao(bandeira, linha.Faixa);

                Assert.NotNull(condicao);
                Assert.Equal(bandeira is Bandeira.Visa or Bandeira.Mastercard ? linha.Principais : linha.Outras, condicao.Taxa);
                Assert.Equal(linha.Prazo, condicao.PrazoDias);
            }
        }
    }

    [Fact]
    public void Condicao_que_o_contrato_nao_tem_devolve_nulo()
    {
        var contrato = new Contrato([Cond()]);

        Assert.NotNull(contrato.Condicao(Bandeira.Visa, Faixa.Debito));
        Assert.Null(contrato.Condicao(Bandeira.Visa, Faixa.CreditoAVista));
    }
}
