using Conciliador.Dominio.Contratos;
using Conciliador.Dominio.Vendas;

namespace Conciliador.Dominio.Conciliacoes;

/// <summary>Uma venda candidata, com o que o casamento descobre sobre ela.</summary>
internal sealed class VendaEmCasamento(Venda venda)
{
    public Venda Venda { get; } = venda;

    public DateTime Horario => Venda.DataHora;

    public DateOnly Data { get; } = DateOnly.FromDateTime(venda.DataHora);

    public Faixa Faixa { get; } = Faixas.Da(venda.Forma, venda.Parcelas);

    public TransacaoEmCasamento? Par { get; set; }

    public OrigemDoPar Origem { get; set; }

    /// <summary>Os NSUs candidatos, quando a venda caiu num grupo misto. Não nulo = a venda vira AConferir.</summary>
    public long[]? CandidatasDoAConferir { get; set; }
}

/// <summary>Uma transação candidata, com o par e a marca de "citada num AConferir".</summary>
internal sealed class TransacaoEmCasamento(Transacao transacao)
{
    public Transacao Transacao { get; } = transacao;

    public DateTime Horario => Transacao.DataHora;

    public VendaEmCasamento? Par { get; set; }

    public bool Citada { get; set; }
}

/// <summary>A chave da 2ª passada: valor, bandeira, faixa e número de parcelas.</summary>
internal readonly record struct ChaveDeCasamento(decimal Valor, Bandeira? Bandeira, Faixa Faixa, int Parcelas);

/// <summary>
/// As duas passadas do casamento (spec §4.5). Recebem as vendas e as transações já ordenadas por (horário, id/NSU)
/// e devolvem o resultado marcado nos próprios objetos. Nada aqui depende da ordem da entrada original.
/// </summary>
internal static class Casamento
{
    /// <summary>1ª passada: a venda com NSU casa com a transação de mesmo NSU, se ela ainda estiver livre.</summary>
    public static void PrimeiraPassada(IEnumerable<VendaEmCasamento> vendas, IReadOnlyDictionary<long, TransacaoEmCasamento> porNsu)
    {
        foreach (var venda in vendas)
        {
            if (venda.Venda.Nsu is { } nsu && porNsu.TryGetValue(nsu, out var transacao) && transacao.Par is null)
            {
                Parear(venda, transacao, OrigemDoPar.PeloNsu);
            }
        }
    }

