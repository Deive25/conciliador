using Conciliador.Dominio.Conciliacoes;

namespace Conciliador.Medicao.Execucao;

public sealed record EtapaMedida(string Nome, long Milissegundos);

/// <summary>O que se mediu num trabalho da fila (plano do 1.6, decisão 3).</summary>
/// <param name="EnvioMs">O envio (gravar na pasta e calcular o SHA-256), à parte do trabalho. Zero na conciliação, que não tem arquivo.</param>
/// <param name="TrabalhoMs">O <c>ProcessarProximoAsync</c> inteiro: de pegar o trabalho ao <c>COMMIT</c>.</param>
/// <param name="PicoDoWorkingSetMb">O maior working set do processo, lido a cada 50 ms durante o trabalho.</param>
/// <param name="BaseDoWorkingSetMb">O working set logo antes do trabalho, depois de uma coleta de lixo.</param>
/// <param name="AlocadoMb">Os bytes alocados durante o trabalho (<c>GC.GetTotalAllocatedBytes</c>).</param>
public sealed record MedidaDoTrabalho(
    string Nome,
    double EnvioMs,
    double TrabalhoMs,
    double PicoDoWorkingSetMb,
    double BaseDoWorkingSetMb,
    double AlocadoMb,
    IReadOnlyList<EtapaMedida> Etapas,
    string LinhaDeLog);

/// <summary>Uma repetição: os quatro trabalhos, o que a conciliação achou e a conferência com o gabarito.</summary>
public sealed record ResultadoDaRepeticao(
    IReadOnlyList<MedidaDoTrabalho> Trabalhos,
    IReadOnlyList<string> DivergenciasObtidas,
    ResumoDaConciliacao ResumoObtido,
    ResultadoDaComparacao Conferencia,
    string VersaoDoPostgres);

/// <summary>Um trabalho que não terminou como <c>Concluido</c>: a medição para, com o motivo.</summary>
public sealed class MedicaoFalhouException(string mensagem) : Exception(mensagem);

/// <summary>As metas da spec (§7).</summary>
public sealed record Metas(TimeSpan Importacao, double MemoriaEmMb, TimeSpan Conciliacao)
{
    public static Metas Padrao { get; } = new(TimeSpan.FromSeconds(60), 300, TimeSpan.FromSeconds(20));

    /// <summary>Sem limite nenhum: só o gabarito pode reprovar. É o que os testes usam, porque o processo do xUnit não é o do Worker.</summary>
    public static Metas SemLimites { get; } = new(TimeSpan.MaxValue, double.MaxValue, TimeSpan.MaxValue);
}
