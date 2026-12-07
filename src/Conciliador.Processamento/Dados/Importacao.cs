namespace Conciliador.Processamento.Dados;

public enum TipoDeImportacao
{
    Vendas,
    Recebiveis,
}

/// <summary>Um erro do arquivo, guardado em <c>jsonb</c> dentro da importação.</summary>
public class ErroDaImportacao
{
    public int Linha { get; set; }
    public string? Coluna { get; set; }
    public string Mensagem { get; set; } = "";
}

/// <summary>Um arquivo recebido. O <c>Id</c> sai de uma sequência no envio e, por isso, segue a ordem de chegada.</summary>
public class Importacao
{
    public long Id { get; set; }
    public long TrabalhoId { get; set; }
    public Trabalho Trabalho { get; set; } = null!;
    public TipoDeImportacao Tipo { get; set; }

    /// <summary>Nome que o cliente deu ao arquivo. Só informativo: nunca vira caminho.</summary>
    public string? NomeOriginal { get; set; }

    /// <summary>Nome do arquivo dentro da pasta de entrada (a pasta é configuração, por isso não entra aqui).</summary>
    public string Arquivo { get; set; } = "";

    public long TamanhoBytes { get; set; }

    /// <summary>SHA-256 do conteúdo, em hexadecimal minúsculo (64 caracteres).</summary>
    public string Sha256 { get; set; } = "";

    public DateTimeOffset RecebidaEm { get; set; }

    /// <summary>
    /// Verdadeiro quando a importação falhou de vez. Existe porque um índice parcial só enxerga a própria tabela:
    /// ela muda junto com a situação do trabalho, na mesma transação.
    /// </summary>
    public bool Falhou { get; set; }

    public int? Lidas { get; set; }
    public int? Novas { get; set; }
    public int? Atualizadas { get; set; }
    public int? SemMudanca { get; set; }
    public int TotalErros { get; set; }

    /// <summary>Os primeiros erros do arquivo (até 100), em ordem de linha.</summary>
    public List<ErroDaImportacao> Erros { get; set; } = [];
}
