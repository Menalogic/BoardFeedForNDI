namespace BoardFeed;

/// <summary>One capture in flight. Only the worker calls into the source, which may hang
/// inside PrintWindow. The sender can always repeat its last complete frame or render black.
/// The worker never sees the NDI sender or its buffers.</summary>
internal sealed class CaptureWorker : IDisposable
{
    private readonly object _gate = new();
    private readonly Func<CaptureResult> _grab;
    private readonly Action _release;
    private bool _closed, _ready;
    private CaptureResult _result;
    private Exception? _failure;

    internal CaptureWorker(Func<CaptureResult> grab, Action release)
    {
        _grab = grab;
        _release = release;
        new Thread(Loop) { IsBackground = true, Name = "Board Feed capture" }.Start();
    }

    private void Loop()
    {
        try
        {
            while (true)
            {
                lock (_gate)
                {
                    while (_ready && !_closed) Monitor.Wait(_gate);
                    if (_closed) return;
                }
                var result = _grab();
                lock (_gate)
                {
                    _result = result;
                    _ready = true;
                    Monitor.Pulse(_gate);
                }
            }
        }
        catch (Exception ex)
        {
            lock (_gate) { _failure = ex; Monitor.Pulse(_gate); }
        }
        finally { _release(); }
    }

    // Copy before releasing the worker to overwrite the capture. No lock is held
    // while Windows draws, or while NDI waits for the next output frame.
    internal CaptureResult? Read(int waitMs, Action copy)
    {
        lock (_gate)
        {
            if (!_ready && !_closed && _failure == null && waitMs > 0) Monitor.Wait(_gate, waitMs);
            if (_failure != null) throw new InvalidOperationException(_failure.Message, _failure);
            if (!_ready || _closed) return null;
            if (_result == CaptureResult.Ok) copy();
            _ready = false;
            Monitor.Pulse(_gate);
            return _result;
        }
    }

    public void Dispose()
    {
        lock (_gate) { _closed = true; Monitor.PulseAll(_gate); }
    }
}
