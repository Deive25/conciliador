using Conciliador.Dominio;
using Conciliador.Dominio.Conciliacoes;
using Conciliador.Dominio.Contratos;

namespace Conciliador.Medicao.Gerador;

/// <summary>O que o montador entrega ao escritor: as vendas e as transações numeradas, e o gabarito.</summary>
internal sealed record ModeloMontado(
    IReadOnlyList<VendaGerada> Vendas,
    IReadOnlyList<TransacaoGerada> TransacoesNoExtrato,
    Gabarito Gabarito);

/// <summary>
/// Monta, com uma semente, as vendas e as transações do mês. Cada caso nasce sabendo a divergência que gera (plano do 1.6,
/// decisões 5 e 6), então o gabarito sai da construção e o casamento do domínio nunca é chamado.
/// </summary>
/// <remarks>
/// Para um caso não se misturar com outro, tudo o que entra na 2ª passada ou fica sem par usa um valor reservado: centavos
/// que os preços comuns nunca usam, sem repetir. O "café" é a exceção planejada: valores comuns repetidos, sem NSU, com
/// cada transação a menos de 1 min da própria venda e o empate de 2 min, então todo par claro é o par certo e o grupo que
/// sobra é homogêneo (spec §4.5). Por isso o café nunca recebe taxa nem prazo errados.
/// </remarks>
internal sealed class Montador
{
    private static readonly int[] CentavosComuns = [0, 50, 90, 99];
    private static readonly int[] CentavosReservados = [.. Enumerable.Range(0, 100).Except(CentavosComuns)];
    private static readonly long[] PrecosDoCafe = [500, 750, 1000];
    private static readonly Bandeira[] BandeirasDoCafe = [Bandeira.Visa, Bandeira.Elo];

    // Entre os parcelados (2 a 12), as parcelas pequenas são mais comuns: o peso é 1 / n.
    private static readonly double[] PesosDosParcelados = [.. Enumerable.Range(2, 11).Select(n => 1.0 / n)];
    private static readonly double SomaDosPesos = PesosDosParcelados.Sum();
    private static readonly double MediaDosParcelados = Enumerable.Range(2, 11).Sum(n => n * (1.0 / n)) / SomaDosPesos;

    private const string LetrasEDigitos = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    private readonly Random _rng;
    private readonly PlanoDaGeracao _plano;
    private readonly int _parcelasPedidas;
    private readonly DateOnly _mes;
    private readonly int _diasDoMes;
    private readonly DateOnly _corte;
    private readonly ContasDoContrato _contas = new();

    private readonly List<VendaGerada> _vendas = [];
    private readonly List<TransacaoGerada> _transacoes = [];
    private readonly List<Previsao> _previsoes = [];
    private readonly HashSet<long> _reservados = [];

    public Montador(OpcoesDoGerador opcoes)
    {
        _rng = new Random(opcoes.Semente);
        _plano = PlanoDaGeracao.De(opcoes.Vendas);
        _parcelasPedidas = opcoes.Parcelas;
        _mes = opcoes.Mes;
        _diasDoMes = DateTime.DaysInMonth(_mes.Year, _mes.Month);

        // A extrato "foi tirado" 10 dias depois do fim do mês: até lá a parcela é PAGA, e depois, PREVISTA.
        _corte = new DateOnly(_mes.Year, _mes.Month, _diasDoMes).AddDays(10);
    }

    /// <summary>A divergência que um caso produz, com as peças de que o gabarito precisa. Os NSUs só existem depois da numeração.</summary>
    private sealed record Previsao(TipoDeDivergencia Tipo, VendaGerada? Venda, TransacaoGerada[] Transacoes);

