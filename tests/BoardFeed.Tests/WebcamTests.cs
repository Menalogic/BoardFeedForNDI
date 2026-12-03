using Xunit;

namespace BoardFeed.Tests;

public class WebcamTests
{
    // FFmpeg 9.1's "-list_devices true -f dshow -i dummy" output (shortened)
    private const string Devices = """
        [in#0 @ 000001f6a68b3580] "HD Webcam USB" (video)
        [in#0 @ 000001f6a68b3580]   Alternative name "@device_pnp_\\?\usb#vid_0c45&pid_6366&mi_00#7&1a22b50&3&0000#{65e8773d}\global"
        [in#0 @ 000001f6a68b3580] "OBS Virtual Camera" (video)
        [in#0 @ 000001f6a68b3580] "USB Camera" (video)
        [in#0 @ 000001f6a68b3580] "USB Camera" (video)
        [in#0 @ 000001f6a68b3580] "Microphone (USB Camera)" (audio)
        """;

    // "-list_options true -f dshow -i video=HD Webcam USB"
    private const string Options = """
        [in#0 @ 00000214737d45c0]  Pin "Capture" (alternative pin name "Capture")
        [in#0 @ 00000214737d45c0]   vcodec=mjpeg  min s=1920x1080 fps=5 max s=1920x1080 fps=30
        [in#0 @ 00000214737d45c0]   vcodec=mjpeg  min s=1280x720 fps=5 max s=1280x720 fps=30
        [in#0 @ 00000214737d45c0]   vcodec=mjpeg  min s=640x480 fps=5 max s=640x480 fps=30
        [in#0 @ 00000214737d45c0]   pixel_format=yuyv422  min s=1920x1080 fps=5 max s=1920x1080 fps=5
        [in#0 @ 00000214737d45c0]   pixel_format=yuyv422  min s=1280x720 fps=10 max s=1280x720 fps=10
        [in#0 @ 00000214737d45c0]   pixel_format=yuyv422  min s=640x480 fps=30 max s=640x480 fps=30
        """;

    [Fact]
    public void Webcams_are_the_video_devices_and_twins_are_numbered()
    {
        var list = Webcams.ParseDevices(Devices);
        Assert.Equal(["HD Webcam USB", "OBS Virtual Camera", "USB Camera", "USB Camera"], list.Select(d => d.Name));
        Assert.Equal([0, 0, 0, 1], list.Select(d => d.Number));
        Assert.Equal("USB Camera (2)", list[3].Label);
        Assert.Equal("webcam:1:USB Camera", list[3].Address);
    }

    [Fact]   // 1080p compressed at 30, not 1080p raw at 5
    public void The_sharpest_smooth_mode_is_chosen()
    {
        var mode = Webcams.BestMode(Options)!;
        Assert.Equal(("mjpeg", 1920, 1080, 30.0), (mode.Codec, mode.Width, mode.Height, mode.Fps));
        var raw = Webcams.BestMode("pixel_format=yuyv422  min s=640x480 fps=30 max s=640x480 fps=30\npixel_format=yuyv422  min s=1280x720 fps=10 max s=1280x720 fps=10")!;
        Assert.Equal(("yuyv422", 640, 480), (raw.PixelFormat, raw.Width, raw.Height));
        Assert.Null(Webcams.BestMode("nothing listed"));
    }

    [Fact]
    public void A_webcam_is_a_camera_source_with_its_own_input()
    {
        var device = new Webcams.Device("HD Webcam USB", 0);
        var source = CaptureSource.Webcam(device);
        Assert.True(source.IsStream);
        Assert.True(source.IsWebcam);
        Assert.False(source.IsWindow);
        Assert.Equal("Webcam: HD Webcam USB", source.Label);
        Assert.Equal("HD Webcam USB", source.ShortLabel);
        Assert.Equal(device, Webcams.FromAddress(source.StreamUrl!));

        var args = CameraUrl.FfmpegArguments(source.StreamUrl!, Webcams.InputArguments(device, Webcams.BestMode(Options)));
        Assert.Equal("video=HD Webcam USB", args[args.ToList().IndexOf("-i") + 1]);
        Assert.Contains("dshow", args);
        Assert.Contains("1920x1080", args);
        Assert.Equal("pipe:1", args[^1]);
        Assert.DoesNotContain("-video_device_number", args);
        Assert.Contains("-video_device_number", Webcams.InputArguments(new Webcams.Device("USB Camera", 1), null));
    }

    [Fact]
    public void A_busy_webcam_is_explained()
    {
        Assert.Contains("busy", CameraStream.Explain("Could not run graph (sometimes caused by a device already in use by other application)", webcam: true));
        Assert.Contains("not found", CameraStream.Explain("Could not find video device with name [HD Webcam USB]", webcam: true));
    }
}
