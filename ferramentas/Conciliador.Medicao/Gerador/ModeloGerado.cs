using Conciliador.Dominio;

namespace Conciliador.Medicao.Gerador;

internal enum TipoDePar
{
    Nenhum,
    PeloNsu,
    PelosAtributos,
}

/// <summary>Uma venda da loja. Para o cartão, a forma, a bandeira e as parcelas vêm da transação a que ela se refere.</summary>
internal sealed class VendaGerada
{
    public required int Ordem { get; init; }

    /// <summary>O minuto da venda (a loja grava só os minutos).</summary>
    public required DateTime Minuto { get; init; }

    public required long ValorCent { get; init; }

    /// <summary><c>null</c> em pix e dinheiro.</summary>
    public TransacaoGerada? Transacao { get; init; }

    /// <summary>"pix" ou "dinheiro"; <c>null</c> no cartão.</summary>
    public string? FormaSemCartao { get; init; }

    public bool ComNsu { get; init; }

    public bool Cancelada { get; init; }

    public TipoDePar Par { get; set; }

    public string Id { get; set; } = "";
}

/// <summary>Uma transação da adquirente. As parcelas saem das contas de <see cref="ContasDoContrato"/>.</summary>
internal sealed class TransacaoGerada
{
    public required int Ordem { get; init; }

    /// <summary>O horário com segundos: o mesmo minuto da venda.</summary>
    public required DateTime DataHora { get; init; }

    public required Bandeira Bandeira { get; init; }

    public required bool Debito { get; set; }

    public required long BrutoCent { get; init; }

    public required string Autorizacao { get; init; }

    public required string FinalDoCartao { get; init; }

    public int Total { get; set; } = 1;

    /// <summary>Pode ter de 1 a 12 parcelas: é o que o gerador ajusta para fechar a contagem exata de parcelas.</summary>
    public bool Flexivel { get; init; }

    /// <summary><c>false</c> quando é só um NSU de uma venda que o extrato não tem.</summary>
    public bool NoExtrato { get; init; } = true;

    public bool PrecisaDeNsu { get; set; }

    public bool Estornada { get; init; }

    /// <summary>A taxa da parcela 1 acima do contrato, em centavos (0 = taxa certa).</summary>
    public int DeltaDaTaxaCent { get; set; }

    /// <summary>Quantos dias a parcela 1 é paga depois do vencimento (0 = em dia).</summary>
    public int DiasDeAtraso { get; set; }

    public long Nsu { get; set; }
}

internal readonly record struct ParcelaGerada(
    int Numero,
    long BrutoCent,
    long TaxaCent,
    long TaxaEsperadaCent,
    long LiquidoCent,
    DateOnly Vencimento,
    DateOnly DataDePagamento,
    string Situacao);
