namespace WiimControl;

sealed class LiveAudioStream : Stream
{
    private readonly Queue<byte[]> _chunks = new();
    private readonly object _gate = new();
    private int _offset;
    private long _buffered;
    private bool _complete;
    private TaskCompletionSource _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public long Buffered
    {
        get { lock (_gate) return _buffered; }
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public void Complete()
    {
        TaskCompletionSource arrived;
        lock (_gate)
        {
            _complete = true;
            arrived = _arrived;
        }
        arrived.TrySetResult();
    }

    public async Task WaitBufferedAsync(long bytes, TimeSpan longest, CancellationToken token = default)
    {
        var until = DateTime.UtcNow + longest;
        while (DateTime.UtcNow < until && !token.IsCancellationRequested)
        {
            Task arrived;
            lock (_gate)
            {
                if (_buffered >= bytes || _complete) return;
                arrived = _arrived.Task;
            }
            var left = until - DateTime.UtcNow;
            if (left <= TimeSpan.Zero) return;
            await Task.WhenAny(arrived, Task.Delay(left, token)).ConfigureAwait(false);
        }
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length == 0) return;
        TaskCompletionSource arrived;
        lock (_gate)
        {
            if (_complete) return;
            _chunks.Enqueue(buffer.ToArray());
            _buffered += buffer.Length;
            arrived = _arrived;
            _arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        arrived.TrySetResult();
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Write(buffer.Span);
        return ValueTask.CompletedTask;
    }

    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        while (true)
        {
            Task arrived;
            lock (_gate)
            {
                if (_chunks.Count > 0)
                {
                    int copied = 0;
                    while (copied < buffer.Length && _chunks.Count > 0)
                    {
                        var chunk = _chunks.Peek();
                        int take = Math.Min(buffer.Length - copied, chunk.Length - _offset);
                        chunk.AsSpan(_offset, take).CopyTo(buffer.Span[copied..]);
                        copied += take;
                        _offset += take;
                        if (_offset == chunk.Length)
                        {
                            _chunks.Dequeue();
                            _offset = 0;
                        }
                    }
                    _buffered -= copied;
                    return copied;
                }
                if (_complete) return 0;
                arrived = _arrived.Task;
            }
            await arrived.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) Complete();
        base.Dispose(disposing);
    }
}
