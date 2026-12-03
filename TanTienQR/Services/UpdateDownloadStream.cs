namespace TanTienQR.Services;

/// <summary>Counts actual bytes read; the signed manifest is authoritative even without Content-Length.</summary>
internal sealed class UpdateDownloadStream(
    Stream inner, long expectedBytes, Action<long> progress, Action completed) : Stream
{
    private long _received;
    private bool _completed;

    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => _received; set => throw new NotSupportedException(); }

    private int Record(int read)
    {
        if (read == 0)
        {
            if (_received != expectedBytes)
                throw new InvalidDataException("Tải bị gián đoạn: số byte nhận được không khớp manifest đã ký.");
            if (!_completed)
            {
                _completed = true;
                completed();
            }
            return 0;
        }
        _received = checked(_received + read);
        if (_received > expectedBytes)
            throw new InvalidDataException("Tệp tải về vượt kích thước đã ký.");
        progress(_received);
        return read;
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        count == 0 ? 0 : Record(inner.Read(buffer, offset, count));

    public override int Read(Span<byte> buffer) =>
        buffer.Length == 0 ? 0 : Record(inner.Read(buffer));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        buffer.Length == 0 ? 0 : Record(await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false));

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    protected override void Dispose(bool disposing)
    {
        if (disposing) inner.Dispose();
        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        await inner.DisposeAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