    /// <summary>2ª passada: só com o que sobrou, por chave. As chaves não se misturam, então a ordem entre elas não importa.</summary>
    public static void SegundaPassada(
        IEnumerable<VendaEmCasamento> vendas,
        IEnumerable<TransacaoEmCasamento> transacoes,
        ToleranciasDoCasamento tolerancias)
    {
        var vendasPorChave = vendas
            .Where(v => v.Par is null)
            .GroupBy(v => new ChaveDeCasamento(v.Venda.Valor, v.Venda.Bandeira, v.Faixa, v.Venda.Parcelas))
            .ToDictionary(g => g.Key, g => g.ToList());
        var transacoesPorChave = transacoes
            .Where(t => t.Par is null)
            .GroupBy(t => new ChaveDeCasamento(t.Transacao.ValorBruto, t.Transacao.Bandeira, t.Transacao.Faixa, t.Transacao.TotalParcelas))
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var (chave, vendasDaChave) in vendasPorChave)
        {
            if (transacoesPorChave.TryGetValue(chave, out var transacoesDaChave))
            {
                CasarChave(vendasDaChave, transacoesDaChave, tolerancias);
            }
        }
    }

    private static void CasarChave(List<VendaEmCasamento> vendas, List<TransacaoEmCasamento> transacoes, ToleranciasDoCasamento tolerancias)
    {
        // Os pares claros saem em rodadas, cada uma sobre uma fotografia do que ainda está livre.
        while (vendas.Count > 0 && transacoes.Count > 0)
        {
            var temposDasVendas = vendas.Select(v => v.Horario).ToArray();
            var temposDasTransacoes = transacoes.Select(t => t.Horario).ToArray();
            var pareouVenda = new bool[vendas.Count];
            var pareouTransacao = new bool[transacoes.Count];
            var achou = false;

            var melhorDaTransacao = new int[transacoes.Count];
            for (var j = 0; j < transacoes.Count; j++)
            {
                melhorDaTransacao[j] = MaisProximaSemEmpate(temposDasVendas, temposDasTransacoes[j], tolerancias);
            }

            for (var i = 0; i < vendas.Count; i++)
            {
                var j = MaisProximaSemEmpate(temposDasTransacoes, temposDasVendas[i], tolerancias);
                if (j >= 0 && melhorDaTransacao[j] == i)
                {
                    Parear(vendas[i], transacoes[j], OrigemDoPar.PelosAtributos);
                    pareouVenda[i] = true;
                    pareouTransacao[j] = true;
                    achou = true;
                }
            }

            if (!achou)
            {
                break;
            }

            vendas = vendas.Where((_, i) => !pareouVenda[i]).ToList();
            transacoes = transacoes.Where((_, j) => !pareouTransacao[j]).ToList();
        }

        if (vendas.Count > 0 && transacoes.Count > 0)
        {
            ResolverGrupos(vendas, transacoes, tolerancias);
        }
    }

    /// <summary>
    /// O que sobra com candidatas forma grupos. Como a janela é simétrica e as listas estão ordenadas por horário,
    /// as candidatas de cada venda são um trecho contínuo das transações, e os grupos são os blocos de trechos que
    /// se tocam (sem montar o grafo venda a venda).
    /// </summary>
    private static void ResolverGrupos(List<VendaEmCasamento> vendas, List<TransacaoEmCasamento> transacoes, ToleranciasDoCasamento tolerancias)
    {
        var tempos = transacoes.Select(t => t.Horario).ToArray();
        var livre = new bool[transacoes.Count];
        Array.Fill(livre, true);

        var bloco = new List<(VendaEmCasamento Venda, int Inicio, int Fim)>();
        var fimDoBloco = 0;

        foreach (var venda in vendas)
        {
            var inicio = PrimeiroNaoMenorQue(tempos, venda.Horario - tolerancias.JanelaDeCandidatas);
            var fim = PrimeiroMaiorQue(tempos, venda.Horario + tolerancias.JanelaDeCandidatas);
            if (inicio >= fim)
            {
                continue;
            }

            if (bloco.Count > 0 && inicio >= fimDoBloco)
            {
                ResolverBloco(bloco, transacoes, livre);
                bloco.Clear();
            }

            fimDoBloco = bloco.Count == 0 ? fim : Math.Max(fimDoBloco, fim);
            bloco.Add((venda, inicio, fim));
        }

        if (bloco.Count > 0)
        {
            ResolverBloco(bloco, transacoes, livre);
        }
    }

    private static void ResolverBloco(
        List<(VendaEmCasamento Venda, int Inicio, int Fim)> bloco,
        List<TransacaoEmCasamento> transacoes,
        bool[] livre)
    {
        var primeiroInicio = bloco[0].Inicio;
        var ultimoFim = bloco.Max(b => b.Fim);
        var situacao = bloco[0].Venda.Venda.Situacao;
        var estorno = transacoes[primeiroInicio].Transacao.Estornada;

        var homogeneo = bloco.All(b => b.Venda.Venda.Situacao == situacao)
            && Enumerable.Range(primeiroInicio, ultimoFim - primeiroInicio).All(k => transacoes[k].Transacao.Estornada == estorno);

        foreach (var (venda, inicio, fim) in bloco)
        {
            if (homogeneo)
            {
                // Qualquer escolha dá o mesmo resultado: a venda, em ordem, fica com a candidata livre mais cedo.
                for (var k = inicio; k < fim; k++)
                {
                    if (livre[k])
                    {
                        livre[k] = false;
                        Parear(venda, transacoes[k], OrigemDoPar.PelosAtributos);
                        break;
                    }
                }
            }
            else
            {
                venda.CandidatasDoAConferir = [.. Enumerable.Range(inicio, fim - inicio).Select(k => transacoes[k].Transacao.Nsu).Order()];
                for (var k = inicio; k < fim; k++)
                {
                    transacoes[k].Citada = true;
                }
            }
        }
    }

    /// <summary>
    /// O índice da candidata mais próxima do alvo, ou -1 se não há candidata (a mais de 24 h) ou se há empate (outra
    /// candidata a até 2 min a mais da distância mínima). A segunda mais próxima está entre os dois vizinhos de cada lado.
    /// </summary>
    private static int MaisProximaSemEmpate(DateTime[] tempos, DateTime alvo, ToleranciasDoCasamento tolerancias)
    {
        var posicao = PrimeiroNaoMenorQue(tempos, alvo);
        var melhor = -1;
        var distanciaDaMelhor = TimeSpan.MaxValue;
        var distanciaDaSegunda = TimeSpan.MaxValue;

        for (var indice = posicao - 2; indice <= posicao + 1; indice++)
        {
            if (indice < 0 || indice >= tempos.Length)
            {
                continue;
            }

            var distancia = (tempos[indice] - alvo).Duration();
            if (distancia > tolerancias.JanelaDeCandidatas)
            {
                continue;
            }

            if (distancia < distanciaDaMelhor)
            {
                distanciaDaSegunda = distanciaDaMelhor;
                distanciaDaMelhor = distancia;
                melhor = indice;
            }
            else if (distancia < distanciaDaSegunda)
            {
                distanciaDaSegunda = distancia;
            }
        }

        var temSegunda = distanciaDaSegunda != TimeSpan.MaxValue;
        return melhor >= 0 && !(temSegunda && distanciaDaSegunda - distanciaDaMelhor <= tolerancias.Empate) ? melhor : -1;
    }

    private static void Parear(VendaEmCasamento venda, TransacaoEmCasamento transacao, OrigemDoPar origem)
    {
        venda.Par = transacao;
        venda.Origem = origem;
        transacao.Par = venda;
    }

    /// <summary>Primeiro índice com tempo &gt;= alvo (ou o tamanho, se não há).</summary>
    internal static int PrimeiroNaoMenorQue(DateTime[] tempos, DateTime alvo)
    {
        int baixo = 0, alto = tempos.Length;
        while (baixo < alto)
        {
            var meio = (baixo + alto) / 2;
            if (tempos[meio] < alvo)
            {
                baixo = meio + 1;
            }
            else
            {
                alto = meio;
            }
        }

        return baixo;
    }

    /// <summary>Primeiro índice com tempo &gt; alvo (ou o tamanho, se não há).</summary>
    private static int PrimeiroMaiorQue(DateTime[] tempos, DateTime alvo)
    {
        int baixo = 0, alto = tempos.Length;
        while (baixo < alto)
        {
            var meio = (baixo + alto) / 2;
            if (tempos[meio] <= alvo)
            {
                baixo = meio + 1;
            }
            else
            {
                alto = meio;
            }
        }

        return baixo;
    }
}
