using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Xunit;

namespace BoardFeed.Tests;

public class OperatorTests
{
    [Fact]
    public void Shrinking_list_cannot_restore_an_unrelated_source()
    {
        var gone = new CaptureSource("Old", null, Rectangle.Empty, (IntPtr)14, 7);
        var recycled = gone with { ProcessId = 8 };
        Assert.Equal(-1, SendFeedPanel.RestoreIndex([recycled, CaptureSource.Pattern], gone));
        Assert.Equal(0, SendFeedPanel.RestoreIndex([gone with { Label = "Changed" }], gone));
        Assert.Equal(-1, SendFeedPanel.RestoreIndex([], null));
    }

    [Fact]
    public void Duplicate_titles_keep_both_windows()
    {
        var a = new CaptureSource("Browser", null, Rectangle.Empty, (IntPtr)2, 4);
        var b = a with { Window = (IntPtr)3 };
        var windows = CaptureSource.Disambiguate([a,b]).ToArray();
        Assert.Equal(2,windows.Length);
        Assert.NotEqual(windows[0].Label,windows[1].Label);
        Assert.True(windows[1].SameAs(b));
    }

    [Theory]
    [InlineData("rtsp://example.invalid/video?token=hidden")]
    [InlineData("rtmp://guest:hidden@example.invalid/feed?auth=hidden")]
    [InlineData("rtsp://example.invalid/video#hidden")]
    public void Address_and_crop_do_not_expose_tokens(string url)
    {
        var settings = Settings.Clean(new Settings {
            Cameras = [new SavedCamera { Name="Gym", Url=url }],
            Regions = new() { ["camera:" + url] = [0,0,200,200] },
            RegionsOff = ["camera:" + url]
        });
        var camera = Assert.Single(settings.Cameras);
        Assert.Equal(url,camera.FullUrl());
        var src = CaptureSource.Camera(camera);
        Assert.Null(settings.RegionFor(src));
        Assert.NotNull(settings.SavedRegionFor(src));
        Assert.DoesNotContain("hidden",JsonSerializer.Serialize(settings));
    }

    [Fact]
    public void Saved_setup_round_trips_and_rejects_bad_dimensions()
    {
        var p = new BoardSetup("Gym",396,192,"Monitor","Board",OutputRate.Fps2997,true,
            AudioChoice.SilenceKey,new PictureLook(90,true),new Rectangle(3,4,100,90));
        var json = JsonSerializer.Serialize(new Settings { Setups = [p,p with { Title="Invalid", Width=13 },p with { Title="gym" }] });
        Assert.Equal(p,Assert.Single(Settings.Clean(JsonSerializer.Deserialize<Settings>(json)!).Setups));
    }

    [Fact]
    public void Test_pattern_uses_requested_size_without_an_input()
    {
        Assert.False(CaptureSource.Pattern.IsWindow);
        using var capture = new ScreenCapture(CaptureSource.Pattern,396,192);
        Assert.Equal(CaptureResult.Ok,capture.Capture());
        using var picture = capture.Snapshot();
        Assert.Equal(new Size(396,192),picture.Size);
        Assert.NotEqual(picture.GetPixel(12,15),picture.GetPixel(310,15));
    }

    [Theory]
    [InlineData(PictureMode.Normal, 41)]
    [InlineData(PictureMode.Freeze, 42)]
    [InlineData(PictureMode.Blackout, unchecked((int)0xff000000))]
    public void Sender_selects_correct_pixels(PictureMode mode,int expected)
    {
        var ptr=Marshal.AllocHGlobal(12);
        try
        {
            Marshal.WriteInt32(ptr,41);
            Marshal.WriteInt32(ptr+4,42);
            var picture=new PictureControl();
            picture.Toggle(mode);
            Assert.Equal(mode, picture.Render(ptr+8,ptr,ptr+4,4));
            Assert.Equal(expected,Marshal.ReadInt32(ptr+8));
        }
        finally { Marshal.FreeHGlobal(ptr); }
    }

