// Local receiver check for the "Send a feed" path. Not a Daktronics board test.
//
//   send <W> <H> <seconds> <outDir> [monitor] [camera <url>]
//       Opens a test-pattern window and sends it (or monitor 1) with the app's own NdiFeed as "DPF Test" at W×H,
//       waits until NDI discovery shows the feed, writes its DPF file with the app's DpfFile into outDir.
//       Add "tone" to play a quiet 1 kHz tone (peak 0.1 = −20 dBFS) in the pattern window and send it with
//       "Only this app's sound"; add "mute" to mute the sound halfway through; "pointer" to show the mouse pointer.
//   receive <full NDI name> <seconds> <png> [WxH]
//       With WxH (e.g. 396x192), every received frame must be exactly that size. Exits 1 on any failure: source
//       not found, no picture received, or a frame of the wrong size.
//       A separate NDI receiver (highest bandwidth, BGRA): reports the exact size, pixel format, frame rate,
//       aspect ratio and stride of the frames it gets, the measured frame rate, a few pixel colours, how many
//       transparent (stop) frames arrived, and saves the last opaque frame as a PNG.
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using BoardFeed;

if (args.Length >= 5 && args[0] == "send") return Send(int.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]), args[4], args.Skip(5).Contains("monitor"), args.Skip(5).Contains("2997"),
                                                      args.Skip(5).Contains("tone"), args.Skip(5).Contains("mute"), args.Skip(5).Contains("pointer"), args.Skip(5).Contains("appsound"));
// pattern <seconds> <x> <y> [unaware]: just the test-pattern window at screen position x,y (a DPI-unaware process with
// "unaware"), titled "DPF Scale pattern", for sending from another process with "send ... window DPF Scale pattern"
if (args.Length >= 4 && args[0] == "pattern")
{
    if (args.Contains("unaware")) Application.SetHighDpiMode(HighDpiMode.DpiUnaware);
    var pf = new PatternForm { Text = "DPF Scale pattern", Location = new Point(int.Parse(args[2]), int.Parse(args[3])) };
    var t = new System.Windows.Forms.Timer { Interval = int.Parse(args[1]) * 1000 };
    t.Tick += (_, _) => pf.Close();
    pf.Shown += (_, _) => { t.Start(); Console.WriteLine($"pattern client area {pf.ClientSize.Width} x {pf.ClientSize.Height} (logical)"); };
    Application.Run(pf);
    return 0;
}
if (args.Length >= 3 && args[0] == "bench") return Bench(int.Parse(args[1]), int.Parse(args[2]));
if (args.Length >= 4 && args[0] == "receive") return Receive(args[1], int.Parse(args[2]), args[3], args.Length > 4 ? args[4] : null);
Console.WriteLine("usage: send <W> <H> <seconds> <outDir> [monitor] | receive <full name> <seconds> <png>");
return 2;

