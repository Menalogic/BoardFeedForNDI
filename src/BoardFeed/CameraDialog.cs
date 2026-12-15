namespace BoardFeed;

/// <summary>Add or edit a camera stream: a name and the stream address (from the Hudl app: Broadcast → Stream URL).</summary>
public sealed class CameraDialog : Form
{
    private readonly TextBox _name = new() { Width = 260 };
    private readonly TextBox _url = new() { Width = 470 };
    private readonly Label _problem = new() { AutoSize = true, ForeColor = Color.Firebrick, MaximumSize = new Size(470, 0), Margin = new Padding(0, 6, 0, 0) };
    private readonly IReadOnlyCollection<string> _otherNames;

    /// <summary>The camera as saved (null if cancelled or removed).</summary>
    public SavedCamera? Camera { get; private set; }
    /// <summary>True when Remove was clicked.</summary>
    public bool Removed { get; private set; }

    public CameraDialog(SavedCamera? editing, IReadOnlyCollection<string> otherNames)
    {
        _otherNames = otherNames;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = editing is null ? "Add a camera stream" : "Edit camera stream";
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

        _name.Text = editing?.Name ?? "";
        _url.Text = editing?.Url ?? "";   // a password shows as ••• (unchanged, it's kept as it was)
        Label Line(string t, bool muted = false, int top = 0) =>
            new() { Text = t, AutoSize = true, MaximumSize = new Size(470, 0), ForeColor = muted ? Theme.Muted : Theme.Text, Margin = new Padding(0, top, 0, 4) };

        var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        layout.Controls.Add(Line("Camera name (shown under Camera / Hudl)"));
        layout.Controls.Add(_name);
        layout.Controls.Add(Line("Stream address", top: 12));
        layout.Controls.Add(_url);
        layout.Controls.Add(Line("For a Hudl camera: in the Hudl app, open the camera's Broadcast page and copy its Stream URL, " +
                                 "e.g. rtsp://10.0.0.5/axis-media/media.amp or rtmp://10.0.0.6/live/tactical. " +
                                 "This PC must be on the same network as the camera.", muted: true, top: 6));
        if (Ffmpeg.Find() is null)
        {
            layout.Controls.Add(Line(Ffmpeg.Missing + " The Board Feed download includes it.", top: 8));
            var get = new ThemedButton("Get Board Feed with FFmpeg (boardfeed.menalogic.com)", ButtonKind.Subtle) { Margin = new Padding(0, 0, 0, 0) };
            get.Click += (_, _) => MainForm.OpenLink(Ffmpeg.DownloadPage);
            layout.Controls.Add(get);
        }
        layout.Controls.Add(_problem);

        var save = new ThemedButton("Save", ButtonKind.Primary) { Padding = new Padding(22, 6, 22, 6) };
        var cancel = new ThemedButton("Cancel", ButtonKind.Secondary) { DialogResult = DialogResult.Cancel, Padding = new Padding(16, 6, 16, 6) };
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 16, 0, 0) };
        buttons.Controls.AddRange([save, cancel]);
        if (editing is not null)
        {
            var remove = new ThemedButton("Remove camera", ButtonKind.Subtle) { Margin = new Padding(24, 2, 0, 2) };
            remove.Click += (_, _) =>
            {
                if (MessageBox.Show(this, $"Remove \"{editing.Name}\" from the Source list?", Text, MessageBoxButtons.YesNo,
                                    MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                Removed = true;
                DialogResult = DialogResult.OK;
            };
            buttons.Controls.Add(remove);
        }
        layout.Controls.Add(buttons);
        Controls.Add(layout);

        save.Click += (_, _) =>
        {
            var name = _name.Text.Trim();
            var url = _url.Text.Trim();
            // the address as shown, with its password hidden, wasn't changed: keep the saved one
            var keep = editing is not null && url == editing.Url && editing.FullUrl() is { } full ? full : null;
            if (keep is null && url.Contains('•')) { _problem.Text = "Paste the complete stream address again, including any login or access token."; return; }
            url = keep ?? url;
            var problem = CameraUrl.NameProblem(name) ?? CameraUrl.Problem(url) ??
                          (_otherNames.Contains(name, StringComparer.OrdinalIgnoreCase) ? "There's already a camera with that name." : null);
            if (problem is not null) { _problem.Text = problem; return; }
            Camera = SavedCamera.Create(name, url);
            if (Camera.FullUrl() != url) { _problem.Text = "Windows could not protect this address. Camera was not saved."; return; }
            DialogResult = DialogResult.OK;
        };
        AcceptButton = save;
        CancelButton = cancel;
        Theme.StyleFields(this);
        ResumeLayout(false);
        PerformLayout();
    }
}
