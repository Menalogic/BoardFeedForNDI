namespace BoardFeed;

/// <summary>
/// Resizes BGRA pictures fast and well, on all the processor's cores: shrinking averages every source pixel an output
/// pixel covers (area averaging, like Windows' HALFTONE mode, so text stays readable); enlarging blends the nearest
/// four (bilinear). Replaces GDI's HALFTONE StretchBlt, which took about 11 ms a frame for 1920 × 1080 → 1162 × 640
/// and held the feed under 30 frames a second on slower PCs. Pure; tested.
/// </summary>
public static class ImageScaler
{
    /// <summary>One output column's (or row's) source pixels and their weights (summing to 1).</summary>
    internal readonly record struct Taps(int First, float[] Weights);

    private static readonly object CacheLock = new();
    private static (int Src, int Dst, Taps[] Taps) _cacheX, _cacheY;

    /// <summary>For each of <paramref name="dst"/> outputs, which of <paramref name="src"/> inputs it takes and how much.</summary>
    internal static Taps[] Plan(int src, int dst)
    {
        var taps = new Taps[dst];
        var scale = (double)src / dst;
        for (var i = 0; i < dst; i++)
        {
            if (scale >= 1)
            {
                // shrinking: the source span [i·s, (i+1)·s) is averaged, partial pixels at the ends weighted by overlap
                double start = i * scale, end = Math.Min(src, (i + 1) * scale);
                var first = (int)Math.Floor(start);
                var last = Math.Min(src - 1, (int)Math.Ceiling(end) - 1);
                var w = new float[last - first + 1];
                double total = 0;
                for (var j = first; j <= last; j++)
                {
                    var overlap = Math.Min(end, j + 1) - Math.Max(start, j);
                    w[j - first] = (float)Math.Max(0, overlap);
                    total += w[j - first];
                }
                for (var k = 0; k < w.Length; k++) w[k] = (float)(w[k] / total);
                taps[i] = new Taps(first, w);
            }
            else
            {
                // enlarging: blend the two nearest source pixels
                var centre = (i + 0.5) * scale - 0.5;
                var first = (int)Math.Floor(centre);
                var frac = (float)(centre - first);
                if (first < 0) { first = 0; frac = 0; }
                if (first >= src - 1) { first = src - 1; frac = 0; }
                taps[i] = frac == 0 ? new Taps(first, [1f]) : new Taps(first, [1 - frac, frac]);
            }
        }
        return taps;
    }

    private static Taps[] Cached(ref (int Src, int Dst, Taps[] Taps) cache, int src, int dst)
    {
        lock (CacheLock)
        {
            if (cache.Taps is not null && cache.Src == src && cache.Dst == dst) return cache.Taps;
            var taps = Plan(src, dst);
            cache = (src, dst, taps);
            return taps;
        }
    }

    /// <summary>Scales the <paramref name="part"/> of a BGRA picture into the <paramref name="into"/> rectangle of
    /// another. Strides are in bytes. Alpha is carried along (the caller makes the result opaque).</summary>
    public static unsafe void Scale(IntPtr src, int srcStride, Rectangle part, IntPtr dst, int dstStride, Rectangle into)
    {
        if (part.Width <= 0 || part.Height <= 0 || into.Width <= 0 || into.Height <= 0) return;
        var xs = Cached(ref _cacheX, part.Width, into.Width);
        var ys = Cached(ref _cacheY, part.Height, into.Height);
        var srcBase = (byte*)src + (long)part.Y * srcStride + part.X * 4L;
        var dstBase = (byte*)dst + (long)into.Y * dstStride + into.X * 4L;
        var width = part.Width;
        Parallel.For(0, into.Height, () => new float[width * 4], (y, _, row) =>
        {
            // 1. this output row's source rows, blended into one row of floats
            Array.Clear(row);
            var ty = ys[y];
            for (var k = 0; k < ty.Weights.Length; k++)
            {
                var w = ty.Weights[k];
                var s = srcBase + (long)(ty.First + k) * srcStride;
                for (var i = 0; i < width * 4; i++) row[i] += s[i] * w;
            }
            // 2. that row, shrunk or enlarged across
            var d = dstBase + (long)y * dstStride;
            for (var x = 0; x < xs.Length; x++)
            {
                var tx = xs[x];
                float b = 0, g = 0, r = 0, a = 0;
                var at = tx.First * 4;
                for (var k = 0; k < tx.Weights.Length; k++, at += 4)
                {
                    var w = tx.Weights[k];
                    b += row[at] * w; g += row[at + 1] * w; r += row[at + 2] * w; a += row[at + 3] * w;
                }
                d[x * 4] = Byte(b); d[x * 4 + 1] = Byte(g); d[x * 4 + 2] = Byte(r); d[x * 4 + 3] = Byte(a);
            }
            return row;
        }, _ => { });
    }

    private static byte Byte(float v) => v <= 0 ? (byte)0 : v >= 255 ? (byte)255 : (byte)(v + 0.5f);
}
