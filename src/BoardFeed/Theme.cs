using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace BoardFeed;

/// <summary>The app's look: the logo's navy and orange, a light background, and rounded buttons.</summary>
public static class Theme
{
    public static readonly Color Navy = Color.FromArgb(0x12, 0x2A, 0x47);
    public static readonly Color NavyHover = Color.FromArgb(0x1D, 0x3E, 0x66);
    public static readonly Color Orange = Color.FromArgb(0xFF, 0x8A, 0x00);
    public static readonly Color OrangeHover = Color.FromArgb(0xFF, 0x9E, 0x2E);
    public static readonly Color Red = Color.FromArgb(0xC6, 0x28, 0x28);
    public static readonly Color RedHover = Color.FromArgb(0xD9, 0x3A, 0x3A);
    public static Color Good => Dark ? Color.LightGreen : Color.FromArgb(10,105,75);
    public static Color Warning => Dark ? Color.Gold : Color.FromArgb(144,78,0);
    public static Color Error => Dark ? Color.LightSalmon : Color.Firebrick;
    public static bool Dark { get; set; }
    public static Color Page => Dark ? Color.FromArgb(12,22,36) : Color.FromArgb(0xF4, 0xF6, 0xF9);
    public static Color Card => Dark ? Color.FromArgb(23,38,58) : Color.White;
    public static Color Text => Dark ? Color.FromArgb(238,243,251) : Color.FromArgb(0x1F, 0x29, 0x37);
    public static Color Muted => Dark ? Color.FromArgb(184,201,222) : Color.FromArgb(0x5F, 0x6B, 0x7A);
    public static Color Border => Dark ? Color.FromArgb(74,96,125) : Color.FromArgb(0xD3, 0xDA, 0xE3);
    public static Color Hover => Dark ? Color.FromArgb(45,64,90) : Color.FromArgb(0xE8, 0xEE, 0xF5);

    public static Color Ink => Dark ? Text : Navy;

    internal static void StyleFields(Control root)
    {
        if (SystemInformation.HighContrast) return;
        if (root is TextBoxBase or NumericUpDown or ListBox or ComboBox)
        {
            root.BackColor = Dark ? Page : SystemColors.Window;
            root.ForeColor = Text;
        }
        foreach (Control child in root.Controls) StyleFields(child);
    }

    internal static void Apply(Control root, bool night)
    {
        Color[] Colors() => [Page, Card, Text, Muted, Border, Hover, Error, Good, Warning];
        var before = Colors();
        Dark = night && !SystemInformation.HighContrast;
        var after = Colors();
        void Paint(Control c)
        {
            if (c.BackColor == Navy) { c.Invalidate(true); return; }
            int bg = Array.IndexOf(before,c.BackColor), fg = Array.IndexOf(before,c.ForeColor);
            if (bg >= 0) c.BackColor = after[bg];
            if (fg >= 0) c.ForeColor = after[fg];
            foreach (Control child in c.Controls) Paint(child);
        }
        Paint(root);
        StyleFields(root);
        root.Invalidate(true);
    }

    public static readonly Font Caption = new("Segoe UI Semibold", 8.5F);
    public static readonly Font Body = new("Segoe UI", 10F);
    public static readonly Font Bold = new("Segoe UI Semibold", 10F);
    public static readonly Font Heading = new("Segoe UI Semibold", 13F);
    public static readonly Font BigBold = new("Segoe UI Semibold", 12F);   // the main action (Start feed / Stop feed)
}

/// <summary>What a <see cref="ThemedButton"/> looks like.</summary>
public enum ButtonKind
{
    /// <summary>The main action (Start feed): orange.</summary>
    Accent,
    /// <summary>A strong action (Save DPF files): navy.</summary>
    Primary,
    /// <summary>A normal action: white with an outline.</summary>
    Secondary,
    /// <summary>A small action that sits in a line (Refresh, Choose part): text only, a soft background on hover.</summary>
    Subtle,
    /// <summary>Stopping something (Stop feed): red.</summary>
    Danger,
}

/// <summary>A rounded, flat button in the app's colours. It's still a normal Button for keyboard, screen readers and
/// UI Automation.</summary>
public sealed class ThemedButton : Button
{
    private ButtonKind _kind;
    private bool _hover, _down;
    public string? Symbol { get; init; }
    private static readonly Font Symbols = new("Segoe MDL2 Assets", 11f);

