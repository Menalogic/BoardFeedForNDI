using Microsoft.Win32;

namespace BoardFeed;

/// <summary>
/// "Send a feed": choose a monitor or window → set the output size → Start feed → Create DPF file.
/// The DPF file uses the feed's name exactly as NDI® sends it, written by <see cref="DpfFile"/>.
/// </summary>
public sealed class SendFeedPanel : UserControl
{
    private const int NotSeenHintSeconds = 10;
    private readonly NdiFinder _finder;
    private readonly Settings _settings;
    private NdiFeed? _feed;
    private string? _dpfName;            // full NDI name for the DPF file, e.g. "GYM-PC (Board)"
    private string? _dpfAddress;         // where NDI says the feed is, e.g. "192.168.1.50:5961" (once discovery finds it)
    private CancellationTokenSource? _lookFor;
    private string? _savedFolder;
    private bool _busy;                  // starting or stopping
    private bool _choosing;              // "Part of it" is taking its picture
    private bool _shutDown;              // the window is closing: a feed still starting is stopped, not shown
    private Task<NdiFeed>? _starting;    // a feed being started (closing waits for it, then stops it)
    private long _lastFrames;
    private DateTime _lastTick;
    private int _slowTicks;
    private DateTime _noReceiverSince;   // when the receiver count last dropped to 0 (for the "nothing connected" hint)
    private int _lastReceivers = -1;     // for the log: only changes are written
    private string? _lastNoteKind;       // for the log: the kind of note last shown (minimized, camera, slow…)
    private const int NoReceiverHintSeconds = 60;
    private string? _startupNote;      // said once at start-up, e.g. that the saved source isn't open