    public ModeloMontado Montar()
    {
        CriarOsCasos();
        AjustarAsParcelas();
        Numerar();

        var linhas = _previsoes.Select(Materializar).ToList();
        linhas.Sort(CompararComoODominio);

        var transacoes = _transacoes.Where(t => t.NoExtrato).OrderBy(t => t.Nsu).ToList();
        var vendas = _vendas.OrderBy(v => v.Id, StringComparer.Ordinal).ToList();
        return new ModeloMontado(vendas, transacoes, new Gabarito(linhas, Resumir(vendas, transacoes, linhas)));
    }

    /// <summary>As parcelas de uma transação, com as contas do gerador.</summary>
    public ParcelaGerada[] Parcelas(TransacaoGerada transacao) => _contas.Parcelas(transacao, _corte);

    // ------------------------------------------------------------------ os casos

    private void CriarOsCasos()
    {
        Repetir(_plano.Comuns, CriarComum);
        Repetir(_plano.Cafe, CriarCafe);
        Repetir(_plano.Unico, CriarUnico);
        Repetir(_plano.VendaSemPagamento, CriarVendaSemPagamento);
        Repetir(_plano.PagamentoSemVenda, CriarPagamentoSemVenda);
        Repetir(_plano.DadosDiferentes, CriarDadosDiferentes);
        Repetir(_plano.Taxa, CriarTaxaDiferente);
        Repetir(_plano.Prazo, CriarForaDoPrazo);
        Repetir(_plano.Dobro, CriarCobrancaEmDobro);
        Repetir(_plano.Estorno, CriarEstornoSemCancelamento);
        Repetir(_plano.Cobrada, CriarCanceladaECobrada);
        Repetir(_plano.ParesAConferir, CriarParAConferir);
        Repetir(_plano.CanceladaEEstornada, CriarCanceladaEEstornada);
        Repetir(_plano.CanceladaSemTransacao, CriarCanceladaSemTransacao);
        Repetir(_plano.EstornadaSemVenda, CriarEstornadaSemVenda);
        Repetir(_plano.PixEDinheiro, CriarPixOuDinheiro);
    }

    private static void Repetir(int vezes, Action criar)
    {
        for (var i = 0; i < vezes; i++)
        {
            criar();
        }
    }

    /// <summary>Casada pelo NSU, tudo certo: nenhuma divergência.</summary>
    private void CriarComum()
    {
        var preco = PrecoComum();
        CriarPar(Minuto(), preco, preco, flexivel: true, comNsu: true);
    }

    /// <summary>O "café": débito, 2 bandeiras e 3 valores, sem NSU, concluídos e pagos. Os pares saem na 2ª passada, sem divergência.</summary>
    private void CriarCafe()
    {
        var preco = PrecosDoCafe[_rng.Next(PrecosDoCafe.Length)];
        var bandeira = BandeirasDoCafe[_rng.Next(BandeirasDoCafe.Length)];
        CriarPar(Minuto(), preco, preco, flexivel: false, comNsu: false, debito: true, bandeira: bandeira);
    }

    /// <summary>Sem NSU, com valor único: o par é claro na 2ª passada, sem divergência.</summary>
    private void CriarUnico()
    {
        var valor = Reservado();
        CriarPar(Minuto(), valor, valor, flexivel: true, comNsu: false);
    }

    private void CriarVendaSemPagamento()
    {
        var minuto = Minuto();
        var valor = Reservado();

        // Metade das vendas tem um NSU que o extrato não conhece.
        var comNsu = _rng.NextDouble() < 0.5;
        var transacao = NovaTransacao(Horario(minuto), valor, flexivel: false, noExtrato: false);
        var venda = NovaVenda(minuto, valor, transacao, comNsu);
        _previsoes.Add(new(TipoDeDivergencia.VendaSemPagamento, venda, []));
    }

    private void CriarPagamentoSemVenda()
    {
        var transacao = NovaTransacao(Horario(Minuto()), Reservado(), flexivel: true);
        _previsoes.Add(new(TipoDeDivergencia.PagamentoSemVenda, null, [transacao]));
    }

