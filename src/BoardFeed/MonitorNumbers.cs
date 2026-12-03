namespace BoardFeed;

/// <summary>
/// "Identify monitors": while the Source list is open, each screen shows its number in large type (the same number as
/// "Monitor 2: 1920 × 1080" in the list), so the scoreboard screen is picked right the first time. The numbers never
/// take the focus or the mouse, and they're never shown while a feed is running (the list is locked then), so they
/// can't end up on a board.
/// </summary>
public sealed class MonitorNumbers : IDisposable
{
    private readonly List<Form> _shown = new();

    public void Show()
    {
        Hide();
        foreach (var screen in Screen.AllScreens)
        {
            var tag = new NumberTag(CaptureSource.MonitorNumber(screen.DeviceName), screen.Primary);
            var h = Math.Max(120, screen.Bounds.Height / 5);
            var w = h * 4 / 3;
            tag.Bounds = new Rectangle(screen.Bounds.X + (screen.Bounds.Width - w) / 2, screen.Bounds.Y + (screen.Bounds.Height - h) / 2, w, h);
            tag.Show();
            tag.Bounds = new Rectangle(screen.Bounds.X + (screen.Bounds.Width - w) / 2, screen.Bounds.Y + (screen.Bounds.Height - h) / 2, w, h);   // again: Windows may rescale on a monitor with other scaling
            _shown.Add(tag);
        }
    }

    public void Hide()
    {
        foreach (var f in _shown) { f.Close(); f.Dispose(); }
        _shown.Clear();
    }

    public void Dispose() => Hide();

    /// <summary>A navy tile with the monitor's number, orange-edged, that ignores the mouse and never takes the focus.</summary>
    private sealed class NumberTag : Form
    {
        private readonly int _number;
        private readonly bool _main;

        public NumberTag(int number, bool main)
        {
            _number = number;
            _main = main;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Navy;
            AutoScaleMode = AutoScaleMode.None;   // sized in the screen's own pixels
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= 0x80 | 0x20 | 0x08000000;   // tool window (no taskbar or Alt+Tab), click-through, no activation
                return p;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Navy);
            var edge = Math.Max(4, Height / 40);
            using (var pen = new Pen(Theme.Orange, edge)) g.DrawRectangle(pen, edge / 2, edge / 2, Width - edge, Height - edge);
            using var big = new Font("Segoe UI Semibold", Height * 0.5f, GraphicsUnit.Pixel);
            using var small = new Font("Segoe UI", Height * 0.09f, GraphicsUnit.Pixel);
            TextRenderer.DrawText(g, _number.ToString(), big, new Rectangle(0, 0, Width, (int)(Height * 0.78)), Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, $"Monitor {_number}{(_main ? " (main)" : "")}", small, new Rectangle(0, (int)(Height * 0.72), Width, (int)(Height * 0.2)), Theme.Orange,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}
