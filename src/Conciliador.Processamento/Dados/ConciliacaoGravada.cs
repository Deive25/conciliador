namespace Conciliador.Processamento.Dados;

/// <summary>
/// Uma conciliação pedida (tabela <c>conciliacoes</c>). Cada uma tem o seu trabalho na fila. O <see cref="Resumo"/>
/// é o JSON do resumo do domínio e fica nulo até a conciliação concluir.
/// </summary>
public class ConciliacaoGravada
{
    public long Id { get; set; }
    public long TrabalhoId { get; set; }
    public Trabalho Trabalho { get; set; } = null!;
    public DateOnly De { get; set; }
    public DateOnly Ate { get; set; }
    public DateTimeOffset CriadaEm { get; set; }

    /// <summary>JSON (<c>jsonb</c>) do <c>ResumoDaConciliacao</c>, ou <c>null</c> enquanto não concluiu.</summary>
    public string? Resumo { get; set; }
}
