using System.Globalization;

using Conciliador.Dominio.Contratos;
using Conciliador.Dominio.Recebiveis;
using Conciliador.Dominio.Vendas;

namespace Conciliador.Dominio.Conciliacoes;

/// <summary>
/// O casamento das vendas da loja com o extrato da adquirente (spec §4.5 a §4.7). É uma função pura: sem banco,
/// sem arquivo e sem relógio. A mesma entrada, em qualquer ordem, dá o mesmo resultado.
/// </summary>
public static class Conciliacao
{
    private const string MotivoInconsistente = "parcelas inconsistentes entre importações";
    private const string MotivoEmpate = "empate entre transações candidatas: a escolha mudaria o resultado";

    /// <summary>
    /// Casa as vendas com as parcelas do <paramref name="periodo"/>. Filtra ela mesma: só crédito e débito entram, e as
    /// candidatas são as vendas e as transações de <c>de − 1</c> a <c>ate + 1</c>. Só as divergências cuja data cai no
    /// período são devolvidas.
    /// </summary>
    /// <exception cref="ArgumentException">O período ou o contrato é inválido (use <c>Validar()</c> antes).</exception>
    public static ResultadoDaConciliacao Executar(
        Periodo periodo,
        IEnumerable<Venda> vendas,
        IEnumerable<Parcela> parcelas,
        Contrato contrato,
        ToleranciasDoCasamento tolerancias)
    {
        ArgumentNullException.ThrowIfNull(vendas);
        ArgumentNullException.ThrowIfNull(parcelas);
        ArgumentNullException.ThrowIfNull(contrato);
        ArgumentNullException.ThrowIfNull(tolerancias);
        ExigirValido(periodo.Validar(), nameof(periodo));
        ExigirValido(contrato.Validar(), nameof(contrato));

        var inicioDaJanela = periodo.De.AddDays(-1);
        var fimDaJanela = periodo.Ate.AddDays(1);
        bool NaJanela(DateTime horario)
        {
            var data = DateOnly.FromDateTime(horario);
            return data >= inicioDaJanela && data <= fimDaJanela;
        }

        // Ordem fixa antes de tudo: é ela que torna o resultado independente da ordem da entrada.
        var vendasCandidatas = vendas
            .Where(v => v.Forma is FormaDePagamento.Credito or FormaDePagamento.Debito && NaJanela(v.DataHora))
            .OrderBy(v => v.DataHora)
            .ThenBy(v => v.IdVenda, StringComparer.Ordinal)
            .Select(v => new VendaEmCasamento(v))
            .ToList();
        var transacoesCandidatas = Transacao.Agrupar(parcelas)
            .Where(t => NaJanela(t.DataHora))
            .OrderBy(t => t.DataHora)
            .ThenBy(t => t.Nsu)
            .Select(t => new TransacaoEmCasamento(t))
            .ToList();
        var consistentes = transacoesCandidatas.Where(t => !t.Transacao.Inconsistente).ToList();
        var inconsistentes = transacoesCandidatas.Where(t => t.Transacao.Inconsistente).ToList();

        Casamento.PrimeiraPassada(vendasCandidatas, consistentes.ToDictionary(t => t.Transacao.Nsu));
        Casamento.SegundaPassada(vendasCandidatas, consistentes, tolerancias);

        var divergencias = new List<Divergencia>();
        void Reportar(Divergencia divergencia)
        {
            if (periodo.Contem(divergencia.Data))
            {
                divergencias.Add(divergencia);
            }
        }

        DivergenciasDasVendas(vendasCandidatas, Reportar);
        DivergenciasDasTransacoes(consistentes, periodo, contrato, tolerancias, Reportar, out var semCondicao);
        foreach (var inconsistente in inconsistentes)
        {
            var t = inconsistente.Transacao;
            Reportar(new(TipoDeDivergencia.AConferir, t.Data, null, [t.Nsu], t.ValorBruto, new DetalheAConferir(MotivoInconsistente)));
        }

        divergencias.Sort(Comparar);

        var pares = vendasCandidatas
            .Where(v => v.Par is not null)
            .Select(v => new ParConciliado(v.Venda.IdVenda, v.Par!.Transacao.Nsu, v.Origem))
            .ToList();

        return new ResultadoDaConciliacao(
            pares,
            divergencias,
            Resumir(periodo, vendasCandidatas, transacoesCandidatas, divergencias, semCondicao));
    }

    private static void ExigirValido(IReadOnlyList<ErroDeValidacao> erros, string parametro)
    {
        if (erros.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", erros.Select(e => $"{e.Campo}: {e.Mensagem}")), parametro);
        }
    }

