namespace BoardFeed;

/// <summary>
/// Region of Interest: the part of a monitor or window that's sent, in the source's own pixels (a monitor's pixels
/// from its top-left corner, or a window's inside from its top-left corner). Pure; tested.
/// </summary>
public static class RegionMath
{
    public const int MinimumSize = 16;

    /// <summary>The part to capture from a source of <paramref name="source"/> size. No region: all of it. A region
    /// that sticks out is trimmed to what's there (Clipped = true); if too little is left, all of it is used.</summary>
    public static (Rectangle Area, bool Clipped) Use(Rectangle? region, Size source)
    {
        var all = new Rectangle(Point.Empty, source);
        if (region is not { } r) return (all, false);
        var inside = Rectangle.Intersect(r, all);
        if (inside.Width < MinimumSize || inside.Height < MinimumSize) return (all, true);
        return (inside, inside != r);
    }

    /// <summary>True when too little of <paramref name="region"/> is left in the source to send. A window that shrank
    /// so it's entirely inside the part isn't lost: all of what's left is still in the part.</summary>
    public static bool IsLost(Rectangle region, Size source)
    {
        var inside = Rectangle.Intersect(region, new Rectangle(Point.Empty, source));
        return inside.Width < MinimumSize || inside.Height < MinimumSize;
    }

