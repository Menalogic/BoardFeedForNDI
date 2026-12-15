using System.Drawing.Imaging;

namespace BoardFeed;

public enum PictureMode { Normal, Freeze, Blackout }

// A blackout can cover a held frame. Preserve it until the operator explicitly resumes.
internal sealed class PictureControl
{
    private volatile PictureMode _requested;
    private PictureMode _beforeBlack;
    private byte[]? _held;
    public PictureMode Requested => _requested;
    public bool ReturningToFreeze => Requested == PictureMode.Blackout && _beforeBlack == PictureMode.Freeze;

    // UI thread is the only writer. The sender reads one request per frame.
    public void Toggle(PictureMode action)
    {
        if (action == PictureMode.Blackout)
        {
            if (_requested == PictureMode.Blackout) _requested = _beforeBlack;
            else { _beforeBlack = _requested; _requested = PictureMode.Blackout; }
        }
        else if (action == PictureMode.Freeze && _requested != PictureMode.Blackout)
            _requested = _requested == PictureMode.Freeze ? PictureMode.Normal : PictureMode.Freeze;
    }

    // Only the sender thread accesses _held. Never retain a pointer owned by NDI.
    public unsafe PictureMode Render(IntPtr destination, IntPtr source, IntPtr previous, int bytes)
    {
        var mode = Requested;
        if (mode == PictureMode.Normal) _held = null;
        if (mode == PictureMode.Freeze)
        {
            _held ??= new ReadOnlySpan<byte>((void*)(previous == IntPtr.Zero ? source : previous),bytes).ToArray();
            _held.AsSpan().CopyTo(new Span<byte>((void*)destination,bytes));
        }
        else if (mode == PictureMode.Blackout)
            new Span<uint>((void*)destination, bytes / 4).Fill(0xff000000);
        else Buffer.MemoryCopy((void*)source, (void*)destination, bytes, bytes);
        return mode;
    }
}

internal static class ProgramOutput
{
    internal static unsafe void TestCard(IntPtr pixels, int width, int height)
    {
        using var image = new Bitmap(width, height, width * 4, PixelFormat.Format32bppRgb, pixels);
        using var g = Graphics.FromImage(image);
        Color[] bars = [Color.White, Color.Yellow, Color.Cyan, Color.Lime, Color.Magenta, Color.Red, Color.Blue];
        for (int i = 0; i < bars.Length; i++)
        {
            using var brush = new SolidBrush(bars[i]);
            g.FillRectangle(brush, i * width / 7, 0, width / 7 + 1, height);
        }
        g.FillRectangle(Brushes.Black, 0, height / 3, width, height / 3);
        using var font = new Font("Segoe UI", Math.Max(2, Math.Min(width / 9f, height / 6f)), FontStyle.Bold, GraphicsUnit.Pixel);
        using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString($"{width} × {height}", font, Brushes.White, new Rectangle(0, 0, width, height), center);
        g.DrawRectangle(Pens.White, 0, 0, width - 1, height - 1);
        g.DrawRectangle(Pens.Black, 1, 1, width - 3, height - 3);
    }
}
