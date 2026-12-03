using System.Runtime.InteropServices;
using Xunit;

namespace BoardFeed.Tests;

public class NativeAndSettingsTests
{
    [Fact]   // must match the NDI SDK headers on x64, as both code reviews checked by hand
    public void Ndi_struct_layouts_match_the_sdk()
    {
        Assert.Equal(24, Marshal.SizeOf<NdiFeed.Native.SendCreate>());
        Assert.Equal(72, Marshal.SizeOf<NdiFeed.Native.VideoFrameV2>());
        Assert.Equal(32, (int)Marshal.OffsetOf<NdiFeed.Native.VideoFrameV2>("Timecode"));
        Assert.Equal(40, (int)Marshal.OffsetOf<NdiFeed.Native.VideoFrameV2>("Data"));
        Assert.Equal(48, (int)Marshal.OffsetOf<NdiFeed.Native.VideoFrameV2>("LineStrideInBytes"));
        Assert.Equal(56, (int)Marshal.OffsetOf<NdiFeed.Native.VideoFrameV2>("Metadata"));
        Assert.Equal(16, Marshal.SizeOf<NdiFeed.Native.Source>());
    }

    [Fact]
    public void Bad_saved_settings_fall_back_to_defaults()
    {
        var s = Settings.Clean(new Settings
        {
            OutputSize = (OutputSize)99, OutputRate = (OutputRate)7, CustomWidth = 5000, CustomHeight = 2,
            FeedName = "Board (left)", LastFolder = @"C:\x",
        });
        Assert.Null(s.OutputSize);
        Assert.Null(s.OutputRate);
        Assert.Null(s.CustomWidth);
        Assert.Null(s.CustomHeight);
        Assert.Null(s.FeedName);
        Assert.Equal(@"C:\x", s.LastFolder);
    }

    [Fact]
    public void Good_saved_settings_are_kept()
    {
        var s = Settings.Clean(new Settings { OutputSize = OutputSize.Custom, OutputRate = OutputRate.Fps2997, CustomWidth = 396, CustomHeight = 192, FeedName = "Board" });
        Assert.Equal(OutputSize.Custom, s.OutputSize);
        Assert.Equal(OutputRate.Fps2997, s.OutputRate);
        Assert.Equal(396, s.CustomWidth);
        Assert.Equal("Board", s.FeedName);
    }

    [Theory]
    [InlineData(@"\\.\DISPLAY1", 1)]
    [InlineData(@"\\.\DISPLAY12", 12)]
    [InlineData("odd", 0)]
    public void Monitor_numbers_come_from_the_device_name(string device, int number) =>
        Assert.Equal(number, CaptureSource.MonitorNumber(device));

    [Fact]
    public void Host_name_is_in_capitals_and_counts_as_this_pc()
    {
        var host = DpfFile.HostName();
        Assert.Equal(host.ToUpperInvariant(), host);
        Assert.True(DpfFile.IsFromComputer($"{host} (Board)", DpfFile.ThisComputerNames()));
    }
}