static int Send(int w, int h, int seconds, string outDir, bool monitor, bool ntsc, bool tone, bool mute, bool pointer, bool args0AppSound = false)
{
    Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
    var form = new PatternForm();
    System.Media.SoundPlayer? player = null;
    // the tone stops however the run ends (it once kept looping after a crash)
    void StopTone() { try { player?.Stop(); player?.Dispose(); player = null; } catch { } }
    AppDomain.CurrentDomain.UnhandledException += (_, _) => StopTone();
    Application.ThreadException += (_, e) => { StopTone(); Console.WriteLine("ERROR " + e.Exception.Message); form.Close(); };
    form.FormClosed += (_, _) => StopTone();
    var exit = 0;
    form.Shown += async (_, _) =>
    {
        await Task.Delay(500);
        Console.WriteLine($"pattern window client area: {form.ClientSize.Width} x {form.ClientSize.Height} px");
        var cameraUrl = Environment.GetCommandLineArgs().SkipWhile(a => a != "camera").Skip(1).FirstOrDefault();
        var windowTitle = Environment.GetCommandLineArgs().SkipWhile(a => a != "window").Skip(1).FirstOrDefault();
        var source = windowTitle is not null
            ? CaptureSource.List().First(s => s.IsWindow && s.Label.Contains(windowTitle))
            : cameraUrl is not null
            ? CaptureSource.Camera(new SavedCamera { Name = "Test camera", Url = cameraUrl })
            : monitor
            ? CaptureSource.List().First(s => s.IsMonitor)
            : new CaptureSource("pattern", null, Rectangle.Empty, form.Handle, (uint)Environment.ProcessId);
        Console.WriteLine($"source: {(monitor || cameraUrl is not null || windowTitle is not null ? source.Label : "test-pattern window")}");
        var (format, error) = OutputFormat.Create(OutputSize.Custom, ntsc ? OutputRate.Fps2997 : OutputRate.Fps30, w.ToString(), h.ToString());
        if (format is null) { Console.WriteLine("ERROR " + error); exit = 1; form.Close(); return; }
        var options = new FeedOptions(tone || args0AppSound ? AudioChoice.AppOnly : AudioChoice.Silence, pointer, false,
            Environment.GetCommandLineArgs().Contains("region") ? new Rectangle(0, 0, 412, 200) : null,
            new PictureLook(int.TryParse(Environment.GetCommandLineArgs().SkipWhile(a => a != "turn").Skip(1).FirstOrDefault(), out var turn) ? turn : 0,
                            Environment.GetCommandLineArgs().Contains("mirror")));   // "turn 90", "mirror": a webcam's look   // "region": the top-left part, about the board's shape
        NdiFeed feed;
        try { feed = NdiFeed.Start(source, format, "DPF Test", null, options); }
        catch (Exception ex) { Console.WriteLine("ERROR " + ex.Message); exit = 1; form.Close(); return; }
        using var _feed = feed;
        Console.WriteLine($"sound: {feed.Audio.Label}");
        if (tone)
        {
            player = new System.Media.SoundPlayer(new MemoryStream(ToneWav(1000, 0.01)));
            player.PlayLooping();
            Console.WriteLine("playing a quiet 1 kHz tone at peak 0.01 (-40 dBFS)");
        }
        using var finder = new NdiFinder();
        var found = await Task.Run(() => finder.Find(3000));
        var me = found.FirstOrDefault(s => s.Name.EndsWith(" (DPF Test)") && DpfFile.IsFromComputer(s.Name, DpfFile.ThisComputerNames()));
        Console.WriteLine(me is null ? "NOT FOUND on the network" : $"advertised as: {me.Name}");
        if (me is not null)
        {
            Directory.CreateDirectory(outDir);
            File.WriteAllBytes(Path.Combine(outDir, DpfFile.FileName(me.Name)), DpfFile.Bytes(me.Name));
            Console.WriteLine($"wrote {DpfFile.FileName(me.Name)}");
            Console.WriteLine("READY");
        }
        for (var t = 0; t < seconds; t += 2)
        {
            await Task.Delay(2000);
            if (mute && t + 2 >= seconds / 2 && !feed.Muted) { feed.Muted = true; Console.WriteLine($"t={t + 2}s MUTED"); }
            Console.WriteLine($"t={t + 2}s receivers={feed.Receivers} frames={feed.FramesSent} level={feed.AudioLevel:0.000} capture={feed.LastResult} camera={feed.StreamProblem ?? "ok"}");
        }
        StopTone();
        Console.WriteLine($"frames sent: {feed.FramesSent}, receivers at end: {feed.Receivers}, last capture: {feed.LastResult}, error: {feed.Error ?? "none"}");
        // stop off the UI thread: this tool captures its own window, and PrintWindow needs this thread to paint
        await Task.Run(feed.Dispose);   // sends the transparent stop frames
        Console.WriteLine("stopped");
        form.Close();
    };
    Application.Run(form);
    return exit;
}