    [Fact]
    public void Blackout_does_not_reveal_changed_source_until_resume()
    {
        var ptr = Marshal.AllocHGlobal(12);
        try
        {
            var control = new PictureControl();
            Marshal.WriteInt32(ptr, 101);
            Marshal.WriteInt32(ptr+4, 202);
            int Send()
            {
                control.Render(ptr+8, ptr, ptr+4, 4);
                return Marshal.ReadInt32(ptr+8);
            }
            control.Toggle(PictureMode.Freeze);
            Assert.Equal(202, Send());
            Marshal.WriteInt32(ptr+4, 303);
            control.Toggle(PictureMode.Blackout);
            Assert.Equal(unchecked((int)0xff000000), Send());
            Assert.True(control.ReturningToFreeze);
            control.Toggle(PictureMode.Blackout);
            Assert.Equal(202, Send());
            control.Toggle(PictureMode.Freeze);
            Assert.Equal(101, Send());
            control.Toggle(PictureMode.Freeze);
            Assert.Equal(303, Send());
        }
        finally { Marshal.FreeHGlobal(ptr); }
    }

    [Theory]
    [InlineData(0,false,CaptureResult.Ok,0,"Starting")]
    [InlineData(10,true,CaptureResult.Ok,1,"Video stalled")]
    [InlineData(10,false,CaptureResult.StreamWaiting,1,"Waiting for camera")]
    [InlineData(10,false,CaptureResult.Minimized,1,"Capture interrupted")]
    [InlineData(10,false,CaptureResult.Ok,0,"Waiting for receiver")]
    [InlineData(10,false,CaptureResult.Ok,2,"Sending")]
    public void Header_reports_current_conditions(long frames, bool stalled, CaptureResult capture, int receivers, string expected)
    {
        var state = LiveState.Describe(frames,stalled,capture,PictureMode.Normal,PictureMode.Normal,receivers);
        Assert.Equal(expected,state.Text);
        Assert.Equal(expected == "Sending", state.Health == Health.Good);
    }

    [Theory]
    [InlineData(CaptureResult.Gone,"disconnected")]
    [InlineData(CaptureResult.Minimized,"Restore")]
    [InlineData(CaptureResult.NotResponding,"responding")]
    [InlineData(CaptureResult.StreamWaiting,"camera")]
    [InlineData(CaptureResult.Failed,"source")]
    public void Missing_picture_has_an_actionable_reason(CaptureResult result,string term)
    {
        Assert.Contains(term,SendFeedPanel.PreviewProblem(result,null));
        Assert.Null(SendFeedPanel.PreviewProblem(CaptureResult.Ok,null));
    }

    [Fact]
    public void Blackout_must_be_published_before_it_is_reported()
    {
        var state = LiveState.Describe(65,false,CaptureResult.Ok,PictureMode.Blackout,PictureMode.Normal,1);
        Assert.Equal("Switching",state.Text);
        Assert.Equal("Blackout",LiveState.Describe(66,false,CaptureResult.Ok,PictureMode.Blackout,PictureMode.Blackout,1).Text);
    }

    [Fact]
    public async Task Stop_gates_audio_before_capture_thread_can_exit()
    {
        // Deliberately omit the native sender. An audio callback reaching native code would fail.
        var feed=(NdiFeed)RuntimeHelpers.GetUninitializedObject(typeof(NdiFeed));
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        void Set(string name,object value)=>typeof(NdiFeed).GetField(name,flags)!.SetValue(feed,value);
        Set("_stopLock",new object());
        Set("_exitLock",new object());
        using var gate=new ManualResetEventSlim(false);
        var thread=new Thread(()=>gate.Wait()){IsBackground=true};
        Set("_thread",thread);
        thread.Start();
        try
        {
            Assert.False(feed.AudioClosed);
            var stop=feed.StopAsync();
            Assert.True(feed.AudioClosed);
            Assert.Same(stop,feed.StopAsync());
            void Block()=>typeof(NdiFeed).GetMethod("SendAudio",flags)!.Invoke(feed,[new float[]{1,1},1]);
            Block();
            await stop;
            Block();
            Assert.Equal(0f,feed.AudioLevel);
        }
        finally
        {
            gate.Set();
            thread.Join();
            if((bool)typeof(NdiFeed).GetField("_abandonedHere",flags)!.GetValue(feed)!)
            {
                var counter=typeof(NdiFeed).GetField("_abandoned",BindingFlags.Static|BindingFlags.NonPublic)!;
                counter.SetValue(null,(int)counter.GetValue(null)!-1);
            }
        }
    }
}