    private readonly ComboBox _source = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 380, DropDownWidth = 560, DrawMode = DrawMode.OwnerDrawFixed, MaxDropDownItems = 20 };
    private readonly ThemedButton _refresh = new("Refresh sources", ButtonKind.Secondary) { Margin = new Padding(8, 0, 0, 0) };
    private readonly ComboBox _size = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210, DrawMode = DrawMode.OwnerDrawFixed };
    private readonly NumericUpDown _width = new() { Width = 70, Minimum = OutputFormat.MinimumDimension, Maximum = OutputFormat.MaximumWidth, Increment = 2, TextAlign = HorizontalAlignment.Right };
    private readonly NumericUpDown _height = new() { Width = 70, Minimum = OutputFormat.MinimumDimension, Maximum = OutputFormat.MaximumHeight, Increment = 2, TextAlign = HorizontalAlignment.Right };
    private readonly Label _by = new() { Text = "×", AutoSize = true, Margin = new Padding(2, 7, 2, 0) };
    private readonly ComboBox _rate = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
    private readonly ComboBox _audio = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, DropDownWidth = 520 };
    // the sound level, shown only while a feed with sound is running (nothing to show before that)
    private readonly ProgressBar _level = new() { Width = 90, Height = 12, Maximum = 100, Margin = new Padding(10, 9, 0, 0), Style = ProgressBarStyle.Continuous, Visible = false };
    private readonly OnOffSwitch _pointer = new("Mouse pointer");   // Off by default
    // with a webcam chosen, the mouse pointer row becomes "Webcam picture": turn and mirror (a webcam has no pointer)
    private readonly Label _pointerLabel = new() { Text = "    Mouse pointer", AutoSize = true, Margin = new Padding(0, 9, 10, 0) };
    private readonly ComboBox _turn = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, Margin = new Padding(0, 5, 4, 0) };
    private readonly Label _mirrorLabel = new() { Text = "Mirror", AutoSize = true, Margin = new Padding(0, 9, 8, 0) };
    private readonly Label _turnLabel = new() { Text = "Turn", AutoSize = true, Margin = new Padding(18, 9, 8, 0) };
    private readonly OnOffSwitch _mirror = new("Mirror");
    private readonly FlowLayoutPanel _lookPanel = new() { AutoSize = true, WrapContents = false, Margin = new Padding(0), Visible = false };   // shown as one piece (re-showing single controls in a row can reorder them)
    private bool _showingLook;
    private HelpIconButton _lookHelp = null!;
    private FlowLayoutPanel _nameRow = null!;   // filling the turn and mirror controls: not a change by the user
    private static readonly (int Turn, string Text)[] Turns =
        [(0, "Upright (no turn)"), (90, "Turn right 90°"), (180, "Upside down (180°)"), (270, "Turn left 90°")];
    private const string LookHelp = "For a webcam mounted on its side or upside down, turn the picture upright. Mirror flips it left to right, like a selfie view; leave it Off if there's writing in the picture.\n\nChanging either forgets a part chosen for this webcam (choose it again).";
    private readonly TextBox _name = new() { Width = 220 };
    // the full NDI name is shown around the box: "GYM-PC ( [Board] )"; a problem with the name shows in red after it
    private readonly Label _hostPrefix = new() { AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(3, 6, 0, 0) };
    private readonly Label _closeParen = new() { Text = ")", AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, 6, 0, 0) };
    private readonly Label _fullName = new() { AutoSize = true, ForeColor = Color.Firebrick, Margin = new Padding(0, 0, 0, 0) };
    // the main action: big and bold (orange to start, red to stop); Create DPF file is done once per board, so quieter
    private readonly ThemedButton _start = new("Start feed", ButtonKind.Accent) { Large = true, Padding = new Padding(18, 8, 18, 8), Margin = new Padding(12, 2, 8, 2) };
    private readonly ThemedButton _dpf = new("Create DPF file…", ButtonKind.Secondary) { Enabled = false, Padding = new Padding(8, 5, 8, 5), Margin = new Padding(0, 8, 0, 2) };
    private readonly ThemedButton _open = new("Open folder", ButtonKind.Secondary) { Visible = false, Padding = new Padding(16, 7, 16, 7) };
    // the preview sits on the window's own colour, so the board's exact shape (and any black bars in it) shows
    // drawn like the board: its exact shape, no smoothing, LED dots when there's room (see BoardPreview)
    private readonly BoardPreview _preview = new() { Dock = DockStyle.Fill, MinimumSize = new Size(0, 90) };
    // off: the preview shrinks the screen straight to the box (as sharp as the monitor can show it);
    // on: the board's own pixels (e.g. 396 × 192), enlarged, which is exactly what the board gets
    private readonly ToolTip _previewTip = new();
    private BoardViewForm? _boardViewForm;
    private readonly Label _intro = new() { AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, 0, 0, 8),
        Text = "Pick a source, set the board's size, then click Start feed. Make the DPF file once the feed is running." };
    private readonly HelpPopup _help = new();
    private readonly MonitorNumbers _monitorNumbers = new();   // shown on each screen while the Source list is open

    private const string SourceHelp = "The monitor, app window or camera to send. While this list is open, each screen shows its monitor number. Refresh sources finds windows and webcams added since.\n\nWebcams are listed under Webcams by themselves (needs FFmpeg); only one program can use a webcam at a time.\n\nCamera streams: choose Add a camera stream… at the end of the list and paste the camera's address (for a Hudl camera, its Stream URL from the Hudl app). Needs FFmpeg; Edit camera… changes or removes it.\n\nArea: All of it sends the whole monitor or window. Part of it sends just one area, in the board's shape, so there are no black bars; Change… picks a different area.";
    private const string RateHelp = "Not sure? Leave 30. Scores and graphics look the same either way.\n\nIf smooth motion (scrolling, video) jumps about every 30 seconds, use 29.97.\n60 and 59.94 are smoother but use more of this PC and the network.";
    private const string SoundHelp = "Sound to send with the picture. Silence (the default) sends none.\n\nWhile a feed with sound is running, switch this to Silence to turn the sound off, and back to turn it on again, without stopping the feed.";
    private const string NameHelp = "The name the board's player looks for. Keep it the same after you've made the DPF file.";
    private const string DpfHelp = "The DPF file (Dynamic Playlist File) tells a Daktronics board's player which feed to show.\n\nCopy it to the player once; it stays right as long as the feed name and this PC's name don't change.";
    private readonly Label _info = new() { AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
    private readonly Label _status = new() { AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
    private readonly ThemedButton _getNdi = new("Get NDI Tools from ndi.video", ButtonKind.Secondary) { Visible = false, Margin = new Padding(0, 4, 0, 0) };
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 500 };
    // Region of Interest: which part of the source is sent
    // Area: all of the source, or the saved part of it (two clear choices; Change… only when the part is in use)
    // a two-button switch like the page switch at the top: the chosen one is navy
    private readonly ThemedButton _areaAll = new("All of it", ButtonKind.Primary) { Margin = new Padding(0, 2, 0, 2), AccessibleRole = AccessibleRole.RadioButton };
    private readonly ThemedButton _areaPart = new("Part of it", ButtonKind.Secondary) { Margin = new Padding(6, 2, 10, 2), AccessibleRole = AccessibleRole.RadioButton };
    private readonly ThemedButton _areaChange = new("Change…", ButtonKind.Subtle) { Visible = false, Margin = new Padding(0, 2, 0, 2) };
    // the preview before sending: the chosen source at the chosen size, twice a second, nothing sent
    private readonly Label _previewCaption = new() { AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, 4, 0, 2) };
    private readonly System.Windows.Forms.Timer _previewTick = new() { Interval = 500 };
    private readonly PreviewCapture _screenCap = new();   // at the preview box's size
    private Task? _previewTask;
    private const string PreviewCaptionIdle = "Preview (not sending yet)";
    private const string PreviewCaptionLive = "Live preview";

    /// <summary>Raised when sending starts or stops; the argument is the feed's name, or null when stopped.</summary>
    public event Action<string?>? SendingChanged;

    public bool IsSending => _feed is not null;
    public Button StartButton => _start;

    public SendFeedPanel(NdiFinder finder, Settings settings)
    {
        _finder = finder;
        _settings = settings;
        Dock = DockStyle.Fill;
        Padding = new Padding(16, 12, 16, 8);
        BackColor = Theme.Card;
        ForeColor = Theme.Text;
        _preview.Surround = Theme.Card;

        foreach (var s in OutputFormat.Choices) _size.Items.Add(new Choice<OutputSize>(s, OutputFormat.Label(s)));
        foreach (var r in OutputFormat.Rates) _rate.Items.Add(new Choice<OutputRate>(r, OutputFormat.Label(r)));
        _pointer.Checked = settings.ShowPointer;
        Select(_size, settings.OutputSize ?? OutputSize.Custom);
        Select(_rate, settings.OutputRate ?? OutputRate.Fps30);
        _width.Value = settings.CustomWidth ?? 396;
        _height.Value = settings.CustomHeight ?? 192;
        _name.Text = settings.FeedName ?? FeedName.Default;

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Add(string label, Control c) { grid.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 9, 10, 0) }); grid.Controls.Add(c); }
        void Span(Control c) { grid.Controls.Add(c); grid.SetColumnSpan(c, 2); }
        // a thin line between the three steps, so the page reads as Source / Size / Feed
        Control Divider() => new Panel { Height = 1, BackColor = Theme.Border, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 8, 0, 8) };
        Span(_intro);
        // 1. what to send, and how it looks (the mouse pointer, or a webcam's turn and mirror)
        Add("1. Source", Row(_source, Help("Source", SourceHelp), _refresh));
        Add("    Area", Row(_areaAll, _areaPart, _areaChange));
        foreach (var (_, text) in Turns) _turn.Items.Add(text);
        grid.Controls.Add(_pointerLabel);
        _lookHelp = Help("Webcam picture", LookHelp);
        _lookPanel.Controls.AddRange([_mirrorLabel, _mirror, _turnLabel, _turn, _lookHelp]);
        grid.Controls.Add(Row(_pointer, _lookPanel));
        Span(Divider());
        // 2. the board's picture and sound
        Add("2. Output size (px)", Row(_size, _width, _by, _height));
        Add("    Frame rate", Row(_rate, Help("Frame rate", RateHelp)));
        Add("    Sound", Row(_audio, Help("Sound", SoundHelp), _level));
        Span(Divider());
        // 3. the feed's name, with the main buttons beside it: Start feed / Stop feed, and Create DPF file
        _hostPrefix.Text = DpfFile.HostName() + " (";
        var nameHelp = Help("NDI feed name", NameHelp);
        var dpfHelp = Help("DPF file", DpfHelp);
        // the name and its brackets sit level with the middle of the taller Start button
        _hostPrefix.Margin = new Padding(3, 13, 0, 0);
        _name.Margin = new Padding(3, 10, 3, 0);
        _closeParen.Margin = new Padding(0, 13, 0, 0);
        nameHelp.Margin = new Padding(nameHelp.Margin.Left, 12, nameHelp.Margin.Right, 0);
        dpfHelp.Margin = new Padding(2, 12, 0, 0);
        grid.Controls.Add(new Label { Text = "3. NDI feed name", AutoSize = true, Margin = new Padding(0, 16, 10, 0) });
        grid.Controls.Add(_nameRow = Row(_hostPrefix, _name, _closeParen, nameHelp, _start, _dpf, dpfHelp));
        // the status line sits right under the buttons, where you look after clicking: a problem with the name, what
        // happened, Open folder after saving, Get NDI Tools. One always-visible box: the grid skips hidden controls,
        // which would shift every row below and give the preview's stretch to the wrong row.
        var statusBox = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
        statusBox.Controls.AddRange([_fullName, _status, _open, _getNdi]);
        // an empty line takes no room (inside this box, hiding is safe)
        foreach (var l in new[] { _fullName, _status })
        {
            l.Visible = l.Text.Length > 0;
            l.TextChanged += (sender, _) => { if (sender is Label me) me.Visible = me.Text.Length > 0; };
        }
        Span(statusBox);
        Span(_preview);
        _previewCaption.Anchor = AnchorStyles.None;   // centred under the preview
        Span(_previewCaption);
        Span(_info);
        // the line under the preview only takes room while there's something on it (it's the last row, so hiding it
        // doesn't move the rows above)
        _info.Visible = false;
        _info.TextChanged += (_, _) => _info.Visible = _info.Text.Length > 0;
        // every row above the preview fits its contents; the preview takes the rest (count: intro, 3 source rows, line,
        // 3 size rows, line, name row, status box = 11)
        for (var i = 0; i < 11; i++) grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // preview
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(grid);
        // on a short screen (1366 × 768, or 150 % scaling) the page scrolls rather than squeezing Start feed out of view
        AutoScroll = true;
        // ...but only when it really doesn't fit: everything except the preview, plus a small preview
        _grid = grid;
        grid.Layout += (_, _) => { if (IsHandleCreated && !IsDisposed) BeginInvoke(FitScroll); };

        _refresh.Click += (_, _) =>
        {
            if (_source.SelectedItem is CaptureSource { IsStream: true, IsWebcam: false } cam) EditCamera(cam);
            else { FillSources(announce: true); _ = FindWebcamsAsync(); }
        };
        _size.SelectedIndexChanged += (_, _) => ShowCustom();
        _size.DrawItem += DrawSize;
        _source.DrawItem += DrawSource;
        _source.DropDown += (_, _) => { if (_feed is null && !_busy) _monitorNumbers.Show(); };
        _source.DropDownClosed += (_, _) => _monitorNumbers.Hide();
        _source.SelectedIndexChanged += (_, _) =>
        {
            if (_source.SelectedItem is AddCamera)
            {
                // "Add a camera stream…": go back to the source that was chosen, then ask for the camera
                var back = _lastChosen;
                _source.SelectedIndex = back;
                BeginInvoke(() => EditCamera(null));
                return;
            }
            SkipHeading();
            if (_source.SelectedItem is CaptureSource) _lastChosen = _source.SelectedIndex;
            _refresh.Text = _source.SelectedItem is CaptureSource { IsStream: true, IsWebcam: false } ? "Edit camera…" : "Refresh sources";
            ShowLook();
            _pointer.Enabled = _feed is null && !_busy && _source.SelectedItem is not CaptureSource { IsStream: true };   // a camera has no pointer
            FillAudio();
            ShowRegion();
            // the start-up note ("the source you used last time isn't open…") no longer applies once one is picked
            if (_startupNote is not null && _status.Text == _startupNote && _source.SelectedItem is CaptureSource) ShowStatus("");
        };
        _areaAll.Click += (_, _) =>
        {
            if (_source.SelectedItem is not CaptureSource src || _settings.RegionFor(src) is null) return;   // already all of it
            _settings.UsePart(src, false);
            ShowRegion();
        };
        _areaPart.Click += (_, _) =>
        {
            if (_source.SelectedItem is not CaptureSource src) { ShowStatus("Choose a monitor or window first."); return; }
            if (_settings.RegionFor(src) is not null) return;   // already using the part (Change… picks another)
            // a part saved before is used again straight away; the first time, the picker opens
            if (_settings.SavedRegionFor(src) is not null) { _settings.UsePart(src, true); ShowRegion(); }
            else ChoosePart();
        };
        _areaChange.Click += (_, _) => ChoosePart();
        _turn.SelectedIndexChanged += (_, _) => LookChanged();
        _mirror.CheckedChanged += (_, _) => LookChanged();
        _audio.SelectedIndexChanged += (_, _) =>
        {
            // the level bar only means something when there's sound to send
            _level.Visible = _feed is { Audio.IsSilence: false };
            // while sending: Silence turns the sound off, the sound turns it back on
            if (_feed is { Audio.IsSilence: false } f) f.Muted = (_audio.SelectedItem as AudioChoice)?.IsSilence ?? true;
        };
        _source.ItemHeight = _size.ItemHeight = Font.Height + 6;
        _name.TextChanged += (_, _) => { ShowFullName(); FitNameBox(); };
        _name.FontChanged += (_, _) => FitNameBox();
        _name.DpiChangedAfterParent += (_, _) => FitNameBox();
        _start.Click += async (_, _) =>
        {
            if (_busy || _choosing) return;
            if (_feed is null) { await StartFeedAsync(); return; }
            // something (a board's player or a monitor app) is showing it: make sure
            if (_feed.Receivers > 0 &&
                MessageBox.Show(FindForm(), "Something is receiving this feed, so the board will lose its picture.\n\nStop the feed?",
                                MainForm.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            await StopFeedAsync();
        };
        _dpf.Click += (_, _) => CreateDpf();
        _open.Click += (_, _) => MainForm.OpenFolder(_savedFolder);
        _getNdi.Click += (_, _) => MainForm.OpenLink(NdiFinder.DownloadPage);
        _tick.Tick += (_, _) => UpdateRunning();
        _previewTick.Tick += (_, _) => UpdatePreview();
        _preview.Resize += (_, _) => UpdatePreview();   // a new box size: capture at that size
        // click the preview (or press Enter on it) for the larger view
        _preview.ShowExpandHint = true;
        _preview.TabStop = true;
        _preview.AccessibleRole = AccessibleRole.PushButton;
        _preview.AccessibleName = "Preview: click to see it larger";
        _previewTip.SetToolTip(_preview, "Click to see it larger");
        _preview.Click += (_, _) => OpenBoardView();
        _preview.KeyDown += (_, e) => { if (e.KeyCode is Keys.Enter or Keys.Space) OpenBoardView(); };
        _width.ValueChanged += (_, _) => ShowPreviewCaption();
        _height.ValueChanged += (_, _) => ShowPreviewCaption();
        _width.TextChanged += (_, _) => WarnIfTooBig(_width, "wide");
        _height.TextChanged += (_, _) => WarnIfTooBig(_height, "high");
        _size.SelectedIndexChanged += (_, _) => ShowPreviewCaption();
        Resize += (_, _) => { FitText(); FitNameBox(); };
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        FillSources(announce: false);
        _ = FindWebcamsAsync();   // in the background: asking FFmpeg takes about half a second
        FillAudio();
        ShowCustom();
        ShowFullName();
        FitNameBox();
        _previewTick.Start();
        ShowPreviewCaption();
        FitText();
        if (NdiFinder.Problem() is { } ndi) ShowNdiProblem(ndi);
        else ShowStatus(_startupNote ?? "");   // the guide at the top says what to do
    }

    /// <summary>The name box fits its text, so ")" sits just after the name: at least "Board" wide, at most about
    /// 40 characters (longer names scroll inside the box).</summary>
    private void FitNameBox()
    {
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        int Measure(string t) => TextRenderer.MeasureText(t, _name.Font, Size.Empty, flags).Width;
        var room = _name.Width - _name.ClientSize.Width + LogicalToDeviceUnits(8);   // border plus the caret
        var min = Measure("Board") + room;
        var max = Measure(new string('n', 40)) + room;
        // and never so wide that ")", the help icon and a short name problem can't fit beside it
        if (_name.Parent is { } row && row.Parent is not null)
        {
            var left = PointToClient(row.PointToScreen(_name.Location)).X;
            var after = 0;
            for (var i = row.Controls.GetChildIndex(_name) + 1; i < row.Controls.Count; i++)
            {
                var c = row.Controls[i];
                if (c.Visible) after += c.PreferredSize.Width + c.Margin.Horizontal;
            }
            max = Math.Max(min, Math.Min(max, ClientSize.Width - left - after - LogicalToDeviceUnits(40)));
        }
        var width = Math.Clamp(Measure(_name.Text) + room, min, max);
        if (width == _name.Width) return;
        _name.Width = width;
        // typing may have scrolled the text sideways before the box grew: scroll back, keeping the caret
        var (start, length) = (_name.SelectionStart, _name.SelectionLength);
        _name.Select(0, 0);
        _name.Select(start, length);
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 3, 0, 3) };
        row.Controls.AddRange(controls);
        return row;
    }

    private static void Select<T>(ComboBox box, T value) where T : struct
    {
        for (var i = 0; i < box.Items.Count; i++)
            if (((Choice<T>)box.Items[i]!).Value.Equals(value)) { box.SelectedIndex = i; return; }
        box.SelectedIndex = 0;
    }

    /// <summary>Long lines wrap to the panel's width instead of running off the edge.</summary>
    private TableLayoutPanel? _grid;

    /// <summary>The page scrolls only when the window is too short for all the settings and a small preview (the
    /// preview shrinks first). A fixed minimum used to show a scroll bar even when everything fitted.</summary>
    private void FitScroll()
    {
        if (_grid is not { } grid || IsDisposed) return;
        var heights = grid.GetRowHeights();
        var previewRow = grid.GetPositionFromControl(_preview).Row;   // GetRow is -1 for controls placed in order
        if (previewRow < 0 || previewRow >= heights.Length) return;
        var needed = heights.Sum() - heights[previewRow] + _preview.MinimumSize.Height + _preview.Margin.Vertical
                     + grid.Padding.Vertical + Padding.Vertical;
        if (Math.Abs(AutoScrollMinSize.Height - needed) > 2) AutoScrollMinSize = new Size(0, needed);
    }

    private void FitText()
    {
        var w = Math.Max(200, ClientSize.Width - Padding.Horizontal - 12);
        foreach (var l in new[] { _status, _info }) l.MaximumSize = new Size(w, 0);
        _fullName.MaximumSize = new Size(w, 0);   // a name problem shows under the row
    }

    /// <summary>The size boxes can't go past the limit and would quietly change a bigger number to it, so say so
    /// while it's being typed.</summary>
    private void WarnIfTooBig(NumericUpDown box, string how)
    {
        if (!int.TryParse(box.Text, out var typed) || typed <= box.Maximum) return;
        ShowStatus($"{typed} is too {how}: custom sizes go up to {OutputFormat.MaximumWidth} × {OutputFormat.MaximumHeight} " +
                   $"so it will be {box.Maximum}.");
    }

    /// <summary>A small "?" that shows <paramref name="text"/> when clicked (see <see cref="HelpPopup"/>).</summary>
    private HelpIconButton Help(string topic, string text)
    {
        var b = new HelpIconButton
        {
            Margin = new Padding(6, 4, 4, 0), AccessibleName = "Help: " + topic, AccessibleDescription = text,
            Tag = HelpPopup.ButtonTag,
        };
        b.Click += (_, _) => _help.Toggle(b, text);
        return b;
    }

    /// <summary>The board's size (being sent, or chosen), or null if the custom size isn't valid.</summary>
    private (int W, int H)? BoardSize() => _feed is not null ? (_feed.Format.Width, _feed.Format.Height) : PreviewSize();

    /// <summary>"Preview · 396 × 192 board (not sending yet)": the size the board gets, over its picture.</summary>
    private void ShowPreviewCaption()
    {
        var size = BoardSize();
        _previewCaption.Text = (_feed is null, size) switch
        {
            (true, { } z) => $"Preview · {z.W} × {z.H} board (not sending yet)",
            (true, null) => PreviewCaptionIdle,
            (false, { } z) => $"Live preview (the board gets {z.W} × {z.H})",
            _ => PreviewCaptionLive,
        };
        _preview.Board = size is { } b ? new Size(b.W, b.H) : Size.Empty;
        _preview.Invalidate();
    }

    private void OnDisplayChanged(object? sender, EventArgs e)
    {
        if (IsDisposed || !IsHandleCreated) return;
        BeginInvoke(() => { if (_feed is null && !_busy) FillSources(announce: false); });
    }

    /// <summary>Fills the source list, keeping the current choice (same monitor, or same window and app). If that
    /// source is gone, nothing is selected and the user is told, rather than quietly picking another one.</summary>
    private void FillSources(bool announce)
    {
        var previous = _source.SelectedItem as CaptureSource;
        var sources = CaptureSource.List();
        // grouped: a "Monitors" heading, the monitors, an "App windows" heading, the windows
        var items = new List<object>();
        if (sources.Any(s => s.IsMonitor)) items.Add(new Heading("Monitors"));
        items.AddRange(sources.Where(s => s.IsMonitor));
        if (sources.Any(s => s.IsWindow)) items.Add(new Heading("App windows"));
        items.AddRange(sources.Where(s => s.IsWindow));
        // camera streams (e.g. Hudl cameras), then the way to add one
        // webcams (found by themselves), then the camera streams you added and the way to add one
        // without FFmpeg webcams can't be listed at all: say so, rather than leave a plugged-in webcam missing
        var noFfmpeg = Ffmpeg.Find() is null;
        if (Webcams.Cached.Count > 0 || noFfmpeg) items.Add(new Heading("Webcams"));
        if (noFfmpeg) items.Add(new Heading(Ffmpeg.WebcamsNeedIt, Note: true));
        items.AddRange(Webcams.Cached.Select(CaptureSource.Webcam));
        items.Add(new Heading("Camera streams"));
        items.AddRange(_settings.Cameras.Select(CaptureSource.Camera));
        items.Add(new AddCamera());
        _source.BeginUpdate();
        _source.Items.Clear();
        _source.Items.AddRange(items.ToArray());
        _source.EndUpdate();
        int index;
        if (previous is not null)
        {
            index = items.FindIndex(i => i is CaptureSource s && s.SameAs(previous));
            if (index < 0) { ShowStatus($"\"{previous.Label}\" isn't open any more. Choose a source."); return; }
        }
        else
        {
            // never fall back to another source (that could put the desktop on the board): the saved one, the same
            // app's only window if its title changed (e.g. another Chrome tab), or nothing and a plain message
            var last = _settings.LastSource;
            index = last is null ? -1 : items.FindIndex(i => i is CaptureSource s && (s.MonitorDevice == last || s.Label == last));
            if (index < 0 && _settings.LastSourceApp is { Length: > 0 } app)
            {
                var same = items.Select((item, i) => (item, i)).Where(x => x.item is CaptureSource { IsWindow: true } s && s.App == app).ToList();
                if (same.Count == 1)
                {
                    index = same[0].i;
                    _startupNote = $"Picked {app} again (its title has changed). Check the preview before you start.";
                }
            }
            if (index < 0 && last is not null)
                _startupNote = "The source you used last time isn't open, so nothing is chosen. Choose a monitor or app window.";
        }
        _source.SelectedIndex = index;
        if (announce) ShowStatus($"Found {sources.Count(s => s.IsMonitor)} monitor(s) and {sources.Count(s => s.IsWindow)} app window(s).");
    }

    private void ShowCustom()
    {
        var custom = (_size.SelectedItem as Choice<OutputSize>)?.Value == OutputSize.Custom;
        _width.Visible = _height.Visible = _by.Visible = custom;
    }

    private void ShowFullName()
    {
        if (_feed is not null) return;
        _hostPrefix.Text = DpfFile.HostName() + " (";
        _fullName.Text = FeedName.Problem(_name.Text) ?? "";   // only a problem is shown; the name itself is around the box
    }

    private void ShowNdiProblem(string problem)
    {
        ShowStatus(problem);
        _getNdi.Visible = true;
    }

    private async Task StartFeedAsync()
    {
        if (NdiFinder.Problem() is { } ndi) { ShowNdiProblem(ndi); return; }
        _getNdi.Visible = false;
        if (_source.SelectedItem is not CaptureSource source) { ShowStatus("Choose a monitor or window first."); return; }
        var size = ((Choice<OutputSize>)_size.SelectedItem!).Value;
        var rate = ((Choice<OutputRate>)_rate.SelectedItem!).Value;
        var (format, error) = OutputFormat.Create(size, rate, ((int)_width.Value).ToString(), ((int)_height.Value).ToString());
        if (format is null) { ShowStatus(error!); return; }
        var name = _name.Text.Trim();
        if (FeedName.Problem(name) is { } bad) { ShowStatus(bad); return; }
        if (source.IsWindow && !Win32.IsWindow(source.Window)) { FillSources(announce: false); ShowStatus("That window has closed. Choose another."); return; }
        if (source.IsStream && Ffmpeg.Find() is null) { ShowStatus(Ffmpeg.Missing); return; }

        _busy = true;
        SetEditing(false);
        _start.Enabled = false;
        ShowStatus("Starting…");
        try
        {
            // the same name twice would make the DPF file point at the other feed
            var pc = DpfFile.ThisComputerNames();
            var running = await Task.Run(() => _finder.Find(1500));
            if (running.FirstOrDefault(s => DpfFile.IsFromComputer(s.Name, pc) &&
                                           s.Name.EndsWith($" ({name})", StringComparison.OrdinalIgnoreCase)) is { } clash)
            {
                ShowStatus($"A feed called {clash.Name} is already running on this PC. Choose another feed name, or stop the other feed first.");
                return;
            }

            _settings.OutputSize = size;
            _settings.OutputRate = rate;
            if (size == OutputSize.Custom) { _settings.CustomWidth = format.Width; _settings.CustomHeight = format.Height; }
            _settings.FeedName = name;
            _settings.LastSource = source.MonitorDevice ?? source.Label;
            _settings.LastSourceApp = source.IsWindow ? source.App : null;
            var audio = _audio.SelectedItem as AudioChoice ?? AudioChoice.Silence;
            _settings.AudioSource = audio.Key;
            _settings.ShowPointer = _pointer.Checked;
            _settings.Save();

            NdiFeed feed;
            var options = new FeedOptions(audio, _pointer.Checked, false, _settings.RegionFor(source), _settings.LookFor(source));
            var starting = Task.Run(() => NdiFeed.Start(source, format, name, OnFeedEnded, options));
            _starting = starting;
            try { feed = await starting; }
            catch (Exception ex) { ShowStatus($"Couldn't start the feed: {ex.Message}"); Log.Write($"Couldn't start the feed: {ex.Message}"); return; }
            finally { _starting = null; }
            if (_shutDown) { _ = feed.StopAsync(); return; }   // closed while starting (Shutdown stops it too)
            _feed = feed;
            _dpfName = feed.SourceName;           // the name NDI itself reports; discovery confirms it below
            _dpf.Enabled = _dpfName is not null;
            ShowLiveSound(feed);
            ShowPreviewCaption();
            _open.Visible = false;
            _lastFrames = 0;
            _lastTick = DateTime.UtcNow;
            _slowTicks = 0;
            Win32.SetThreadExecutionState(Win32.ES_CONTINUOUS | Win32.ES_SYSTEM_REQUIRED | Win32.ES_DISPLAY_REQUIRED);
            // show the computer name NDI actually uses (from the sender), in case it differs from the guess
            if (_dpfName is { } sent && sent.EndsWith($" ({name})", StringComparison.Ordinal))
                _hostPrefix.Text = sent[..^(name.Length + 2)] + " (";
            _fullName.Text = "";
            _tick.Start();
            UpdateRunning();
            SendingChanged?.Invoke(name);
            _noReceiverSince = DateTime.UtcNow;
            _lastReceivers = -1;
            _lastNoteKind = null;
            Log.Write($"Feed started: \"{feed.SourceName ?? name}\", {format.Width} x {format.Height} at " +
                      $"{OutputFormat.RateText(format.RateNumerator, format.RateDenominator)} frames a second, from " +
                      $"{(source.IsStream ? "camera " + source.ShortLabel : source.Label)}" +
                      $"{(options.Region is { } part ? $", part {part.X},{part.Y} {part.Width} x {part.Height}" : "")}, sound: {audio.Label}");
            ShowStatus("");   // the title, the red Stop button and the line under the preview say it's sending
            _lookFor = new CancellationTokenSource();
            _ = LookForFeedAsync(feed, _lookFor.Token);
            // it may have ended before _feed was set (window closed during Start), when its end was ignored
            if (!feed.Running) OnFeedEnded(feed);
        }
        catch (Exception ex) { ShowStatus($"Couldn't start the feed: {ex.Message}"); Log.Write($"Couldn't start the feed: {ex.Message}"); }
        finally
        {
            _busy = false;
            _start.Enabled = true;
            if (_feed is null) SetEditing(true);
            else { _start.Text = "Stop feed"; _start.Kind = ButtonKind.Danger; _start.Pulse = true; }
        }
    }

    private void OnFeedEnded(NdiFeed feed)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(async () => { if (_feed == feed) await StopFeedAsync(feed.Error); }); }
        catch (InvalidOperationException) { /* the window is closing */ }
    }

    /// <summary>Waits until NDI discovery on this PC shows the feed. That proves the feed is advertised, not that
    /// other computers can reach it; the receiver count shows real connections.</summary>
    private async Task LookForFeedAsync(NdiFeed feed, CancellationToken token)
    {
        var suffix = $" ({feed.Name})";
        var pc = DpfFile.ThisComputerNames();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var hinted = false;
        while (!token.IsCancellationRequested)
        {
            IReadOnlyList<NdiSource> found;
            try { found = await Task.Run(() => _finder.Find(clock.ElapsedMilliseconds < 3000 ? 2000 : 3000), token); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested || _feed != feed) return;
                ShowStatus($"Couldn't check the network: {ex.Message}");
                return;
            }
            if (token.IsCancellationRequested || _feed != feed) return;
            var match = feed.SourceName is { } exact
                ? found.FirstOrDefault(s => s.Name == exact)
                : found.FirstOrDefault(s => s.Name.EndsWith(suffix, StringComparison.Ordinal) && DpfFile.IsFromComputer(s.Name, pc));
            if (match is not null)
            {
                _dpfName = match.Name;
                _dpfAddress = DpfFile.AddressProblem(match.Url) is null ? match.Url!.Trim() : null;
                _dpf.Enabled = true;
                ShowStatus("");
                return;
            }
            if (!hinted && clock.Elapsed.TotalSeconds >= NotSeenHintSeconds)
            {
                hinted = true;
                ShowStatus("NDI can't see the feed yet: check that Windows Firewall allows Board Feed. Still checking…");
            }
        }
    }

    private async Task StopFeedAsync(string? why = null)
    {
        if (_feed is not { } feed) return;
        _busy = true;
        _lookFor?.Cancel();
        _lookFor?.Dispose();
        _lookFor = null;
        _tick.Stop();
        _start.Enabled = _dpf.Enabled = false;
        ShowStatus("Stopping…");
        Log.Write($"Feed stopped: \"{feed.SourceName ?? feed.Name}\" after {feed.FramesSent} frames" + (why is null ? "" : $". {why}"));
        await feed.StopAsync();   // the same clean-up task closing the window waits for; up to 5 s if the app is frozen
        _feed = null;
        _dpfName = null;
        _dpfAddress = null;
        _busy = false;
        Win32.SetThreadExecutionState(Win32.ES_CONTINUOUS);   // the PC may sleep again
        SetEditing(true);
        _start.Enabled = true;
        _info.Text = "";
        _preview.Picture = null;
        ShowFullName();
        _audio.Items.Clear();
        FillAudio();
        SendingChanged?.Invoke(null);
        ShowPreviewCaption();   // the preview carries on within half a second
        if (why is not null) FillSources(announce: false);   // the window or monitor may be gone
        ShowStatus(NdiFeed.AnyAbandoned
            ? "The captured app isn't responding, so the feed will disappear when it responds or when you close Board Feed."
            : why ?? "");   // a plain Stop needs no message; a reason (window closed…) is still shown
    }

    /// <summary>Stops the feed when the window closes and waits for its clean-up, the same task Stop uses, so a Stop
    /// that's still running is waited for too (at most about 6 s).</summary>
    public void Shutdown()
    {
        _shutDown = true;
        // a feed still starting: wait for it (Start doesn't need this thread), then stop it like any other
        if (_starting is { } starting)
        {
            try { if (starting.Wait(TimeSpan.FromSeconds(5))) starting.Result.StopAsync().Wait(TimeSpan.FromSeconds(6)); }
            catch (Exception) { /* it didn't start */ }
        }
        _lookFor?.Cancel();
        _tick.Stop();
        StopPreview();
        var feed = _feed;
        _feed = null;
        feed?.StopAsync().Wait(TimeSpan.FromSeconds(6));
        Win32.SetThreadExecutionState(Win32.ES_CONTINUOUS);
    }

    private void SetEditing(bool on)
    {
        _source.Enabled = _refresh.Enabled = _size.Enabled = _width.Enabled = _height.Enabled = _rate.Enabled = _name.Enabled = on;
        _areaAll.Enabled = _areaPart.Enabled = _areaChange.Enabled = on;
        _pointer.Enabled = on && _source.SelectedItem is not CaptureSource { IsStream: true };
        _turn.Enabled = _mirror.Enabled = on;
        // while a feed with sound runs, Sound stays usable to switch between the sound and Silence (off)
        _audio.Enabled = on || _feed is { Audio.IsSilence: false };
        if (on) { _level.Value = 0; _level.Visible = false; }
        _start.Text = on ? "Start feed" : "Stop feed";
        _start.Kind = on ? ButtonKind.Accent : ButtonKind.Danger;
        _start.Pulse = !on;   // a pulsing "live" dot while sending
    }

    private void UpdateRunning()
    {
        if (_feed is not { } feed) return;
        var f = feed.Format;
        var target = (double)f.RateNumerator / f.RateDenominator;
        var now = DateTime.UtcNow;
        var frames = feed.FramesSent;
        var seconds = (now - _lastTick).TotalSeconds;
        var actual = seconds > 0 && _lastFrames > 0 ? (frames - _lastFrames) / seconds : target;
        _lastFrames = frames;
        _lastTick = now;
        _slowTicks = actual < target * 0.9 ? _slowTicks + 1 : 0;

        var receivers = feed.Receivers;
        if (receivers != _lastReceivers)
        {
            if (_lastReceivers >= 0 || receivers > 0) Log.Write($"Receivers connected: {receivers}");
            if (receivers == 0) _noReceiverSince = now;
            _lastReceivers = receivers;
        }
        _level.Value = Math.Clamp((int)Math.Round(feed.AudioLevel * 100), 0, 100);
        // one short line: size · rate (the real one only when it's low) · sound off · who's receiving
        var line = $"{f.Width} × {f.Height} · {OutputFormat.RateText(f.RateNumerator, f.RateDenominator)} fps" +
                   (_slowTicks >= 4 ? $" (now {actual:0.0})" : "") +
                   (!feed.Audio.IsSilence && feed.Muted ? " · sound off" : "") +
                   (receivers == 0 ? " · not received yet" : $" · {receivers} receiving") + ".";
        var stale = feed.SecondsSinceGoodFrame;
        var note = feed.LastResult switch
        {
            CaptureResult.Minimized => " Window minimized: sending its last picture.",
            CaptureResult.NotResponding => $" Window not responding: sending its last picture ({stale:0} s).",
            CaptureResult.Failed => $" Can't capture (is the PC locked?): sending the last picture ({stale:0} s).",
            CaptureResult.StreamWaiting => $" {feed.StreamProblem ?? "Waiting for the camera…"} ({stale:0} s)",
            _ => _slowTicks >= 4 ? " This PC can't keep up; a smaller source may help." : "",
        };
        // nothing has connected for a while: the usual causes, in the order to check them
        if (receivers == 0 && (now - _noReceiverSince).TotalSeconds >= NoReceiverHintSeconds)
            note += " Nothing connected for a minute: check the DPF file's name and Windows Firewall.";
        var kind = feed.AudioLost ? "sound lost" : feed.RegionLost ? "part lost" : feed.LastResult != CaptureResult.Ok ? feed.LastResult.ToString() :
                   _slowTicks >= 4 ? "slow" : null;
        if (kind != _lastNoteKind)
        {
            if (kind is not null)
                Log.Write($"Note: {kind}" + (kind == "slow" ? $" ({actual:0.0} frames a second)" :
                                             feed.LastResult == CaptureResult.StreamWaiting ? $" ({feed.StreamProblem})" : ""));
            else Log.Write("Back to normal");
            _lastNoteKind = kind;
        }
        if (feed.RegionLost) note = " The chosen part isn't in the window: sending its last picture.";
        else if (feed.RegionClipped) note += " Only some of the chosen part is in the window.";
        if (feed.LastResult == CaptureResult.Ok && _source.SelectedItem is CaptureSource { IsMonitor: true } s &&
            Screen.FromControl(this).DeviceName == s.MonitorDevice && FindForm()?.WindowState != FormWindowState.Minimized)
            note += " Tip: minimize this window so it isn't in the picture.";
        if (feed.AudioLost) note += " Sound source disconnected: no sound now.";
        _info.Text = line + note;
        _info.ForeColor = note.Length > 0 && feed.LastResult != CaptureResult.Ok || _slowTicks >= 4 ? Color.Firebrick : SystemColors.ControlText;
    }

    private void CreateDpf()
    {
        if (_dpfName is not { } name) return;
        var byAddress = false;
        if (_dpfAddress is { } address)
        {
            // most players find the feed by its name; a few connect more reliably straight to its address
            var byName = new TaskDialogButton("By name (recommended)") { Tag = false };
            var byAddr = new TaskDialogButton($"By address ({address})") { Tag = true };
            var pick = TaskDialog.ShowDialog(FindForm()!, new TaskDialogPage
            {
                Caption = MainForm.AppName,
                Heading = "How should the board's player find this feed?",
                Text = $"By name: the player looks for \"{name}\". Keeps working if this PC's IP address changes.\n\n" +
                       $"By address: the player connects straight to {address}. Try it if the player won't play the feed " +
                       "by name. It stops working if this PC's IP address changes, or if another NDI program starts " +
                       "before Board Feed and takes that port; then make the file again.",
                Buttons = { byName, byAddr, TaskDialogButton.Cancel },
                DefaultButton = byName,
            });
            if (pick == TaskDialogButton.Cancel || pick.Tag is not bool chosen) return;
            byAddress = chosen;
        }
        var target = MainForm.ChooseDpfFile(this, _settings, byAddress ? DpfFile.AddressFileName(name) : DpfFile.FileName(name));
        if (target is null) return;
        var folder = Path.GetDirectoryName(target)!;
        try
        {
            File.WriteAllBytes(target, byAddress ? DpfFile.AddressBytes(_dpfAddress!) : DpfFile.Bytes(name));
            Log.Write($"DPF file saved ({(byAddress ? "by address " + _dpfAddress : "by name")}): {target}");
            _savedFolder = folder;
            _open.Visible = true;
            ShowStatus($"Saved 1 file to {folder}: {Path.GetFileName(target)}");
        }
        catch (Exception ex) { ShowStatus($"Couldn't save the DPF file: {ex.Message}"); }
    }

    /// <summary>While a feed with sound runs, the Sound list offers just that sound and Silence: picking Silence turns
    /// the sound off without stopping the feed (receivers keep the same sound stream), and picking the sound turns it
    /// back on. A feed started with Silence has no sound to turn on, so the list stays locked.</summary>
    private void ShowLiveSound(NdiFeed feed)
    {
        if (feed.Audio.IsSilence) { _audio.Enabled = false; return; }
        _level.Visible = true;
        _audio.BeginUpdate();
        _audio.Items.Clear();
        _audio.Items.Add(new AudioChoice(AudioChoice.SilenceKey, "Silence (sound off)"));
        _audio.Items.Add(feed.Audio);
        _audio.SelectedIndex = feed.Muted ? 0 : 1;
        _audio.EndUpdate();
        _audio.Enabled = true;
    }

    /// <summary>Fills the sound list, keeping the current or saved choice. "Only this app's sound" is offered when an
    /// app window is the source (and Windows is new enough).</summary>
    private void FillAudio()
    {
        if (_feed is not null) return;
        var keep = (_audio.SelectedItem as AudioChoice)?.Key ?? _settings.AudioSource ?? AudioChoice.SilenceKey;
        var choices = AudioChoice.List().ToList();
        if (_source.SelectedItem is CaptureSource { IsWindow: true } && AudioChoice.AppOnlySupported) choices.Insert(1, AudioChoice.AppOnly);
        _audio.BeginUpdate();
        _audio.Items.Clear();
        foreach (var c in choices) _audio.Items.Add(c);
        _audio.EndUpdate();
        var index = choices.FindIndex(c => c.Key == keep);
        _audio.SelectedIndex = index >= 0 ? index : 0;   // a device that's gone, or app sound for a monitor: silence
    }

    /// <summary>Updates the preview twice a second, on a worker thread so a slow app never freezes the window.
    /// Normally the source is shrunk straight to the preview box (as sharp as the screen can show it), before and while
    /// sending. With "Show board pixels", or when Board view is open, it's also captured at the board's own size
    /// (while sending, those pixels come from the feed). Nothing here is sent. Skipped while minimized.</summary>
    private void UpdatePreview()
    {
        if (_busy || !Visible || FindForm()?.WindowState == FormWindowState.Minimized) return;
        if (_previewTask is { IsCompleted: false }) return;
        if (_source.SelectedItem is not CaptureSource source || BoardSize() is not { } board)
        {
            StopPreview();
            _preview.Picture = null;
            return;
        }
        var region = _settings.RegionFor(source);
        // the small preview always shows the screen picture; the board's own pixels are only needed by Board view
        var wantScreen = true;
        ScreenCapture? screen = null;
        try
        {
            if (wantScreen && BoxSize(board) is { } box) screen = _screenCap.For(source, box, region);
            else _screenCap.Stop(null);
        }
        catch (Exception) { return; }
        if (screen is null) return;
        screen.ShowPointer = _pointer.Checked;
        screen.Look = _settings.LookFor(source);
        _previewTask = Task.Run(() => PreviewCapture.Grab(screen))
            .ContinueWith(t =>
            {
                var shot = t.IsCompletedSuccessfully ? t.Result : null;
                try
                {
                    if (IsDisposed || !IsHandleCreated) { shot?.Dispose(); return; }
                    BeginInvoke(() =>
                    {
                        if (screen != _screenCap.Current) { shot?.Dispose(); return; }   // a late picture of an old source
                        _preview.Picture = shot;   // null when the source has gone: an empty box, not its last picture
                        ShowCameraState(source.IsStream ? screen.StreamProblem : null);
                    });
                }
                catch (InvalidOperationException) { shot?.Dispose(); }   // the window is closing
            }, TaskScheduler.Default);
    }

    /// <summary>The largest size in the board's shape that fits the preview box (what the screen is shrunk to).</summary>
    private (int W, int H)? BoxSize((int W, int H) board)
    {
        var area = _preview.ClientSize;
        if (area.Width < 4 || area.Height < 4) return null;
        var fit = OutputFormat.Fit(board.W, board.H, Math.Min(area.Width, 1920), Math.Min(area.Height, 1080));
        return fit.Width >= 2 && fit.Height >= 2 ? (fit.Width, fit.Height) : null;
    }

    /// <summary>Stops the preview captures; one still running is freed when it finishes.</summary>
    private void StopPreview()
    {
        _screenCap.Stop(_previewTask);
    }

    /// <summary>One preview capture, made again when the source, size or chosen part changes.</summary>
    private sealed class PreviewCapture
    {
        private ScreenCapture? _capture;
        private (CaptureSource Source, int W, int H, Rectangle? Region)? _key;

        /// <summary>The capture in use now (a picture from any other one is late and dropped).</summary>
        public ScreenCapture? Current => _capture;

        /// <summary>The capture for these settings. Only called when no capture is running, so the old one can go.</summary>
        public ScreenCapture For(CaptureSource source, (int W, int H) size, Rectangle? region)
        {
            if (_capture is not null && _key is { } k && k.Source.SameAs(source) && k.W == size.W && k.H == size.H && k.Region == region)
                return _capture;
            _capture?.Dispose();
            _capture = null;
            _capture = new ScreenCapture(source, size.W, size.H) { Region = region };
            _key = (source, size.W, size.H, region);
            return _capture;
        }

        public void Stop(Task? running)
        {
            var capture = _capture;
            _capture = null;
            _key = null;
            if (capture is null) return;
            if (running is { IsCompleted: false }) running.ContinueWith(_ => capture.Dispose(), TaskScheduler.Default);
            else capture.Dispose();
        }

        public static Bitmap? Grab(ScreenCapture? capture) =>
            capture is null || capture.Capture() == CaptureResult.Gone ? null : capture.Snapshot();
    }

    /// <summary>The size the preview uses: the preset, or the custom width and height if they're valid.</summary>
    /// <remarks>Reads the boxes' Text, never their Value: reading a NumericUpDown's Value while someone is typing in
    /// it commits the half-typed number (the timer read "1" of "1152" as 16, the typing went on to "16152", and that
    /// was cut to 1920). While a number is half typed, the last valid size is used.</remarks>
    private (int W, int H)? PreviewSize()
    {
        if (_size.SelectedItem is not Choice<OutputSize> choice) return null;
        var (format, _) = OutputFormat.Create(choice.Value, OutputRate.Fps30, _width.Text.Trim(), _height.Text.Trim());
        if (format is null) return choice.Value == OutputSize.Custom ? _lastCustomSize : null;
        if (choice.Value == OutputSize.Custom) _lastCustomSize = (format.Width, format.Height);
        return (format.Width, format.Height);
    }
    private (int W, int H)? _lastCustomSize;

    /// <summary>Shows the Area choice for the selected source: All of it, or Part of it (with its size, and Change…).</summary>
    private void ShowRegion()
    {
        var source = _source.SelectedItem as CaptureSource;
        var saved = source is null ? null : _settings.SavedRegionFor(source);
        var inUse = source is not null && _settings.RegionFor(source) is not null;
        _areaPart.Text = saved is { } r ? $"Part of it ({r.Width} × {r.Height})" : "Part of it";
        _areaAll.Kind = inUse ? ButtonKind.Secondary : ButtonKind.Primary;
        _areaPart.Kind = inUse ? ButtonKind.Primary : ButtonKind.Secondary;
        _areaAll.AccessibleName = "All of it" + (inUse ? "" : " (selected)");
        _areaPart.AccessibleName = _areaPart.Text + (inUse ? " (selected)" : "");
        _areaChange.Visible = inUse;
    }

    /// <summary>Opens the picker on a still picture of the source and remembers the chosen part for that source.</summary>
    private async void ChoosePart()
    {
        if (_source.SelectedItem is not CaptureSource source) { ShowStatus("Choose a monitor or window first."); return; }
        if (PreviewSize() is not { } size) { ShowStatus("Set a valid output size first, so the part can be the board's shape."); return; }
        // the still picture is taken off the window's thread, so an app that has just frozen can't freeze Board Feed
        // nothing else can change (or start) until the picture is taken, so the feed can't start with the old part
        _choosing = true;
        _areaAll.Enabled = _areaPart.Enabled = _areaChange.Enabled = _start.Enabled = _source.Enabled = _refresh.Enabled = false;
        ShowStatus("Taking a picture of the source…");
        var look = _settings.LookFor(source);
        var grab = Task.Run(() => ScreenCapture.Grab(source, look));
        var finished = await Task.WhenAny(grab, Task.Delay(TimeSpan.FromSeconds(4))) == grab;
        _choosing = false;
        _areaAll.Enabled = _areaPart.Enabled = _areaChange.Enabled = _source.Enabled = _refresh.Enabled = _feed is null;
        _start.Enabled = !_busy;
        if (IsDisposed || _shutDown) { if (finished && grab.IsCompletedSuccessfully) grab.Result?.Dispose(); return; }
        if (!finished)
        {
            _ = grab.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result?.Dispose(); }, TaskScheduler.Default);
            ShowStatus("That app isn't responding, so no picture could be taken. Try again when it responds.");
            ShowRegion();   // back to what was chosen before
            return;
        }
        using var picture = grab.IsCompletedSuccessfully ? grab.Result : null;
        if (picture is null)
        {
            ShowStatus("Couldn't take a picture of that source. If it's a window, make sure it's open (not minimized) and responding.");
            ShowRegion();
            return;
        }
        ShowStatus("");
        using var picker = new RegionPicker(picture, _settings.SavedRegionFor(source), new Size(size.W, size.H), source.ShortLabel);
        if (picker.ShowDialog(FindForm()) != DialogResult.OK) { ShowRegion(); return; }   // Cancel: as it was
        if (picker.ChosenPart is { } part) _settings.SetRegion(source, part);
        else _settings.UsePart(source, false);                                            // "Use all of it"
        ShowRegion();
    }

    /// <summary>Opens (or brings back) the larger view: the same picture, as big as you like.</summary>
    private void OpenBoardView()
    {
        if (_boardViewForm is { IsDisposed: false } open) { open.Activate(); return; }
        _boardViewForm = new BoardViewForm(
            () => _source.SelectedItem is CaptureSource src && BoardSize() is { } z
                ? new BoardViewSource(src, _settings.RegionFor(src), new Size(z.W, z.H), _pointer.Checked, _settings.LookFor(src)) : null);
        _boardViewForm.FormClosed += (_, _) => _boardViewForm = null;
        _boardViewForm.Show(FindForm());
    }

    private void ShowStatus(string text) => _status.Text = text;

    /// <summary>A heading in the Source list ("MONITORS"), or with Note a grey explanation line under one. Neither can
    /// be chosen.</summary>
    private sealed record Heading(string Text, bool Note = false)
    {
        public override string ToString() => Text;
    }

    /// <summary>Shows Mouse pointer, or for a webcam its turn and mirror (as saved for that webcam).</summary>
    private void ShowLook()
    {
        var webcam = _source.SelectedItem as CaptureSource is { IsWebcam: true } s ? s : null;
        _pointerLabel.Text = webcam is null ? "    Mouse pointer" : "    Webcam picture";
        _pointer.Visible = webcam is null;
        _lookPanel.Visible = webcam is not null;
        if (webcam is null) return;
        var look = _settings.LookFor(webcam);
        _showingLook = true;
        try
        {
            _turn.SelectedIndex = Math.Max(0, Array.FindIndex(Turns, t => t.Turn == look.Turn));
            _mirror.Checked = look.Mirror;
        }
        finally { _showingLook = false; }
    }

    /// <summary>The user changed Turn or Mirror: save it for this webcam; the preview shows it within half a second.</summary>
    private void LookChanged()
    {
        if (_showingLook || _feed is not null || _source.SelectedItem is not CaptureSource { IsWebcam: true } webcam) return;
        var look = new PictureLook(Turns[Math.Max(0, _turn.SelectedIndex)].Turn, _mirror.Checked);
        var hadPart = _settings.SavedRegionFor(webcam) is not null;
        _settings.SetLook(webcam, look);
        ShowRegion();
        if (hadPart) ShowStatus("The part chosen for this webcam was forgotten, because the picture is turned or mirrored now. Choose it again if you need it.");
    }

    /// <summary>Asks FFmpeg which webcams there are (off the window's thread) and refills the list if that changed,
    /// keeping the choice (or picking the saved webcam at start-up). Not while sending, starting or the list is open.</summary>
    private async Task FindWebcamsAsync()
    {
        var before = Webcams.Cached;
        IReadOnlyList<Webcams.Device> found;
        try { found = await Task.Run(Webcams.Find); }
        catch (Exception) { return; }
        if (IsDisposed || found.SequenceEqual(before)) return;
        if (_feed is not null || _busy || _choosing || _source.DroppedDown) return;
        var startupPick = _source.SelectedItem is null && _settings.LastSource?.StartsWith("Webcam: ") == true;
        FillSources(announce: false);
        if (startupPick && _source.SelectedItem is CaptureSource && _status.Text == _startupNote) ShowStatus("");
    }

    /// <summary>The last item in the Source list: opens the "Add a camera stream" window.</summary>
    private sealed record AddCamera
    {
        public override string ToString() => "Add a camera stream…";
    }
    private int _lastChosen = -1;   // the last real source chosen, to go back to after "Add a camera stream…"
    private bool _captionIsCamera;

    /// <summary>Before sending, the caption under the preview says why a camera has no picture (connecting, can't
    /// reach it…), and goes back to normal once pictures arrive.</summary>
    private void ShowCameraState(string? problem)
    {
        if (_feed is not null) return;
        if (problem is not null) { _previewCaption.Text = problem; _captionIsCamera = true; }
        else if (_captionIsCamera) { _captionIsCamera = false; ShowPreviewCaption(); }
    }

    /// <summary>Adds a camera stream (<paramref name="editing"/> null) or changes or removes one, then chooses it.</summary>
    private void EditCamera(CaptureSource? editing)
    {
        if (_feed is not null || _busy) return;
        var saved = editing is null ? null : _settings.Cameras.FirstOrDefault(c => CaptureSource.Camera(c).Label == editing.Label);
        var others = _settings.Cameras.Where(c => c != saved).Select(c => c.Name).ToList();
        using var dialog = new CameraDialog(saved, others);
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
        if (dialog.Removed && saved is not null)
        {
            _settings.Cameras.Remove(saved);
            _settings.Save();
            _source.SelectedIndex = -1;
            FillSources(announce: false);
            ShowStatus($"Removed {saved.Name}. Choose a source.");
            return;
        }
        if (dialog.Camera is not { } camera) return;
        var at = saved is null ? -1 : _settings.Cameras.IndexOf(saved);
        if (at >= 0) _settings.Cameras[at] = camera; else _settings.Cameras.Add(camera);
        _settings.Save();
        _source.SelectedIndex = -1;
        FillSources(announce: false);
        var label = CaptureSource.Camera(camera).Label;
        for (var i = 0; i < _source.Items.Count; i++)
            if (_source.Items[i] is CaptureSource s && s.Label == label) { _source.SelectedIndex = i; break; }
        ShowStatus(Ffmpeg.Find() is null ? Ffmpeg.Missing : $"Added {camera.Name}. The preview shows its picture once it connects (a few seconds).");
    }

    /// <summary>Headings can't be chosen: moving onto one goes on to the next source (or back, at the end).</summary>
    private int _lastSourceIndex = -1;
    private void SkipHeading()
    {
        var i = _source.SelectedIndex;
        if (i >= 0 && _source.Items[i] is Heading)
        {
            // past any run of headings and notes (e.g. WEBCAMS and its "need ffmpeg.exe" line), in the direction of
            // travel; if there's nothing that way, the nearest the other way
            var down = i >= _lastSourceIndex;
            int Find(int step)
            {
                for (var j = i + step; j >= 0 && j < _source.Items.Count; j += step)
                    if (_source.Items[j] is CaptureSource or AddCamera) return j;
                return -1;
            }
            var next = Find(down ? 1 : -1);
            if (next < 0) next = Find(down ? -1 : 1);
            if (next >= 0) { _source.SelectedIndex = next; return; }
        }
        _lastSourceIndex = i;
    }

    private Color TextColor(DrawItemEventArgs e, ComboBox box) =>
        !box.Enabled ? Theme.Muted : (e.State & DrawItemState.Selected) != 0 ? SystemColors.HighlightText : SystemColors.ControlText;

    private void DrawSource(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) { e.DrawBackground(); return; }
        var item = _source.Items[e.Index];
        var editArea = (e.State & DrawItemState.ComboBoxEdit) != 0;
        var r = e.Bounds;
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        if (item is Heading { Note: true } note)
        {
            using var back = new SolidBrush(SystemColors.Window);
            e.Graphics.FillRectangle(back, r);
            using var italic = new Font(e.Font ?? Font, FontStyle.Italic);
            TextRenderer.DrawText(e.Graphics, note.Text, italic, new Rectangle(r.X + 18, r.Y, r.Width - 18, r.Height), Theme.Muted, flags);
            return;
        }
        if (item is Heading h)
        {
            using var back = new SolidBrush(SystemColors.Window);
            e.Graphics.FillRectangle(back, r);
            using var bold = new Font(e.Font ?? Font, FontStyle.Bold);
            TextRenderer.DrawText(e.Graphics, h.Text.ToUpperInvariant(), bold, new Rectangle(r.X + 4, r.Y, r.Width - 4, r.Height), Theme.Muted, flags);
            return;
        }
        e.DrawBackground();
        if (item is AddCamera add)
        {
            var color = (e.State & DrawItemState.Selected) != 0 ? SystemColors.HighlightText : Theme.Navy;
            TextRenderer.DrawText(e.Graphics, "+  " + add, e.Font ?? Font, new Rectangle(r.X + 18, r.Y, r.Width - 18, r.Height), color, flags);
            e.DrawFocusRectangle();
            return;
        }
        if (item is not CaptureSource s) return;
        // in the closed box show the kind too; in the open list the heading says it
        var text = editArea ? s.Label : s.ShortLabel;
        var indent = editArea ? 2 : 18;
        TextRenderer.DrawText(e.Graphics, text, e.Font ?? Font, new Rectangle(r.X + indent, r.Y, r.Width - indent, r.Height), TextColor(e, _source), flags);
        e.DrawFocusRectangle();
    }

    /// <summary>Sizes in lined-up columns: "1080p — 1920 × 1080", with the p's, dashes and ×'s under each other.</summary>
    private void DrawSize(object? sender, DrawItemEventArgs e)
    {
        e.DrawBackground();
        if (e.Index < 0) return;
        var value = ((Choice<OutputSize>)_size.Items[e.Index]!).Value;
        var g = e.Graphics;
        var font = e.Font ?? Font;
        var color = TextColor(e, _size);
        var r = e.Bounds;
        const TextFormatFlags v = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        if (value == OutputSize.Custom)
        {
            TextRenderer.DrawText(g, "Custom size", font, new Rectangle(r.X + 6, r.Y, r.Width - 6, r.Height), color, v);
            e.DrawFocusRectangle();
            return;
        }
        int W(string t) => TextRenderer.MeasureText(g, t, font, Size.Empty, v).Width;
        var (w, h) = OutputFormat.PresetSize(value);
        var gap = W(" ");
        var c1 = W("1080p"); var c2 = W("—"); var c3 = W("1920"); var c4 = W("×");
        var x = r.X + 6;
        void Cell(string t, int width, TextFormatFlags align)
        {
            TextRenderer.DrawText(g, t, font, new Rectangle(x, r.Y, width, r.Height), color, v | align);
            x += width + gap;
        }
        Cell($"{h}p", c1, TextFormatFlags.Right);
        Cell("—", c2, TextFormatFlags.HorizontalCenter);
        Cell($"{w}", c3, TextFormatFlags.Right);
        Cell("×", c4, TextFormatFlags.HorizontalCenter);
        Cell($"{h}", c3, TextFormatFlags.Left);
        e.DrawFocusRectangle();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            _previewTick.Dispose();
            _help.Dispose();
            _monitorNumbers.Dispose();
            StopPreview();
            Shutdown();
            _tick.Dispose();
            _boardViewForm?.Close();
            _previewTip.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed record Choice<T>(T Value, string Label) where T : struct
    {
        public override string ToString() => Label;
    }
}
