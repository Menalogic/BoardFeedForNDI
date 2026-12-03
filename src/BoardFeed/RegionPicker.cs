namespace BoardFeed;

/// <summary>
/// "Choose part…": a still picture of the source; drag a box around the part to send. "Keep the board's shape" makes
/// the box the board's proportions so it fills the board with no black bars. Arrow keys nudge the box (Shift: 10 px).
/// Coordinates are the source's own pixels.
/// </summary>
public sealed class RegionPicker : Form
{
    private readonly Bitmap _picture;
    private readonly Size _source;
    private readonly double _boardAspect;
    private readonly Size _board;
    // how the chosen box comes out on the board: shrunk, pixel for pixel, or enlarged
    private readonly Label _fit = new() { AutoSize = true, Font = new Font("Segoe UI Semibold", 10F), Margin = new Padding(12, 6, 0, 0) };
    private readonly ThemedButton _oneToOne = new("Board size (1:1)", ButtonKind.Secondary) { Margin = new Padding(12, 0, 0, 0) };
    private readonly Canvas _canvas = new();
    private readonly CheckBox _keepShape = new() { AutoSize = true, Checked = true, Margin = new Padding(0, 6, 16, 0) };
    private readonly NumericUpDown _x = Box(), _y = Box(), _w = Box(), _h = Box();
    private readonly Label _hint = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 6, 0, 0),
        Text = "Drag a corner or edge to resize, drag inside to move, or drag outside to draw a new box. The mouse wheel resizes too; arrow keys nudge (Shift: 10 pixels)." };
    private Rectangle _box;
    private Rectangle CurrentBox => _box;
    private double _scale = 1;
    private int SourceWidth => _source.Width;
    private bool _syncing;

    /// <summary>The chosen part, when the result is OK. Null means "use all of it".</summary>
    public Rectangle? ChosenPart { get; private set; }

    public RegionPicker(Bitmap picture, Rectangle? current, Size board, string sourceLabel)
    {
        _picture = picture;
        _source = picture.Size;
        _boardAspect = (double)board.Width / board.Height;
        _board = board;
        Text = $"Choose the part to send — {sourceLabel}";
        Font = new Font("Segoe UI", 10F);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        KeyPreview = true;
        Padding = new Padding(12);
        _keepShape.Text = $"Keep the board's shape ({board.Width} × {board.Height}), so it fills the board";

        // the picture, as large as fits on this screen
        var work = Screen.FromPoint(Cursor.Position).WorkingArea;
        var maxW = work.Width * 0.85 - 40;
        var maxH = work.Height * 0.85 - 200;
        _scale = Math.Min(1.0, Math.Min(maxW / _source.Width, maxH / _source.Height));
        _canvas.Size = new Size((int)(_source.Width * _scale), (int)(_source.Height * _scale));
        _canvas.Owner = this;

        foreach (var (box, max) in new[] { (_x, _source.Width), (_y, _source.Height), (_w, _source.Width), (_h, _source.Height) }) box.Maximum = max;
        var numbers = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
        numbers.Controls.AddRange([Caption("From left"), _x, Caption("from top"), _y, Caption("width"), _w, Caption("height"), _h, Caption("pixels"), _fit]);
        var keepRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        keepRow.Controls.AddRange([_keepShape, _oneToOne]);
        _oneToOne.Click += (_, _) => SetBox(OneToOne());

        var use = new ThemedButton("Use this part", ButtonKind.Primary) { DialogResult = DialogResult.OK, Padding = new Padding(16, 7, 16, 7) };
        var all = new ThemedButton("Use all of it", ButtonKind.Secondary) { Padding = new Padding(16, 7, 16, 7) };
        var cancel = new ThemedButton("Cancel", ButtonKind.Secondary) { DialogResult = DialogResult.Cancel, Padding = new Padding(16, 7, 16, 7) };
        all.Click += (_, _) => { ChosenPart = null; DialogResult = DialogResult.OK; };
        use.Click += (_, _) => ChosenPart = _box.Size == _source ? null : _box;
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 0) };
        buttons.Controls.AddRange([cancel, all, use]);

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        layout.Controls.Add(_canvas);
        layout.Controls.Add(_hint);
        layout.Controls.Add(keepRow);
        layout.Controls.Add(numbers);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        AcceptButton = use;
        CancelButton = cancel;

        // start from the saved part, or a centred box the board's shape
        var start = current is { } c ? RegionMath.Use(c, _source).Area : new Rectangle(Point.Empty, _source);
        // a new box starts at 80 % of the largest board-shaped box, centred, so every handle is easy to grab
        SetBox(current is null ? RegionMath.Scale(RegionMath.ToAspect(start, _boardAspect, _source), 0.8, _boardAspect, _source) : start);

        _keepShape.CheckedChanged += (_, _) => { if (_keepShape.Checked) SetBox(RegionMath.ToAspect(_box, _boardAspect, _source)); _h.Enabled = !_keepShape.Checked; };
        _h.Enabled = !_keepShape.Checked;
        foreach (var box in new[] { _x, _y, _w, _h }) box.ValueChanged += (_, _) => FromNumbers();
    }

    private static NumericUpDown Box() => new() { Width = 80, Minimum = 0, TextAlign = HorizontalAlignment.Right, Margin = new Padding(4, 2, 4, 0) };
    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(6, 6, 0, 0) };

    private double? Aspect => _keepShape.Checked ? _boardAspect : null;

    private void SetBox(Rectangle r)
    {
        _box = r;
        _syncing = true;
        _x.Value = Math.Clamp(r.X, 0, (int)_x.Maximum);
        _y.Value = Math.Clamp(r.Y, 0, (int)_y.Maximum);
        _w.Value = Math.Clamp(r.Width, 0, (int)_w.Maximum);
        _h.Value = Math.Clamp(r.Height, 0, (int)_h.Maximum);
        _syncing = false;
        ShowFit();
        _canvas.Invalidate();
    }

    /// <summary>Says how the box comes out on the board. Pixel for pixel is the sharpest; shrunk makes text smaller;
    /// enlarged makes it bigger but softer.</summary>
    private void ShowFit()
    {
        if (_box.Width <= 0 || _box.Height <= 0) { _fit.Text = ""; return; }
        // the part is fitted into the board keeping its shape, so the smaller of the two scales applies
        var scale = Math.Min((double)_board.Width / _box.Width, (double)_board.Height / _box.Height);
        if (Math.Abs(scale - 1) < 0.03) { _fit.Text = "Pixel for pixel on the board (sharpest)"; _fit.ForeColor = Color.SeaGreen; }
        else if (scale < 1) { _fit.Text = $"Shrunk {1 / scale:0.#}× on the board"; _fit.ForeColor = scale < 0.4 ? Color.Firebrick : Theme.Text; }
        else { _fit.Text = $"Enlarged {scale:0.#}× on the board"; _fit.ForeColor = Theme.Text; }
    }

    /// <summary>A box exactly the board's size, centred on the current box, kept inside the picture (or as large as
    /// fits, if the picture is smaller than the board).</summary>
    private Rectangle OneToOne()
    {
        var w = Math.Min(_board.Width, _source.Width);
        var h = Math.Min(_board.Height, _source.Height);
        var cx = _box.Left + _box.Width / 2;
        var cy = _box.Top + _box.Height / 2;
        var x = Math.Clamp(cx - w / 2, 0, _source.Width - w);
        var y = Math.Clamp(cy - h / 2, 0, _source.Height - h);
        return new Rectangle(x, y, w, h);
    }

    private void FromNumbers()
    {
        if (_syncing) return;
        var w = (int)_w.Value;
        var h = _keepShape.Checked ? (int)Math.Round(w / _boardAspect) : (int)_h.Value;
        var r = Rectangle.Intersect(new Rectangle((int)_x.Value, (int)_y.Value, w, h), new Rectangle(Point.Empty, _source));
        if (_keepShape.Checked) r = RegionMath.ToAspect(r, _boardAspect, _source);
        if (r.Width >= RegionMath.MinimumSize && r.Height >= RegionMath.MinimumSize) SetBox(r);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        var step = (keyData & Keys.Shift) != 0 ? 10 : 1;
        var (dx, dy) = (keyData & Keys.KeyCode) switch
        {
            Keys.Left => (-step, 0), Keys.Right => (step, 0), Keys.Up => (0, -step), Keys.Down => (0, step), _ => (0, 0),
        };
        if ((dx != 0 || dy != 0) && ActiveControl is not NumericUpDown)
        {
            SetBox(RegionMath.Move(_box, dx, dy, _source));
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>
    /// The picture with the chosen part bright and the rest dimmed. Drag a corner or an edge handle to resize (keeping
    /// the board's shape when that's ticked), drag inside to move, drag outside to draw a new box; the mouse wheel
    /// makes the box bigger or smaller around its middle.
    /// </summary>
    private sealed class Canvas : Control
    {
        // screen pixels at 100 % display scaling, enlarged with Windows' scaling
        private int HandleSize => LogicalToDeviceUnits(10);
        private int GrabDistance => LogicalToDeviceUnits(8);   // how close to a handle or edge counts as grabbing it

        /// <summary>Screen pixels per source pixel, from the canvas's real size (so it stays right if the window moves
        /// to a monitor with different scaling).</summary>
        private double ViewScale => Owner.SourceWidth > 0 && ClientSize.Width > 0 ? (double)ClientSize.Width / Owner.SourceWidth : 1;
        public RegionPicker Owner = null!;
        private Point _anchor, _grab;
        private Rectangle _grabBox;
        private enum Mode { None, Drawing, Moving, Corner, Edge }
        private Mode _mode;
        private RegionMath.Edge _edge;

        public Canvas()
        {
            DoubleBuffered = true;
            Cursor = Cursors.Cross;
            Margin = new Padding(0);
        }

        private Point ToSource(Point p) => new((int)Math.Round(p.X / ViewScale), (int)Math.Round(p.Y / ViewScale));
        private Rectangle ToScreen(Rectangle r) => new((int)Math.Round(r.X * ViewScale), (int)Math.Round(r.Y * ViewScale),
                                                       (int)Math.Round(r.Width * ViewScale), (int)Math.Round(r.Height * ViewScale));

        /// <summary>What's under the mouse (in screen pixels): a corner, an edge, the inside, or nothing.</summary>
        private (Mode Mode, Point Corner, RegionMath.Edge Edge) HitTest(Point m)
        {
            var b = ToScreen(Owner.CurrentBox);
            bool Near(int a, int v) => Math.Abs(a - v) <= GrabDistance;
            var withinX = m.X >= b.Left - GrabDistance && m.X <= b.Right + GrabDistance;
            var withinY = m.Y >= b.Top - GrabDistance && m.Y <= b.Bottom + GrabDistance;
            // corners first: the opposite corner is the one that stays put
            if (Near(m.X, b.Left) && Near(m.Y, b.Top)) return (Mode.Corner, new Point(b.Right, b.Bottom), default);
            if (Near(m.X, b.Right) && Near(m.Y, b.Top)) return (Mode.Corner, new Point(b.Left, b.Bottom), default);
            if (Near(m.X, b.Left) && Near(m.Y, b.Bottom)) return (Mode.Corner, new Point(b.Right, b.Top), default);
            if (Near(m.X, b.Right) && Near(m.Y, b.Bottom)) return (Mode.Corner, new Point(b.Left, b.Top), default);
            if (Near(m.X, b.Left) && withinY) return (Mode.Edge, default, RegionMath.Edge.Left);
            if (Near(m.X, b.Right) && withinY) return (Mode.Edge, default, RegionMath.Edge.Right);
            if (Near(m.Y, b.Top) && withinX) return (Mode.Edge, default, RegionMath.Edge.Top);
            if (Near(m.Y, b.Bottom) && withinX) return (Mode.Edge, default, RegionMath.Edge.Bottom);
            if (b.Contains(m)) return (Mode.Moving, default, default);
            return (Mode.None, default, default);
        }

        private static Cursor CursorFor((Mode Mode, Point Corner, RegionMath.Edge Edge) hit, Point m) => hit.Mode switch
        {
            Mode.Moving => Cursors.SizeAll,
            Mode.Corner => (m.X < hit.Corner.X) == (m.Y < hit.Corner.Y) ? Cursors.SizeNWSE : Cursors.SizeNESW,
            Mode.Edge => hit.Edge is RegionMath.Edge.Left or RegionMath.Edge.Right ? Cursors.SizeWE : Cursors.SizeNS,
            _ => Cursors.Cross,
        };

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            var p = ToSource(e.Location);
            var hit = HitTest(e.Location);
            _grabBox = Owner.CurrentBox;
            switch (hit.Mode)
            {
                case Mode.Corner: _mode = Mode.Corner; _anchor = ToSource(hit.Corner); break;
                case Mode.Edge: _mode = Mode.Edge; _edge = hit.Edge; break;
                case Mode.Moving: _mode = Mode.Moving; _grab = p; break;
                default: _mode = Mode.Drawing; _anchor = p; break;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var p = ToSource(e.Location);
            switch (_mode)
            {
                case Mode.Drawing or Mode.Corner:
                    var r = RegionMath.Drag(_anchor, p, Owner.Aspect, Owner._source);
                    if (r.Width >= 4 && r.Height >= 4) Owner.SetBox(r);
                    break;
                case Mode.Edge:
                    Owner.SetBox(RegionMath.ResizeEdge(_grabBox, _edge, p, Owner.Aspect, Owner._source));
                    break;
                case Mode.Moving:
                    Owner.SetBox(RegionMath.Move(_grabBox, p.X - _grab.X, p.Y - _grab.Y, Owner._source));
                    break;
                default:
                    Cursor = CursorFor(HitTest(e.Location), e.Location);
                    break;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            var box = Owner.CurrentBox;
            if (box.Width < RegionMath.MinimumSize || box.Height < RegionMath.MinimumSize)
                Owner.SetBox(_mode == Mode.Drawing ? RegionMath.ToAspect(new Rectangle(Point.Empty, Owner._source), Owner._boardAspect, Owner._source) : _grabBox);
            _mode = Mode.None;
        }

        /// <summary>The wheel makes the box bigger (up) or smaller (down) around its middle, in small steps.</summary>
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            var steps = e.Delta / 120.0;
            var factor = Math.Pow(1.08, steps);
            Owner.SetBox(RegionMath.Scale(Owner.CurrentBox, factor, Owner.Aspect, Owner._source));
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            // so the wheel reaches it, but don't pull focus out of a number box someone is typing in
            if (FindForm()?.ActiveControl is not NumericUpDown) Focus();
            base.OnMouseEnter(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.DrawImage(Owner._picture, new Rectangle(Point.Empty, Size));
            var box = ToScreen(Owner.CurrentBox);
            using (var dim = new SolidBrush(Color.FromArgb(150, 0, 0, 0)))
            using (var outside = new System.Drawing.Region(new Rectangle(Point.Empty, Size)))
            {
                outside.Exclude(box);
                g.FillRegion(dim, outside);
            }
            using (var pen = new Pen(Theme.Orange, 2)) g.DrawRectangle(pen, box);

            // handles: the four corners and the middle of each edge
            var mx = box.Left + box.Width / 2;
            var my = box.Top + box.Height / 2;
            using var fill = new SolidBrush(Color.White);
            using var edge = new Pen(Theme.Orange, 2);
            foreach (var (x, y) in new[] { (box.Left, box.Top), (box.Right, box.Top), (box.Left, box.Bottom), (box.Right, box.Bottom),
                                           (mx, box.Top), (mx, box.Bottom), (box.Left, my), (box.Right, my) })
            {
                var h = new Rectangle(x - HandleSize / 2, y - HandleSize / 2, HandleSize, HandleSize);
                g.FillRectangle(fill, h);
                g.DrawRectangle(edge, h);
            }

            var label = $"{Owner.CurrentBox.Width} × {Owner.CurrentBox.Height}";
            var size = TextRenderer.MeasureText(label, Font);
            var at = new Point(box.X + 8, Math.Max(0, box.Y - size.Height - 8));
            using (var back = new SolidBrush(Color.FromArgb(200, 0, 0, 0))) g.FillRectangle(back, new Rectangle(at, size));
            TextRenderer.DrawText(g, label, Font, at, Color.White);
        }
    }
}
