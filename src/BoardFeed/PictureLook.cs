namespace BoardFeed;

/// <summary>
/// How a webcam's picture is turned and mirrored before it's used (preview, "Part of it", the board): first turned
/// clockwise by <see cref="Turn"/> degrees (0, 90, 180 or 270), then mirrored left to right if <see cref="Mirror"/>.
/// Done in Board Feed, not in FFmpeg, so switching is instant and the webcam isn't reopened. Pure; tested.
/// </summary>
public readonly record struct PictureLook(int Turn, bool Mirror)
{
    public static readonly PictureLook None = new(0, false);

    public bool IsNone => Turn == 0 && !Mirror;

    public static bool ValidTurn(int turn) => turn is 0 or 90 or 180 or 270;

    /// <summary>The picture's size after turning (a quarter turn swaps width and height).</summary>
    public (int W, int H) Size(int w, int h) => Turn is 90 or 270 ? (h, w) : (w, h);

    /// <summary>Copies a <paramref name="w"/> × <paramref name="h"/> BGRA picture (rows top to bottom, no padding)
    /// into <paramref name="dst"/>, turned and mirrored; <paramref name="dst"/> must hold the turned size.</summary>
    public unsafe void Apply(IntPtr src, int w, int h, IntPtr dst)
    {
        var (ow, oh) = Size(w, h);
        if (IsNone)
        {
            var bytes = (long)w * h * 4;
            Buffer.MemoryCopy((void*)src, (void*)dst, bytes, bytes);
            return;
        }
        var s = (uint*)src;
        var d = (uint*)dst;
        var turn = Turn;
        var mirror = Mirror;
        Parallel.For(0, oh, y =>
        {
            var row = d + (long)y * ow;
            for (var x = 0; x < ow; x++)
            {
                var ux = mirror ? ow - 1 - x : x;   // mirrored output column → the turned picture's column
                int sx, sy;
                switch (turn)
                {
                    case 90: sx = y; sy = h - 1 - ux; break;           // clockwise: the left column becomes the top row
                    case 180: sx = w - 1 - ux; sy = h - 1 - y; break;
                    case 270: sx = w - 1 - y; sy = ux; break;
                    default: sx = ux; sy = y; break;
                }
                row[x] = s[(long)sy * w + sx];
            }
        });
    }

    /// <summary>The same turn and mirror for a still picture (for choosing a part), done by GDI+.</summary>
    public void Apply(Bitmap picture)
    {
        var rotate = Turn switch { 90 => RotateFlipType.Rotate90FlipNone, 180 => RotateFlipType.Rotate180FlipNone, 270 => RotateFlipType.Rotate270FlipNone, _ => RotateFlipType.RotateNoneFlipNone };
        if (rotate != RotateFlipType.RotateNoneFlipNone) picture.RotateFlip(rotate);
        if (Mirror) picture.RotateFlip(RotateFlipType.RotateNoneFlipX);
    }
}