    private void CriarDadosDiferentes()
    {
        var precoDaVenda = PrecoComum();
        long precoDaTransacao;
        do
        {
            precoDaTransacao = PrecoComum();
        }
        while (precoDaTransacao == precoDaVenda);

        var (venda, transacao) = CriarPar(Minuto(), precoDaVenda, precoDaTransacao, flexivel: true, comNsu: true);
        _previsoes.Add(new(TipoDeDivergencia.DadosDiferentes, venda, [transacao]));
    }

    /// <summary>Uma taxa acima do contrato na 1ª parcela. O preço tem um piso para a parcela aguentar o desvio.</summary>
    private void CriarTaxaDiferente()
    {
        var preco = PrecoComum(minimoEmReais: 40);
        var (venda, transacao) = CriarPar(Minuto(), preco, preco, flexivel: true, comNsu: true);
        transacao.DeltaDaTaxaCent = _rng.Next(5, 151);
        _previsoes.Add(new(TipoDeDivergencia.TaxaDiferente, venda, [transacao]));
    }

    /// <summary>
    /// A 1ª parcela paga de 1 a 9 dias depois do vencimento, sempre antes da data de corte (uma parcela "atrasada" que
    /// ainda é só prevista não faria sentido). Débito, ou crédito à vista nos primeiros dias do mês.
    /// </summary>
    private void CriarForaDoPrazo()
    {
        var debito = _rng.NextDouble() < 0.7;
        var preco = PrecoComum();
        var (venda, transacao) = CriarPar(debito ? Minuto() : Minuto(diaMaximo: 5), preco, preco, flexivel: false, comNsu: true, debito: debito);

        var folga = Math.Min(9, _corte.DayNumber - VencimentoDaPrimeira(transacao).DayNumber);
        if (folga < 1)
        {
            // O vencimento do crédito passou do corte (mês curto, fim de semana): no débito, o prazo é de 1 dia.
            transacao.Debito = true;
            folga = Math.Min(9, _corte.DayNumber - VencimentoDaPrimeira(transacao).DayNumber);
        }

        transacao.DiasDeAtraso = _rng.Next(1, folga + 1);
        _previsoes.Add(new(TipoDeDivergencia.ForaDoPrazo, venda, [transacao]));
    }

    /// <summary>A venda casa com a original; a duplicata vem de 1 a 9 minutos depois, com o mesmo bruto, bandeira e final do cartão.</summary>
    private void CriarCobrancaEmDobro()
    {
        var valor = Reservado();
        var (_, original) = CriarPar(Minuto(), valor, valor, flexivel: false, comNsu: true);
        var duplicata = NovaTransacao(
            original.DataHora.AddSeconds(_rng.Next(60, 541)),
            valor,
            flexivel: false,
            debito: original.Debito,
            bandeira: original.Bandeira,
            finalDoCartao: original.FinalDoCartao);
        _previsoes.Add(new(TipoDeDivergencia.PossivelCobrancaEmDobro, null, [duplicata, original]));
    }

    private void CriarEstornoSemCancelamento()
    {
        var preco = PrecoComum();
        var (venda, transacao) = CriarPar(Minuto(), preco, preco, flexivel: true, comNsu: true, estornada: true);
        _previsoes.Add(new(TipoDeDivergencia.EstornoSemCancelamento, venda, [transacao]));
    }

    private void CriarCanceladaECobrada()
    {
        var preco = PrecoComum();
        var (venda, transacao) = CriarPar(Minuto(), preco, preco, flexivel: true, comNsu: true, cancelada: true);
        _previsoes.Add(new(TipoDeDivergencia.CanceladaECobrada, venda, [transacao]));
    }

