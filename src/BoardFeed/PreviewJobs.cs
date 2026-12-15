namespace BoardFeed;

/// <summary>UI-thread bookkeeping for one preview. Never let an old source hold up
/// a different one, or repeatedly launch more captures of the same frozen window.</summary>
internal sealed class PreviewJobs
{
    private readonly List<(CaptureSource Source, Task Task, long Started)> _pending = [];
    private Task? _current;
    public bool Stalled { get; private set; }

    internal bool Busy(CaptureSource source)
    {
        _pending.RemoveAll(job => job.Task.IsCompleted);
        Stalled = false;
        foreach (var job in _pending)
        {
            if (!job.Source.SameAs(source)) continue;
            Stalled = Environment.TickCount64 - job.Started >= 2000;
            return true;
        }
        return false;
    }

    internal void Start(CaptureSource source, Task task)
    {
        _current = task;
        _pending.Add((source, task, Environment.TickCount64));
    }

    internal void Detach(IDisposable capture)
    {
        var job = _current;
        _current = null;
        if (job is { IsCompleted: false })
            _ = job.ContinueWith(_ => capture.Dispose(), TaskScheduler.Default);
        else capture.Dispose();
    }
}