static unsafe int Receive(string name, int seconds, string png, string? expect)
{
    (int W, int H)? expected = null;
    if (expect is not null)
    {
        var parts = expect.ToLowerInvariant().Split('x');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var ew) || !int.TryParse(parts[1], out var eh))
        { Console.WriteLine($"ERROR expected size should look like 396x192, not {expect}"); return 1; }
        expected = (ew, eh);
    }
    var wrongSize = 0;
    N.SetDllDirectory(NdiFinder.FindRuntimeDir()!);
    if (!N.NDIlib_initialize()) { Console.WriteLine("ERROR NDI init"); return 1; }
    using var finder = new NdiFinder();
    var src = finder.Find(3000).FirstOrDefault(s => s.Name == name);
    if (src is null) { Console.WriteLine($"ERROR source not found: {name}"); return 1; }
    var create = new N.RecvCreateV3
    {
        Name = Marshal.StringToCoTaskMemUTF8(src.Name),
        Url = src.Url is null ? IntPtr.Zero : Marshal.StringToCoTaskMemUTF8(src.Url),
        ColorFormat = 0,          // NDIlib_recv_color_format_BGRX_BGRA
        Bandwidth = 100,          // NDIlib_recv_bandwidth_highest
        AllowVideoFields = 0,
        RecvName = Marshal.StringToCoTaskMemUTF8("ndi-receive check"),
    };
    var recv = N.NDIlib_recv_create_v3(ref create);
    if (recv == IntPtr.Zero) { Console.WriteLine("ERROR recv_create"); return 1; }
    Console.WriteLine($"connected to {src.Name}");

    var shapes = new Dictionary<string, int>();
    var sound = new Dictionary<string, int>();
    long soundSamples = 0;
    int silentBlocks = 0, loudBlocks = 0;
    float peak = 0;
    double firstSound = -1, lastSound = -1;
    int opaque = 0, transparent = 0;
    Bitmap? last = null;
    var clock = Stopwatch.StartNew();
    double firstOpaque = -1, lastOpaque = -1;
    while (clock.Elapsed.TotalSeconds < seconds)
    {
        var f = new N.VideoFrameV2();
        var a = new N.AudioFrameV2();
        var type = N.NDIlib_recv_capture_v2(recv, ref f, ref a, IntPtr.Zero, 1000);
        if (type == 2)
        {
            try
            {
                var key = $"{a.SampleRate} Hz, {a.Channels} channels, stride {a.ChannelStrideInBytes}";
                sound[key] = sound.GetValueOrDefault(key) + 1;
                soundSamples += a.Samples;
                if (firstSound < 0) firstSound = clock.Elapsed.TotalSeconds;
                lastSound = clock.Elapsed.TotalSeconds;
                var blockPeak = 0f;
                for (var ch = 0; ch < a.Channels; ch++)
                    for (var i = 0; i < a.Samples; i++)
                        blockPeak = Math.Max(blockPeak, Math.Abs(((float*)((byte*)a.Data + ch * a.ChannelStrideInBytes))[i]));
                if (blockPeak == 0) silentBlocks++; else loudBlocks++;
                peak = Math.Max(peak, blockPeak);
            }
            finally { N.NDIlib_recv_free_audio_v2(recv, ref a); }
            continue;
        }
        if (type != 1) continue;
        try
        {
            var fourcc = new string(BitConverter.GetBytes(f.FourCC).Select(b => (char)b).ToArray());
            var key = $"{f.Xres} x {f.Yres}  {fourcc}  {f.FrameRateN}/{f.FrameRateD}  aspect {f.PictureAspectRatio:0.####}  stride {f.LineStrideInBytes}  progressive={f.FrameFormatType == 1}";
            shapes[key] = shapes.GetValueOrDefault(key) + 1;
            if (expected is { } e && (f.Xres != e.W || f.Yres != e.H)) wrongSize++;
            var centre = (byte*)f.Data + (f.Yres / 2) * f.LineStrideInBytes + (f.Xres / 2) * 4;
            if (centre[3] == 0 && fourcc == "BGRA") { transparent++; continue; }
            opaque++;
            if (firstOpaque < 0) firstOpaque = clock.Elapsed.TotalSeconds;
            lastOpaque = clock.Elapsed.TotalSeconds;
            last?.Dispose();
            last = new Bitmap(f.Xres, f.Yres, PixelFormat.Format32bppArgb);   // copy: NDI frees f.Data below
            var bd = last.LockBits(new Rectangle(0, 0, f.Xres, f.Yres), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            for (var row = 0; row < f.Yres; row++)
                Buffer.MemoryCopy((byte*)f.Data + row * f.LineStrideInBytes, (byte*)bd.Scan0 + row * bd.Stride, bd.Stride, f.Xres * 4);
            last.UnlockBits(bd);
        }
        finally { N.NDIlib_recv_free_video_v2(recv, ref f); }
    }
    N.NDIlib_recv_destroy(recv);
    foreach (var (k, v) in shapes) Console.WriteLine($"frames: {v,5}  {k}");
    foreach (var (k, v) in sound) Console.WriteLine($"sound blocks: {v,5}  {k}");
    if (sound.Count == 0) Console.WriteLine("sound: none received");
    else
    {
        Console.WriteLine($"sound: {soundSamples} samples per channel over {lastSound - firstSound:0.0} s " +
                          $"(~{soundSamples / Math.Max(0.001, lastSound - firstSound):0} per second); blocks with sound {loudBlocks}, silent {silentBlocks}");
        Console.WriteLine($"sound peak as received (NDI float): {peak:0.000}  (NDI full scale is 10.0; the -40 dBFS test tone should read about 0.1)");
    }
    Console.WriteLine($"opaque frames: {opaque}, transparent frames: {transparent}");
    if (opaque > 1 && lastOpaque > firstOpaque) Console.WriteLine($"measured rate: {(opaque - 1) / (lastOpaque - firstOpaque):0.00} frames/s");
    if (last is not null)
    {
        Console.WriteLine($"last opaque frame: {last.Width} x {last.Height}");
        foreach (var (label, x, y) in new[] { ("left edge", 0, last.Height / 2), ("right edge", last.Width - 1, last.Height / 2),
                                              ("top edge", last.Width / 2, 0), ("centre", last.Width / 2, last.Height / 2) })
        {
            var c = last.GetPixel(x, y);
            Console.WriteLine($"  {label,-10} ({x},{y}): R{c.R} G{c.G} B{c.B} A{c.A}");
        }
        // the picture's extent: first/last columns and rows on the middle lines that aren't black
        int L = -1, R = -1, T = -1, B = -1;
        for (var x = 0; x < last.Width; x++) if (!Black(last.GetPixel(x, last.Height / 2))) { if (L < 0) L = x; R = x; }
        for (var y = 0; y < last.Height; y++) if (!Black(last.GetPixel(last.Width / 2, y))) { if (T < 0) T = y; B = y; }
        Console.WriteLine($"picture area (non-black on middle lines): x {L}..{R} ({R - L + 1} wide), y {T}..{B} ({B - T + 1} high)");
        last.Save(png, ImageFormat.Png);
        Console.WriteLine($"saved {png}");
    }
    var pass = opaque > 0 && wrongSize == 0;
    if (opaque == 0) Console.WriteLine("FAIL: no picture received");
    if (expected is { } want)
        Console.WriteLine(wrongSize == 0 ? $"SIZE CHECK PASS: every frame was {want.W} x {want.H}" : $"SIZE CHECK FAIL: {wrongSize} frame(s) were not {want.W} x {want.H}");
    Console.WriteLine(pass ? "RESULT: PASS" : "RESULT: FAIL");
    return pass ? 0 : 1;
}

