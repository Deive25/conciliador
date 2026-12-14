using Conciliador.Dominio.Conciliacoes;

namespace Conciliador.Medicao.Execucao;

/// <summary>Compara o resumo esperado pelo gerador com o que a conciliação gravou.</summary>
public static class ConferenciaDoResumo
{
    /// <summary>As diferenças entre o resumo esperado e o obtido, uma por linha. Vazia quando os dois são iguais.</summary>
    public static IReadOnlyList<string> Diferencas(ResumoDaConciliacao esperado, ResumoDaConciliacao obtido)
    {
        var diferencas = new List<string>();

        void Comparar<T>(string campo, T valorEsperado, T valorObtido)
        {
            if (!EqualityComparer<T>.Default.Equals(valorEsperado, valorObtido))
            {
                diferencas.Add($"{campo}: esperado {valorEsperado}, obtido {valorObtido}");
            }
        }

        Comparar("vendas no cartão (quantidade)", esperado.Vendas.Quantidade, obtido.Vendas.Quantidade);
        Comparar("vendas no cartão (valor)", esperado.Vendas.Valor, obtido.Vendas.Valor);
        Comparar("transações (quantidade)", esperado.Transacoes.Quantidade, obtido.Transacoes.Quantidade);
        Comparar("transações (bruto)", esperado.Transacoes.Bruto, obtido.Transacoes.Bruto);
        Comparar("transações (taxa)", esperado.Transacoes.Taxa, obtido.Transacoes.Taxa);
        Comparar("transações (líquido)", esperado.Transacoes.Liquido, obtido.Transacoes.Liquido);
        Comparar("pares pelo NSU", esperado.ParesPeloNsu, obtido.ParesPeloNsu);
        Comparar("pares pelos atributos", esperado.ParesPelosAtributos, obtido.ParesPelosAtributos);
        Comparar("transações sem condição no contrato", esperado.TransacoesSemCondicao, obtido.TransacoesSemCondicao);

        foreach (var tipo in Enum.GetValues<TipoDeDivergencia>())
        {
            var doEsperado = esperado.Divergencias.FirstOrDefault(t => t.Tipo == tipo);
            var doObtido = obtido.Divergencias.FirstOrDefault(t => t.Tipo == tipo);
            Comparar($"{tipo} (quantidade)", doEsperado?.Quantidade ?? 0, doObtido?.Quantidade ?? 0);
            Comparar($"{tipo} (valor)", doEsperado?.Valor ?? 0m, doObtido?.Valor ?? 0m);
        }

        return diferencas;
    }
}
