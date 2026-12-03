using System.Runtime.InteropServices;
using Xunit;

namespace BoardFeed.Tests;

public class PictureLookTests
{
    // a 3 × 2 picture whose pixels are numbered 1..6, row by row:  1 2 3 / 4 5 6
    private static uint[] Apply(PictureLook look, out int w, out int h)
    {
        uint[] src = [1, 2, 3, 4, 5, 6];
        (w, h) = look.Size(3, 2);
        var dst = new uint[6];
        var s = GCHandle.Alloc(src, GCHandleType.Pinned);
        var d = GCHandle.Alloc(dst, GCHandleType.Pinned);
        try { look.Apply(s.AddrOfPinnedObject(), 3, 2, d.AddrOfPinnedObject()); }
        finally { s.Free(); d.Free(); }
        return dst;
    }

    [Theory]
    [InlineData(0, false, 3, 2, new uint[] { 1, 2, 3, 4, 5, 6 })]
    [InlineData(0, true, 3, 2, new uint[] { 3, 2, 1, 6, 5, 4 })]     // mirror: left and right swapped
    [InlineData(90, false, 2, 3, new uint[] { 4, 1, 5, 2, 6, 3 })]   // turned right: the left column becomes the top row
    [InlineData(180, false, 3, 2, new uint[] { 6, 5, 4, 3, 2, 1 })]
    [InlineData(270, false, 2, 3, new uint[] { 3, 6, 2, 5, 1, 4 })]  // turned left
    [InlineData(90, true, 2, 3, new uint[] { 1, 4, 2, 5, 3, 6 })]    // turned right, then mirrored
    public void Pictures_are_turned_then_mirrored(int turn, bool mirror, int ew, int eh, uint[] expected)
    {
        var got = Apply(new PictureLook(turn, mirror), out var w, out var h);
        Assert.Equal((ew, eh), (w, h));
        Assert.Equal(expected, got);
    }

    [Fact]   // the still for "Part of it" is turned the same way as the feed
    public void Stills_match_the_feed()
    {
        foreach (var look in new[] { new PictureLook(90, false), new PictureLook(270, true), new PictureLook(180, true), new PictureLook(0, true) })
        {
            using var bmp = new Bitmap(3, 2, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            for (var i = 0; i < 6; i++) bmp.SetPixel(i % 3, i / 3, Color.FromArgb(255, i + 1, 0, 0));
            look.Apply(bmp);
            var feed = Apply(look, out var w, out var h);
            Assert.Equal((w, h), (bmp.Width, bmp.Height));
            for (var i = 0; i < 6; i++) Assert.Equal((int)feed[i], bmp.GetPixel(i % w, i / w).R);
        }
    }

    [Fact]   // a webcam's look is remembered; changing it forgets the part chosen on the old picture
    public void Looks_are_saved_per_webcam_and_reset_the_part()
    {
        var s = new Settings();
        var cam = CaptureSource.Webcam(new Webcams.Device("HD Webcam USB", 0));
        s.Regions[cam.RegionKey] = [0, 0, 640, 360];
        var path = Settings.FilePath;   // SetLook saves: keep the real settings file safe
        var backup = File.Exists(path) ? File.ReadAllBytes(path) : null;
        try
        {
            s.SetLook(cam, new PictureLook(90, true));
            Assert.Equal(new PictureLook(90, true), s.LookFor(cam));
            Assert.Null(s.SavedRegionFor(cam));
            Assert.Equal(PictureLook.None, s.LookFor(CaptureSource.Camera(new SavedCamera { Name = "x", Url = "rtmp://10.0.0.22/live/x" })));
        }
        finally
        {
            if (backup is null) File.Delete(path); else File.WriteAllBytes(path, backup);
        }
    }
}
