using System.Runtime.InteropServices;
using Xunit;

namespace BoardFeed.Tests;

public class ReliabilityTests
{
    private sealed class Resource : IDisposable
    {
        internal TaskCompletionSource Released { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Dispose() => Released.SetResult();
    }

    [Fact]
    public async Task A_blocked_window_does_not_own_the_next_preview()
    {
        var jobs = new PreviewJobs();
        var window = new CaptureSource("Window: Clock", null, Rectangle.Empty, (IntPtr)43, 1);
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var old = new Resource();
        jobs.Start(window, pending.Task);
        jobs.Detach(old);
        Assert.False(old.Released.Task.IsCompleted);
        Assert.True(jobs.Busy(window with { Label = "New title" }));
        Assert.False(jobs.Busy(CaptureSource.Pattern));
        var current = new Resource();
        jobs.Start(CaptureSource.Pattern,Task.CompletedTask);
        jobs.Detach(current);
        Assert.True(current.Released.Task.IsCompleted);
        Assert.True(jobs.Busy(window));
        pending.SetResult();
        await old.Released.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(jobs.Busy(window));
    }

    [Fact]
    public void Blocked_capture_allows_blackout_and_defers_free_until_return()
    {
        using var entered = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        using var freed = new ManualResetEventSlim();
        using var worker = new CaptureWorker(() =>
        {
            entered.Set();
            resume.Wait(TimeSpan.FromSeconds(10));
            return CaptureResult.Ok;
        }, freed.Set);
        var buffer = Marshal.AllocHGlobal(4);
        try
        {
            Assert.True(entered.Wait(2000));
            var picture = new PictureControl();
            picture.Toggle(PictureMode.Blackout);
            Assert.Null(worker.Read(0, () => Assert.Fail("Partial picture copied")));
            Assert.Equal(PictureMode.Blackout, picture.Render(buffer, IntPtr.Zero, IntPtr.Zero, 4));
            Assert.Equal(unchecked((int)0xff000000), Marshal.ReadInt32(buffer));
            worker.Dispose();
            Assert.False(freed.IsSet);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            resume.Set();
            Assert.True(freed.Wait(2000));
        }
    }

    [Fact]
    public void Copies_only_completed_pictures_and_recovers_after_interruption()
    {
        var count = 0;
        var copies = 0;
        using var worker = new CaptureWorker(() => ++count switch
        {
            1 => CaptureResult.Minimized,
            2 => CaptureResult.Ok,
            _ => CaptureResult.Gone
        }, () => { });
        Assert.Equal(CaptureResult.Minimized, worker.Read(2000, () => copies++));
        Assert.Equal(CaptureResult.Ok, worker.Read(2000, () => copies++));
        Assert.Equal(CaptureResult.Gone, worker.Read(2000, () => copies++));
        Assert.Equal(1, copies);
    }

    [Fact]
    public void Capture_errors_reach_the_sender()
    {
        using var worker = new CaptureWorker(() => throw new IOException("Disconnected"), () => { });
        var error = Assert.Throws<InvalidOperationException>(() => worker.Read(2000, () => { }));
        Assert.IsType<IOException>(error.InnerException);
    }

    [Fact]
    public void Saved_window_never_relies_on_recycled_handles()
    {
        var a = new CaptureSource("Window: Clock", null, Rectangle.Empty, (IntPtr)43, 1);
        var b = a with { Window = (IntPtr)44 };
        var choices = CaptureSource.Disambiguate([a,b]).ToList();
        foreach (var key in new[] { a.Label, choices[0].Label, choices[0].SavedKey })
        {
            Assert.Equal(-1,CaptureSource.ResolveSaved(choices,key,out var ambiguous));
            Assert.True(ambiguous);
        }
        Assert.Equal(-1,CaptureSource.ResolveSaved([b],choices[0].SavedKey,out var manual));
        Assert.True(manual);
        Assert.Equal(0,CaptureSource.ResolveSaved([a],a.SavedKey,out var unique));
        Assert.False(unique);
    }

    [Fact]
    public void Restores_unique_monitor_and_pattern_but_rejects_duplicate_labels()
    {
        var monitor = new CaptureSource("Main", "display1", Rectangle.Empty, IntPtr.Zero);
        CaptureSource[] list = [monitor, CaptureSource.Pattern];
        Assert.Equal(0, CaptureSource.ResolveSaved(list, "display1", out _));
        Assert.Equal(1, CaptureSource.ResolveSaved(list, "Test pattern", out _));
        Assert.Equal(-1, CaptureSource.ResolveSaved([monitor,monitor], "display1", out var ambiguous));
        Assert.True(ambiguous);
        Assert.Equal(-1, CaptureSource.ResolveSaved(list, null, out _));
    }

    [Fact]
    public void Meter_uses_actual_time_and_ignores_extra_UI_ticks()
    {
        var meter = new OutputMeter();
        void Sample(double time, long frames) => meter.Sample(TimeSpan.FromSeconds(time),frames,30);
        Sample(.5,15);
        Assert.Null(meter.Fps);
        Sample(1.25,25);
        Assert.Equal(20d,meter.Fps);
        Sample(1.251,25);
        Sample(1.30,26);
        Assert.Equal(1,meter.SlowIntervals);
        Sample(2.25,25);
        Assert.Equal(0d,meter.Fps);
        Assert.Equal(2,meter.SlowIntervals);
        Sample(3.25,55);
        Assert.Equal(30d,meter.Fps);
        Assert.Equal(0,meter.SlowIntervals);
    }
}
