using System.Drawing.Drawing2D;

namespace BoardFeed;

/// <summary>
/// Shows the picture the way the board shows it: in the board's exact shape, with no smoothing, and, when there's
/// room (3 or more screen pixels per board pixel), each board pixel drawn as an LED dot with a thin dark gap. A
/// stretched, smoothed picture looks soft on a PC; an LED board looks crisp from the stands, and this aims for that.
/// </summary>
public sealed class BoardPreview : Control
{
    /// <summary>Screen pixels per board pixel needed before LED dots are drawn.</summary>
    public const int LedMinimumScale = 3;
    private Bitmap? _picture;
    private Size _board;
    private Bitmap? _dotTile;
    private int _dotTileSize;
    private Bitmap? _led;              // the LED drawing of the current picture, made once per picture
    private (Bitmap? Picture, int Cell) _ledKey;

    public BoardPreview()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    /// <summary>The picture (board-sized). The control owns it: the previous one is disposed when replaced.</summary>
    public Bitmap? Picture
    {
        get => _picture;
        set
        {
            if (ReferenceEquals(value, _picture)) return;
            var old = _picture;
            _picture = value;
            old?.Dispose();
            Invalidate();
        }
    }

    /// <summary>The board's size in pixels (sets the shape even before a picture arrives).</summary>
    public Size Board
    {
        get => _board;
        set { if (value != _board) { _board = value; Invalidate(); } }
    }

    /// <summary>Draw LED dots when there's room (on by default).</summary>
    public string? EmptyMessage { get; set; }
    public bool LedLook { get; set; } = true;

    /// <summary>Show the picture at its true size (one screen pixel per board pixel).</summary>
    public bool ActualSize { get; set; }

    /// <summary>The colour around the board.</summary>
    public Color Surround { get; set; } = SystemColors.Control;

