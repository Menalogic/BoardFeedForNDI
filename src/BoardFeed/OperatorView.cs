namespace BoardFeed;

public sealed partial class SendFeedPanel
{
    internal event Action<LiveState>? LiveStateChanged;
    private readonly LiveReadout _readout = new();
    private readonly Label _next = new() { AutoSize=true, ForeColor=Theme.Muted, Margin=new Padding(8,13,0,0) };
    private FlowLayoutPanel _liveTools = null!;
    private readonly Label _choice = new() { Dock = DockStyle.Fill, AutoEllipsis = true, UseMnemonic = false,
        TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty, ForeColor = Theme.Muted };
    private readonly ThemedButton _editCamera = Small("Edit camera…");
    private readonly List<Control> _setup = [];
    private readonly List<Control> _advancedRows = [];
    private readonly List<Control> _soundRow = [];
    private readonly List<Control> _areaRow = [];
    private readonly List<Control> _pointerRow = [];
    private readonly ThemedButton _advanced = Small("Advanced settings");
    private readonly ThemedButton _profiles = Small("Saved setups");
    private readonly ThemedButton _copy = Small("Copy name");
    private readonly ThemedButton _freeze = Small("Freeze picture");
    private readonly ThemedButton _black = Small("Blackout");
    private readonly Label _summary = new() { AutoSize = true, Font = Theme.BigBold, AutoEllipsis = true, UseMnemonic = false, Margin = new Padding(0,4,0,8) };
    private FlowLayoutPanel _actions = null!;
    private bool _expanded;
    private static ThemedButton Small(string text) => new(text) { Padding = new Padding(7,4,7,4), Margin = new Padding(0,2,6,2) };

    private readonly Dictionary<ThemedButton,Func<CaptureSource,bool>> _categories = [];
    private static ThemedButton Category(string title, string glyph) => new(title)
    {
        Symbol = glyph, Padding = new Padding(21,4,2,4), Margin = new Padding(0,2,4,2)
    };

    private Control Sources()
    {
        var row = Row();
        row.Dock = DockStyle.Fill;
        row.WrapContents = true;
        void Add(string title, string glyph, Func<CaptureSource,bool> match, bool network = false)
        {
            var button = Category(title,glyph);
            _categories.Add(button,match);
            row.Controls.Add(button);
            button.Click += (_,_) =>
            {
                if (_busy || _choosing || IsSending) return;
                if (network && !_sources.Any(match)) { EditCamera(null); return; }
                var menu = new ContextMenuStrip { Font = Theme.Body, ShowCheckMargin = true, ShowImageMargin = false };
                foreach (var item in _sources.Where(match))
                {
                    var label = item.ShortLabel.Replace("&", "&&");
                    var option = new ToolStripMenuItem(label, null, (_,_) =>
                    {
                        var index = RestoreIndex(_sources, item);
                        if (index >= 0) SelectSource(_sources[index]);
                        else ShowStatus("That source is gone. Refresh sources and try again.");
                    });
                    option.Checked = _selected?.SameAs(item) == true;
                    menu.Items.Add(option);
                }
                if (network) menu.Items.Add("+ Add a camera stream…", null, (_,_) => BeginInvoke(() => EditCamera(null)));
                else if (menu.Items.Count == 0) menu.Items.Add(title == "Webcam" && Ffmpeg.Find() is null ?
                    Ffmpeg.WebcamsNeedIt : "None found. Refresh sources.").Enabled = false;
                if (title == "Monitor") _monitorNumbers.Show();
                menu.Closed += (_,_) => { _monitorNumbers.Hide(); BeginInvoke(menu.Dispose); };
                menu.Show(button, 0, button.Height);
            };
        }
        Add("Monitor", "\uE7F4", s => s.IsMonitor);
        Add("Window", "\uE737", s => s.IsWindow);
        Add("Webcam", "\uE722", s => s.IsWebcam);
        Add("Camera / Hudl", "\uE714", s => s.IsStream && !s.IsWebcam, true);
        var test = Category("Test pattern","\uE790");
        _categories.Add(test, s => s.IsPattern);
        test.Click += (_,_) => { if (!_busy && !_choosing && !IsSending) SelectSource(CaptureSource.Pattern); };
        row.Controls.Add(test);
        return row;
    }

    private void BuildOperatorView(TableLayoutPanel grid)
    {
        int row = 0;
        void Line(Control content, string? title = null, List<Control>? group = null, bool stretch = false)
        {
            grid.RowStyles.Add(new RowStyle(stretch ? SizeType.Percent : SizeType.AutoSize, stretch ? 100 : 0));
            if (title != null)
            {
                Label label = title.Length > 0 && char.IsDigit(title[0]) ? new StepLabel(title) :
                    new Label { Text = title, Font = Theme.Bold, ForeColor = Theme.Muted, AutoSize = true, Margin = new Padding(0,9,12,0) };
                grid.Controls.Add(label,0,row);
                group?.Add(label);
            }
            grid.Controls.Add(content, title == null ? 0 : 1, row++);
            if (title == null) grid.SetColumnSpan(content,2);
            group?.Add(content);
        }
        void Rule() => Line(new Panel { Height = 1, BackColor = Theme.Border, Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0,6,0,6) }, group:_setup);

