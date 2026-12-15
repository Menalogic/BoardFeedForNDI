using System.Diagnostics;

namespace BoardFeed;

/// <summary>Board Feed for NDI®. One window, two tabs: "Send a feed" (capture → NDI feed → its DPF file), and "DPF files for running
/// feeds": a checklist of NDI feeds where "Save DPF files…" writes one .dpf per ticked feed.</summary>
public sealed class MainForm : Form
{
    private const int SearchMilliseconds = 3000;
    private readonly NdiFinder _finder = new();
    private readonly Settings _settings = Settings.Load();
    private readonly IReadOnlyList<string> _thisPc = DpfFile.ThisComputerNames();
    private readonly HashSet<string> _ticked = new(StringComparer.Ordinal);
    private IReadOnlyList<NdiSource> _all = [];
    private bool _filling;
    private string? _savedFolder;
    private readonly SendFeedPanel _send;
    // two pages switched by buttons under the header (instead of the old Windows tabs)
    private readonly Panel _existingTab = new() { Dock = DockStyle.Fill, Padding = new Padding(16, 12, 16, 12), BackColor = Theme.Card, Visible = false };
    private readonly PageTab _showSend = new("Send a feed");
    private readonly PageTab _showExisting = new("DPF files for existing NDI® feeds");
    private readonly ThemedButton _about = new("About", ButtonKind.Secondary) { Anchor = AnchorStyles.Right, Margin = new Padding(0) };
    public const string AppName = "Board Feed for NDI®";
    private readonly LiveBadge _live = new();   // "● LIVE on NDI®: Board" in the header while sending

    // the notification-area icon: shown only while the window is hidden there
    private readonly NotifyIcon _tray = new() { Visible = false };
    private bool _exiting;          // closing for real: chosen in the close question, Exit in the icon's menu, or Windows
    private bool _toldAboutTray;    // the "still running" note is shown the first time only

