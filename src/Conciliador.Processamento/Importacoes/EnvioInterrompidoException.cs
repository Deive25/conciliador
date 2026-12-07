namespace Conciliador.Processamento.Importacoes;

/// <summary>
/// A leitura do conteúdo enviado falhou (corpo cortado, conexão caiu): erro de quem enviou.
/// Fica separada de um <see cref="IOException"/> da gravação na pasta, que é erro do servidor.
/// </summary>
public sealed class EnvioInterrompidoException(Exception causa)
    : Exception("A leitura do arquivo enviado foi interrompida.", causa);
