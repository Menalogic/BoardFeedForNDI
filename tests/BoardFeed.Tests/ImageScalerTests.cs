using System.Runtime.InteropServices;
using Xunit;

namespace BoardFeed.Tests;

public class ImageScalerTests
{
    [Theory]
    [InlineData(1920, 1162)]
    [InlineData(1920, 396)]
    [InlineData(1080, 640)]
    [InlineData(200, 396)]   // enlarging
    [InlineData(500, 500)]
    public void Every_output_pixel_takes_a_full_share_of_the_source(int src, int dst)
    {
        foreach (var t in ImageScaler.Plan(src, dst))
        {
            Assert.InRange(t.Weights.Sum(), 0.999f, 1.001f);
            Assert.InRange(t.First, 0, src - 1);
            Assert.InRange(t.First + t.Weights.Length - 1, 0, src - 1);
        }
    }

    [Fact]   // halving averages each 2 × 2 block
    public void Shrinking_averages_the_pixels_covered()
    {
        var src = new byte[4 * 2 * 4];
        // row 0: black, white, red, red; row 1: black, white, red, red (BGRA)
        byte[][] row = [[0, 0, 0, 255], [255, 255, 255, 255], [0, 0, 255, 255], [0, 0, 255, 255]];
        for (var y = 0; y < 2; y++)
            for (var x = 0; x < 4; x++) row[x].CopyTo(src, (y * 4 + x) * 4);
        var dst = Run(src, 4, 2, 2, 1);
        Assert.Equal(new byte[] { 128, 128, 128, 255, 0, 0, 255, 255 }, dst);
    }

    [Fact]
    public void A_flat_colour_stays_the_same_at_any_size()
    {
        var src = new byte[37 * 23 * 4];
        for (var i = 0; i < src.Length; i += 4) { src[i] = 10; src[i + 1] = 120; src[i + 2] = 230; src[i + 3] = 255; }
        foreach (var (w, h) in new[] { (11, 7), (37, 23), (80, 50) })
        {
            var dst = Run(src, 37, 23, w, h);
            for (var i = 0; i < dst.Length; i += 4) Assert.Equal(new byte[] { 10, 120, 230, 255 }, dst[i..(i + 4)]);
        }
    }

    [Theory]   // an app that ignores display scaling fills only this much of its captured picture
    [InlineData(1000, 500, 96, 120, 800, 400)]    // 125 %
    [InlineData(1200, 600, 96, 144, 800, 400)]    // 150 %
    [InlineData(800, 400, 96, 96, 800, 400)]      // 100 %: all of it
    [InlineData(1200, 600, 144, 144, 1200, 600)]  // aware of the scaling: all of it
    [InlineData(1200, 600, 120, 144, 1000, 500)]  // started at 125 %, now on a 150 % screen
    public void Unscaled_apps_fill_part_of_the_picture(int w, int h, int drawnDpi, int monitorDpi, int ew, int eh) =>
        Assert.Equal(new Size(ew, eh), Win32.DrawnSize(w, h, drawnDpi, monitorDpi));

    private static byte[] Run(byte[] src, int sw, int sh, int dw, int dh)
    {
        var s = GCHandle.Alloc(src, GCHandleType.Pinned);
        var dst = new byte[dw * dh * 4];
        var d = GCHandle.Alloc(dst, GCHandleType.Pinned);
        try { ImageScaler.Scale(s.AddrOfPinnedObject(), sw * 4, new Rectangle(0, 0, sw, sh), d.AddrOfPinnedObject(), dw * 4, new Rectangle(0, 0, dw, dh)); }
        finally { s.Free(); d.Free(); }
        return dst;
    }
}
