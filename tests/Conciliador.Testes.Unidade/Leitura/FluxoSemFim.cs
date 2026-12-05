namespace Conciliador.Testes.Unidade.Leitura;

/// <summary>
/// Um <see cref="Stream"/> que entrega o <c>inicio</c> uma vez e depois repete o <c>repetido</c> para sempre.
/// Serve para provar que o leitor não carrega o arquivo: com um arquivo sem fim, só quem lê uma linha por vez
/// devolve alguma coisa. Se o leitor tentar ler tudo, o fluxo avisa (em vez de travar o teste) ao passar do limite.
/// </summary>
internal sealed class FluxoSemFim(string inicio, string repetido, long limiteDeBytes = 64L * 1024 * 1024) : Stream
{
    private readonly byte[] _inicio = System.Text.Encoding.UTF8.GetBytes(inicio);
    private readonly byte[] _repetido = System.Text.Encoding.UTF8.GetBytes(repetido);

    /// <summary>Quantos bytes já foram entregues a quem lê.</summary>
    public long BytesLidos { get; private set; }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        if (BytesLidos >= limiteDeBytes)
        {
            throw new InvalidOperationException("O leitor consumiu o fluxo sem fim além do limite: ele não está lendo por streaming.");
        }

        for (var i = 0; i < buffer.Length; i++)
        {
            buffer[i] = BytesLidos < _inicio.Length
                ? _inicio[BytesLidos]
                : _repetido[(BytesLidos - _inicio.Length) % _repetido.Length];
            BytesLidos++;
        }

        return buffer.Length;
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        => ValueTask.FromResult(Read(buffer.Span));

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => Task.FromResult(Read(buffer.AsSpan(offset, count)));

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
