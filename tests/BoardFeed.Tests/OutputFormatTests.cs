using Xunit;

namespace BoardFeed.Tests;

public class OutputFormatTests
{
    [Theory]   // CueGem's presets
    [InlineData(OutputSize.FullHd1080, 1920, 1080)]
    [InlineData(OutputSize.Hd720, 1280, 720)]
    [InlineData(OutputSize.Sd480, 854, 480)]
    [InlineData(OutputSize.Sd360, 640, 360)]
    [InlineData(OutputSize.Sd240, 426, 240)]
    [InlineData(OutputSize.Sd144, 256, 144)]
    public void Presets_have_cuegems_sizes(OutputSize size, int w, int h)
    {
        var (format, error) = OutputFormat.Create(size, OutputRate.Fps30, null, null);
        Assert.Null(error);
        Assert.Equal(new OutputFormat(w, h, 30, 1), format);
    }

    [Theory]
    [InlineData("396", "192")]
    [InlineData("1152", "640")]
    [InlineData("360", "198")]
    [InlineData("16", "16")]
    [InlineData("1920", "1080")]
    public void Custom_sizes_within_the_limits_are_used_exactly(string w, string h)
    {
        var (format, error) = OutputFormat.Create(OutputSize.Custom, OutputRate.Fps2997, w, h);
        Assert.Null(error);
        Assert.Equal(new OutputFormat(int.Parse(w), int.Parse(h), 30000, 1001), format);   // 29.97 kept as a fraction
    }

    [Theory]
    [InlineData("395", "192")]    // odd
    [InlineData("396", "193")]
    [InlineData("14", "192")]     // too small
    [InlineData("1922", "192")]   // too wide
    [InlineData("396", "1082")]   // too high
    [InlineData("396px", "192")]
    [InlineData("", "192")]
    [InlineData("-396", "192")]
    public void Custom_sizes_outside_the_limits_are_refused(string w, string h)
    {
        var (format, error) = OutputFormat.Create(OutputSize.Custom, OutputRate.Fps30, w, h);
        Assert.Null(format);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Theory]
    [InlineData(1920, 1080, 396, 192, 27, 0, 341, 192)]     // 16:9 into a wider board: bars left and right
    [InlineData(1920, 1080, 1152, 640, 7, 0, 1138, 640)]    // gym board 1.8:1 is a bit wider than 16:9: thin bars at the sides
    [InlineData(1080, 1920, 396, 192, 144, 0, 108, 192)]    // portrait: tall bars
    [InlineData(2000, 500, 396, 192, 0, 46, 396, 99)]       // very wide: bars above and below
    [InlineData(396, 192, 396, 192, 0, 0, 396, 192)]        // same size: fills exactly
    [InlineData(800, 400, 1920, 1080, 0, 60, 1920, 960)]    // enlarges too
    public void Fit_keeps_proportions_and_centres(int sw, int sh, int ow, int oh, int x, int y, int w, int h) =>
        Assert.Equal((x, y, w, h), OutputFormat.Fit(sw, sh, ow, oh));

    [Fact]
    public void Fit_never_leaves_the_output()
    {
        foreach (var (sw, sh) in new[] { (1, 1000), (1000, 1), (1366, 768), (3440, 1440), (7, 3) })
        foreach (var (ow, oh) in new[] { (396, 192), (16, 16), (1920, 1080), (360, 198) })
        {
            var (x, y, w, h) = OutputFormat.Fit(sw, sh, ow, oh);
            Assert.InRange(w, 1, ow);
            Assert.InRange(h, 1, oh);
            Assert.True(x >= 0 && y >= 0 && x + w <= ow && y + h <= oh);
            Assert.True(w == ow || h == oh);   // as large as fits
        }
    }

    [Theory]
    [InlineData("Board", null)]
    [InlineData("Replay-Main", null)]
    [InlineData("Gym ribbon 2", null)]
    [InlineData("", "Type a name for the feed.")]
    [InlineData("   ", "Type a name for the feed.")]
    [InlineData("Board (left)", "Use only letters, numbers, spaces, - _ and . in the feed name.")]
    [InlineData("Café", "Use only letters, numbers, spaces, - _ and . in the feed name.")]
    public void Feed_names(string name, string? problem) => Assert.Equal(problem, FeedName.Problem(name));

    [Fact]
    public void Full_name_and_its_dpf_file()
    {
        var full = FeedName.FullName("gym-pc", " Board ");
        Assert.Equal("GYM-PC (Board)", full);
        Assert.Equal("BF-Name GYM-PC (Board).dpf", DpfFile.FileName(full));
        Assert.Equal("src=ndi://*?name=GYM-PC+%28Board%29\r\n", DpfFile.Content(full));
    }
}