    private static void DivergenciasDasVendas(List<VendaEmCasamento> vendas, Action<Divergencia> reportar)
    {
        foreach (var v in vendas)
        {
            var venda = v.Venda;
            if (v.Par is { } par)
            {
                var transacao = par.Transacao;
                if (v.Origem == OrigemDoPar.PeloNsu && CamposDiferentes(venda, transacao) is { Count: > 0 } campos)
                {
                    reportar(new(TipoDeDivergencia.DadosDiferentes, v.Data, venda.IdVenda, [transacao.Nsu], venda.Valor, new DetalheDadosDiferentes(campos)));
                }

                if (venda.Situacao == SituacaoDaVenda.Concluida && transacao.Estornada)
                {
                    reportar(new(TipoDeDivergencia.EstornoSemCancelamento, v.Data, venda.IdVenda, [transacao.Nsu], venda.Valor, null));
                }
                else if (venda.Situacao == SituacaoDaVenda.Cancelada && !transacao.Estornada)
                {
                    reportar(new(TipoDeDivergencia.CanceladaECobrada, v.Data, venda.IdVenda, [transacao.Nsu], transacao.ValorBruto, null));
                }
            }
            else if (v.CandidatasDoAConferir is { } candidatas)
            {
                reportar(new(TipoDeDivergencia.AConferir, v.Data, venda.IdVenda, candidatas, venda.Valor, new DetalheAConferir(MotivoEmpate)));
            }
            else if (venda.Situacao == SituacaoDaVenda.Concluida)
            {
                reportar(new(TipoDeDivergencia.VendaSemPagamento, v.Data, venda.IdVenda, [], venda.Valor, null));
            }
        }
    }

    private static List<CampoDiferente> CamposDiferentes(Venda venda, Transacao transacao)
    {
        var campos = new List<CampoDiferente>();
        if (venda.Valor != transacao.ValorBruto)
        {
            campos.Add(new("Valor", Dinheiro(venda.Valor), Dinheiro(transacao.ValorBruto)));
        }

        if (venda.Parcelas != transacao.TotalParcelas)
        {
            campos.Add(new("Parcelas", venda.Parcelas.ToString(CultureInfo.InvariantCulture), transacao.TotalParcelas.ToString(CultureInfo.InvariantCulture)));
        }

        if (venda.Bandeira != transacao.Bandeira)
        {
            campos.Add(new("Bandeira", venda.Bandeira?.ToString().ToUpperInvariant() ?? "(sem bandeira)", transacao.Bandeira.ToString().ToUpperInvariant()));
        }

        var formaDaTransacao = transacao.Modalidade == Modalidade.Debito ? FormaDePagamento.Debito : FormaDePagamento.Credito;
        if (venda.Forma != formaDaTransacao)
        {
            campos.Add(new("Forma", venda.Forma.ToString(), formaDaTransacao.ToString()));
        }

        return campos;
    }

    private static string Dinheiro(decimal valor) => valor.ToString("F2", CultureInfo.InvariantCulture);