        _name.AccessibleName = "NDI® feed name";
        _size.AccessibleName = "Video board size";
        _width.AccessibleName = "Width in pixels";
        _height.AccessibleName = "Height in pixels";
        _audio.AccessibleName = "Audio";
        _rate.AccessibleName = "Frame rate";
        foreach (var box in new[] { _size,_rate,_audio,_turn }) box.FlatStyle = FlatStyle.Flat;
        _preview.Surround = Color.FromArgb(11,23,39);
        _preview.EmptyMessage = "Choose a source above to preview your video board";
        _preview.Margin = new Padding(0,7,0,0);
        foreach (var box in new[]{_audio,_rate,_turn})
        {
            box.DrawMode = DrawMode.OwnerDrawFixed;
            box.ItemHeight = Font.Height + 6;
            box.DrawItem += (_,e) =>
            {
                e.DrawBackground();
                if (e.Index < 0) return;
                TextRenderer.DrawText(e.Graphics, box.GetItemText(box.Items[e.Index]), box.Font, e.Bounds, TextColor(e,box),
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                e.DrawFocusRectangle();
            };
        }

        _previewTip.SetToolTip(_width, "Board width in pixels");
        _previewTip.SetToolTip(_height, "Board height in pixels");
        _turn.Width = 156;
        _advanced.Kind = ButtonKind.Subtle;
        _advanced.Padding = new Padding(6,3,6,3);
        _profiles.Padding = new Padding(6,3,6,3);
        _refresh.Padding = new Padding(7,4,7,4);
        _refresh.Text = "Refresh";
        _lookHelp = Help("Webcam picture", LookHelp);
        foreach (var (_, text) in Turns) _turn.Items.Add(text);
        _lookPanel.Controls.AddRange([_mirrorLabel, _mirror, _turnLabel, _turn, _lookHelp]);

        Line(_summary);
        Line(_readout);
        Line(Sources(),"1   Source",_setup);
        var selection = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
        selection.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        for (int i=0;i<3;i++) selection.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        selection.Controls.Add(_choice,0,0);
        selection.Controls.Add(_editCamera,1,0);
        selection.Controls.Add(_refresh,2,0);
        selection.Controls.Add(Help("Source",SourceHelp),3,0);
        _editCamera.Click += (_,_) => EditCamera(_selected);
        _refresh.Kind = ButtonKind.Subtle;
        Line(selection,"",_setup);
        Line(Row(_areaAll,_areaPart,_areaChange),"Area",_areaRow);
        Rule();
        _size.Width = 174;
        _size.Margin = new Padding(0,2,12,0);
        _width.Width = _height.Width = 64;
        _width.Font = _height.Font = _name.Font = Theme.Bold;
        _by.Margin = new Padding(7,6,7,0);
        _hostPrefix.Margin = new Padding(0,6,4,0);
        _closeParen.Margin = new Padding(4,6,0,0);
        var pixels = new Label { Text = "px", AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0,6,0,0) };
        _size.SelectedIndexChanged += (_,_) => pixels.Visible = _size.SelectedItem is Choice<OutputSize> { Value: OutputSize.Custom };
        pixels.Visible = _size.SelectedItem is Choice<OutputSize> { Value: OutputSize.Custom };
        Line(Row(_size,new FieldFrame(_width),_by,new FieldFrame(_height),pixels),"2   Board size",_setup);
        _hostPrefix.Text = DpfFile.HostName() + " (";
        _nameRow = Row(_hostPrefix,new FieldFrame(_name),_closeParen,Help("NDI® feed name",NameHelp));
        Line(_nameRow,"3   Feed name",_setup);
        Rule();
        Line(Row(_profiles,_advanced),"Options",_setup);
        Line(Row(_pointer,_lookPanel),"Picture",_pointerRow);
        Line(Row(_rate,Help("Frame rate",RateHelp)),"Frame rate",_advancedRows);
        Line(Row(_audio,Help("Audio",SoundHelp),_level),"Audio",_soundRow);
        var dpfHelp = Help("DPF file",DpfHelp);
        dpfHelp.Margin = new Padding(4,10,0,0);
        _liveTools = Row(_freeze,_black,_copy,_dpf,dpfHelp);
        _liveTools.Margin = Padding.Empty;
        _actions = Row(_start,_liveTools,_next);
        _actions.Dock = DockStyle.Fill;
        _actions.WrapContents = true;
        _actions.Resize += (_,_) => _liveTools.MaximumSize = new Size(_actions.ClientSize.Width,0);
        _liveTools.WrapContents = true;
        _start.Margin = new Padding(0,2,10,2);
        _copy.Kind = ButtonKind.Subtle;
        _copy.Margin = new Padding(4,3,8,2);
        _freeze.MinimumSize = new Size(120,40);
        _black.MinimumSize = new Size(122,40);
        _previewTip.SetToolTip(_copy,"Copy the full NDI® feed name to the clipboard");
        _start.Padding = new Padding(14,5,14,5);
        _dpf.Margin = new Padding(0,3,0,2);
        Line(_actions);
        var status = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
        status.Controls.AddRange([_fullName,_status,_open,_getNdi]);
        foreach (var l in new[]{_fullName,_status,_info})
        {
            l.Visible = l.Text.Length > 0;
            l.TextChanged += (_,_) => l.Visible = l.Text.Length > 0;
        }
        Line(status);
        Line(_preview,stretch:true);
        _previewCaption.Anchor = AnchorStyles.None;
        Line(_previewCaption);
        Line(_info);
        _advanced.Click += (_,_) => { _expanded = !_expanded; UpdateLayoutState(); };
        _profiles.Click += (_,_) => { if (!_busy && !_choosing && !IsSending) ShowProfiles(); };
        _copy.Click += (_,_) =>
        {
            try { Clipboard.SetText(_dpfName ?? $"{DpfFile.HostName()} ({_name.Text.Trim()})"); ShowStatus("Feed name copied."); }
            catch (System.Runtime.InteropServices.ExternalException) { ShowStatus("Clipboard busy. Try copying again."); }
        };
        _freeze.Click += (_,_) => ChangePicture(PictureMode.Freeze);
        _black.Click += (_,_) => ChangePicture(PictureMode.Blackout);
        _previewTip.SetToolTip(_black,"Sends black and mutes audio. Ending blackout restores the previous picture mode and audio setting.");
        _previewTip.SetToolTip(_freeze,"Holds the outgoing picture. Sound continues.");
        _audio.SelectedIndexChanged += (_,_) => UpdateAdvancedText();
        _rate.SelectedIndexChanged += (_,_) => UpdateAdvancedText();
        _pointer.CheckedChanged += (_,_) => UpdateAdvancedText();
        UpdateLayoutState();
    }

    private void ChangePicture(PictureMode mode)
    {
        if (_busy || _feed is not { } feed) return;
        if (feed.Mode != feed.PublishedMode) return;
        feed.Picture.Toggle(mode);
        UpdateRunning();
    }

    private void UpdateAdvancedText()
    {
        var sound = _audio.SelectedItem is AudioChoice {IsSilence:false};
        var fps = _rate.SelectedItem is Choice<OutputRate> choice ? OutputFormat.Rate(choice.Value) : (30,1);
        _advanced.Text = _expanded ? "Hide advanced settings" :
            $"Advanced   ·   {OutputFormat.RateText(fps.Item1,fps.Item2)} fps   ·   {(sound ? "Audio on" : "No audio")}" +
            (_pointer.Checked && _selected is CaptureSource {IsStream:false, IsPattern:false} ? "   ·   Pointer on" : "");
    }

    private void UpdateHint()
    {
        _next.Text = _selected == null ? "You can preview a source before sending it." :
            !_previewReady ? "Start feed becomes available when the picture is ready." :
            "After starting, create a DPF file if your player needs one.";
    }

    private void UpdateLayoutState()
    {
        var live = _feed is not null;
        var src = _selected;
        _grid?.SuspendLayout();
        _choice.Text = src?.ShortLabel ?? "Choose what to show on your video board";
        _choice.ForeColor = src == null ? Theme.Muted : Theme.Text;
        _previewTip.SetToolTip(_choice,src?.Label);
        _editCamera.Visible = src is { IsStream:true, IsWebcam:false };
        _editCamera.Enabled = !_busy && !_choosing;
        foreach (var (button,match) in _categories)
        {
            button.Enabled = !_busy && !_choosing;
            var active = src != null && match(src);
            button.Kind = active ? ButtonKind.Primary : ButtonKind.Secondary;
            button.AccessibleName = button.Text + (active ? " (selected)" : "");
        }
        foreach (var c in _setup) c.Visible = !live;
        foreach (var c in _advancedRows) c.Visible = !live && _expanded;
        foreach (var c in _soundRow) c.Visible = live ? !_feed!.Audio.IsSilence : _expanded;
        foreach (var c in _areaRow) c.Visible = !live && src is {IsPattern:false};
        foreach (var c in _pointerRow) c.Visible = !live && (src is {IsWebcam:true} || (_expanded && src is {IsStream:false,IsPattern:false}));
        _pointerRow[0].Text = src?.IsWebcam == true ? "Webcam picture" : "Mouse pointer";
        _liveTools.Visible = live;
        _next.Visible = !live;
        UpdateHint();
        _readout.Visible = _summary.Visible = live;
        _summary.MaximumSize = new Size(Math.Max(250,ClientSize.Width - Padding.Horizontal - 20),0);
        _summary.Text = live ? $"{src?.ShortLabel}   →   {_feed!.SourceName ?? _feed.Name}" : "";
        if (live) _preview.AccessibleDescription = "Most recent outgoing picture.";
        _preview.EmptyMessage = live ? "Waiting for the first outgoing picture…" :
            src is null ? "Select Test pattern to check your board size" : "Waiting for a picture…";
        _start.Enabled = !_busy && !_choosing && (live || (_previewReady && src is not null));
        _profiles.Enabled = !_busy && !_choosing;
        _preview.Invalidate();
        UpdateAdvancedText();
        _grid?.ResumeLayout(true);
    }
}
