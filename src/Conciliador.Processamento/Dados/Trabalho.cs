namespace Conciliador.Processamento.Dados;

public enum TipoDeTrabalho
{
    Importacao,
}

public enum SituacaoDoTrabalho
{
    Pendente,
    Concluido,
    Falhou,
}

/// <summary>Uma linha da fila (spec §6). A parte 2 do 1.3 é quem a consome.</summary>
public class Trabalho
{
    public long Id { get; set; }
    public TipoDeTrabalho Tipo { get; set; }
    public SituacaoDoTrabalho Situacao { get; set; }
    public int Tentativas { get; set; }
    public DateTimeOffset CriadoEm { get; set; }
    public DateTimeOffset AtualizadoEm { get; set; }

    /// <summary>Mensagem da última falha inesperada, ou <c>null</c>.</summary>
    public string? Erro { get; set; }
}