    public ThemedButton(string text, ButtonKind kind = ButtonKind.Secondary)
    {
        Text = text;
        _kind = kind;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        UseVisualStyleBackColor = false;
        Font = kind is ButtonKind.Accent or ButtonKind.Primary or ButtonKind.Danger ? Theme.Bold : Theme.Body;
        Padding = kind == ButtonKind.Subtle ? new Padding(6, 2, 6, 2) : new Padding(14, 5, 14, 5);
        Margin = new Padding(0, 2, 8, 2);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    public ButtonKind Kind
    {
        get => _kind;
        set
        {
            if (_kind == value) return;
            _kind = value;
            Font = PickFont();
            Invalidate();
        }
    }

    private bool _large;
    /// <summary>The page's main action: bigger text, so the eye goes there first.</summary>
    public bool Large
    {
        get => _large;
        set { _large = value; Font = PickFont(); }
    }

    // a pulsing "live" dot before the text (Stop feed while sending); steady when Windows' animations are off
    private readonly System.Windows.Forms.Timer _pulseTimer = new() { Interval = 50 };
    private readonly Stopwatch _pulseClock = Stopwatch.StartNew();
    private bool _pulse;
    public bool Pulse
    {
        get => _pulse;
        set
        {
            if (_pulse == value) return;
            _pulse = value;
            if (value && SystemInformation.IsMenuAnimationEnabled) { _pulseTimer.Tick -= PulseTick; _pulseTimer.Tick += PulseTick; _pulseTimer.Start(); }
            else _pulseTimer.Stop();
            Invalidate();
        }
    }
    private void PulseTick(object? sender, EventArgs e) => Invalidate();
    protected override void Dispose(bool disposing) { if (disposing) _pulseTimer.Dispose(); base.Dispose(disposing); }

    private Font PickFont() => _large ? Theme.BigBold : _kind is ButtonKind.Accent or ButtonKind.Primary or ButtonKind.Danger ? Theme.Bold : Theme.Body;

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { _down = true; Invalidate(); } base.OnKeyDown(e); }
    protected override void OnKeyUp(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { _down = false; Invalidate(); } base.OnKeyUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var back = Parent?.BackColor ?? Theme.Card;
        g.Clear(back);
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        var (fill, text, border) = Colors();
        if (fill != Color.Transparent)
        {
            using var path = Rounded(r, 6);
            using var brush = new SolidBrush(fill);
            g.FillPath(brush, path);
            if (border != Color.Transparent) { using var pen = new Pen(border); g.DrawPath(pen, path); }
        }
        var textArea = r;
        if (Symbol is { } symbol)
        {
            int inset = LogicalToDeviceUnits(21);
            TextRenderer.DrawText(g, symbol, Symbols, new Rectangle(LogicalToDeviceUnits(5), 0, inset, Height),
                text, TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            textArea = new Rectangle(inset, 0, Width - inset, Height);
        }
        if (_pulse)
        {
            // the dot sits left of the text; the text shifts right by the same amount to stay centred as a pair
            var d = Math.Max(8, Font.Height / 2);
            var gap = d;
            var textWidth = TextRenderer.MeasureText(g, Text, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
            var x = (Width - (d + gap + textWidth)) / 2;
            var alpha = _pulseTimer.Enabled ? (int)(140 + 115 * (0.5 + 0.5 * Math.Sin(_pulseClock.Elapsed.TotalSeconds * Math.PI * 1.2))) : 255;
            using (var dot = new SolidBrush(Color.FromArgb(alpha, text)))
                g.FillEllipse(dot, x, (Height - d) / 2f, d, d);
            textArea = new Rectangle(x + d + gap, r.Y, textWidth + 2, r.Height);
        }
        TextRenderer.DrawText(g, Text, Font, textArea, text,
            (_pulse ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter) | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | (_pulse ? TextFormatFlags.NoPadding : 0));
        if (Focused && ShowFocusCues)
        {
            var f = Rectangle.Inflate(r, -3, -3);
            using var pen = new Pen(_kind is ButtonKind.Accent or ButtonKind.Primary or ButtonKind.Danger ? Color.White : Theme.Navy) { DashStyle = DashStyle.Dot };
            g.DrawRectangle(pen, f);
        }
    }

    private (Color Fill, Color Text, Color Border) Colors()
    {
        // Windows High Contrast: use the user's own colours, not the brand ones
        if (SystemInformation.HighContrast)
            return !Enabled ? (SystemColors.Control, SystemColors.GrayText, SystemColors.GrayText)
                 : _hover || _down || _kind is ButtonKind.Primary or ButtonKind.Accent or ButtonKind.Danger
                     ? (SystemColors.Highlight, SystemColors.HighlightText, SystemColors.HighlightText)
                     : (SystemColors.ButtonFace, SystemColors.ControlText, SystemColors.ControlText);
        if (!Enabled)
            return _kind == ButtonKind.Subtle ? (Color.Transparent, Theme.Muted, Color.Transparent) : (Theme.Hover, Theme.Muted, Color.Transparent);
        var lit = _hover || _down;
        return _kind switch
        {
            ButtonKind.Accent => (lit ? Theme.OrangeHover : Theme.Orange, Theme.Navy, Color.Transparent),
            ButtonKind.Primary => (lit ? Theme.NavyHover : Theme.Dark ? Color.FromArgb(39,93,153) : Theme.Navy, Color.White, Color.Transparent),
            ButtonKind.Danger => (lit ? Theme.RedHover : Theme.Red, Color.White, Color.Transparent),
            ButtonKind.Subtle => (lit ? Theme.Hover : Color.Transparent, Theme.Ink, Color.Transparent),
            _ => (lit ? Theme.Hover : Theme.Card, Theme.Ink, Theme.Border),
        };
    }

    internal static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

/// <summary>A page tab: the selected one is white with an orange line on top and joins the white page below it, so
/// it reads as "this page" rather than as a setting; the other is plain text on the grey background. Still a real
/// Button for the keyboard and screen readers ("tab", "selected").</summary>
public sealed class PageTab : Button
{
    private bool _selected, _hover;

    public PageTab(string text)
    {
        Text = text;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        UseVisualStyleBackColor = false;
        Font = Theme.Bold;   // the same font either way, so the tabs don't change width when chosen
        Padding = new Padding(18, 9, 18, 8);
        Margin = new Padding(0, 0, 4, 0);
        AccessibleRole = AccessibleRole.PageTab;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    public bool Selected
    {
        get => _selected;
        set { _selected = value; AccessibleName = Text + (value ? " (selected)" : ""); Invalidate(); }
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Page);
        var hc = SystemInformation.HighContrast;
        // a top-rounded shape that runs off the bottom edge, so the selected tab joins the page below
        var r = new Rectangle(0, 0, Width - 1, Height + 8);
        Color text;
        if (_selected)
        {
            using (var path = ThemedButton.Rounded(r, 7))
            using (var fill = new SolidBrush(hc ? SystemColors.Window : Theme.Card))
                g.FillPath(fill, path);
            g.SmoothingMode = SmoothingMode.None;
            using (var bar = new SolidBrush(hc ? SystemColors.Highlight : Theme.Orange))
                g.FillRectangle(bar, 5, 0, Width - 10, Math.Max(3, LogicalToDeviceUnits(3)));
            text = hc ? SystemColors.WindowText : Theme.Ink;
        }
        else
        {
            if (_hover)
            {
                using var path = ThemedButton.Rounded(r, 7);
                using var fill = new SolidBrush(hc ? SystemColors.Highlight : Theme.Hover);
                g.FillPath(fill, path);
            }
            text = hc ? (_hover ? SystemColors.HighlightText : SystemColors.ControlText) : _hover ? Theme.Ink : Theme.Muted;
        }
        TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 2, Width, Height - 2), text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        if (Focused && ShowFocusCues)
        {
            using var pen = new Pen(text) { DashStyle = DashStyle.Dot };
            g.DrawRectangle(pen, 4, 6, Width - 9, Height - 11);
        }
    }
}

/// <summary>The help icon: Windows' own "help circle" symbol (a thin circle with "?", from the Segoe Fluent Icons
/// font, or Segoe MDL2 Assets on Windows 10), grey, navy on hover or focus. Still a real Button for the keyboard and
/// screen readers.</summary>
public sealed class HelpIconButton : Button
{
    private const string Glyph = "";   // "Unknown" (help circle) in both icon fonts
    private static readonly string IconFont = PickIconFont();
    private bool _hover, _down;

    public HelpIconButton()
    {
        Text = "?";   // for screen readers; the icon is drawn instead
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        Size = new Size(22, 22);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    private static string PickIconFont()
    {
        using var fonts = new System.Drawing.Text.InstalledFontCollection();
        var names = fonts.Families.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return names.Contains("Segoe Fluent Icons") ? "Segoe Fluent Icons" : names.Contains("Segoe MDL2 Assets") ? "Segoe MDL2 Assets" : "";
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Card);
        var hc = SystemInformation.HighContrast;
        var lit = _hover || _down || Focused;
        var color = hc ? (lit ? SystemColors.Highlight : SystemColors.ControlText)
                       : lit ? Theme.Ink : Color.FromArgb(0x7A, 0x86, 0x96);
        var box = ClientRectangle;
        if (IconFont.Length > 0)
        {
            using var font = new Font(IconFont, Math.Min(box.Width, box.Height) * 0.78f, GraphicsUnit.Pixel);
            TextRenderer.DrawText(g, Glyph, font, box, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
        else
        {
            // no icon font (very old Windows): a thin circle with "?"
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var d = Math.Min(box.Width, box.Height) - 3;
            var r = new Rectangle((box.Width - d) / 2, (box.Height - d) / 2, d, d);
            using (var pen = new Pen(color, 1.5f)) g.DrawEllipse(pen, r);
            using var font = new Font("Segoe UI", d * 0.55f, FontStyle.Bold, GraphicsUnit.Pixel);
            TextRenderer.DrawText(g, "?", font, r, color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}

/// <summary>An Off / On switch made of two buttons (the chosen one is navy), like the page and Area switches.
/// <see cref="Checked"/> is On.</summary>
public sealed class OnOffSwitch : FlowLayoutPanel
{
    private readonly ThemedButton _off = new("Off", ButtonKind.Primary) { Margin = new Padding(0, 2, 0, 2), AccessibleRole = AccessibleRole.RadioButton };
    private readonly ThemedButton _on = new("On", ButtonKind.Secondary) { Margin = new Padding(6, 2, 0, 2), AccessibleRole = AccessibleRole.RadioButton };
    private readonly string _what;
    private bool _checked;

    public event EventHandler? CheckedChanged;

    /// <param name="what">What it switches, for screen readers (e.g. "Mouse pointer").</param>
    public OnOffSwitch(string what)
    {
        _what = what;
        AutoSize = true;
        WrapContents = false;
        Margin = new Padding(0, 1, 0, 1);
        Controls.AddRange([_off, _on]);
        _off.Click += (_, _) => Checked = false;
        _on.Click += (_, _) => Checked = true;
        ShowState();
    }

    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            ShowState();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ShowState()
    {
        _off.Kind = _checked ? ButtonKind.Secondary : ButtonKind.Primary;
        _on.Kind = _checked ? ButtonKind.Primary : ButtonKind.Secondary;
        _off.AccessibleName = $"{_what}: Off" + (_checked ? "" : " (selected)");
        _on.AccessibleName = $"{_what}: On" + (_checked ? " (selected)" : "");
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        _off.Enabled = _on.Enabled = Enabled;
        base.OnEnabledChanged(e);
    }
}

/// <summary>The "on air" sign in the header while a feed is going out: a red pill with a pulsing white dot and
/// "Sending · &lt;name&gt;". Steady when Windows' animations are off. Screen readers hear its text.</summary>
public sealed class LiveBadge : Control
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 50 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private Color _fill = Color.FromArgb(18,112,91);
    internal void SetState(LiveState state)
    {
        var color = state.Health switch { Health.Error => Theme.Red, Health.Good => Color.FromArgb(18,112,91), _ => Color.FromArgb(139,75,0) };
        if (_fill == color && Text == state.Text) return;
        _fill = color;
        Text = AccessibleName = state.Text;
        SizeBadge();
    }

    public LiveBadge()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
        Font = Theme.Bold;
        ForeColor = Color.White;
        TabStop = false;
        AccessibleRole = AccessibleRole.StaticText;
        Visible = false;
        _timer.Tick += (_, _) => Invalidate();
    }

    /// <summary>Shows the badge for a feed going out (its name), or hides it (null).</summary>
    public void Show(string? feedName)
    {
        if (feedName is null) { Visible = false; _timer.Stop(); return; }
        Text = $"Sending · {(feedName.Length > 16 ? feedName[..15] + "…" : feedName)}";
        AccessibleName = $"Live: sending the NDI feed {feedName}";
        SizeBadge();
    }

    private void SizeBadge()
    {
        var t = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        var d = Math.Max(8, Font.Height / 2);
        Size = new Size(t.Width + d + LogicalToDeviceUnits(34), t.Height + LogicalToDeviceUnits(12));
        Visible = true;
        if (SystemInformation.IsMenuAnimationEnabled) _timer.Start();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Navy);
        var hc = SystemInformation.HighContrast;
        using (var path = ThemedButton.Rounded(new Rectangle(0, 0, Width - 1, Height - 1), Height / 2))
        using (var fill = new SolidBrush(hc ? SystemColors.Highlight : _fill))
            g.FillPath(fill, path);
        var text = hc ? SystemColors.HighlightText : Color.White;
        var d = Math.Max(8, Font.Height / 2);
        var x = LogicalToDeviceUnits(14);
        var alpha = _timer.Enabled ? (int)(120 + 135 * (0.5 + 0.5 * Math.Sin(_clock.Elapsed.TotalSeconds * Math.PI * 1.2))) : 255;
        using (var dot = new SolidBrush(Color.FromArgb(alpha, text))) g.FillEllipse(dot, x, (Height - d) / 2f, d, d);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(x + d + LogicalToDeviceUnits(8), 0, Width, Height), text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    }

    protected override void Dispose(bool disposing) { if (disposing) _timer.Dispose(); base.Dispose(disposing); }
}