    /// <summary>
    /// Duas vendas iguais no mesmo minuto, sem NSU, uma concluída e outra cancelada, e duas transações do mesmo minuto:
    /// a 2ª passada não escolhe, e as duas vendas viram AConferir (uma linha por venda, com os dois NSUs).
    /// </summary>
    private void CriarParAConferir()
    {
        var minuto = Minuto();
        var valor = Reservado();
        var debito = _rng.NextDouble() < 0.5;
        var bandeira = SortearBandeira();

        var primeira = NovaTransacao(Horario(minuto), valor, flexivel: false, debito: debito, bandeira: bandeira);
        var segunda = NovaTransacao(Horario(minuto), valor, flexivel: false, debito: debito, bandeira: bandeira);
        var concluida = NovaVenda(minuto, valor, primeira, comNsu: false);
        var cancelada = NovaVenda(minuto, valor, segunda, comNsu: false, cancelada: true);

        _previsoes.Add(new(TipoDeDivergencia.AConferir, concluida, [primeira, segunda]));
        _previsoes.Add(new(TipoDeDivergencia.AConferir, cancelada, [primeira, segunda]));
    }

    private void CriarCanceladaEEstornada()
    {
        var preco = PrecoComum();
        CriarPar(Minuto(), preco, preco, flexivel: true, comNsu: true, cancelada: true, estornada: true);
    }

    private void CriarCanceladaSemTransacao()
    {
        var minuto = Minuto();
        var valor = Reservado();
        var transacao = NovaTransacao(Horario(minuto), valor, flexivel: false, noExtrato: false);
        NovaVenda(minuto, valor, transacao, comNsu: _rng.NextDouble() < 0.5, cancelada: true);
    }

    private void CriarEstornadaSemVenda() =>
        NovaTransacao(Horario(Minuto()), Reservado(), flexivel: true, estornada: true);

    private void CriarPixOuDinheiro()
    {
        var forma = _rng.NextDouble() < 0.6 ? "pix" : "dinheiro";
        _vendas.Add(new VendaGerada
        {
            Ordem = _vendas.Count,
            Minuto = Minuto(),
            ValorCent = PrecoComum(),
            FormaSemCartao = forma,
            Cancelada = _rng.NextDouble() < 0.05,
        });
    }

    // ------------------------------------------------------------------ peças

    private (VendaGerada Venda, TransacaoGerada Transacao) CriarPar(
        DateTime minuto,
        long valorDaVenda,
        long valorDaTransacao,
        bool flexivel,
        bool comNsu,
        bool cancelada = false,
        bool estornada = false,
        bool? debito = null,
        Bandeira? bandeira = null)
    {
        var transacao = NovaTransacao(Horario(minuto), valorDaTransacao, flexivel, debito: debito, bandeira: bandeira, estornada: estornada);
        var venda = NovaVenda(minuto, valorDaVenda, transacao, comNsu, cancelada);
        venda.Par = comNsu ? TipoDePar.PeloNsu : TipoDePar.PelosAtributos;
        return (venda, transacao);
    }

    private VendaGerada NovaVenda(DateTime minuto, long valor, TransacaoGerada transacao, bool comNsu, bool cancelada = false)
    {
        var venda = new VendaGerada
        {
            Ordem = _vendas.Count,
            Minuto = minuto,
            ValorCent = valor,
            Transacao = transacao,
            ComNsu = comNsu,
            Cancelada = cancelada,
        };
        if (comNsu)
        {
            transacao.PrecisaDeNsu = true;
        }

        _vendas.Add(venda);
        return venda;
    }

    private TransacaoGerada NovaTransacao(
        DateTime horario,
        long bruto,
        bool flexivel,
        bool noExtrato = true,
        bool? debito = null,
        Bandeira? bandeira = null,
        bool estornada = false,
        string? finalDoCartao = null)
    {
        var transacao = new TransacaoGerada
        {
            Ordem = _transacoes.Count,
            DataHora = horario,
            Bandeira = bandeira ?? SortearBandeira(),
            Debito = debito ?? _rng.NextDouble() < 0.55,
            BrutoCent = bruto,
            Autorizacao = SortearAutorizacao(),
            FinalDoCartao = finalDoCartao ?? _rng.Next(0, 10_000).ToString("0000", System.Globalization.CultureInfo.InvariantCulture),
            Flexivel = flexivel,
            NoExtrato = noExtrato,
            Estornada = estornada,
        };
        _transacoes.Add(transacao);
        return transacao;
    }