    /// <summary>A box dragged from <paramref name="anchor"/> to <paramref name="current"/>, kept to
    /// <paramref name="aspect"/> (width ÷ height) when it's given, and kept inside <paramref name="bounds"/>.</summary>
    public static Rectangle Drag(Point anchor, Point current, double? aspect, Size bounds)
    {
        anchor = Clamp(anchor, bounds);
        double dx = current.X - anchor.X, dy = current.Y - anchor.Y;
        double w = Math.Abs(dx), h = Math.Abs(dy);
        if (aspect is { } a && a > 0)
        {
            if (h == 0 || w / h > a) h = w / a; else w = h * a;   // grow the short side to match the shape
        }
        // the room there is in the dragged direction
        var maxW = dx >= 0 ? bounds.Width - anchor.X : anchor.X;
        var maxH = dy >= 0 ? bounds.Height - anchor.Y : anchor.Y;
        if (aspect is not null)
        {
            var k = Math.Min(1.0, Math.Min(w > 0 ? maxW / w : 1.0, h > 0 ? maxH / h : 1.0));
            w *= k;
            h *= k;
        }
        else
        {
            w = Math.Min(w, maxW);
            h = Math.Min(h, maxH);
        }
        var x = dx >= 0 ? anchor.X : anchor.X - w;
        var y = dy >= 0 ? anchor.Y : anchor.Y - h;
        return Rectangle.FromLTRB((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(x + w), (int)Math.Round(y + h));
    }

    /// <summary>The largest box of shape <paramref name="aspect"/> inside <paramref name="r"/>, centred on it, kept
    /// inside <paramref name="bounds"/>. Used when "Keep the board's shape" is switched on.</summary>
    public static Rectangle ToAspect(Rectangle r, double aspect, Size bounds)
    {
        r = Rectangle.Intersect(r, new Rectangle(Point.Empty, bounds));
        if (r.Width <= 0 || r.Height <= 0) r = new Rectangle(Point.Empty, bounds);
        double w = r.Width, h = r.Height;
        if (w / h > aspect) w = h * aspect; else h = w / aspect;
        var x = r.X + (r.Width - w) / 2;
        var y = r.Y + (r.Height - h) / 2;
        return new Rectangle((int)Math.Round(x), (int)Math.Round(y), Math.Max(1, (int)Math.Round(w)), Math.Max(1, (int)Math.Round(h)));
    }

    public enum Edge { Left, Right, Top, Bottom }

    /// <summary>Resizes by dragging one edge to <paramref name="current"/>; the opposite edge stays put. With
    /// <paramref name="aspect"/>, the other direction follows to keep the shape, centred on the box's middle, and the
    /// box is kept inside <paramref name="bounds"/> (it stops growing when it reaches the edge).</summary>
    public static Rectangle ResizeEdge(Rectangle start, Edge edge, Point current, double? aspect, Size bounds)
    {
        double l = start.Left, t = start.Top, r = start.Right, b = start.Bottom;
        switch (edge)
        {
            case Edge.Left: l = Math.Clamp(current.X, 0, r - MinimumSize); break;
            case Edge.Right: r = Math.Clamp(current.X, l + MinimumSize, bounds.Width); break;
            case Edge.Top: t = Math.Clamp(current.Y, 0, b - MinimumSize); break;
            case Edge.Bottom: b = Math.Clamp(current.Y, t + MinimumSize, bounds.Height); break;
        }
        if (aspect is not { } a || a <= 0) return Round(l, t, r - l, b - t);

        var cx = start.Left + start.Width / 2.0;
        var cy = start.Top + start.Height / 2.0;
        if (edge is Edge.Left or Edge.Right)
        {
            var w = r - l;
            var h = w / a;
            if (h > bounds.Height) { h = bounds.Height; w = h * a; }   // too tall: stop at the edge, keeping the shape
            var x = edge == Edge.Right ? l : r - w;                     // the opposite edge stays put
            var y = Math.Clamp(cy - h / 2, 0, bounds.Height - h);
            return Round(x, y, w, h);
        }
        else
        {
            var h = b - t;
            var w = h * a;
            if (w > bounds.Width) { w = bounds.Width; h = w / a; }
            var y = edge == Edge.Bottom ? t : b - h;
            var x = Math.Clamp(cx - w / 2, 0, bounds.Width - w);
            return Round(x, y, w, h);
        }
    }

    /// <summary>Makes the box bigger (factor &gt; 1) or smaller around its middle, keeping
    /// <paramref name="aspect"/> if given, never smaller than the minimum and never outside
    /// <paramref name="bounds"/>. Used by the mouse wheel.</summary>
    public static Rectangle Scale(Rectangle r, double factor, double? aspect, Size bounds)
    {
        var cx = r.Left + r.Width / 2.0;
        var cy = r.Top + r.Height / 2.0;
        double w = r.Width * factor, h = r.Height * factor;
        if (aspect is { } a && a > 0)
        {
            h = w / a;
            if (w > bounds.Width) { w = bounds.Width; h = w / a; }
            if (h > bounds.Height) { h = bounds.Height; w = h * a; }
            if (w < MinimumSize || h < MinimumSize)
            {
                var k = Math.Max(MinimumSize / w, MinimumSize / h);
                w *= k;
                h *= k;
            }
            w = Math.Min(w, bounds.Width);    // a very thin board can't push it past the source
            h = Math.Min(h, bounds.Height);
        }
        else
        {
            w = Math.Clamp(w, MinimumSize, bounds.Width);
            h = Math.Clamp(h, MinimumSize, bounds.Height);
        }
        var x = Math.Clamp(cx - w / 2, 0, Math.Max(0, bounds.Width - w));
        var y = Math.Clamp(cy - h / 2, 0, Math.Max(0, bounds.Height - h));
        return Round(x, y, w, h);
    }

    private static Rectangle Round(double x, double y, double w, double h) =>
        new((int)Math.Round(x), (int)Math.Round(y), Math.Max(1, (int)Math.Round(w)), Math.Max(1, (int)Math.Round(h)));

    /// <summary>Moves <paramref name="r"/> by (dx, dy), keeping it inside <paramref name="bounds"/>.</summary>
    public static Rectangle Move(Rectangle r, int dx, int dy, Size bounds) =>
        new(Math.Clamp(r.X + dx, 0, Math.Max(0, bounds.Width - r.Width)),
            Math.Clamp(r.Y + dy, 0, Math.Max(0, bounds.Height - r.Height)), r.Width, r.Height);

    private static Point Clamp(Point p, Size bounds) =>
        new(Math.Clamp(p.X, 0, bounds.Width), Math.Clamp(p.Y, 0, bounds.Height));
}
