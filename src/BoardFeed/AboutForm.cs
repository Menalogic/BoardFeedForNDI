using System.Reflection;

namespace BoardFeed;

/// <summary>About Board Feed for NDI®: version, what it does, and the NDI® trademark notice NDI asks for.</summary>
public sealed class AboutForm : Form
{
    public const string TrademarkNotice = "NDI® is a registered trademark of Vizrt NDI AB.";
    public const string NdiSite = "https://ndi.video";

    public AboutForm()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);   // sizes below are at 100 %; Windows scaling enlarges them
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "About " + MainForm.AppName;
        Font = Theme.Body;
        BackColor = Theme.Card;
        ForeColor = Theme.Text;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(20);

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        Label Line(string text, Font? font = null) =>
            new() { Text = text, AutoSize = true, MaximumSize = new Size(460, 0), Font = font ?? Theme.Body, Margin = new Padding(0, 0, 0, 10) };

        var ndi = new ThemedButton("Learn about NDI® at ndi.video", ButtonKind.Subtle) { Margin = new Padding(0, 0, 0, 6) };
        ndi.Click += (_, _) => MainForm.OpenLink(NdiSite);
        var licence = new ThemedButton("Licence (MIT)", ButtonKind.Subtle) { Margin = new Padding(0, 0, 0, 6) };
        // the local log (never sent anywhere), for tracing a problem after a game
        var log = new ThemedButton("Open the log folder", ButtonKind.Subtle) { Margin = new Padding(0, 0, 0, 16) };
        log.Click += (_, _) => { System.IO.Directory.CreateDirectory(Log.Folder); MainForm.OpenFolder(Log.Folder); };
        licence.Click += (_, _) => MessageBox.Show(this, LicenceText(), "Licence — " + MainForm.AppName, MessageBoxButtons.OK, MessageBoxIcon.None);
        // Anchor None centres it in the About box's single column
        var ok = new ThemedButton("OK", ButtonKind.Primary) { DialogResult = DialogResult.OK, Padding = new Padding(22, 6, 22, 6), Anchor = AnchorStyles.None };

        using (var icon = AppIcon.Load(64))
            if (icon is not null)
                layout.Controls.Add(new PictureBox { Image = icon.ToBitmap(), SizeMode = PictureBoxSizeMode.AutoSize, Margin = new Padding(0, 0, 0, 10) });
        layout.Controls.AddRange([
            Line(MainForm.AppName, Theme.Heading),
            Line($"Version {version?.Major}.{version?.Minor}.{version?.Build}"),
            Line("Sends a screen, app window, webcam or network camera to a video board over NDI®, at exactly the size the " +
                 "board needs, and makes the DPF file the board's player uses to find it."),
            Line("No accounts or tracking, and nothing is sent to the internet: it only sends the feed you start, " +
                 "listens for NDI® feeds on your network, connects to the camera streams you add, saves files where you " +
                 "choose, and keeps its settings and a log (never sent anywhere) in %LOCALAPPDATA%\\BoardFeed."),
            Line("Free software under the MIT Licence. Webcams and camera streams use FFmpeg (LGPL), a separate program."),
            Line(TrademarkNotice),
            ndi,
            licence,
            log,
            ok,
        ]);
        Controls.Add(layout);
        AcceptButton = CancelButton = ok;
        ResumeLayout(false);
        PerformLayout();
    }

    /// <summary>The MIT licence text, built into the exe so it travels with every copy.</summary>
    public static string LicenceText()
    {
        using var stream = typeof(AboutForm).Assembly.GetManifestResourceStream("LICENSE.txt");
        if (stream is null) return "MIT Licence. See the LICENSE file that comes with Board Feed.";
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

/// <summary>The app's icon (design/logo/files/BoardFeed.ico, all sizes from 16 to 256 px), built into the exe.</summary>
public static class AppIcon
{
    /// <summary>The icon at the size closest to <paramref name="size"/> (Windows picks per size from the .ico).</summary>
    public static Icon? Load(int size = 0)
    {
        try
        {
            using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream("BoardFeed.ico");
            if (stream is null) return null;
            return size > 0 ? new Icon(stream, size, size) : new Icon(stream);
        }
        catch (Exception) { return null; }
    }
}