    private DateOnly VencimentoDaPrimeira(TransacaoGerada transacao) =>
        _contas.Vencimento(
            transacao.Bandeira, ContasDoContrato.FaixaDa(transacao.Debito, 1), DateOnly.FromDateTime(transacao.DataHora), 1);

    // ------------------------------------------------------------------ sorteios

    /// <summary>Um minuto entre 08:00 e 21:59 de um dia do mês (até <paramref name="diaMaximo"/>, se informado): nada vira o dia.</summary>
    private DateTime Minuto(int diaMaximo = 0)
    {
        var dia = _rng.Next(1, (diaMaximo > 0 ? Math.Min(diaMaximo, _diasDoMes) : _diasDoMes) + 1);
        var minutoDoDia = _rng.Next(8 * 60, 22 * 60);
        return _mes.AddDays(dia - 1).ToDateTime(TimeOnly.MinValue).AddMinutes(minutoDoDia);
    }

    /// <summary>O horário da transação: o mesmo minuto da venda, com os segundos sorteados (a loja grava só os minutos).</summary>
    private DateTime Horario(DateTime minuto) => minuto.AddSeconds(_rng.Next(0, 60));

    /// <summary>Preço que termina em ,00, ,50, ,90 ou ,99, com mais preços baixos que altos.</summary>
    private long PrecoComum(int minimoEmReais = 5)
    {
        var reais = minimoEmReais + (int)(Math.Pow(_rng.NextDouble(), 3) * 1500);
        return (reais * 100L) + CentavosComuns[_rng.Next(CentavosComuns.Length)];
    }

    /// <summary>Um valor com centavos que os preços comuns nunca usam e que nunca se repete.</summary>
    private long Reservado()
    {
        while (true)
        {
            var valor = (_rng.Next(2, 3000) * 100L) + CentavosReservados[_rng.Next(CentavosReservados.Length)];
            if (_reservados.Add(valor))
            {
                return valor;
            }
        }
    }

    private Bandeira SortearBandeira()
    {
        var x = _rng.NextDouble();
        return x < 0.35 ? Bandeira.Visa
            : x < 0.65 ? Bandeira.Mastercard
            : x < 0.80 ? Bandeira.Elo
            : x < 0.88 ? Bandeira.Amex
            : Bandeira.Hipercard;
    }

    private string SortearAutorizacao() =>
        string.Create(6, _rng, static (letras, rng) =>
        {
            for (var i = 0; i < letras.Length; i++)
            {
                letras[i] = LetrasEDigitos[rng.Next(LetrasEDigitos.Length)];
            }
        });

    // ------------------------------------------------------------------ parcelas exatas

    /// <summary>
    /// As transações "flexíveis" recebem de 1 a 12 parcelas, com a média certa, e depois os centavos de diferença se acertam
    /// de 1 em 1 até a soma ser exatamente a pedida. As outras têm 1 parcela.
    /// </summary>
    private void AjustarAsParcelas()
    {
        var flexiveis = _transacoes.Where(t => t.NoExtrato && t.Flexivel).ToList();
        var fixas = _transacoes.Count(t => t.NoExtrato && !t.Flexivel);
        var alvo = _parcelasPedidas - fixas;
        if (alvo < flexiveis.Count || alvo > 12L * flexiveis.Count)
        {
            throw new InvalidOperationException("As parcelas pedidas não cabem neste número de vendas (confira com Validar()).");
        }

        // A fração de transações parceladas que dá, em média, o alvo.
        var mediaPedida = (double)alvo / flexiveis.Count;
        var fracao = Math.Clamp((mediaPedida - 1) / (MediaDosParcelados - 1), 0, 1);
        long soma = 0;
        foreach (var transacao in flexiveis)
        {
            if (_rng.NextDouble() < fracao)
            {
                transacao.Debito = false;
                transacao.Total = SortearParcelado();
            }

            soma += transacao.Total;
        }

        var falta = alvo - soma;
        var inicio = _rng.Next(flexiveis.Count);
        while (falta != 0)
        {
            var avancou = false;
            for (var k = 0; k < flexiveis.Count && falta != 0; k++)
            {
                var transacao = flexiveis[(inicio + k) % flexiveis.Count];
                if (falta > 0 && transacao.Debito)
                {
                    transacao.Debito = false;
                    transacao.Total = 2;
                    falta--;
                    avancou = true;
                }
                else if (falta > 0 && transacao.Total < 12)
                {
                    transacao.Total++;
                    falta--;
                    avancou = true;
                }
                else if (falta < 0 && !transacao.Debito && transacao.Total > 1)
                {
                    transacao.Total--;
                    falta++;
                    avancou = true;
                }
            }

            if (!avancou)
            {
                throw new InvalidOperationException("Não foi possível fechar a contagem exata de parcelas.");
            }
        }
    }

