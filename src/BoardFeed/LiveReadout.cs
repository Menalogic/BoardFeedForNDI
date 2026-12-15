namespace BoardFeed;

internal enum Health { Good, Attention, Error }

internal readonly record struct LiveState(string Text, Health Health)
{
    internal static LiveState Describe(long frames, bool stalled, CaptureResult capture, PictureMode requested,
        PictureMode published, int receivers)
    {
        if (stalled) return new("Video stalled", Health.Error);
        if (frames == 0) return new("Starting", Health.Attention);
        if (requested != published) return new("Switching", Health.Attention);
        if (published == PictureMode.Blackout) return new("Blackout", Health.Attention);
        if (published == PictureMode.Freeze) return new("Frozen", Health.Attention);
        if (capture == CaptureResult.StreamWaiting) return new("Waiting for camera", Health.Attention);
        if (capture != CaptureResult.Ok) return new("Capture interrupted", Health.Error);
        return receivers == 0 ? new("Waiting for receiver", Health.Attention) : new("Sending", Health.Good);
    }
}

// Use monotonic elapsed time and complete sampling intervals. Button clicks also
// refresh the UI and must not reset the baseline or count as slow intervals.
internal sealed class OutputMeter
{
    private TimeSpan _start;
    private long _frames;
    internal double? Fps { get; private set; }
    internal int SlowIntervals { get; private set; }

    internal void Sample(TimeSpan now, long frames, double target)
    {
        var seconds = (now - _start).TotalSeconds;
        if (seconds < 1) return;
        Fps = (frames - _frames) / seconds;
        SlowIntervals = Fps < target * 0.9 ? SlowIntervals + 1 : 0;
        _start = now;
        _frames = frames;
    }
}

internal sealed class LiveReadout : TableLayoutPanel
{
    private readonly Label[] _values = new Label[4];

    public LiveReadout()
    {
        Dock = DockStyle.Fill;
        AutoSize = true;
        Margin = new Padding(0,0,0,4);
        Padding = new Padding(10,7,10,7);
        BackColor = Theme.Page;
        ColumnCount = 4;
        RowCount = 2;
        string[] titles = ["OUTPUT", "ELAPSED", "FRAME RATE", "CONNECTIONS"];
        for (var i=0; i<4; i++)
        {
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, i==0 ? 34 : 22));
            Controls.Add(new Label { Text=titles[i], ForeColor=Theme.Muted, AutoSize=true,
                Font=Theme.Caption, Margin=new Padding(4,0,0,1) },i,0);
            _values[i] = new Label { AutoSize=true, Font=Theme.BigBold, Margin=new Padding(4,0,0,0),
                AccessibleName=titles[i] };
            Controls.Add(_values[i],i,1);
        }
    }

    internal void UpdateValues(TimeSpan elapsed, string rate, int receivers, LiveState state)
    {
        _values[0].Text = state.Text;
        _values[0].ForeColor = state.Health switch { Health.Error => Theme.Error, Health.Good => Theme.Good, _ => Theme.Warning };
        _values[1].Text = $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
        _values[2].Text = rate;
        _values[3].Text = receivers.ToString();
        _values[3].ForeColor = receivers == 0 ? Theme.Warning : Theme.Text;
    }
}
