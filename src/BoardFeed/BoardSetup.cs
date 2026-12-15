using System.Text.Json.Serialization;

namespace BoardFeed;

public sealed record BoardSetup(string Title, int Width, int Height, string? Source, string Feed,
    OutputRate Rate, bool Pointer, string Audio, PictureLook Look, Rectangle? Crop)
{
    [JsonIgnore]
    internal bool Valid => !string.IsNullOrWhiteSpace(Title) && Title.Length <= 48 && Enum.IsDefined(Rate) &&
        FeedName.Problem(Feed) is null && PictureLook.ValidTurn(Look.Turn) &&
        OutputFormat.Create(OutputSize.Custom, Rate, Width.ToString(), Height.ToString()).Format != null &&
        (Crop is null || Crop is { X: >= 0, Y: >= 0, Width: >= RegionMath.MinimumSize, Height: >= RegionMath.MinimumSize });
    public override string ToString() => $"{Title}   ·   {Width} × {Height}";
}

public sealed partial class SendFeedPanel
{
    private void ShowProfiles()
    {
        using var dialog = new Form { Text = "Saved setups", Font = Theme.Body, BackColor = Theme.Card, ForeColor = Theme.Text,
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimizeBox = false, MaximizeBox = false,
            Padding = new Padding(16), AutoScaleMode = AutoScaleMode.Dpi };
        var list = new ListBox { Width = 455, Height = 160, AccessibleName = "Saved setups", HorizontalScrollbar = true };
        var title = new TextBox { Width = 455, MaxLength = 48, AccessibleName = "Setup name", PlaceholderText = "Name this setup, e.g. Main gym" };
        var save = Small("Save current setup");
        var load = Small("Load setup");
        var size = Small("Use size only");
        var delete = Small("Remove");
        var close = Small("Close");
        close.DialogResult = DialogResult.Cancel;
        dialog.CancelButton = close;
        var panel = new FlowLayoutPanel { Location = new Point(16,16), AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        panel.Controls.AddRange([list,Row(load,size,delete),new Label { AutoSize = true, Text = "Name the current setup to save it, even if you only need its size.", Margin = new Padding(3,18,3,4) }, title,Row(save,close)]);
        dialog.Controls.Add(panel);
        void RefreshList()
        {
            list.Items.Clear();
            foreach (var p in _settings.Setups) list.Items.Add(p);
            load.Enabled = size.Enabled = delete.Enabled = false;
        }
        list.SelectedIndexChanged += (_,_) =>
        {
            if (list.SelectedItem is not BoardSetup item) return;
            title.Text = item.Title;
            load.Enabled = size.Enabled = delete.Enabled = true;
        };
        RefreshList();
        bool Confirm(string action) => MessageBox.Show(dialog, action, "Saved setups", MessageBoxButtons.YesNo,
            MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        delete.Click += (_,_) =>
        {
            if (list.SelectedItem is not BoardSetup item || !Confirm($"Remove {item.Title}?")) return;
            _settings.Setups.Remove(item);
            _settings.Save();
            title.Clear();
            RefreshList();
        };
        save.Click += (_,_) =>
        {
            var rate = ((Choice<OutputRate>)_rate.SelectedItem!).Value;
            var (fmt,error) = OutputFormat.Create(((Choice<OutputSize>)_size.SelectedItem!).Value,rate,_width.Text,_height.Text);
            var label = title.Text.Trim();
            if (fmt is null || label.Length == 0 || FeedName.Problem(_name.Text.Trim()) != null)
            {
                MessageBox.Show(dialog,error ?? (label.Length == 0 ? "Enter a setup name." : FeedName.Problem(_name.Text.Trim())));
                return;
            }
            var source = _selected;
            var setup = new BoardSetup(label,fmt.Width,fmt.Height,source?.SavedKey,_name.Text.Trim(),rate,
                _pointer.Checked,(_audio.SelectedItem as AudioChoice)?.Key ?? AudioChoice.SilenceKey,
                source is null ? default : _settings.LookFor(source),source is null ? null : _settings.RegionFor(source));
            var index = _settings.Setups.FindIndex(x => string.Equals(x.Title,label,StringComparison.OrdinalIgnoreCase));
            if (index >= 0 && !Confirm($"Replace {label} with the current setup?")) return;
            if (index < 0) _settings.Setups.Add(setup); else _settings.Setups[index] = setup;
            if (_settings.Save()) { ShowStatus($"Saved {label}."); dialog.Close(); }
            else RefreshList();
        };
        void Apply(bool onlySize)
        {
            if (list.SelectedItem is not BoardSetup p) return;
            Select(_size,OutputSize.Custom);
            _width.Value = p.Width;
            _height.Value = p.Height;
            if (onlySize) { ShowStatus($"Board size set to {p.Width} × {p.Height}."); dialog.Close(); return; }
            _name.Text = p.Feed;
            Select(_rate,p.Rate);
            _pointer.Checked = p.Pointer;
            RefreshSourceList();
            var index = CaptureSource.ResolveSaved(_sources, p.Source, out var ambiguous);
            var src = index < 0 ? null : _sources[index];
            if (src != null)
            {
                if (src.IsWebcam && p.Look != _settings.LookFor(src)) _settings.SetLook(src,p.Look);
                if (p.Crop is { } crop) _settings.SetRegion(src,crop);
                else _settings.UsePart(src,false);
            }
            SelectSource(src);
            var audio = _audio.Items.Cast<AudioChoice>().ToList().FindIndex(a => a.Key == p.Audio);
            _audio.SelectedIndex = src is null || audio < 0 ? 0 : audio;
            _expanded = _audio.SelectedItem is AudioChoice { IsSilence:false };
            UpdateLayoutState();
            ShowStatus(ambiguous ? AmbiguousSource + " Audio is off." :
                src is null ? "Setup loaded without a source. Choose a source and check audio." :
                audio < 0 ? "Saved audio unavailable. Audio is off." : $"Loaded {p.Title}. Check the preview before starting.");
            dialog.Close();
        }
        load.Click += (_,_) => Apply(false);
        list.DoubleClick += (_,_) => Apply(false);
        size.Click += (_,_) => Apply(true);
        Theme.StyleFields(dialog);
        dialog.ShowDialog(FindForm());
    }
}