    private int SortearParcelado()
    {
        var sorteio = _rng.NextDouble() * SomaDosPesos;
        for (var i = 0; i < PesosDosParcelados.Length; i++)
        {
            sorteio -= PesosDosParcelados[i];
            if (sorteio < 0)
            {
                return i + 2;
            }
        }

        return 12;
    }

    // ------------------------------------------------------------------ numeração

    /// <summary>O <c>id_venda</c> e o NSU seguem a ordem do horário, como numa loja de verdade.</summary>
    private void Numerar()
    {
        var prefixo = $"V-{_mes.Year:0000}{_mes.Month:00}-";
        var porHorario = _vendas.OrderBy(v => v.Minuto).ThenBy(v => v.Ordem).ToList();
        for (var i = 0; i < porHorario.Count; i++)
        {
            porHorario[i].Id = prefixo + (i + 1).ToString("000000", System.Globalization.CultureInfo.InvariantCulture);
        }

        var baseDoNsu = ((_mes.Year * 100L) + _mes.Month) * 1_000_000L;
        var comNsu = _transacoes.Where(t => t.NoExtrato || t.PrecisaDeNsu).OrderBy(t => t.DataHora).ThenBy(t => t.Ordem).ToList();
        for (var i = 0; i < comNsu.Count; i++)
        {
            comNsu[i].Nsu = baseDoNsu + i + 1;
        }
    }

    // ------------------------------------------------------------------ o gabarito

    private LinhaDoGabarito Materializar(Previsao previsao)
    {
        var venda = previsao.Venda;
        var primeira = previsao.Transacoes.FirstOrDefault();

        switch (previsao.Tipo)
        {
            case TipoDeDivergencia.VendaSemPagamento:
                return new(previsao.Tipo, DataDaVenda(venda!), venda!.Id, [], Reais(venda.ValorCent));

            case TipoDeDivergencia.PagamentoSemVenda:
                return new(previsao.Tipo, DateOnly.FromDateTime(primeira!.DataHora), null, [primeira.Nsu], Reais(primeira.BrutoCent));

            case TipoDeDivergencia.DadosDiferentes:
            case TipoDeDivergencia.EstornoSemCancelamento:
                return new(previsao.Tipo, DataDaVenda(venda!), venda!.Id, [primeira!.Nsu], Reais(venda.ValorCent));

            case TipoDeDivergencia.CanceladaECobrada:
                return new(previsao.Tipo, DataDaVenda(venda!), venda!.Id, [primeira!.Nsu], Reais(primeira.BrutoCent));

            case TipoDeDivergencia.TaxaDiferente:
            {
                // A soma de (cobrada - esperada) de todas as parcelas: é o desvio injetado.
                var desvio = _contas.Parcelas(primeira!, _corte).Sum(p => p.TaxaCent - p.TaxaEsperadaCent);
                return new(previsao.Tipo, DataDaVenda(venda!), venda!.Id, [primeira!.Nsu], Reais(desvio));
            }

            case TipoDeDivergencia.ForaDoPrazo:
            {
                // A soma do líquido das parcelas pagas depois do vencimento.
                var atrasado = _contas.Parcelas(primeira!, _corte).Where(p => p.DataDePagamento > p.Vencimento).Sum(p => p.LiquidoCent);
                return new(previsao.Tipo, DataDaVenda(venda!), venda!.Id, [primeira!.Nsu], Reais(atrasado));
            }

            case TipoDeDivergencia.PossivelCobrancaEmDobro:
                // [duplicata, original]: a divergência é da duplicata, e os NSUs saem em ordem crescente.
                return new(
                    previsao.Tipo,
                    DateOnly.FromDateTime(primeira!.DataHora),
                    null,
                    [.. previsao.Transacoes.Select(t => t.Nsu).Order()],
                    Reais(primeira.BrutoCent));

            case TipoDeDivergencia.AConferir:
                return new(previsao.Tipo, DataDaVenda(venda!), venda!.Id, [.. previsao.Transacoes.Select(t => t.Nsu).Order()], Reais(venda.ValorCent));

            default:
                throw new InvalidOperationException($"Tipo sem previsão: {previsao.Tipo}.");
        }
    }

