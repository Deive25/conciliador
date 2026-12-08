using Conciliador.Dominio.Conciliacoes;
using Conciliador.Dominio.Contratos;
using Conciliador.Dominio.Recebiveis;
using Conciliador.Dominio.Vendas;

namespace Conciliador.Testes.Unidade.Conciliacoes;

/// <summary>Atalhos para chamar a conciliação nos testes.</summary>
internal static class Execucao
{
    public static readonly Periodo Novembro = new(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));

    public static ResultadoDaConciliacao RodarTudo(
        IEnumerable<Venda> vendas,
        IEnumerable<Parcela> parcelas,
        Periodo? periodo = null,
        Contrato? contrato = null) =>
        Conciliacao.Executar(periodo ?? Novembro, vendas, parcelas, contrato ?? Contrato.Exemplo, ToleranciasDoCasamento.Padrao);

    public static ResultadoDaConciliacao Rodar(Venda[] vendas, params Parcela[][] transacoes) =>
        RodarTudo(vendas, transacoes.SelectMany(t => t));

    public static ResultadoDaConciliacao Rodar(Venda[] vendas, Periodo periodo, params Parcela[][] transacoes) =>
        RodarTudo(vendas, transacoes.SelectMany(t => t), periodo);

    /// <summary>O tipo, o id_venda e os NSUs de cada divergência, como no gabarito.</summary>
    public static string[] Resumida(ResultadoDaConciliacao resultado) =>
        resultado.Divergencias.Select(d => $"{d.Tipo};{d.IdVenda};{string.Join(' ', d.Nsus)}").ToArray();
}
