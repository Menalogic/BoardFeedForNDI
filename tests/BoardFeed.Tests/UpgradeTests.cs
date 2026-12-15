using Xunit;

namespace BoardFeed.Tests;

public class UpgradeTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("BoardFeed-upgrade-").FullName;
    private string Current => Path.Combine(_folder, "BoardFeed", "settings.json");
    private string Legacy => Path.Combine(_folder, "NdiDpfFiles", "settings.json");
    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void Stable_build_uses_the_existing_settings_folder()
    {
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BoardFeed", "settings.json"), Settings.FilePath);
    }

    [Fact]
    public void Legacy_fallback_is_read_only_and_current_settings_have_priority()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Legacy)!);
        const string old = """{"FeedName":"Legacy","LastSource":"Window: Example","OutputSize":"Custom","CustomWidth":396,"CustomHeight":192,"OutputRate":"Fps5994","ShowPointer":true}""";
        File.WriteAllText(Legacy, old);
        var s = Settings.LoadFrom(Current,Legacy);
        Assert.Equal("Legacy",s.FeedName);
        Assert.Equal("Window: Example",s.LastSource);
        Assert.Equal(OutputRate.Fps5994,s.OutputRate);
        Assert.Equal(396,s.CustomWidth);
        Assert.Equal(192,s.CustomHeight);
        Assert.True(s.ShowPointer);
        s.FeedName = "Main";
        Assert.True(s.SaveTo(Current));
        Assert.Equal("Main",Settings.LoadFrom(Current,Legacy).FeedName);
        Assert.Equal(old,File.ReadAllText(Legacy));
    }

    [Theory]
    [InlineData(true,true)]
    [InlineData(true,false)]
    [InlineData(false,true)]
    [InlineData(false,false)]
    public void V122_camera_keeps_its_crop_and_masks_query_on_disk(bool password, bool disabled)
    {
        const string tail = "example.invalid/stream?key=example-token";
        var full = password ? "rtsp://user:example-password@" + tail : "rtsp://" + tail;
        var oldDisplay = password ? "rtsp://user:•••@" + tail : full;
        var oldKey = "camera:" + oldDisplay;
        var camera = new SavedCamera { Name="Court", Url=oldDisplay,
            ProtectedUrl=password ? Secret.Protect(full) : null };
        var old = new Settings { Cameras=[camera], LastSource="Camera: Court",
            Regions=new() { [oldKey]=[10,20,396,192] }, RegionsOff=disabled ? [oldKey] : [] };
        Assert.True(old.SaveTo(Current));
        for (int i=0; i<2; i++)
        {
            var loaded = Settings.LoadFrom(Current,Legacy);
            var cam = Assert.Single(loaded.Cameras);
            Assert.Equal(full, cam.FullUrl());
            Assert.DoesNotContain("example-token",cam.Url);
            var source = CaptureSource.Camera(cam);
            Assert.Equal(new Rectangle(10,20,396,192),loaded.SavedRegionFor(source));
            Assert.Equal(disabled,loaded.RegionFor(source) is null);
            Assert.Equal(loaded.LastSource,source.Label);
            Assert.Equal(i == 0, loaded.HidLogins);
            var saved = File.ReadAllText(Current);
            Assert.DoesNotContain("example-token",saved);
            Assert.DoesNotContain("example-password",saved);
        }
    }
}