    private static DateOnly DataDaVenda(VendaGerada venda) => DateOnly.FromDateTime(venda.Minuto);

    private static decimal Reais(long centavos) => centavos / 100m;

    /// <summary>A mesma ordem do domínio e da API: (data, tipo, id_venda em ordem ordinal, NSUs).</summary>
    private static int CompararComoODominio(LinhaDoGabarito a, LinhaDoGabarito b)
    {
        var resultado = a.Data.CompareTo(b.Data);
        if (resultado == 0)
        {
            resultado = a.Tipo.CompareTo(b.Tipo);
        }

        if (resultado == 0)
        {
            resultado = string.CompareOrdinal(a.IdVenda ?? "", b.IdVenda ?? "");
        }

        for (var i = 0; resultado == 0 && i < Math.Min(a.Nsus.Count, b.Nsus.Count); i++)
        {
            resultado = a.Nsus[i].CompareTo(b.Nsus[i]);
        }

        return resultado != 0 ? resultado : a.Nsus.Count.CompareTo(b.Nsus.Count);
    }

    /// <summary>O resumo esperado do mês: as vendas no cartão, as transações, os pares e as divergências por tipo.</summary>
    private ResumoDaConciliacao Resumir(IReadOnlyList<VendaGerada> vendas, IReadOnlyList<TransacaoGerada> transacoes, List<LinhaDoGabarito> linhas)
    {
        var noCartao = vendas.Where(v => v.Transacao is not null).ToList();
        long bruto = 0, taxa = 0, liquido = 0;
        foreach (var transacao in transacoes)
        {
            foreach (var parcela in _contas.Parcelas(transacao, _corte))
            {
                bruto += parcela.BrutoCent;
                taxa += parcela.TaxaCent;
                liquido += parcela.LiquidoCent;
            }
        }

        return new ResumoDaConciliacao(
            new TotalDeVendas(noCartao.Count, Reais(noCartao.Sum(v => v.ValorCent))),
            new TotalDeTransacoes(transacoes.Count, Reais(bruto), Reais(taxa), Reais(liquido)),
            noCartao.Count(v => v.Par == TipoDePar.PeloNsu),
            noCartao.Count(v => v.Par == TipoDePar.PelosAtributos),
            [
                .. Enum.GetValues<TipoDeDivergencia>().Select(tipo =>
                {
                    var doTipo = linhas.Where(l => l.Tipo == tipo).ToList();
                    return new TotalPorTipo(tipo, doTipo.Count, doTipo.Sum(l => l.Valor));
                }),
            ],
            TransacoesSemCondicao: 0);
    }
}