static bool Black(Color c) => c.R < 16 && c.G < 16 && c.B < 16;

/// <summary>One second of a stereo sine tone as a 48 kHz 16-bit WAV, at the given peak (0–1).</summary>
static byte[] ToneWav(int hz, double peak)
{
    const int rate = 48000;
    var ms = new MemoryStream();
    var w = new BinaryWriter(ms);
    var bytes = rate * 4;
    w.Write("RIFF"u8.ToArray()); w.Write(36 + bytes); w.Write("WAVEfmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)2);
    w.Write(rate); w.Write(rate * 4); w.Write((short)4); w.Write((short)16); w.Write("data"u8.ToArray()); w.Write(bytes);
    for (var i = 0; i < rate; i++)
    {
        var v = (short)Math.Round(Math.Sin(2 * Math.PI * hz * i / rate) * peak * 32767);
        w.Write(v); w.Write(v);
    }
    return ms.ToArray();
}

/// <summary>A known picture: blue, an 8-pixel red border, a white circle. Its edges show clipping or stretching.</summary>
// bench <W> <H>: how long capturing monitor 1 into W x H takes per frame (no NDI), 60 frames
static int Bench(int w, int h)
{
    Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
    var source = CaptureSource.List().First(s => s.IsMonitor);
    Console.WriteLine($"source: {source.Label} -> {w} x {h}");
    using var cap = new ScreenCapture(source, w, h);
    for (var i = 0; i < 5; i++) cap.Capture();   // warm up
    var clock = System.Diagnostics.Stopwatch.StartNew();
    const int n = 60;
    for (var i = 0; i < n; i++) cap.Capture();
    Console.WriteLine($"capture: {clock.Elapsed.TotalMilliseconds / n:0.0} ms per frame ({n / clock.Elapsed.TotalSeconds:0} frames/s max)");
    var b = source.MonitorBounds;
    var screen = BenchGdi.GetDC(IntPtr.Zero);
    var dc = BenchGdi.CreateCompatibleDC(screen);
    var full = BenchGdi.CreateCompatibleBitmap(screen, b.Width, b.Height);
    BenchGdi.SelectObject(dc, full);
    var dc2 = BenchGdi.CreateCompatibleDC(screen);
    var small = BenchGdi.CreateCompatibleBitmap(screen, w, h);
    BenchGdi.SelectObject(dc2, small);
    void Time(string what, Action act)
    {
        for (var i = 0; i < 3; i++) act();
        var c = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < n; i++) act();
        BenchGdi.GdiFlush();
        Console.WriteLine($"{what}: {c.Elapsed.TotalMilliseconds / n:0.0} ms");
    }
    var srcBuf = System.Runtime.InteropServices.Marshal.AllocHGlobal(b.Width * b.Height * 4);
    var dstBuf = System.Runtime.InteropServices.Marshal.AllocHGlobal(w * h * 4);
    Time("ImageScaler full -> output", () => ImageScaler.Scale(srcBuf, b.Width * 4, new Rectangle(0, 0, b.Width, b.Height), dstBuf, w * 4, new Rectangle(0, 0, w, h)));
    Time("BitBlt screen -> full-size bitmap", () => BenchGdi.BitBlt(dc, 0, 0, b.Width, b.Height, screen, b.X, b.Y, 0x00CC0020));
    BenchGdi.SetStretchBltMode(dc2, 4);
    Time("HALFTONE full-size bitmap -> output", () => BenchGdi.StretchBlt(dc2, 0, 0, w, h, dc, 0, 0, b.Width, b.Height, 0x00CC0020));
    Time("HALFTONE screen -> output", () => BenchGdi.StretchBlt(dc2, 0, 0, w, h, screen, b.X, b.Y, b.Width, b.Height, 0x00CC0020));
    BenchGdi.SetStretchBltMode(dc2, 3);
    Time("COLORONCOLOR screen -> output", () => BenchGdi.StretchBlt(dc2, 0, 0, w, h, screen, b.X, b.Y, b.Width, b.Height, 0x00CC0020));
    return 0;
}

