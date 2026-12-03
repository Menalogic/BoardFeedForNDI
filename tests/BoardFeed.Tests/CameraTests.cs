using System.Runtime.InteropServices;
using Xunit;

namespace BoardFeed.Tests;

public class CameraTests
{
    [Theory]   // the two addresses from a school's Hudl app, and other camera streams
    [InlineData("rtsp://10.0.0.21/axis-media/media.amp")]
    [InlineData("rtmp://10.0.0.22/live/tactical")]
    [InlineData("rtsp://admin:secret@192.168.1.20:554/stream1")]
    [InlineData("srt://10.0.0.5:9000")]
    [InlineData("  rtmp://camera.local/live/main  ")]
    public void Camera_addresses_are_accepted(string url) => Assert.Null(CameraUrl.Problem(url));

    [Theory]   // only network streams: no files, devices or other FFmpeg inputs
    [InlineData("")]
    [InlineData("10.0.0.22/live/tactical")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("C:\\videos\\game.mp4")]
    [InlineData("concat:a.mp4|b.mp4")]
    [InlineData("rtmp://")]
    [InlineData("rtsp://10.0.0.5/a b")]
    public void Other_inputs_are_refused(string url) => Assert.NotNull(CameraUrl.Problem(url));

    [Fact]
    public void Passwords_are_hidden_on_screen()
    {
        Assert.Equal("rtsp://admin:•••@192.168.1.20/stream1", CameraUrl.ForDisplay("rtsp://admin:secret@192.168.1.20/stream1"));
        Assert.Equal("rtmp://10.0.0.22/live/tactical", CameraUrl.ForDisplay("rtmp://10.0.0.22/live/tactical"));
    }

    [Theory]
    [InlineData("Focus Indoor", true)]
    [InlineData("Gym (North) #2", true)]
    [InlineData("", false)]
    [InlineData("Cam/1", false)]
    public void Camera_names(string name, bool ok) => Assert.Equal(ok, CameraUrl.NameProblem(name) is null);

    [Fact]   // FFmpeg's output line; "0x41524742" (the FourCC) mustn't be read as a size
    public void FFmpeg_output_size_is_read()
    {
        Assert.Equal((1920, 1080), CameraUrl.OutputSize(
            "  Stream #0:0: Video: rawvideo (BGRA / 0x41524742), bgra(pc, gbr/unknown/unknown, progressive), 1920x1080 [SAR 1:1 DAR 16:9], q=2-31, 1990656 kb/s, 30 fps, 30 tbn"));
        Assert.Equal((1280, 720), CameraUrl.OutputSize("  Stream #0:0: Video: rawvideo (BGRA / 0x41524742), bgra, 1280x720, 30 fps"));
        Assert.Null(CameraUrl.OutputSize("  Stream #0:1: Audio: pcm_s16le, 48000 Hz, stereo"));
    }

    [Fact]
    public void FFmpeg_reads_RTSP_over_TCP_and_writes_BGRA()
    {
        var rtsp = CameraUrl.FfmpegArguments("rtsp://10.0.0.21/axis-media/media.amp");
        Assert.Contains("tcp", rtsp);
        Assert.Equal("rtsp://10.0.0.21/axis-media/media.amp", rtsp[rtsp.ToList().IndexOf("-i") + 1]);
        var rtmp = CameraUrl.FfmpegArguments("rtmp://10.0.0.22/live/tactical");
        Assert.DoesNotContain("-rtsp_transport", rtmp);
        Assert.Equal("pipe:1", rtmp[^1]);
        Assert.Contains("bgra", rtmp);
    }

    [Fact]
    public void Camera_problems_are_in_plain_words()
    {
        Assert.Contains("same network", CameraStream.Explain("[tcp @ 0x1] Connection to tcp://10.0.0.5:554 failed: Connection timed out"));
        Assert.Contains("password", CameraStream.Explain("method DESCRIBE failed: 401 Unauthorized"));
        Assert.Contains("Trying again", CameraStream.Explain(null));
        Assert.Contains("stopped sending", CameraStream.Explain("[in#0/flv @ 0000016b037c39c0] Error during demuxing: I/O error"));
        Assert.Contains("no answer", CameraStream.Explain("Error opening input files: Error number -138 occurred"));
        Assert.DoesNotContain("@", CameraStream.Explain("[rtsp @ 000001] something odd happened: failed"));
    }

    [Fact]
    public void Cameras_are_sources_with_their_own_part()
    {
        var cam = CaptureSource.Camera(new SavedCamera { Name = "Focus Indoor", Url = "rtmp://10.0.0.22/live/tactical" });
        Assert.True(cam.IsStream);
        Assert.False(cam.IsWindow);
        Assert.False(cam.IsMonitor);
        Assert.Equal("Camera: Focus Indoor", cam.Label);
        Assert.Equal("Focus Indoor", cam.ShortLabel);
        Assert.Equal("camera:rtmp://10.0.0.22/live/tactical", cam.RegionKey);
        Assert.True(cam.SameAs(CaptureSource.Camera(new SavedCamera { Name = "Focus Indoor", Url = "rtmp://10.0.0.22/live/tactical" })));
    }