public class AboutTests
{
    [Fact]   // NDI's brand guide: the About box must say "NDI® is a registered trademark of Vizrt NDI AB"
    public void About_box_shows_the_ndi_trademark_notice_and_the_name_with_the_mark()
    {
        Exception? failure = null;
        var texts = new List<string>();
        var t = new Thread(() =>
        {
            try
            {
                using var about = new AboutForm();
                void Walk(System.Windows.Forms.Control c) { texts.Add(c.Text); foreach (System.Windows.Forms.Control k in c.Controls) Walk(k); }
                Walk(about);
            }
            catch (Exception ex) { failure = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        Assert.Null(failure);
        Assert.Contains("NDI® is a registered trademark of Vizrt NDI AB.", texts);
        Assert.Contains("Board Feed for NDI®", texts);
        Assert.Equal("Board Feed for NDI®", MainForm.AppName);
    }
}

public class SoundAndRateTests
{
    [Fact]   // NDIlib_audio_frame_v3_t on x64
    public void Ndi_audio_frame_layout_matches_the_sdk()
    {
        Assert.Equal(64, System.Runtime.InteropServices.Marshal.SizeOf<NdiFeed.Native.AudioFrameV3>());
        Assert.Equal(16, (int)System.Runtime.InteropServices.Marshal.OffsetOf<NdiFeed.Native.AudioFrameV3>("Timecode"));
        Assert.Equal(24, (int)System.Runtime.InteropServices.Marshal.OffsetOf<NdiFeed.Native.AudioFrameV3>("FourCC"));
        Assert.Equal(32, (int)System.Runtime.InteropServices.Marshal.OffsetOf<NdiFeed.Native.AudioFrameV3>("Data"));
        Assert.Equal(40, (int)System.Runtime.InteropServices.Marshal.OffsetOf<NdiFeed.Native.AudioFrameV3>("ChannelStrideInBytes"));
    }

    [Fact]   // PROPVARIANT holding a BLOB: size at 8, pointer at 16 (getting this wrong broke "only this app's sound")
    public void Blob_propvariant_layout()
    {
        Assert.Equal(24, System.Runtime.InteropServices.Marshal.SizeOf<Wasapi.PropVariant>());
        Assert.Equal(8, (int)System.Runtime.InteropServices.Marshal.OffsetOf<Wasapi.PropVariant>("BlobSize"));
        Assert.Equal(16, (int)System.Runtime.InteropServices.Marshal.OffsetOf<Wasapi.PropVariant>("BlobData"));
    }

    [Theory]
    [InlineData(OutputRate.Fps30, 30, 1, "30")]
    [InlineData(OutputRate.Fps2997, 30000, 1001, "29.97")]
    [InlineData(OutputRate.Fps60, 60, 1, "60")]
    [InlineData(OutputRate.Fps5994, 60000, 1001, "59.94")]
    public void Frame_rates_are_exact_fractions(OutputRate rate, int n, int d, string text)
    {
        Assert.Equal((n, d), OutputFormat.Rate(rate));
        Assert.Equal(text, OutputFormat.RateText(n, d));
    }

    [Fact]
    public void New_settings_start_muted_with_silence_and_no_pointer()
    {
        var s = new Settings();
        Assert.Null(s.AudioSource);
        Assert.False(s.ShowPointer);
        Assert.True(AudioChoice.Silence.IsSilence);
        Assert.Equal(AudioChoice.SilenceKey, AudioChoice.List()[0].Key);
    }
}

public class WindowLabelTests
{
    [Theory]
    [InlineData("Google Chrome", "Inbox (199) - Gmail - Google Chrome", "Google Chrome — Inbox (199) - Gmail")]
    [InlineData("Microsoft Teams", "Chat | Alex Smith | Microsoft Teams", "Microsoft Teams — Chat | Alex Smith")]
    [InlineData("Notepad", "notes.txt - Notepad", "Notepad — notes.txt")]
    [InlineData("ChatGPT", "ChatGPT", "ChatGPT")]
    [InlineData("Photos", "COMPARE.jpg", "Photos — COMPARE.jpg")]
    public void App_name_first_without_the_repeat_at_the_end(string app, string title, string label) =>
        Assert.Equal(label, CaptureSource.WindowLabel(app, title));
}

public class HelpPopupTests
{
    [Fact]   // one help at a time: another "?" replaces it at once, the same "?" again closes it
    public void Clicking_another_question_mark_switches_and_the_same_one_closes()
    {
        Exception? failure = null;
        var t = new Thread(() =>
        {
            try
            {
                using var form = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(100, 100) };
                var a = new Button { Text = "?", Tag = HelpPopup.ButtonTag, Location = new Point(10, 10) };
                var b = new Button { Text = "?", Tag = HelpPopup.ButtonTag, Location = new Point(10, 60) };
                form.Controls.AddRange([a, b]);
                form.Show();
                using var help = new HelpPopup();
                help.Toggle(a, "first");
                Assert.Same(a, help.ShownFor);
                Assert.Equal("first", help.ShownText);
                help.Toggle(b, "second");
                Assert.Same(b, help.ShownFor);
                Assert.Equal("second", help.ShownText);
                Assert.True(help.Top > b.PointToScreen(Point.Empty).Y);   // under the button it belongs to
                help.Toggle(b, "second");
                Assert.Null(help.ShownFor);
                help.Toggle(a, "first");
                Assert.Same(a, help.ShownFor);
            }
            catch (Exception ex) { failure = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        Assert.Null(failure);
    }
}