static class BenchGdi
{
    [System.Runtime.InteropServices.DllImport("user32")] public static extern IntPtr GetDC(IntPtr h);
    [System.Runtime.InteropServices.DllImport("gdi32")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32")] public static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [System.Runtime.InteropServices.DllImport("gdi32")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [System.Runtime.InteropServices.DllImport("gdi32")] public static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, uint rop);
    [System.Runtime.InteropServices.DllImport("gdi32")] public static extern bool StretchBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, int sw, int sh, uint rop);
    [System.Runtime.InteropServices.DllImport("gdi32")] public static extern int SetStretchBltMode(IntPtr dc, int m);
    [System.Runtime.InteropServices.DllImport("gdi32")] public static extern bool GdiFlush();
}

sealed class PatternForm : Form
{
    // BF_DEMO=1: a simple scoreboard graphic instead of the test pattern, for the website's screenshots
    private static readonly bool Demo = Environment.GetEnvironmentVariable("BF_DEMO") == "1";

    public PatternForm()
    {
        Text = Demo ? "Tonight's Game" : "DPF Test pattern";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(40, 40);
        ClientSize = new Size(800, 400);
        DoubleBuffered = true;
        var t = new System.Windows.Forms.Timer { Interval = 100 };
        t.Tick += (_, _) => Invalidate();
        t.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var r = ClientRectangle;
        if (Demo) { DrawScoreboard(g, r); return; }
        g.Clear(Color.FromArgb(0, 0, 160));
        using var red = new Pen(Color.Red, 8) { Alignment = System.Drawing.Drawing2D.PenAlignment.Inset };
        g.DrawRectangle(red, r);
        var d = Math.Min(r.Width, r.Height) * 3 / 4;
        g.FillEllipse(Brushes.White, (r.Width - d) / 2, (r.Height - d) / 2, d, d);
        g.DrawString(DateTime.Now.ToString("HH:mm:ss.f"), new Font("Segoe UI", 20), Brushes.Black, r.Width / 2 - 70, r.Height / 2 - 18);
    }