    private static void DivergenciasDasTransacoes(
        List<TransacaoEmCasamento> transacoes,
        Periodo periodo,
        Contrato contrato,
        ToleranciasDoCasamento tolerancias,
        Action<Divergencia> reportar,
        out int semCondicao)
    {
        semCondicao = 0;

        // As transações casadas, por (bruto, bandeira, final do cartão), já em ordem de horário e NSU.
        var casadas = transacoes
            .Where(t => t.Par is not null)
            .GroupBy(t => (t.Transacao.ValorBruto, t.Transacao.Bandeira, t.Transacao.FinalCartao))
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var item in transacoes)
        {
            var t = item.Transacao;

            if (!t.Estornada && periodo.Contem(t.Data))
            {
                var condicao = contrato.Condicao(t.Bandeira, t.Faixa);
                if (condicao is null)
                {
                    semCondicao++;
                }
                else
                {
                    ConferirTaxaEPrazo(item, condicao, tolerancias, reportar);
                }
            }

            if (item.Par is not null || t.Estornada || item.Citada)
            {
                continue;
            }

            var referencia = casadas.TryGetValue((t.ValorBruto, t.Bandeira, t.FinalCartao), out var lista)
                ? CasadaMaisProxima(lista, t.DataHora, tolerancias.CobrancaEmDobro)
                : null;
            if (referencia is null)
            {
                reportar(new(TipoDeDivergencia.PagamentoSemVenda, t.Data, null, [t.Nsu], t.ValorBruto, null));
            }
            else
            {
                var nsuCasado = referencia.Transacao.Nsu;
                reportar(new(TipoDeDivergencia.PossivelCobrancaEmDobro, t.Data, null, [.. new[] { t.Nsu, nsuCasado }.Order()], t.ValorBruto, new DetalheCobrancaEmDobro(nsuCasado)));
            }
        }
    }

    private static void ConferirTaxaEPrazo(TransacaoEmCasamento item, CondicaoDoContrato condicao, ToleranciasDoCasamento tolerancias, Action<Divergencia> reportar)
    {
        var t = item.Transacao;
        var idVenda = item.Par?.Venda.IdVenda;

        var foraDaFolga = new List<ParcelaComTaxaDiferente>();
        var diferencaTotal = 0m;
        var atrasadas = new List<ParcelaForaDoPrazo>();

        foreach (var p in t.Parcelas)
        {
            var esperada = condicao.TaxaEsperada(p.ValorBruto);
            diferencaTotal += p.Taxa - esperada;
            if (!tolerancias.TaxaAceita(esperada, p.Taxa))
            {
                foraDaFolga.Add(new(p.Numero, esperada, p.Taxa));
            }

            var vencimento = CalendarioDePagamento.Vencimento(t.Data, condicao.PrazoDias, p.Numero);
            if (p.DataPagamento > vencimento)
            {
                atrasadas.Add(new(p.Numero, vencimento, p.DataPagamento, p.DataPagamento.DayNumber - vencimento.DayNumber, p.ValorLiquido));
            }
        }

        if (foraDaFolga.Count > 0)
        {
            reportar(new(TipoDeDivergencia.TaxaDiferente, t.Data, idVenda, [t.Nsu], diferencaTotal, new DetalheTaxaDiferente(condicao.Taxa, foraDaFolga)));
        }

        if (atrasadas.Count > 0)
        {
            reportar(new(TipoDeDivergencia.ForaDoPrazo, t.Data, idVenda, [t.Nsu], atrasadas.Sum(a => a.ValorLiquido), new DetalheForaDoPrazo(condicao.PrazoDias, atrasadas)));
        }
    }

    /// <summary>
    /// A transação casada mais próxima no tempo, a até <paramref name="limite"/> (inclusive). No empate, a de menor NSU.
    /// A lista está ordenada por (horário, NSU).
    /// </summary>
    private static TransacaoEmCasamento? CasadaMaisProxima(List<TransacaoEmCasamento> lista, DateTime alvo, TimeSpan limite)
    {
        var tempos = lista.Select(c => c.Horario).ToArray();
        var posicao = Casamento.PrimeiroNaoMenorQue(tempos, alvo);

        TransacaoEmCasamento? direita = posicao < lista.Count ? lista[posicao] : null;
        TransacaoEmCasamento? esquerda = null;
        if (posicao > 0)
        {
            // O primeiro do bloco de horários iguais logo antes do alvo é o de menor NSU dele.
            var k = posicao - 1;
            while (k > 0 && tempos[k - 1] == tempos[posicao - 1])
            {
                k--;
            }

            esquerda = lista[k];
        }

        var distanciaDireita = direita is null ? TimeSpan.MaxValue : direita.Horario - alvo;
        var distanciaEsquerda = esquerda is null ? TimeSpan.MaxValue : alvo - esquerda.Horario;
        var minima = distanciaDireita < distanciaEsquerda ? distanciaDireita : distanciaEsquerda;
        if (minima > limite)
        {
            return null;
        }

        if (distanciaDireita != minima)
        {
            return esquerda;
        }

        if (distanciaEsquerda != minima)
        {
            return direita;
        }

        return direita!.Transacao.Nsu < esquerda!.Transacao.Nsu ? direita : esquerda;
    }

    /// <summary>Ordena por (data, tipo, id_venda em ordem ordinal, NSUs).</summary>
    private static int Comparar(Divergencia a, Divergencia b)
    {
        var resultado = a.Data.CompareTo(b.Data);
        if (resultado == 0)
        {
            resultado = a.Tipo.CompareTo(b.Tipo);
        }

        if (resultado == 0)
        {
            resultado = string.CompareOrdinal(a.IdVenda ?? string.Empty, b.IdVenda ?? string.Empty);
        }

        for (var i = 0; resultado == 0 && i < Math.Min(a.Nsus.Count, b.Nsus.Count); i++)
        {
            resultado = a.Nsus[i].CompareTo(b.Nsus[i]);
        }

        return resultado != 0 ? resultado : a.Nsus.Count.CompareTo(b.Nsus.Count);
    }

    private static ResumoDaConciliacao Resumir(
        Periodo periodo,
        List<VendaEmCasamento> vendas,
        List<TransacaoEmCasamento> transacoes,
        List<Divergencia> divergencias,
        int semCondicao)
    {
        var vendasDoPeriodo = vendas.Where(v => periodo.Contem(v.Data)).ToList();
        var transacoesDoPeriodo = transacoes.Where(t => periodo.Contem(t.Transacao.Data)).Select(t => t.Transacao).ToList();
        var paresDoPeriodo = vendasDoPeriodo.Where(v => v.Par is not null).ToList();

        return new ResumoDaConciliacao(
            new TotalDeVendas(vendasDoPeriodo.Count, vendasDoPeriodo.Sum(v => v.Venda.Valor)),
            new TotalDeTransacoes(
                transacoesDoPeriodo.Count,
                transacoesDoPeriodo.Sum(t => t.ValorBruto),
                transacoesDoPeriodo.Sum(t => t.Taxa),
                transacoesDoPeriodo.Sum(t => t.ValorLiquido)),
            paresDoPeriodo.Count(v => v.Origem == OrigemDoPar.PeloNsu),
            paresDoPeriodo.Count(v => v.Origem == OrigemDoPar.PelosAtributos),
            [.. Enum.GetValues<TipoDeDivergencia>().Select(tipo =>
            {
                var doTipo = divergencias.Where(d => d.Tipo == tipo).ToList();
                return new TotalPorTipo(tipo, doTipo.Count, doTipo.Sum(d => d.Valor));
            })],
            semCondicao);
    }
}
