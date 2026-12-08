using Conciliador.Dominio.Contratos;
using Conciliador.Processamento.Dados;
using Microsoft.EntityFrameworkCore;

namespace Conciliador.Processamento.Contratos;

/// <summary>Ler, substituir e criar o contrato de exemplo (spec §4.4). O contrato é uma tabela só, sem vigência.</summary>
public sealed class ServicoDoContrato(ConciliadorDbContext banco)
{
    /// <summary>As condições do contrato, em ordem de bandeira e faixa (a ordem dos enums, e não a do texto gravado).</summary>
    public Task<List<CondicaoDoContrato>> LerAsync(CancellationToken parada) => LerAsync(banco, parada);

    /// <summary>A mesma leitura num contexto qualquer: a conciliação lê o contrato no retrato dela.</summary>
    public static async Task<List<CondicaoDoContrato>> LerAsync(ConciliadorDbContext contexto, CancellationToken parada)
    {
        var gravadas = await contexto.Condicoes.AsNoTracking().ToListAsync(parada);
        return
        [
            .. gravadas
                .OrderBy(c => c.Bandeira).ThenBy(c => c.Faixa)
                .Select(c => new CondicaoDoContrato(c.Bandeira, c.Faixa, c.Taxa, c.PrazoDias)),
        ];
    }

    /// <summary>Troca o contrato inteiro numa transação. Quem chama já validou as condições.</summary>
    public Task SubstituirAsync(IReadOnlyList<CondicaoDoContrato> condicoes, CancellationToken parada) =>
        GravarAsync(condicoes, soSeVazio: false, parada);

    /// <summary>
    /// Grava o <see cref="Contrato.Exemplo"/> se a tabela estiver vazia, e não mexe em nada se já houver contrato.
    /// A API chama depois das migrações; o Worker não cria.
    /// </summary>
    public Task CriarExemploSeVazioAsync(CancellationToken parada) =>
        GravarAsync(Contrato.Exemplo.Condicoes, soSeVazio: true, parada);

    private async Task GravarAsync(IReadOnlyList<CondicaoDoContrato> condicoes, bool soSeVazio, CancellationToken parada)
    {
        await using var transacao = await banco.Database.BeginTransactionAsync(parada);

        // Com READ COMMITTED, o DELETE de um PUT não vê as linhas que outro PUT acabou de inserir: sem a trava, dois
        // PUTs ao mesmo tempo dariam a união dos dois contratos (ou um erro de chave repetida). SHARE ROW EXCLUSIVE
        // bloqueia outro PUT (e a criação do exemplo), mas não bloqueia leituras nem o retrato da conciliação.
        await banco.Database.ExecuteSqlRawAsync("LOCK TABLE condicoes_contrato IN SHARE ROW EXCLUSIVE MODE", parada);

        if (soSeVazio && await banco.Condicoes.AnyAsync(parada))
        {
            return;
        }

        await banco.Condicoes.ExecuteDeleteAsync(parada);
        banco.Condicoes.AddRange(condicoes.Select(c => new CondicaoGravada
        {
            Bandeira = c.Bandeira,
            Faixa = c.Faixa,
            Taxa = c.Taxa,
            PrazoDias = c.PrazoDias,
        }));
        await banco.SaveChangesAsync(parada);
        await transacao.CommitAsync(parada);
        banco.ChangeTracker.Clear();
    }
}
