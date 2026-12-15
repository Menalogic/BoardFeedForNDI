using System.Drawing.Drawing2D;

namespace BoardFeed;

// Keep Windows editing, keyboard navigation, accessibility and numeric validation.
internal sealed class FieldFrame : Panel
{
    private readonly Control _field;
    public FieldFrame(Control field)
    {
        _field = field;
        DoubleBuffered = true;
        Padding = new Padding(8,5,8,5);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Margin = new Padding(0,1,0,1);
        field.Margin = Padding.Empty;
        field.Location = new Point(Padding.Left,Padding.Top);
        if (field is TextBox text) text.BorderStyle = BorderStyle.None;
        if (field is NumericUpDown number) number.BorderStyle = BorderStyle.None;
        Controls.Add(field);
        field.Enter += (_,_) => Invalidate();
        field.Leave += (_,_) => Invalidate();
        Click += (_,_) => field.Focus();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = new Rectangle(1,1,Width-3,Height-3);
        using var path = ThemedButton.Rounded(bounds,LogicalToDeviceUnits(5));
        using var fill = new SolidBrush(_field.BackColor);
        using var outline = new Pen(SystemInformation.HighContrast ? SystemColors.WindowText :
            ContainsFocus ? Theme.Orange : Theme.Border,ContainsFocus ? 2 : 1);
        g.FillPath(fill,path);
        g.DrawPath(outline,path);
    }
}

internal sealed class StepLabel : Label
{
    private readonly string _digit;
    public StepLabel(string title)
    {
        _digit = title[..1];
        Text = title[1..].Trim();
        AccessibleName = title;
        Font = Theme.Bold;
        AutoSize = true;
        Padding = new Padding(28,3,0,3);
        Margin = new Padding(0,6,12,0);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var diameter = LogicalToDeviceUnits(21);
        var circle = new Rectangle(0,(Height-diameter)/2,diameter,diameter);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(SystemInformation.HighContrast ? SystemColors.Highlight : Theme.Dark ? Theme.NavyHover : Theme.Hover);
        e.Graphics.FillEllipse(brush,circle);
        TextRenderer.DrawText(e.Graphics,_digit,Theme.Caption,circle,
            SystemInformation.HighContrast ? SystemColors.HighlightText : Theme.Ink,
            TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
    }
}