    [Fact]
    public void Bad_saved_cameras_are_dropped()
    {
        var s = Settings.Clean(new Settings
        {
            Cameras = [new() { Name = "Focus Indoor", Url = "rtmp://10.0.0.22/live/tactical" },
                       new() { Name = "focus indoor", Url = "rtsp://10.0.0.9/x" },
                       new() { Name = "Bad", Url = "file:///C:/x" }],
        });
        Assert.Single(s.Cameras);
    }

    [Fact]   // the settings file holds the password only encrypted; the camera still gets the full address
    public void Camera_passwords_are_kept_encrypted()
    {
        const string full = "rtsp://admin:s3cret!@192.168.1.20:554/stream1";
        var cam = SavedCamera.Create("Gym", full);
        Assert.DoesNotContain("s3cret", cam.Url);
        Assert.NotNull(cam.ProtectedUrl);
        Assert.DoesNotContain("s3cret", cam.ProtectedUrl!);
        Assert.Equal(full, cam.FullUrl());
        var json = System.Text.Json.JsonSerializer.Serialize(new Settings { Cameras = [cam] });
        Assert.DoesNotContain("s3cret", json);
        var source = CaptureSource.Camera(cam);
        Assert.Equal(full, source.StreamUrl);
        Assert.DoesNotContain("s3cret", source.RegionKey);   // saved parts are keyed by camera, not by password
    }

    [Fact]
    public void Camera_without_a_password_is_saved_as_is()
    {
        var cam = SavedCamera.Create("Focus Indoor", "rtmp://10.0.0.22/live/tactical");
        Assert.Equal("rtmp://10.0.0.22/live/tactical", cam.Url);
        Assert.Null(cam.ProtectedUrl);
        Assert.Equal(cam.Url, cam.FullUrl());
    }

    [Theory]   // passwords .NET would rewrite (accents, %-escapes) are still never saved in plain text
    [InlineData("rtsp://admin:café@10.0.0.5/stream", "café")]
    [InlineData("rtsp://admin:p%61ss@10.0.0.5/stream", "p%61ss")]
    [InlineData("rtsp://admin:a@b@10.0.0.5/stream", "a@b")]
    [InlineData("rtsp://:secret@10.0.0.5/stream", "secret")]
    public void Unusual_passwords_are_kept_encrypted(string full, string password)
    {
        var cam = SavedCamera.Create("Cam", full);
        Assert.DoesNotContain(password, cam.Url);
        Assert.NotNull(cam.ProtectedUrl);
        Assert.Equal(full, cam.FullUrl());
        Assert.DoesNotContain(password, CaptureSource.Camera(cam).RegionKey);
        Assert.DoesNotContain(password, System.Text.Json.JsonSerializer.Serialize(new Settings { Cameras = [cam] }));
    }

    [Fact]
    public void An_address_without_a_login_has_nothing_hidden()
    {
        Assert.False(CameraUrl.HasLogin("rtmp://10.0.0.22/live/tactical"));
        Assert.False(CameraUrl.HasLogin("rtsp://10.0.0.5/path@thing"));   // an @ after the address isn't a login
        Assert.Equal("rtsp://10.0.0.5/path@thing", CameraUrl.ForDisplay("rtsp://10.0.0.5/path@thing"));
    }

    [Fact]   // settings saved by an earlier version, with the password in plain text, are cleaned up on load
    public void Old_plain_text_passwords_are_encrypted_on_load()
    {
        const string full = "rtsp://admin:s3cret@10.0.0.5/stream";
        var s = Settings.Clean(new Settings
        {
            Cameras = [new() { Name = "Gym", Url = full }],
            Regions = new() { ["camera:" + full] = [0, 0, 640, 360] },
            RegionsOff = ["camera:" + full],
        });
        Assert.True(s.HidLogins);
        Assert.Equal(full, s.Cameras[0].FullUrl());
        var json = System.Text.Json.JsonSerializer.Serialize(s);
        Assert.DoesNotContain("s3cret", json);
        Assert.NotNull(s.RegionFor(CaptureSource.Camera(s.Cameras[0])) ?? s.SavedRegionFor(CaptureSource.Camera(s.Cameras[0])));
    }

    [Fact]   // JOBOBJECT_EXTENDED_LIMIT_INFORMATION on x64
    public void Job_object_layout_matches_windows() =>
        Assert.Equal(144, Marshal.SizeOf<KillWithApp.Native.ExtendedLimit>());
}
