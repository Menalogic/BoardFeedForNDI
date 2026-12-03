namespace BoardFeed;

/// <summary>
/// The one small help box the "?" buttons share. Clicking a "?" shows its text straight away, replacing whatever
/// help was open. Clicking the same "?" again, pressing Esc, clicking anywhere else, or moving the window closes it.
/// It never takes the focus from the window.
/// </summary>
internal sealed class HelpPopup : Form, IMessageFilter
{
    private const int WM_KEYDOWN = 0x100, WM_LBUTTONDOWN = 0x201, WM_RBUTTONDOWN = 0x204, WM_NCLBUTTONDOWN = 0xA1, WM_NCRBUTTONDOWN = 0xA4;
    private const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, CS_DROPSHADOW = 0x20000;
    private const int MaxTextWidth = 380;   // at 100 % scaling

    private readonly Label _text = new() { AutoSize = true, Margin = Padding.Empty };
    private Control? _button;               // the "?" whose help is showing
    private Form? _watched;                 // the window whose moves and deactivation close the help

    /// <summary>The "?" buttons are marked with this tag, so clicking one moves the help instead of closing it.</summary>
    public const string ButtonTag = "help";

    public HelpPopup()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = SystemColors.Info;
        ForeColor = SystemColors.InfoText;
        Font = new Font("Segoe UI", 9.5F);
        Padding = new Padding(10, 8, 10, 8);
        Controls.Add(_text);
        _text.Click += (_, _) => Hide();   // clicking the help itself closes it
        Application.AddMessageFilter(this);
    }

    /// <summary>The "?" whose help is showing, or null when none is (for tests).</summary>
    internal Control? ShownFor => Visible ? _button : null;
    internal string ShownText => _text.Text;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            cp.ClassStyle |= CS_DROPSHADOW;
            return cp;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        ControlPaint.DrawBorder(e.Graphics, ClientRectangle, SystemColors.ControlDark, ButtonBorderStyle.Solid);
    }

    /// <summary>Shows <paramref name="text"/> under <paramref name="button"/>, or closes it if that button's help is
    /// already showing.</summary>
    public void Toggle(Control button, string text)
    {
        if (Visible && _button == button) { Hide(); return; }
        _button = button;
        Watch(button.FindForm());
        _text.MaximumSize = new Size(button.LogicalToDeviceUnits(MaxTextWidth), 0);
        _text.Text = text;
        var size = GetPreferredSize(Size.Empty);
        var area = Screen.FromControl(button).WorkingArea;
        var below = button.PointToScreen(new Point(0, button.Height + 4));
        var x = Math.Max(area.Left, Math.Min(below.X, area.Right - size.Width));
        var y = below.Y + size.Height <= area.Bottom ? below.Y : button.PointToScreen(Point.Empty).Y - size.Height - 4;
        Bounds = new Rectangle(x, y, size.Width, size.Height);
        if (!Visible) Show();
        Invalidate();
    }

    private void Watch(Form? form)
    {
        if (form is null || form == _watched) return;
        if (_watched is not null)
        {
            _watched.Move -= CloseOnEvent;
            _watched.Resize -= CloseOnEvent;
            _watched.Deactivate -= CloseOnEvent;
        }
        _watched = form;
        Owner = form;   // stays above the window, and goes when it goes
        form.Move += CloseOnEvent;
        form.Resize += CloseOnEvent;
        form.Deactivate += CloseOnEvent;
    }

    private void CloseOnEvent(object? sender, EventArgs e) => Hide();

    /// <summary>Closes the help on a click anywhere else in the app, or on Esc (which it then swallows, so Esc
    /// doesn't also close a dialog).</summary>
    public bool PreFilterMessage(ref Message m)
    {
        if (!Visible) return false;
        switch (m.Msg)
        {
            case WM_KEYDOWN when (Keys)(int)m.WParam == Keys.Escape:
                Hide();
                return true;
            case WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_NCLBUTTONDOWN or WM_NCRBUTTONDOWN:
                var target = Control.FromHandle(m.HWnd);
                if (target is not null && (target == this || target.Parent == this)) return false;
                if (target is Button { Tag: ButtonTag }) return false;   // a "?": its click moves or closes the help
                Hide();
                return false;
        }
        return false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Application.RemoveMessageFilter(this);
            if (_watched is not null)
            {
                _watched.Move -= CloseOnEvent;
                _watched.Resize -= CloseOnEvent;
                _watched.Deactivate -= CloseOnEvent;
            }
        }
        base.Dispose(disposing);
    }
}