    private readonly Label _heading = new() { AutoSize = true, Font = Theme.Heading, Margin = new Padding(0, 4, 0, 6) };
    private readonly ThemedButton _refresh = new("Refresh", ButtonKind.Secondary) { Anchor = AnchorStyles.Right };
    private readonly CheckedListBox _list = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false, Font = new Font("Segoe UI", 10.5F) };
    private readonly CheckBox _others = new() { Text = "Show feeds from other computers too", AutoSize = true, Margin = new Padding(0, 6, 18, 0) };
    private readonly CheckBox _byAddress = new() { Text = "By address (IP:port)", AutoSize = true, Margin = new Padding(0, 6, 18, 0) };
    private readonly ToolTip _byAddressTip = new();
    private readonly ThemedButton _all1 = new("Tick all", ButtonKind.Subtle) { Margin = new Padding(0, 3, 4, 0) };
    private readonly ThemedButton _none = new("Untick all", ButtonKind.Subtle) { Margin = new Padding(0, 3, 0, 0) };
    private readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(600, 0), Margin = new Padding(0, 10, 0, 4) };
    private readonly ThemedButton _getNdi = new("Get NDI Tools from ndi.video", ButtonKind.Secondary) { Visible = false, Margin = new Padding(0, 0, 0, 4) };
    private readonly ThemedButton _open = new("Open folder", ButtonKind.Secondary) { Visible = false, Padding = new Padding(16, 7, 16, 7) };
    private readonly ThemedButton _save = new("Save DPF files…", ButtonKind.Primary) { Padding = new Padding(16, 7, 16, 7) };

    public MainForm()
    {
        // sizes below are at 100 % display scaling; Windows scaling (125 %, 150 %...) enlarges them all on ResumeLayout
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = AppName;
        Icon = AppIcon.Load();
        Font = new Font("Segoe UI", 10F);
        StartPosition = FormStartPosition.CenterScreen;
        // fit short screens (e.g. 1366 × 768 laptops): the Send page scrolls if it doesn't fit
        var scale = DeviceDpi / 96.0;
        var work = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1040);
        ClientSize = new Size(850, (int)Math.Min(860, (work.Height - 60) / scale));
        MinimumSize = new Size(760, 540);
        Padding = new Padding(0);
        BackColor = Theme.Page;
        ForeColor = Theme.Text;
        _heading.ForeColor = Theme.Text;

        var top = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, AutoSize = true };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(_heading, 0, 0);
        top.Controls.Add(_refresh, 1, 0);

        var options = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0, 6, 0, 0) };
        options.Controls.AddRange([_others, _byAddress, _all1, _none]);
        _byAddressTip.SetToolTip(_byAddress, "Files that point the player straight at each feed's address (e.g. 192.168.1.50:5961) instead of its name.\n" +
            "Try it if a player won't play a feed by name. They stop working if that PC's IP address changes or the feed gets another port.");

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Margin = new Padding(0, 8, 0, 0) };
        buttons.Controls.AddRange([_save, _open]);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(top, 0, 0);
        layout.Controls.Add(_list, 0, 1);
        layout.Controls.Add(options, 0, 2);
        layout.Controls.Add(_status, 0, 3);
        layout.Controls.Add(_getNdi, 0, 4);
        layout.Controls.Add(buttons, 0, 5);
        _existingTab.Controls.Add(layout);
        _send = new SendFeedPanel(_finder, _settings);
        // the page area: a white card on the light background, holding one page at a time
        var card = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Card };
        card.Controls.Add(_send);
        card.Controls.Add(_existingTab);
        var pageArea = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 0, 16, 16), BackColor = Theme.Page };
        pageArea.Controls.Add(card);
        // the two page tabs, sitting on the white page (no gap below, so the chosen tab joins it)
        var switcher = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(16, 12, 16, 0), BackColor = Theme.Page };
        var night = new ThemedButton("Dark mode") { Margin = new Padding(20,4,0,2), Padding = new Padding(8,3,8,3) };
        switcher.Controls.AddRange([_showSend, _showExisting,night]);
        void SetNight(bool on)
        {
            Theme.Apply(this,on);
            night.Text = Theme.Dark ? "Light mode" : "Dark mode";
        }
        night.Click += (_,_) => { SetNight(!Theme.Dark); _settings.NightMode = Theme.Dark; _settings.Save(); };
        night.Enabled = !SystemInformation.HighContrast;
        Controls.Add(pageArea);
        Controls.Add(switcher);
        var header = Header();
        Controls.Add(header);
        // keyboard order: header (About), then the page switch, then the page
        header.TabIndex = 0;
        switcher.TabIndex = 1;
        pageArea.TabIndex = 2;
        // Left and Right move between the tabs, as in Windows' own tabs
        _showSend.KeyDown += (_, e) => { if (e.KeyCode == Keys.Right) { _showExisting.Focus(); _showExisting.PerformClick(); } };
        _showExisting.KeyDown += (_, e) => { if (e.KeyCode == Keys.Left) { _showSend.Focus(); _showSend.PerformClick(); } };
        ShowSelected(existing: false);
        AcceptButton = _send.StartButton;
        string? activeName = null;
        _send.LiveStateChanged += state =>
        {
            _live.SetState(state);
            if (activeName == null) return;
            var title = $"● {state.Text} · {activeName} — {AppName}";
            if (Text == title) return;
            Text = title;
            var tip = $"Board Feed: {state.Text} · {activeName}";
            _tray.Text = tip.Length <= 127 ? tip : tip[..126] + "…";
        };
        _send.SendingChanged += name =>
        {
            // Enter mustn't stop a running feed by accident (the Start button becomes Stop while sending)
            if (!_existingTab.Visible) AcceptButton = name is null ? _send.StartButton : null;
            Text = name is null ? AppName : $"● Sending \"{name}\" — {AppName}";
            activeName = name;
            _live.Show(name);
            var tip = name is null ? "Board Feed (not sending)" : $"Board Feed: sending \"{name}\"";
            _tray.Text = tip.Length <= 127 ? tip : tip[..126] + "…";   // Windows' limit
        };
        SetUpTray();
        _settings.SaveFailed += () => MessageBox.Show(this, "Windows could not save your settings. Check folder access and free space.", AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        _about.Click += (_, _) => { using var about = new AboutForm(); about.ShowDialog(this); };
        Resize += (_, _) => _status.MaximumSize = new Size(Math.Max(200, _existingTab.ClientSize.Width - 24), 0);
        // search when the list is first shown, not at start-up, so starting a feed isn't slowed down
        SetNight(_settings.NightMode);
        if (_settings.WindowPosition is [var x,var y] && Screen.AllScreens.Any(s => s.WorkingArea.Contains(new Rectangle(x,y,Width,Height))))
        {
            StartPosition = FormStartPosition.Manual;
            Location = new Point(x,y);
        }
        var searched = false;
        async Task ShowPage(bool existing)
        {
            _send.Visible = !existing;
            _existingTab.Visible = existing;
            ShowSelected(existing);
            AcceptButton = existing ? _save : _send.IsSending ? null : _send.StartButton;
            if (existing && !searched) { searched = true; await SearchAsync(); }
        }
        _showSend.Click += async (_, _) => await ShowPage(false);
        _showExisting.Click += async (_, _) => await ShowPage(true);

        _refresh.Click += async (_, _) => await SearchAsync();
        _others.CheckedChanged += (_, _) => Fill();
        _all1.Click += (_, _) => SetAll(true);
        _none.Click += (_, _) => SetAll(false);
        _list.ItemCheck += (_, e) =>
        {
            if (_filling) return;
            var name = (string)_list.Items[e.Index];
            if (e.NewValue == CheckState.Checked) _ticked.Add(name); else _ticked.Remove(name);
            BeginInvoke(UpdateSaveButton);
        };
        _save.Click += (_, _) => SaveFiles();
        _open.Click += (_, _) => OpenFolder(_savedFolder);
        _getNdi.Click += (_, _) => OpenLink(NdiFinder.DownloadPage);
        FormClosing += (_, e) =>
        {
            if (!_exiting && e.CloseReason == CloseReason.UserClosing)
            {
                switch (AskOnClose())
                {
                    case CloseChoice.KeepRunning: e.Cancel = true; HideToTray(); return;
                    case CloseChoice.Cancel: e.Cancel = true; return;
                }
            }
            _tray.Visible = false;
            var pos = WindowState == FormWindowState.Normal ? Location : RestoreBounds.Location;
            _settings.WindowPosition = [pos.X,pos.Y];
            _settings.Save();
            Hide();              // stopping can take a few seconds: don't leave a frozen-looking window
            _send.Shutdown();
        };
        FormClosed += (_, _) => { _tray.Dispose(); CameraStream.CloseAll(); _finder.Dispose(); };
        UpdateHeading();
        UpdateSaveButton();
        ResumeLayout(false);
        PerformLayout();
    }

    /// <summary>Moved to a screen with other display scaling: the contents are rescaled, and the window takes the
    /// size Windows suggests for that screen too (otherwise its right and bottom edges were cut off at 125 %). Kept
    /// on the screen's working area.</summary>
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (WindowState != FormWindowState.Normal) return;
        var suggested = e.SuggestedRectangle;
        if (Math.Abs(Width - suggested.Width) > 2 || Math.Abs(Height - suggested.Height) > 2)
        {
            var work = Screen.FromRectangle(suggested).WorkingArea;
            var w = Math.Min(suggested.Width, work.Width);
            var h = Math.Min(suggested.Height, work.Height);
            Bounds = new Rectangle(Math.Clamp(suggested.X, work.Left, Math.Max(work.Left, work.Right - w)),
                                   Math.Clamp(suggested.Y, work.Top, Math.Max(work.Top, work.Bottom - h)), w, h);
        }
    }

    /// <summary>Shows which page is open: the chosen tab joins the page, and screen readers hear "selected".</summary>
    private void ShowSelected(bool existing)
    {
        _showSend.Selected = !existing;
        _showExisting.Selected = existing;
    }

    /// <summary>The navy bar at the top: the logo, the name, and About.</summary>
    private Control Header()
    {
        var bar = new TableLayoutPanel { Dock = DockStyle.Top, Height = 64, TabStop = false, ColumnCount = 4, BackColor = Theme.Navy, Padding = new Padding(16, 0, 16, 0) };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));   // the LIVE badge, while sending
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var logo = new PictureBox { Size = new Size(40, 40), SizeMode = PictureBoxSizeMode.Zoom, Anchor = AnchorStyles.Left, Margin = new Padding(0, 12, 12, 12) };
        using (var icon = AppIcon.Load(48)) if (icon is not null) logo.Image = icon.ToBitmap();
        var name = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Anchor = AnchorStyles.Left, BackColor = Theme.Navy, Margin = new Padding(0) };
        name.Controls.Add(new Label { Text = "Board", AutoSize = true, Font = new Font("Segoe UI Semibold", 16F), ForeColor = Color.White, Margin = new Padding(0, 0, 0, 0) });
        name.Controls.Add(new Label { Text = "Feed", AutoSize = true, Font = new Font("Segoe UI Semibold", 16F), ForeColor = Theme.Orange, Margin = new Padding(0, 0, 8, 0) });
        name.Controls.Add(new Label { Text = "for NDI®", AutoSize = true, Font = new Font("Segoe UI", 10F), ForeColor = Color.FromArgb(0xC5, 0xD3, 0xE3), Margin = new Padding(0, 9, 0, 0) });
        bar.Controls.Add(logo, 0, 0);
        bar.Controls.Add(name, 1, 0);
        _live.Anchor = AnchorStyles.None;   // centred in the bar's height
        _live.Margin = new Padding(0, 0, 14, 0);
        bar.Controls.Add(_live, 2, 0);
        bar.Controls.Add(_about, 3, 0);
        return bar;
    }

    private enum CloseChoice { KeepRunning, Close, Cancel }

    /// <summary>The X button: keep Board Feed running in the notification area (the feed carries on), or close it.</summary>
    private CloseChoice AskOnClose()
    {
        var sending = _send.IsSending;
        var keep = new TaskDialogCommandLinkButton("Keep it running in the notification area",
            (sending ? "The feed keeps going. " : "") + "Click the Board Feed icon by the clock to open this window again.");
        var close = new TaskDialogCommandLinkButton("Close Board Feed",
            sending ? "Stops the feed. The board loses its picture." : "Nothing is being sent.");
        var page = new TaskDialogPage
        {
            Caption = AppName,
            Heading = sending ? "A feed is being sent. Keep it running?" : "Keep Board Feed running?",
            Icon = sending ? TaskDialogIcon.Warning : TaskDialogIcon.Information,
            AllowCancel = true,
            Buttons = { keep, close, TaskDialogButton.Cancel },
            DefaultButton = keep,
        };
        var result = TaskDialog.ShowDialog(this, page);
        return result == keep ? CloseChoice.KeepRunning : result == close ? CloseChoice.Close : CloseChoice.Cancel;
    }

    private void SetUpTray()
    {
        _tray.Icon = AppIcon.Load(SystemInformation.SmallIconSize.Width) ?? Icon;
        _tray.Text = "Board Feed (not sending)";
        var menu = new ContextMenuStrip();
        var open = menu.Items.Add("Open Board Feed", null, (_, _) => ShowFromTray());
        open.Font = new Font(open.Font, FontStyle.Bold);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit Board Feed", null, (_, _) => ExitFromTray());
        _tray.ContextMenuStrip = menu;
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowFromTray(); };
        _tray.BalloonTipClicked += (_, _) => ShowFromTray();
    }

    private void HideToTray()
    {
        _tray.Visible = true;
        Hide();
        if (_toldAboutTray) return;
        _toldAboutTray = true;
        _tray.ShowBalloonTip(5000, AppName, (_send.IsSending ? "Still sending. " : "Still running. ") +
                             "Click the Board Feed icon to open it again.", ToolTipIcon.None);
    }

    /// <summary>Brings the window back from the notification area (or from behind other windows).</summary>
    public void ShowFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        _tray.Visible = false;
    }

    private void ExitFromTray()
    {
        if (_send.IsSending)
        {
            ShowFromTray();
            if (MessageBox.Show(this, "A feed is being sent. If you close Board Feed, the board loses its picture.\n\nStop the feed and close?",
                                AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
        }
        _exiting = true;
        Close();
    }

    private async Task SearchAsync()
    {
        if (NdiFinder.Problem() is { } problem)
        {
            _all = [];
            Fill();
            ShowStatus(problem);
            _getNdi.Visible = true;
            return;
        }
        _getNdi.Visible = false;
        _refresh.Enabled = _save.Enabled = false;
        _open.Visible = false;
        ShowStatus("Searching for NDI feeds…");
        try
        {
            _all = await Task.Run(() => _finder.Find(SearchMilliseconds));
            Fill();
            ShowCount();
        }
        catch (Exception ex)
        {
            ShowStatus($"Couldn't search for NDI feeds: {ex.Message}");
        }
        finally
        {
            _refresh.Enabled = true;
            UpdateSaveButton();
        }
    }

    private IEnumerable<NdiSource> VisibleSources => _others.Checked ? _all : _all.Where(s => DpfFile.IsFromComputer(s.Name, _thisPc));

    private void Fill()
    {
        _filling = true;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var s in VisibleSources) _list.Items.Add(s.Name, _ticked.Contains(s.Name));
        _list.EndUpdate();
        _filling = false;
        UpdateHeading();
        UpdateSaveButton();
        if (_refresh.Enabled) ShowCount();
    }

    private void ShowCount()
    {
        if (NdiFinder.Problem() is not null) return;
        var shown = VisibleSources.Count();
        if (shown > 0) { ShowStatus($"Found {shown} NDI feed{(shown == 1 ? "" : "s")}. Tick the ones you want, then save."); return; }
        var elsewhere = _all.Count - shown;
        ShowStatus(elsewhere > 0 && !_others.Checked
            ? $"No NDI feeds found from this computer ({elsewhere} from other computers: tick \"Show feeds from other computers too\" to see them). Is the program that sends them running?"
            : "No NDI feeds found. Is the program that sends them running?");
    }

    private void UpdateHeading() =>
        _heading.Text = _others.Checked ? "NDI feeds on the network" : $"NDI feeds from this computer ({_thisPc.FirstOrDefault() ?? "this PC"})";

    private void UpdateSaveButton()
    {
        var n = TickedShown().Count;
        _save.Text = n > 1 ? $"Save {n} DPF files…" : n == 1 ? "Save 1 DPF file…" : "Save DPF files…";
        _save.Enabled = _refresh.Enabled && n > 0;
    }

    private List<string> TickedShown() => _list.CheckedItems.Cast<string>().ToList();

    private void SetAll(bool on)
    {
        for (var i = 0; i < _list.Items.Count; i++) _list.SetItemChecked(i, on);
    }

    private void SaveFiles()
    {
        var names = TickedShown();
        if (names.Count == 0) { ShowStatus("Tick at least one feed first."); return; }
        // by address: each file points at the address NDI reported for that feed; a feed without one is left out
        var byAddress = _byAddress.Checked;
        var noAddress = new List<string>();
        string? AddressOf(string n) => _all.FirstOrDefault(s => s.Name == n)?.Url is { } u && DpfFile.AddressProblem(u) is null ? u.Trim() : null;
        string FileNameFor(string n) => byAddress ? DpfFile.AddressFileName(n) : DpfFile.FileName(n);
        byte[] BytesFor(string n) => byAddress ? DpfFile.AddressBytes(AddressOf(n)!) : DpfFile.Bytes(n);
        if (byAddress)
        {
            noAddress = names.Where(n => AddressOf(n) is null).ToList();
            names = names.Except(noAddress).ToList();
            if (names.Count == 0) { ShowStatus("NDI didn't report an address for the ticked feeds. Untick By address to save them by name."); return; }
        }
        if (names.Count == 1)
        {
            // one file: a Save dialog with its name filled in, e.g. "GYM-PC (Board).dpf"
            var target = ChooseDpfFile(this, _settings, FileNameFor(names[0]));
            if (target is null) return;
            try
            {
                File.WriteAllBytes(target, BytesFor(names[0]));
                Log.Write($"DPF file saved ({(byAddress ? "by address " + AddressOf(names[0]) : "by name")}): {target}");
                _savedFolder = Path.GetDirectoryName(target);
                _open.Visible = true;
                ShowStatus($"Saved 1 file to {_savedFolder}: {Path.GetFileName(target)}" +
                           (noAddress.Count > 0 ? $". No address reported for: {string.Join(", ", noAddress)}." : ""));
            }
            catch (Exception ex) { ShowStatus($"Couldn't save the DPF file: {ex.Message}"); }
            return;
        }
        // several files: choose a folder; each file is named after its feed, as Daktronics names them
        var folder = ChooseFolder(this, _settings, $"Choose where to save the {names.Count} DPF files (each is named after its feed)");
        if (folder is null) return;

        var existing = names.Select(FileNameFor).Where(n => File.Exists(Path.Combine(folder, n))).ToList();
        if (existing.Count > 0 && MessageBox.Show(this,
            $"Replace {existing.Count} existing DPF file(s) in {folder}?\n\n" + string.Join("\n", existing.Take(8)) +
            (existing.Count > 8 ? "\n…" : ""), AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        var saved = 0;
        var failed = new List<string>();
        // two feed names can turn into the same file name (characters Windows can't use become spaces): save the
        // first and say so, rather than silently overwriting it
        foreach (var n in noAddress) failed.Add($"{n}: NDI didn't report its address");
        foreach (var same in names.GroupBy(FileNameFor, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            foreach (var n in same.Skip(1)) failed.Add($"{n}: same file name as {same.First()} ({same.Key})");
            names = names.Except(same.Skip(1)).ToList();
        }
        foreach (var name in names)
        {
            try
            {
                var file = FileNameFor(name);
                using (var stream = new FileStream(Path.Combine(folder, file),
                    existing.Contains(file) ? FileMode.Create : FileMode.CreateNew, FileAccess.Write))
                    stream.Write(BytesFor(name));
                Log.Write($"DPF file saved ({(byAddress ? "by address " + AddressOf(name) : "by name")}): {Path.Combine(folder, FileNameFor(name))}");
                saved++;
            }
            catch (Exception ex) { failed.Add($"{name}: {ex.Message}"); }
        }
        _savedFolder = folder;
        _open.Visible = saved > 0;
        ShowStatus(failed.Count == 0
            ? $"Saved {saved} file{(saved == 1 ? "" : "s")} to {folder}"
            : $"Saved {saved} file{(saved == 1 ? "" : "s")} to {folder}. Couldn't save {failed.Count}: {string.Join("; ", failed)}");
    }

    private void ShowStatus(string text) => _status.Text = text;

    /// <summary>A Save dialog for one DPF file, with the file name filled in and the last folder used. The folder is
    /// remembered. Null if cancelled.</summary>
    internal static string? ChooseDpfFile(IWin32Window owner, Settings settings, string fileName)
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Save the DPF file",
            FileName = fileName,
            DefaultExt = "dpf",
            AddExtension = true,
            Filter = "DPF file (*.dpf)|*.dpf",
            OverwritePrompt = true,
        };
        if (settings.LastFolder is { } last && Directory.Exists(last)) dialog.InitialDirectory = last;
        if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
        settings.LastFolder = Path.GetDirectoryName(dialog.FileName);
        settings.Save();
        return dialog.FileName;
    }

    /// <summary>Asks for a folder, starting at the last one used, and remembers the choice. Null if cancelled.</summary>
    internal static string? ChooseFolder(IWin32Window owner, Settings settings, string title)
    {
        using var dialog = new FolderBrowserDialog { Description = title, UseDescriptionForTitle = true, ShowNewFolderButton = true };
        if (settings.LastFolder is { } last && Directory.Exists(last)) dialog.InitialDirectory = last;
        if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
        settings.LastFolder = dialog.SelectedPath;
        settings.Save();
        return dialog.SelectedPath;
    }

    internal static void OpenFolder(string? folder)
    {
        if (folder is null || !Directory.Exists(folder)) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder }, UseShellExecute = false }); }
        catch (Exception ex) { MessageBox.Show($"Couldn't open the folder: {ex.Message}", AppName); }
    }

    internal static void OpenLink(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show($"Couldn't open {url}: {ex.Message}", AppName); }
    }
}