    /// <summary>A made-up scoreboard: two teams, the score, the period and the clock.</summary>
    private static void DrawScoreboard(Graphics g, Rectangle r)
    {
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.FromArgb(12, 18, 32));
        using var navy = new SolidBrush(Color.FromArgb(18, 42, 71));
        using var home = new SolidBrush(Color.FromArgb(0xC6, 0x28, 0x28));
        using var away = new SolidBrush(Color.FromArgb(0x1E, 0x6F, 0xD9));
        using var gold = new SolidBrush(Color.FromArgb(0xFF, 0xB0, 0x20));
        var half = r.Width / 2;
        g.FillRectangle(home, 0, 0, half, 70);
        g.FillRectangle(away, half, 0, r.Width - half, 70);
        using var teamFont = new Font("Segoe UI Semibold", 30);
        using var scoreFont = new Font("Segoe UI", 120, FontStyle.Bold);
        using var smallFont = new Font("Segoe UI Semibold", 26);
        var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString("HOME", teamFont, Brushes.White, new RectangleF(0, 0, half, 70), center);
        g.DrawString("AWAY", teamFont, Brushes.White, new RectangleF(half, 0, r.Width - half, 70), center);
        g.DrawString("21", scoreFont, Brushes.White, new RectangleF(0, 70, half, 230), center);
        g.DrawString("14", scoreFont, Brushes.White, new RectangleF(half, 70, r.Width - half, 230), center);
        g.FillRectangle(navy, 0, 300, r.Width, r.Height - 300);
        var clock = TimeSpan.FromSeconds(151 - (int)(DateTime.Now.TimeOfDay.TotalSeconds % 151));
        g.DrawString($"4th  {clock.Minutes}:{clock.Seconds:00}", smallFont, gold, new RectangleF(0, 300, r.Width, 50), center);
        g.DrawString("GO TEAM!", smallFont, Brushes.White, new RectangleF(0, 345, r.Width, 50), center);
    }
}

static class N
{
    const string Dll = NdiFinder.RuntimeDll;
    [DllImport("kernel32", CharSet = CharSet.Unicode)] internal static extern bool SetDllDirectory(string p);
    [StructLayout(LayoutKind.Sequential)]
    internal struct RecvCreateV3 { internal IntPtr Name; internal IntPtr Url; internal int ColorFormat; internal int Bandwidth; internal byte AllowVideoFields; internal IntPtr RecvName; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct VideoFrameV2
    {
        internal int Xres; internal int Yres; internal int FourCC; internal int FrameRateN; internal int FrameRateD;
        internal float PictureAspectRatio; internal int FrameFormatType; internal long Timecode; internal IntPtr Data;
        internal int LineStrideInBytes; internal IntPtr Metadata; internal long Timestamp;
    }
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.U1)] internal static extern bool NDIlib_initialize();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern IntPtr NDIlib_recv_create_v3(ref RecvCreateV3 c);
    [StructLayout(LayoutKind.Sequential)]
    internal struct AudioFrameV2
    {
        internal int SampleRate; internal int Channels; internal int Samples; internal long Timecode; internal IntPtr Data;
        internal int ChannelStrideInBytes; internal IntPtr Metadata; internal long Timestamp;
    }
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int NDIlib_recv_capture_v2(IntPtr r, ref VideoFrameV2 v, ref AudioFrameV2 a, IntPtr m, uint timeoutMs);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void NDIlib_recv_free_audio_v2(IntPtr r, ref AudioFrameV2 a);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void NDIlib_recv_free_video_v2(IntPtr r, ref VideoFrameV2 v);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void NDIlib_recv_destroy(IntPtr r);
}


