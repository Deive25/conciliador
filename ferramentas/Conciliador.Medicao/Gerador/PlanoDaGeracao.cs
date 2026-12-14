namespace Conciliador.Medicao.Gerador;

/// <summary>
/// Quantos casos de cada tipo o gerador cria, só em função do número de vendas (plano do 1.6, decisão 5).
/// As taxas são "por 1.000 vendas no cartão". Com 1.000 vendas ou mais, todo tipo de divergência aparece ao menos uma vez.
/// </summary>
internal sealed record PlanoDaGeracao(
    int Vendas,
    int PixEDinheiro,
    int Cafe,
    int Unico,
    int VendaSemPagamento,
    int PagamentoSemVenda,
    int DadosDiferentes,
    int Taxa,
    int Prazo,
    int Dobro,
    int Estorno,
    int Cobrada,
    int ParesAConferir,
    int CanceladaEEstornada,
    int CanceladaSemTransacao,
    int EstornadaSemVenda)
{
    private const double ParteDePixEDinheiro = 0.08;

    public int Cartao => Vendas - PixEDinheiro;

    /// <summary>As vendas no cartão que ficam, depois dos casos especiais, no caso comum: casadas pelo NSU, tudo certo.</summary>
    public int Comuns =>
        Cartao - (Cafe + Unico + VendaSemPagamento + DadosDiferentes + Taxa + Prazo + Dobro + Estorno + Cobrada
            + (2 * ParesAConferir) + CanceladaEEstornada + CanceladaSemTransacao);

    /// <summary>As transações do extrato. A venda sem pagamento e a cancelada sem transação não têm nenhuma; o dobro tem duas.</summary>
    public int Transacoes =>
        Comuns + Cafe + Unico + DadosDiferentes + Taxa + Prazo + (2 * Dobro) + Estorno + Cobrada + (2 * ParesAConferir)
        + CanceladaEEstornada + PagamentoSemVenda + EstornadaSemVenda;

    /// <summary>As que podem ter de 1 a 12 parcelas. As outras têm sempre 1, para a conta das parcelas ser exata e simples.</summary>
    public int Flexiveis =>
        Comuns + Unico + DadosDiferentes + Taxa + Estorno + Cobrada + CanceladaEEstornada + PagamentoSemVenda + EstornadaSemVenda;

    public int MinimoDeParcelas => Transacoes;

    public int MaximoDeParcelas => (Transacoes - Flexiveis) + (12 * Flexiveis);

    /// <summary>Os NSUs usados: um por transação e um por venda com NSU que o extrato não tem (no máximo, uma por venda sem pagamento ou cancelada sem transação).</summary>
    public int NsusNecessarios => Transacoes + VendaSemPagamento + CanceladaSemTransacao;

    public static PlanoDaGeracao De(int vendas)
    {
        var pix = (int)Math.Round(vendas * ParteDePixEDinheiro, MidpointRounding.AwayFromZero);
        var cartao = vendas - pix;
        var minimo = vendas >= 1000 ? 1 : 0;

        int Contagem(double por1000) =>
            Math.Max(minimo, (int)Math.Round(cartao * por1000 / 1000.0, MidpointRounding.AwayFromZero));

        return new PlanoDaGeracao(
            vendas,
            pix,
            Cafe: Contagem(50),
            Unico: Contagem(20),
            VendaSemPagamento: Contagem(5),
            PagamentoSemVenda: Contagem(5),
            DadosDiferentes: Contagem(3),
            Taxa: Contagem(10),
            Prazo: Contagem(10),
            Dobro: Contagem(2),
            Estorno: Contagem(2),
            Cobrada: Contagem(2),
            ParesAConferir: Contagem(1),
            CanceladaEEstornada: Contagem(3),
            CanceladaSemTransacao: Contagem(3),
            EstornadaSemVenda: Contagem(3));
    }
}
