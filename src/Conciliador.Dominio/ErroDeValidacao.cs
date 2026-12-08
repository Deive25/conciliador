namespace Conciliador.Dominio;

/// <summary>
/// Um erro de validação de uma entrada do domínio. O <see cref="Campo"/> usa o caminho que a API devolve no 400
/// (por exemplo <c>condicoes[2].taxa</c>), e a mensagem é para quem usa o sistema.
/// </summary>
public sealed record ErroDeValidacao(string Campo, string Mensagem);
