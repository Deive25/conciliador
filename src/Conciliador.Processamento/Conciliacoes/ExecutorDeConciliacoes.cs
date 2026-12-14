using System.Data;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Conciliador.Dominio.Conciliacoes;
using Conciliador.Dominio.Contratos;
using Conciliador.Dominio.Recebiveis;
using Conciliador.Dominio.Vendas;
using Conciliador.Processamento.Contratos;
using Conciliador.Processamento.Dados;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Conciliador.Processamento.Conciliacoes;

/// <summary>
/// Roda uma conciliação: lê o período num retrato do banco, chama o domínio e grava as divergências e o resumo no
/// contexto do trabalho (o <c>COMMIT</c> é da fila; o <c>SaveChanges</c> das divergências é daqui, para medir a gravação).
/// Plano do 1.4, decisão 10, e do 1.6, decisão 7.
/// </summary>
public sealed class ExecutorDeConciliacoes(IServiceScopeFactory escopos, ILogger<ExecutorDeConciliacoes> log)
{
    /// <summary>
    /// As opções do JSON gravado em <c>jsonb</c> e devolvido pela API: nomes em camelCase, enums como texto
    /// (<c>VendaSemPagamento</c>, nunca um número).
    /// </summary>
    public static JsonSerializerOptions OpcoesDoJson { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public async Task ExecutarAsync(ConciliadorDbContext banco, ConciliacaoGravada conciliacao, CancellationToken parada)
    {
        var periodo = new Periodo(conciliacao.De, conciliacao.Ate);
        var cronometro = Stopwatch.StartNew();
        var (vendas, parcelas, contrato) = await LerRetratoAsync(periodo, parada);
        var leituraMs = cronometro.ElapsedMilliseconds;
        cronometro.Restart();

        var resultado = Conciliacao.Executar(periodo, vendas, parcelas, contrato, ToleranciasDoCasamento.Padrao);
        var casamentoMs = cronometro.ElapsedMilliseconds;
        cronometro.Restart();

        // O detalhe é serializado como object: assim o System.Text.Json usa o tipo concreto (DetalheTaxaDiferente...).
        banco.Divergencias.AddRange(resultado.Divergencias.Select(d => new DivergenciaGravada
        {
            ConciliacaoId = conciliacao.Id,
            Tipo = d.Tipo,
            Data = d.Data,
            IdVenda = d.IdVenda,
            Nsus = [.. d.Nsus],
            Valor = d.Valor,
            Detalhe = d.Detalhe is null ? null : JsonSerializer.Serialize<object>(d.Detalhe, OpcoesDoJson),
        }));
        conciliacao.Resumo = JsonSerializer.Serialize(resultado.Resumo, OpcoesDoJson);
        await banco.SaveChangesAsync(parada);

        log.LogInformation(
            "Conciliação {ConciliacaoId}: {Vendas} vendas e {Parcelas} parcelas lidas, {Divergencias} divergências; "
            + "leitura do retrato em {LeituraMs} ms, casamento em {CasamentoMs} ms, gravação em {GravacaoMs} ms.",
            conciliacao.Id, vendas.Count, parcelas.Count, resultado.Divergencias.Count, leituraMs, casamentoMs, cronometro.ElapsedMilliseconds);
    }

    /// <summary>
    /// Lê as vendas, as parcelas e o contrato numa transação <c>REPEATABLE READ</c> somente leitura, numa conexão à
    /// parte. Sem o retrato, uma importação que terminasse entre a leitura das vendas e a das parcelas apareceria pela
    /// metade. Ele não trava as importações: é o MVCC do PostgreSQL.
    /// </summary>
    private async Task<(List<Venda>, List<Parcela>, Contrato)> LerRetratoAsync(Periodo periodo, CancellationToken parada)
    {
        await using var escopo = escopos.CreateAsyncScope();
        var leitura = escopo.ServiceProvider.GetRequiredService<ConciliadorDbContext>();
        await using var transacao = await leitura.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, parada);

        // O retrato só começa na primeira consulta de verdade, então este comando ainda pode ser o primeiro.
        await leitura.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", parada);

        // De de − 1 a ate + 1, o dia inteiro (o fim é exclusivo: meia-noite do dia seguinte).
        var inicio = periodo.De.AddDays(-1).ToDateTime(TimeOnly.MinValue);
        var fim = periodo.Ate.AddDays(2).ToDateTime(TimeOnly.MinValue);

        var vendas = await leitura.Vendas.AsNoTracking()
            .Where(v => v.DataHora >= inicio && v.DataHora < fim
                && (v.Forma == FormaDePagamento.Credito || v.Forma == FormaDePagamento.Debito))
            .ToListAsync(parada);

        // Todas as parcelas de cada NSU que tem ao menos uma na janela: a inconsistência só aparece com a transação inteira.
        var nsusDaJanela = leitura.Parcelas
            .Where(p => p.DataHoraVenda >= inicio && p.DataHoraVenda < fim)
            .Select(p => p.Nsu);
        var parcelas = await leitura.Parcelas.AsNoTracking()
            .Where(p => nsusDaJanela.Contains(p.Nsu))
            .ToListAsync(parada);

        var condicoes = await ServicoDoContrato.LerAsync(leitura, parada);

        return (
            [.. vendas.Select(v => new Venda(v.IdVenda, v.DataHora, v.Valor, v.Forma, v.Bandeira, v.Parcelas, v.Nsu, v.Situacao))],
            [.. parcelas.Select(p => new Parcela(
                p.Nsu, p.Autorizacao, p.DataHoraVenda, p.Bandeira, p.Modalidade, p.Parcela, p.TotalParcelas, p.FinalCartao,
                p.ValorBruto, p.Taxa, p.ValorLiquido, p.DataPagamento, p.Situacao))],
            new Contrato(condicoes));
    }
}
