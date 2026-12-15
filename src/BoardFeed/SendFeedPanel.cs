using Microsoft.Win32;

namespace BoardFeed;

/// <summary>
/// "Send a feed": choose a monitor or window → set the output size → Start feed → Create DPF file.
/// The DPF file uses the feed's name exactly as NDI® sends it, written by <see cref="DpfFile"/>.
/// </summary>
public sealed partial class SendFeedPanel : UserControl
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
    private bool _choosing;              // "Select area" is taking its picture
    private bool _shutDown;              // the window is closing: a feed still starting is stopped, not shown
    private Task<NdiFeed>? _starting;    // a feed being started (closing waits for it, then stops it)
    private OutputMeter _meter = new();
    private DateTime _noReceiverSince;   // when the receiver count last dropped to 0 (for the "nothing connected" hint)
    private int _lastReceivers = -1;     // for the log: only changes are written
    private string? _lastNoteKind;       // for the log: the kind of note last shown (minimized, camera, slow…)
    private const int NoReceiverHintSeconds = 60;
    private string? _startupNote;      // said once at start-up, e.g. that the saved source isn't open

    private readonly List<CaptureSource> _sources = [];
    private CaptureSource? _selected;
    private bool _restoreWebcam;
    private bool _previewReady;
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
    private readonly ComboBox _turn = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, Margin = new Padding(0, 5, 4, 0) };
    private readonly Label _mirrorLabel = new() { Text = "Mirror", AutoSize = true, Margin = new Padding(0, 9, 8, 0) };
    private readonly Label _turnLabel = new() { Text = "Rotation", AutoSize = true, Margin = new Padding(18, 9, 8, 0) };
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
    private readonly HelpPopup _help = new();
    private readonly MonitorNumbers _monitorNumbers = new();   // shown on each screen while the Source list is open

    private const string SourceHelp = "Choose a monitor, window or webcam above. For Hudl Focus or another network camera, choose Camera / Hudl and paste its stream address. Refresh finds new windows and devices.\n\nSelect area crops to your board’s shape. Always check the preview before starting.";
    private const string RateHelp = "Not sure? Leave 30. Scores and graphics look the same either way.\n\nIf smooth motion (scrolling, video) jumps about every 30 seconds, use 29.97.\n60 and 59.94 are smoother but use more of this PC and the network.";
    private const string SoundHelp = "Sound to send with the picture. Silence (the default) sends none.\n\nWhile a feed with sound is running, switch this to Silence to turn the sound off, and back to turn it on again, without stopping the feed.";
    private const string NameHelp = "The name the board's player looks for. Keep it the same after you've made the DPF file.";
    private const string DpfHelp = "The DPF file (Dynamic Playlist File) tells a Daktronics board's player which feed to show.\n\nCopy it to the player once; it stays right as long as the feed name and this PC's name don't change.";
    private readonly Label _info = new() { AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
    private readonly Label _status = new() { AutoSize = true, UseMnemonic = false, Margin = new Padding(0, 8, 0, 0) };
    private readonly ThemedButton _getNdi = new("Get NDI Tools from ndi.video", ButtonKind.Secondary) { Visible = false, Margin = new Padding(0, 4, 0, 0) };
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 500 };
    // Region of Interest: which part of the source is sent
    // Area: all of the source, or the saved part of it (two clear choices; Adjust area… only when the part is in use)
    // a two-button switch like the page switch at the top: the chosen one is navy
    private readonly ThemedButton _areaAll = new("Entire source", ButtonKind.Primary) { Padding = new Padding(6,3,6,3), Margin = new Padding(0, 2, 0, 2), AccessibleRole = AccessibleRole.RadioButton };
    private readonly ThemedButton _areaPart = new("Select area", ButtonKind.Secondary) { Padding = new Padding(6,3,6,3), Margin = new Padding(6, 2, 10, 2), AccessibleRole = AccessibleRole.RadioButton };
    private readonly ThemedButton _areaChange = new("Adjust…", ButtonKind.Subtle) { Visible = false, Margin = new Padding(0, 2, 0, 2) };
    // the preview before sending: the chosen source at the chosen size, twice a second, nothing sent
    private readonly Label _previewCaption = new() { AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, 4, 0, 2) };
    private readonly System.Windows.Forms.Timer _previewTick = new() { Interval = 500 };
    private readonly PreviewCapture _screenCap = new();   // at the preview box's size
    private readonly PreviewJobs _jobs = new();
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
        BuildOperatorView(grid);
        Controls.Add(grid);
        // on a short screen (1366 × 768, or 150 % scaling) the page scrolls rather than squeezing Start feed out of view
        AutoScroll = true;
        // ...but only when it really doesn't fit: everything except the preview, plus a small preview
        _grid = grid;
        grid.Layout += (_, _) => { if (IsHandleCreated && !IsDisposed) BeginInvoke(FitScroll); };

        _refresh.Click += (_, _) =>
        {
            FillSources(announce: true);
            _ = FindWebcamsAsync();
        };
        _size.SelectedIndexChanged += (_, _) => ShowCustom();
        _size.DrawItem += DrawSize;
        VisibleChanged += (_,_) => { if (!Visible) StopPreview(); };
        _areaAll.Click += (_, _) =>
        {
            if (_selected is not CaptureSource src || _settings.RegionFor(src) is null) return;   // already all of it
            _settings.UsePart(src, false);
            ShowRegion();
        };
        _areaPart.Click += (_, _) =>
        {
            if (_selected is not CaptureSource src) { ShowStatus("Choose a source first."); return; }
            if (_settings.RegionFor(src) is not null) return;   // already using the part (Adjust area… picks another)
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
        _size.ItemHeight = Font.Height + 6;
        _name.TextChanged += (_, _) => { ShowFullName(); FitNameBox(); };
        _name.FontChanged += (_, _) => FitNameBox();
        _name.DpiChangedAfterParent += (_, _) => FitNameBox();
        _start.Click += async (_, _) =>
        {
            if (_busy || _choosing) return;
            if (_feed is null) { await StartFeedAsync(); return; }
            // something (a board's player or a monitor app) is showing it: make sure
            if (_feed.Receivers > 0 &&
                MessageBox.Show(FindForm(), "This feed has active connections. Stopping it will interrupt the picture for those receivers.\n\nStop the feed?",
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
        UpdateLayoutState();
        ShowPreviewCaption();
        FitText();
        if (NdiFinder.Problem() is { } ndi) ShowNdiProblem(ndi);
        else ShowStatus(_startupNote ?? "");   // the guide at the top says what to do
    }

    /// <summary>The name box fits its text, so ")" sits just after the name: at least "Board" wide, at most about
    /// 40 characters (longer names scroll inside the box).</summary>
    private void FitNameBox()
    {
        var desired = TextRenderer.MeasureText(_name.Text, _name.Font, Size.Empty,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
        var room = Math.Max(120,ClientSize.Width - _hostPrefix.PreferredWidth - LogicalToDeviceUnits(285));
        var width = Math.Clamp(desired + LogicalToDeviceUnits(10), LogicalToDeviceUnits(120),
            Math.Max(LogicalToDeviceUnits(120),Math.Min(LogicalToDeviceUnits(320),room)));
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
        _summary.MaximumSize = new Size(w,0);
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
            (true, { } z) => $"Preview only   ·   {z.W} × {z.H} px",
            (true, null) => PreviewCaptionIdle,
            (false, { } z) => $"Outgoing picture   ·   {z.W} × {z.H} px",
            _ => PreviewCaptionLive,
        };
        _preview.Board = size is { } b ? new Size(b.W, b.H) : Size.Empty;
        _preview.Invalidate();
    }

    private void OnDisplayChanged(object? sender, EventArgs e)
    {
        if (IsDisposed || !IsHandleCreated) return;
        BeginInvoke(() => { if (_feed is null && !_busy && !_choosing) FillSources(announce: false); });
    }

    /// <summary>Fills the source list, keeping the current choice (same monitor, or same window and app). If that
    /// source is gone, nothing is selected and the user is told, rather than quietly picking another one.</summary>
    private void FillSources(bool announce)
    {
        var previous = _selected;
        var first = _sources.Count == 0;
        RefreshSourceList();
        var index = RestoreIndex(_sources, previous);
        if (first || _restoreWebcam)
        {
            var last = _settings.LastSource;
            index = CaptureSource.ResolveSaved(_sources, last, out var ambiguous);
            _restoreWebcam = index < 0 && last?.StartsWith("Webcam: ") == true;
            if (index < 0 && last is not null)
                _startupNote = ambiguous ? AmbiguousSource : "Previous source unavailable. Choose a source to preview.";
        }
        SelectSource(index < 0 ? null : _sources[index], restoring: true);
        if (previous != null && index < 0)
            ShowStatus($"“{previous.Label}” is unavailable. Choose a source.");
        else if (announce)
            ShowStatus($"Sources refreshed. {_sources.Count(s => s.IsMonitor)} monitors, {_sources.Count(s => s.IsWindow)} windows and {_sources.Count(s => s.IsWebcam)} webcams.");
    }

    private const string AmbiguousSource = "More than one source shared this name. Choose the source and check the preview.";

    private void RefreshSourceList()
    {
        _sources.Clear();
        _sources.AddRange(CaptureSource.List());
        _sources.AddRange(Webcams.Cached.Select(CaptureSource.Webcam));
        _sources.AddRange(_settings.Cameras.Select(CaptureSource.Camera));
        _sources.Add(CaptureSource.Pattern);
    }

    private void SelectSource(CaptureSource? source, bool restoring = false)
    {
        if (_busy || _choosing || IsSending) return;
        if (!restoring) _restoreWebcam = false;
        _selected = source;
        _previewReady = false;
        ShowPreviewCaption();
        ShowLook();
        _pointer.Enabled = source is { IsStream: false, IsPattern: false };
        FillAudio();
        ShowRegion();
        UpdateLayoutState();
        if (!restoring && !_getNdi.Visible) ShowStatus("");
        if (source != null && _status.Text == _startupNote) ShowStatus("");
    }

    private void ShowCustom()
    {
        var custom = (_size.SelectedItem as Choice<OutputSize>)?.Value == OutputSize.Custom;
        _width.Parent!.Visible = _height.Parent!.Visible = _by.Visible = custom;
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
        if (_selected is not CaptureSource source || !_previewReady) { ShowStatus("Wait for a source picture before starting."); return; }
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
            if (_shutDown) return;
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
            _settings.LastSource = source.SavedKey;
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
            StopPreview();
            _preview.Picture = null;
            _feed = feed;
            _dpfName = feed.SourceName;           // the name NDI itself reports; discovery confirms it below
            _dpf.Enabled = _dpfName is not null;
            ShowLiveSound(feed);
            UpdateLayoutState();
            _preview.Focus();
            ShowPreviewCaption();
            _open.Visible = false;
            _meter = new();
            Win32.SetThreadExecutionState(Win32.ES_CONTINUOUS | Win32.ES_SYSTEM_REQUIRED | Win32.ES_DISPLAY_REQUIRED);
            // show the computer name NDI actually uses (from the sender), in case it differs from the guess
            if (_dpfName is { } sent && sent.EndsWith($" ({name})", StringComparison.Ordinal))
                _hostPrefix.Text = sent[..^(name.Length + 2)] + " (";
            _fullName.Text = "";
            _tick.Start();
            SendingChanged?.Invoke(name);
            _noReceiverSince = DateTime.UtcNow;
            _lastReceivers = -1;
            _lastNoteKind = null;
            UpdateRunning();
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
            else { UpdateRunning(); _start.Text = "Stop feed"; _start.Kind = ButtonKind.Danger; _start.Pulse = false; }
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
        if (_feed is not { } feed || _busy) return;
        _busy = true;
        _freeze.Enabled = _black.Enabled = false;
        _lookFor?.Cancel();
        _lookFor?.Dispose();
        _lookFor = null;
        _tick.Stop();
        LiveStateChanged?.Invoke(new LiveState("Stopping", Health.Attention));
        _start.Enabled = _dpf.Enabled = _audio.Enabled = false;
        ShowStatus("Stopping…");
        Log.Write($"Feed stopped: \"{feed.SourceName ?? feed.Name}\" after {feed.FramesSent} frames" + (why is null ? "" : $". {why}"));
        await feed.StopAsync();   // the same clean-up task closing the window waits for; up to 5 s if the app is frozen
        _feed = null;
        _dpfName = null;
        _dpfAddress = null;
        _busy = false;
        Win32.SetThreadExecutionState(Win32.ES_CONTINUOUS);   // the PC may sleep again
        _previewReady = false;
        SetEditing(true);
        _start.Enabled = _previewReady && _selected != null;
        _info.Text = "";
        _preview.Picture = null;
        ShowFullName();
        _audio.Items.Clear();
        FillAudio();
        SendingChanged?.Invoke(null);
        ShowPreviewCaption();   // the preview carries on within half a second
        if (why is not null) FillSources(announce: false);   // the window or monitor may be gone
        ShowStatus(NdiFeed.AnyAbandoned
            ? "NDI is still stopping. The feed will disappear when it responds or when you close Board Feed."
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
        _refresh.Enabled = _size.Enabled = _width.Enabled = _height.Enabled = _rate.Enabled = _name.Enabled = on;
        _areaAll.Enabled = _areaPart.Enabled = _areaChange.Enabled = on;
        _pointer.Enabled = on && _selected is not CaptureSource { IsStream: true };
        _turn.Enabled = _mirror.Enabled = on;
        // while a feed with sound runs, Sound stays usable to switch between the sound and Silence (off)
        _audio.Enabled = on || _feed is { Audio.IsSilence: false };
        if (on) { _level.Value = 0; _level.Visible = false; }
        _start.Text = on ? "Start feed" : "Starting…";
        _start.Kind = ButtonKind.Accent;
        _start.Pulse = false;
        UpdateLayoutState();
    }

    private void UpdateRunning()
    {
        if (_feed is not { } feed) return;
        var f = feed.Format;
        var target = (double)f.RateNumerator / f.RateDenominator;
        var now = DateTime.UtcNow;
        var frames = feed.FramesSent;
        var elapsed = feed.Elapsed;
        _meter.Sample(elapsed, frames, target);
        var actual = _meter.Fps;
        var slow = _meter.SlowIntervals >= 2;

        var receivers = feed.Receivers;
        if (receivers != _lastReceivers)
        {
            if (_lastReceivers >= 0 || receivers > 0) Log.Write($"NDI connections: {receivers}");
            if (receivers == 0) _noReceiverSince = now;
            _lastReceivers = receivers;
        }
        _level.Value = Math.Clamp((int)Math.Round(feed.AudioLevel * 100), 0, 100);
        var stalled = feed.SecondsSinceSend > 2;
        var state = LiveState.Describe(frames, stalled, feed.LastResult, feed.Mode, feed.PublishedMode, receivers);
        var rate = actual == null || frames == 0 ? "—" : $"{actual:0.0} fps";
        _readout.UpdateValues(elapsed, rate, receivers, state);
        LiveStateChanged?.Invoke(state);
        var pending = feed.Mode != feed.PublishedMode;
        _freeze.Enabled = !_busy && !pending && frames > 0 && feed.Mode != PictureMode.Blackout;
        _black.Enabled = !_busy && !pending;
        _freeze.Text = feed.Mode == PictureMode.Freeze ? "Resume video" : "Freeze picture";
        _black.Text = feed.Mode == PictureMode.Blackout ? (feed.Picture.ReturningToFreeze ? "Restore freeze" : "End blackout") : "Blackout";
        _black.Kind = feed.Mode == PictureMode.Blackout ? ButtonKind.Accent : ButtonKind.Secondary;
        _freeze.Kind = feed.Mode == PictureMode.Freeze ? ButtonKind.Accent : ButtonKind.Secondary;
        var stale = feed.SecondsSinceGoodFrame;
        var note = feed.LastResult switch
        {
            CaptureResult.Minimized => " Restore the minimized source window.",
            CaptureResult.NotResponding => $" Window not responding ({stale:0} s).",
            CaptureResult.Failed => $" No new picture from the source for {stale:0} s.",
            CaptureResult.StreamWaiting => $" {feed.StreamProblem ?? "Waiting for the camera…"} ({stale:0} s)",
            _ => slow ? " This PC can't keep up; a smaller source may help." : "",
        };
        // nothing has connected for a while: the usual causes, in the order to check them
        if (receivers == 0 && (now - _noReceiverSince).TotalSeconds >= NoReceiverHintSeconds)
            note += " Nothing connected for a minute: check the DPF file's name and Windows Firewall.";
        var kind = feed.AudioLost ? "sound lost" : feed.RegionLost ? "part lost" : feed.LastResult != CaptureResult.Ok ? feed.LastResult.ToString() :
                   slow ? "slow" : null;
        if (kind != _lastNoteKind)
        {
            if (kind is not null)
                Log.Write($"Note: {kind}" + (kind == "slow" ? $" ({actual:0.0} frames a second)" :
                                             feed.LastResult == CaptureResult.StreamWaiting ? $" ({feed.StreamProblem})" : ""));
            else Log.Write("Back to normal");
            _lastNoteKind = kind;
        }
        if (feed.RegionLost) note = " The chosen area is outside the source.";
        else if (feed.RegionClipped) note += " Only some of the chosen part is in the window.";
        if (feed.LastResult == CaptureResult.Ok && _selected is CaptureSource { IsMonitor: true } s &&
            Screen.FromControl(this).DeviceName == s.MonitorDevice && FindForm()?.WindowState != FormWindowState.Minimized)
            note += " Tip: minimize this window so it isn't in the picture.";
        var interrupted = feed.LastResult != CaptureResult.Ok;
        if (interrupted && feed.PublishedMode == PictureMode.Normal && !stalled)
            note += feed.HasPicture ? " Holding the last picture." : " Waiting for the first picture.";
        if (feed.AudioLost) note += " Sound source disconnected. No sound now.";
        if (feed.Mode != feed.PublishedMode) note = " Waiting for picture change…" + note;
        else if (feed.PublishedMode == PictureMode.Freeze && !interrupted) note = " Resume video to show the current source." + note;
        else if (feed.PublishedMode == PictureMode.Blackout) note =
            (feed.Picture.ReturningToFreeze ? " Audio muted. Restore freeze returns to the held picture." :
                interrupted ? " Audio muted. Check the source before ending blackout." :
                " Audio muted. End blackout returns to the current source.") + note;
        if (stalled) note = $" No new frame sent for {feed.SecondsSinceSend:0} s." + note;
        if (feed.Muted && feed.Mode != PictureMode.Blackout) note += " Audio muted.";
        _info.Text = note.Trim();
        _info.ForeColor = feed.SecondsSinceSend > 2 || feed.LastResult != CaptureResult.Ok || feed.AudioLost || slow
            ? Theme.Error : note.Length > 0 || receivers == 0 ? Theme.Warning : Theme.Good;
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
        // Rebuilding a ComboBox can raise SelectedIndexChanged with no selection.
        // Preserve the operator's choice through those intermediate events.
        var muted = feed.Muted;
        _level.Visible = true;
        _audio.BeginUpdate();
        _audio.Items.Clear();
        _audio.Items.Add(new AudioChoice(AudioChoice.SilenceKey, "Silence (sound off)"));
        _audio.Items.Add(feed.Audio);
        _audio.SelectedIndex = muted ? 0 : 1;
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
        if (_selected is CaptureSource { IsWindow: true } && AudioChoice.AppOnlySupported) choices.Insert(1, AudioChoice.AppOnly);
        _audio.BeginUpdate();
        _audio.Items.Clear();
        foreach (var c in choices) _audio.Items.Add(c);
        _audio.EndUpdate();
        var index = choices.FindIndex(c => c.Key == keep);
        _audio.SelectedIndex = index >= 0 ? index : 0;   // a device that's gone, or app sound for a monitor: silence
    }

    /// <summary>Updates the preview twice a second, on a worker thread so a slow app never freezes the window.
    /// Idle previews capture at the preview size. Live previews use the published buffer
    /// (while sending, those pixels come from the feed). Nothing here is sent. Skipped while minimized.</summary>
    private void UpdatePreview()
    {
        if (!Visible || FindForm()?.WindowState == FormWindowState.Minimized) { StopPreview(); return; }
        if (_busy) return;
        if (_feed is { } live)
        {
            _preview.Picture = live.Snapshot();
            return;
        }
        if (_selected is not CaptureSource source || BoardSize() is not { } board)
        {
            StopPreview();
            _preview.Picture = null;
            return;
        }
        if (_jobs.Busy(source))
        {
            if (_jobs.Stalled)
                PreviewResult(CaptureResult.Failed, null, "Source isn’t responding. Choose another source or wait for it to recover.");
            return;
        }
        if (source.IsStream && Ffmpeg.Find() is null)
        {
            PreviewResult(CaptureResult.Failed,null,Ffmpeg.Missing);
            return;
        }
        var region = _settings.RegionFor(source);
        // the small preview always shows the screen picture; the board's own pixels are only needed by Board view
        ScreenCapture? screen = null;
        try
        {
            if (BoxSize(board) is { } box) screen = _screenCap.For(source, source.IsPattern ? board : box, region);
            else StopPreview();
        }
        catch (Exception) { PreviewResult(CaptureResult.Failed, null, null); return; }
        if (screen is null) return;
        screen.ShowPointer = _pointer.Checked;
        screen.Look = _settings.LookFor(source);
        _jobs.Start(source, Task.Run(() => PreviewCapture.Grab(screen))
            .ContinueWith(t =>
            {
                var (result, shot) = t.IsCompletedSuccessfully ? t.Result : (CaptureResult.Failed, null);
                try
                {
                    if (IsDisposed || !IsHandleCreated) { shot?.Dispose(); return; }
                    BeginInvoke(() =>
                    {
                        if (screen != _screenCap.Current) { shot?.Dispose(); return; }   // a late picture of an old source
                        if (_feed != null || _busy) { shot?.Dispose(); return; }
                        PreviewResult(result,shot,screen.RegionLost ? "The selected area is outside the source. Adjust the area." :
                            source.IsStream ? screen.StreamProblem : null);
                    });
                }
                catch (InvalidOperationException) { shot?.Dispose(); }   // the window is closing
            }, TaskScheduler.Default));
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
        // Detach the previous operation. Its completion checks the capture identity
        // before touching the UI, and Stop defers disposal until Grab has returned.
        _screenCap.Stop(_jobs);
        if (_feed == null && !_busy)
        {
            _previewReady = false;
            _start.Enabled = false;
            _preview.Picture = null;
        }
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

        public void Stop(PreviewJobs jobs)
        {
            var capture = _capture;
            _capture = null;
            _key = null;
            if (capture != null) jobs.Detach(capture);
        }

        public static (CaptureResult,Bitmap?) Grab(ScreenCapture capture)
        {
            var result = capture.Capture();
            return (result, result == CaptureResult.Ok ? capture.Snapshot() : null);
        }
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

    /// <summary>Shows the Area choice for the selected source: Entire source, or Select area (with its size, and Adjust area…).</summary>
    private void ShowRegion()
    {
        if (!_busy && !IsSending) StopPreview();
        var source = _selected;
        var saved = source is null ? null : _settings.SavedRegionFor(source);
        var inUse = source is not null && _settings.RegionFor(source) is not null;
        _areaPart.Text = saved is { } r ? $"Select area ({r.Width} × {r.Height})" : "Select area";
        _areaAll.Kind = inUse ? ButtonKind.Secondary : ButtonKind.Primary;
        _areaPart.Kind = inUse ? ButtonKind.Primary : ButtonKind.Secondary;
        _areaAll.AccessibleName = "Entire source" + (inUse ? "" : " (selected)");
        _areaPart.AccessibleName = _areaPart.Text + (inUse ? " (selected)" : "");
        _areaChange.Visible = inUse;
        if (!_busy && !IsSending) UpdatePreview();
    }

    /// <summary>Opens the picker on a still picture of the source and remembers the chosen part for that source.</summary>
    private async void ChoosePart()
    {
        if (_selected is not CaptureSource source) { ShowStatus("Choose a source first."); return; }
        if (PreviewSize() is not { } size) { ShowStatus("Set a valid output size first, so the part can be the board's shape."); return; }
        // the still picture is taken off the window's thread, so an app that has just frozen can't freeze Board Feed
        // nothing else can change (or start) until the picture is taken, so the feed can't start with the old part
        _choosing = true;
        UpdateLayoutState();
        _turn.Enabled = _mirror.Enabled = _size.Enabled = _width.Enabled = _height.Enabled = false;
        _areaAll.Enabled = _areaPart.Enabled = _areaChange.Enabled = _start.Enabled = _refresh.Enabled = false;
        ShowStatus("Taking a picture of the source…");
        var look = _settings.LookFor(source);
        var grab = Task.Run(() => ScreenCapture.Grab(source, look));
        var finished = await Task.WhenAny(grab, Task.Delay(TimeSpan.FromSeconds(4))) == grab;
        _choosing = false;
        UpdateLayoutState();
        _turn.Enabled = _mirror.Enabled = _size.Enabled = _width.Enabled = _height.Enabled = true;
        _areaAll.Enabled = _areaPart.Enabled = _areaChange.Enabled = _refresh.Enabled = _feed is null;
        _start.Enabled = !_busy && _previewReady && _selected != null;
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
            () => _selected is CaptureSource src && BoardSize() is { } z
                ? new BoardViewSource(src, _settings.RegionFor(src), new Size(z.W, z.H), _pointer.Checked, _settings.LookFor(src)) : null, () => _feed);
        _boardViewForm.FormClosed += (_, _) => _boardViewForm = null;
        _boardViewForm.Show(FindForm());
    }

    private void ShowStatus(string text) => _status.Text = text;

    /// <summary>Shows Mouse pointer, or for a webcam its turn and mirror (as saved for that webcam).</summary>
    private void ShowLook()
    {
        var webcam = _selected is { IsWebcam: true } s ? s : null;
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
        if (_showingLook || _feed is not null || _selected is not CaptureSource { IsWebcam: true } webcam) return;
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
        if (_feed is not null || _busy || _choosing) return;
        var startupPick = _selected is null && _settings.LastSource?.StartsWith("Webcam: ") == true;
        FillSources(announce: false);
        if (startupPick && _selected is CaptureSource && _status.Text == _startupNote) ShowStatus("");
    }

    internal static int RestoreIndex(IEnumerable<object> items, CaptureSource? previous) =>
        previous is null ? -1 : items.ToList().FindIndex(i => i is CaptureSource s && s.SameAs(previous));

    internal static string? PreviewProblem(CaptureResult result, string? detail) => result switch
    {
        CaptureResult.Ok => null,
        CaptureResult.Gone => "Source closed or disconnected. Choose another source.",
        CaptureResult.Minimized => "Restore the minimized window to preview it.",
        CaptureResult.NotResponding => "The window isn’t responding. Waiting for it to recover…",
        CaptureResult.StreamWaiting => detail ?? "Waiting for the camera to connect…",
        _ => detail ?? "No picture available. Check the source or choose another."
    };

    private void PreviewResult(CaptureResult result, Bitmap? picture, string? detail)
    {
        var problem = PreviewProblem(result, detail);
        _previewReady = problem == null && picture != null;
        _preview.EmptyMessage = problem;
        _preview.AccessibleDescription = problem ?? "Picture ready. Open to see a larger preview.";
        _preview.Picture = picture;
        if (!_previewReady) _preview.Invalidate();
        _start.Enabled = _previewReady && !_choosing && !_busy;
        UpdateHint();
    }

    /// <summary>Adds a camera stream (<paramref name="editing"/> null) or changes or removes one, then chooses it.</summary>
    private void EditCamera(CaptureSource? editing)
    {
        if (_feed is not null || _busy || _choosing) return;
        var saved = editing is null ? null : _settings.Cameras.FirstOrDefault(c => CaptureSource.Camera(c).Label == editing.Label);
        var others = _settings.Cameras.Where(c => c != saved).Select(c => c.Name).ToList();
        using var dialog = new CameraDialog(saved, others);
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
        if (dialog.Removed && saved is not null)
        {
            _settings.Cameras.Remove(saved);
            _settings.Save();
            SelectSource(null);
            FillSources(announce: false);
            SelectSource(null);
            ShowStatus($"Removed {saved.Name}. Choose a source.");
            return;
        }
        if (dialog.Camera is not { } camera) return;
        var at = saved is null ? -1 : _settings.Cameras.IndexOf(saved);
        if (at >= 0) _settings.Cameras[at] = camera; else _settings.Cameras.Add(camera);
        _settings.Save();
        SelectSource(null);
        FillSources(announce: false);
        SelectSource(_sources.FirstOrDefault(c => c.SameAs(CaptureSource.Camera(camera))));
        var action = saved is null ? "Added" : "Updated";
        ShowStatus(Ffmpeg.Find() is null ? Ffmpeg.Missing : $"{action} {camera.Name}. The preview shows its picture once it connects (a few seconds).");
    }

    private Color TextColor(DrawItemEventArgs e, ComboBox box) =>
        !box.Enabled ? Theme.Muted : (e.State & DrawItemState.Selected) != 0 ? SystemColors.HighlightText : Theme.Text;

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
