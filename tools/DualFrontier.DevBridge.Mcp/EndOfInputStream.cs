using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace DualFrontier.DevBridge.Mcp;

/// <summary>Standard input, with a signal when it ends.</summary>
internal sealed class EndOfInputStream : Stream
{
    private readonly Stream _inner;
    private readonly CancellationTokenSource _ended;

    public EndOfInputStream(Stream inner, CancellationTokenSource ended)
    {
        _inner = inner;
        _ended = ended;
    }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => Seen(_inner.Read(buffer, offset, count), count);

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        => Seen(await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false), buffer.Length);

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private int Seen(int read, int asked)
    {
        if (read == 0 && asked > 0)
        {
            _ended.Cancel();
        }

        return read;
    }
}