    /// <summary>Show an "expand" mark in the corner and a hand pointer: clicking opens a larger view.</summary>
    public bool ShowExpandHint
    {
        get => _expandHint;
        set { _expandHint = value; Cursor = value ? Cursors.Hand : Cursors.Default; Invalidate(); }
    }
    private bool _expandHint;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Surround);
        if (_picture is null && EmptyMessage is { } hint)
        {
            var center = new Point(Width/2,Height/2);
            var spacing = LogicalToDeviceUnits(16);
            using var dot = new SolidBrush(Color.FromArgb(34,56,81));
            for (int y=spacing/2;y<Height;y+=spacing)
                for (int x=spacing/2;x<Width;x+=spacing)
                    if (Math.Abs(x-center.X)>LogicalToDeviceUnits(175) || Math.Abs(y-center.Y)>spacing*2)
                        g.FillRectangle(dot,x,y,2,2);
            var title = new Rectangle(0,center.Y-spacing*2,Width,spacing*2);
            const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g,"Video board preview",Theme.BigBold,title,Color.White,flags);
            var message = new Rectangle(spacing,center.Y,Math.Max(1,Width-2*spacing),Math.Max(1,Height-center.Y));
            TextRenderer.DrawText(g,hint,Theme.Body,message,Color.FromArgb(191,211,232),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }
        var board = _picture?.Size ?? _board;
        if (board.Width <= 0 || board.Height <= 0) return;

        var area = ClientRectangle;
        // the box: the largest rectangle in the board's shape that fits. It's the same whatever is shown in it (screen
        // picture or board pixels), so switching "Show board pixels" doesn't make it jump
        var fit = OutputFormat.Fit(board.Width, board.Height, area.Width, area.Height);
        var r = ActualSize
            ? new Rectangle(area.X + (area.Width - board.Width) / 2, area.Y + (area.Height - board.Height) / 2, board.Width, board.Height)
            : new Rectangle(area.X + fit.X, area.Y + fit.Y, fit.Width, fit.Height);
        if (r.Width <= 0 || r.Height <= 0) return;
        var scale = (double)r.Width / board.Width;

        if (_picture is null)
        {
            using var fill = new SolidBrush(Color.FromArgb(48, 48, 48));
            g.FillRectangle(fill, r);
        }
        else if (LedLook && !ActualSize && scale >= LedMinimumScale && _picture.Width * Math.Floor(scale) <= 4096)
        {
            // LED dots need a whole number of screen pixels per board pixel: draw them at the whole-number size, then
            // fit that drawing to the box
            var cell = (int)Math.Floor(scale);
            if (_led is null || !ReferenceEquals(_ledKey.Picture, _picture) || _ledKey.Cell != cell)
            {
                _led?.Dispose();
                _led = new Bitmap(_picture.Width * cell, _picture.Height * cell);
                using var lg = Graphics.FromImage(_led);
                lg.InterpolationMode = InterpolationMode.NearestNeighbor;
                lg.PixelOffsetMode = PixelOffsetMode.Half;
                lg.DrawImage(_picture, new Rectangle(0, 0, _led.Width, _led.Height));
                DrawDots(lg, new Rectangle(0, 0, _led.Width, _led.Height), cell);
                _ledKey = (_picture, cell);
            }
            var led = _led;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(led, r);
        }
        else
        {
            // hard pixel edges; a picture made at the box's own size is drawn 1:1
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(_picture, r);
        }
        using var pen = new Pen(SystemColors.ControlDark);
        g.DrawRectangle(pen, r.X - 1, r.Y - 1, r.Width + 1, r.Height + 1);
        if (_expandHint && _picture is not null && r.Width >= 60 && r.Height >= 40) DrawExpandMark(g, r);   // nothing to enlarge yet: no mark
    }

    /// <summary>A small dark rounded square with outward arrows in the top-right corner of the picture.</summary>
    private void DrawExpandMark(Graphics g, Rectangle r)
    {
        var size = LogicalToDeviceUnits(28);
        var pad = LogicalToDeviceUnits(6);
        var box = new Rectangle(r.Right - size - pad, r.Top + pad, size, size);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = ThemedButton.Rounded(box, LogicalToDeviceUnits(5)))
        using (var fill = new SolidBrush(Color.FromArgb(170, 0, 0, 0)))
            g.FillPath(fill, path);
        // two arrows pointing out to opposite corners
        var inset = size / 4;
        var a = new Point(box.Left + inset, box.Bottom - inset);
        var b = new Point(box.Right - inset, box.Top + inset);
        var head = size / 5;
        using var pen = new Pen(Color.White, Math.Max(2, LogicalToDeviceUnits(2))) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, a, b);
        g.DrawLines(pen, new[] { new Point(b.X - head, b.Y), b, new Point(b.X, b.Y + head) });
        g.DrawLines(pen, new[] { new Point(a.X + head, a.Y), a, new Point(a.X, a.Y - head) });
    }

    /// <summary>Darkens the edges of every board pixel, leaving a round-cornered lit dot in each.</summary>
    private void DrawDots(Graphics g, Rectangle r, int cell)
    {
        if (_dotTile is null || _dotTileSize != cell)
        {
            _dotTile?.Dispose();
            _dotTile = MakeDotTile(cell);
            _dotTileSize = cell;
        }
        using var brush = new TextureBrush(_dotTile, WrapMode.Tile);
        brush.TranslateTransform(r.X, r.Y);
        g.PixelOffsetMode = PixelOffsetMode.Default;
        g.FillRectangle(brush, r);
    }

    /// <summary>One board pixel's mask: see-through in the middle (the lit LED), dark around it (the gap).</summary>
    private static Bitmap MakeDotTile(int cell)
    {
        var tile = new Bitmap(cell, cell, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(tile);
        g.Clear(Color.FromArgb(cell <= 4 ? 140 : 200, 0, 0, 0));   // lighter gaps when the dots are small, so it isn't too dark
        var gap = Math.Max(1, cell / 5);
        var lit = new Rectangle(gap / 2 + gap % 2, gap / 2 + gap % 2, cell - gap, cell - gap);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.SmoothingMode = cell >= 6 ? SmoothingMode.AntiAlias : SmoothingMode.None;
        using var clear = new SolidBrush(Color.Transparent);
        if (cell >= 6)
        {
            using var path = Rounded(lit, Math.Max(1, cell / 4));
            g.FillPath(clear, path);
        }
        else g.FillRectangle(clear, lit);
        return tile;
    }

    private static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        var d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _picture?.Dispose(); _dotTile?.Dispose(); _led?.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>What Board view needs to capture the source itself: the same source, part and pointer setting as the feed.</summary>
public sealed record BoardViewSource(CaptureSource Source, Rectangle? Region, Size Board, bool ShowPointer, PictureLook Look = default);

/// <summary>
/// The larger view: a big, resizable window (it can be maximized, e.g. on a second monitor) showing the source the way
/// the preview does: the same area and framing as the feed, captured at this window's own size so it's as sharp as the
/// screen allows. It's only for looking at; the NDI feed is untouched.
/// </summary>
public sealed class BoardViewForm : Form
{
    private readonly BoardPreview _view = new() { Dock = DockStyle.Fill, Surround = Color.FromArgb(24, 24, 24), LedLook = false };
    private readonly Label _note = new() { AutoSize = true, ForeColor = Color.DarkGray, Margin = new Padding(8, 8, 0, 6) };
    private readonly Func<BoardViewSource?> _source;
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 300 };
    private ScreenCapture? _capture;
    private (CaptureSource Source, int W, int H, Rectangle? Region)? _key;
    private readonly PreviewJobs _jobs = new();

    /// <param name="source">The source, part, board size and pointer setting (null if nothing is chosen).</param>
    private readonly Func<NdiFeed?> _live;
    public BoardViewForm(Func<BoardViewSource?> source, Func<NdiFeed?> live)
    {
        _source = source;
        _live = live;
        Text = "Larger view — " + MainForm.AppName;
        Icon = AppIcon.Load();
        BackColor = Color.FromArgb(24, 24, 24);
        StartPosition = FormStartPosition.CenterScreen;
        var work = Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize = new Size(Math.Min(1300, work.Width - 80), Math.Min(720, work.Height - 80));
        MinimumSize = new Size(400, 260);

        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, BackColor = Color.FromArgb(36, 36, 36) };
        bar.Controls.Add(_note);
        Controls.Add(_view);
        Controls.Add(bar);

        Resize += (_, _) => ShowNote();
        _tick.Tick += (_, _) => Refresh();
        _tick.Start();
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    private new void Refresh()
    {
        if (!Visible || WindowState == FormWindowState.Minimized) { ReleaseCapture(); return; }
        if (_live() is { } feed)
        {
            ReleaseCapture();
            _view.Board = new Size(feed.Format.Width, feed.Format.Height);
            _view.Picture = feed.Snapshot();
            _note.Text = $"Outgoing picture   ·   {feed.Format.Width} × {feed.Format.Height}   ·   Esc closes";
            return;
        }
        var info = _source();
        if (info is null) { ReleaseCapture(); _view.Picture = null; ShowNote(); return; }
        _view.Board = info.Board;
        if (_key is { } previous && (!previous.Source.SameAs(info.Source) || previous.Region != info.Region))
        {
            ReleaseCapture();
            _view.Picture = null;
        }
        if (_jobs.Busy(info.Source))
        {
            if (_jobs.Stalled)
            {
                _view.Picture = null;
                _note.Text = "Source isn't responding. Choose another source in Board Feed.";
            }
            return;
        }
        // capture the source at this window's size, in the board's shape (same framing as the feed, not shrunk to it)
        var area = _view.ClientSize;
        var fit = OutputFormat.Fit(info.Board.Width, info.Board.Height, Math.Min(area.Width, 2560), Math.Min(area.Height, 1440));
        if (fit.Width < 16 || fit.Height < 16) return;
        if (info.Source.IsPattern) fit = (0, 0, info.Board.Width, info.Board.Height);
        try
        {
            if (_capture is null || _key is not { } k || !k.Source.SameAs(info.Source) || k.W != fit.Width || k.H != fit.Height || k.Region != info.Region)
            {
                _capture?.Dispose();
                _capture = new ScreenCapture(info.Source, fit.Width, fit.Height) { Region = info.Region };
                _key = (info.Source, fit.Width, fit.Height, info.Region);
            }
        }
        catch (Exception) { return; }
        var capture = _capture;
        capture.ShowPointer = info.ShowPointer;
        capture.Look = info.Look;
        _jobs.Start(info.Source, Task.Run(() => capture.Capture() == CaptureResult.Ok ? capture.Snapshot() : null)
            .ContinueWith(t =>
            {
                var picture = t.IsCompletedSuccessfully ? t.Result : null;
                try
                {
                    if (IsDisposed || !IsHandleCreated) { picture?.Dispose(); return; }
                    BeginInvoke(() => { if (capture == _capture && _live() == null) _view.Picture = picture; else picture?.Dispose(); });
                }
                catch (InvalidOperationException) { picture?.Dispose(); }
            }, TaskScheduler.Default));
        ShowNote();
    }

    private void ReleaseCapture()
    {
        if (_capture is not { } capture) return;
        _capture = null;
        _key = null;
        _jobs.Detach(capture);
    }

    private void ShowNote()
    {
        var b = _view.Board;
        _note.Text = b.Width <= 0 || b.Height <= 0
            ? "Choose a source in Board Feed."
            : $"A larger view of what's sent to the {b.Width} × {b.Height} board, only for looking at. Maximize it for the sharpest view. Esc closes.";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tick.Dispose();
            ReleaseCapture();
        }
        base.Dispose(disposing);
    }
}
