using Conciliador.Dominio.Conciliacoes;
using Conciliador.Processamento.Dados;

namespace Conciliador.Processamento.Conciliacoes;

/// <summary>Cria a conciliação e o trabalho dela, numa gravação só: nunca existe um sem o outro.</summary>
public sealed class CriadorDeConciliacoes(ConciliadorDbContext banco, TimeProvider relogio)
{
    /// <summary>Quem chama já validou o período (<see cref="Periodo.Validar"/>).</summary>
    public async Task<ConciliacaoGravada> CriarAsync(Periodo periodo, CancellationToken parada)
    {
        var agora = relogio.GetUtcNow();
        var conciliacao = new ConciliacaoGravada
        {
            Trabalho = new Trabalho
            {
                Tipo = TipoDeTrabalho.Conciliacao,
                Situacao = SituacaoDoTrabalho.Pendente,
                CriadoEm = agora,
                AtualizadoEm = agora,
            },
            De = periodo.De,
            Ate = periodo.Ate,
            CriadaEm = agora,
        };

        banco.Conciliacoes.Add(conciliacao);
        await banco.SaveChangesAsync(parada);
        return conciliacao;
    }
}
