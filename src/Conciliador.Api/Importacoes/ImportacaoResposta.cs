using Conciliador.Processamento.Dados;

namespace Conciliador.Api.Importacoes;

public sealed record ContagensResposta(int Lidas, int Novas, int Atualizadas, int SemMudanca);

public sealed record ErroResposta(int Linha, string? Coluna, string Mensagem);

/// <summary>A importação como a API a mostra. A parte 2 do 1.3 preenche as contagens e os erros.</summary>
public sealed record ImportacaoResposta(
    long Id,
    string Tipo,
    string? NomeOriginal,
    long TamanhoBytes,
    string Sha256,
    DateTimeOffset RecebidaEm,
    string Situacao,
    int Tentativas,
    string? Erro,
    ContagensResposta? Contagens,
    int TotalErros,
    IReadOnlyList<ErroResposta> Erros)
{
    public static ImportacaoResposta De(Importacao i) => new(
        i.Id,
        i.Tipo.ToString().ToLowerInvariant(),
        i.NomeOriginal,
        i.TamanhoBytes,
        i.Sha256,
        i.RecebidaEm,
        i.Trabalho.Situacao.ToString().ToLowerInvariant(),
        i.Trabalho.Tentativas,
        i.Trabalho.Erro,
        i.Lidas is { } lidas
            ? new ContagensResposta(lidas, i.Novas ?? 0, i.Atualizadas ?? 0, i.SemMudanca ?? 0)
            : null,
        i.TotalErros,
        [.. i.Erros.Select(e => new ErroResposta(e.Linha, e.Coluna, e.Mensagem))]);
}
