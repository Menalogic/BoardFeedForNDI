using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace BoardFeed;

/// <summary>
/// Something on this PC that can be sent as a feed: a whole monitor (found again by its device name, so it follows
/// resolution and layout changes), or one app window's inside (no title bar), tied to the window and its process.
/// </summary>
public sealed record CaptureSource(string Label, string? MonitorDevice, Rectangle MonitorBounds, IntPtr Window, uint ProcessId = 0,
                                   string App = "", string? StreamUrl = null)
{
    public bool IsMonitor => MonitorDevice is not null;
    /// <summary>A camera stream (e.g. a Hudl camera's RTSP or RTMP address), read with FFmpeg.</summary>
    public bool IsStream => StreamUrl is not null;
    /// <summary>An app window (not a monitor or camera).</summary>
    public static readonly CaptureSource Pattern = new("Test pattern", null, Rectangle.Empty, IntPtr.Zero);
    public bool IsPattern => this == Pattern;
    public bool IsWindow => !IsMonitor && !IsStream && !IsPattern;
    public override string ToString() => Label;

    /// <summary>A webcam (found automatically) as a source.</summary>
    public static CaptureSource Webcam(Webcams.Device d) => new($"Webcam: {d.Label}", null, Rectangle.Empty, IntPtr.Zero, 0, "", d.Address);

    /// <summary>A webcam (not a camera stream you added).</summary>
    public bool IsWebcam => Webcams.IsWebcam(StreamUrl);

    /// <summary>A saved camera stream as a source.</summary>
    public static CaptureSource Camera(SavedCamera c) => new($"Camera: {c.Name}", null, Rectangle.Empty, IntPtr.Zero, 0, "", c.FullUrl() ?? c.Url);

    /// <summary>The label without the "Window:" or "Camera:" kind, for the grouped list under its heading.</summary>
    public string ShortLabel =>
        IsWindow && Label.StartsWith("Window: ") ? Label["Window: ".Length..] :
        IsStream && Label.StartsWith("Camera: ") ? Label["Camera: ".Length..] :
        IsStream && Label.StartsWith("Webcam: ") ? Label["Webcam: ".Length..] : Label;

    /// <summary>What a chosen part (Region of Interest) is remembered under: the monitor, or the app (so a part chosen
    /// in Chrome stays when the tab, and so the window's title, changes).</summary>
    public string RegionKey => IsMonitor ? $"monitor:{MonitorDevice}" : IsStream ? $"camera:{CameraUrl.RegionId(StreamUrl!)}" : $"app:{(App.Length > 0 ? App : ShortLabel)}";

    /// <summary>True when this is the same monitor or window as <paramref name="other"/> (labels can change).</summary>
    public bool SameAs(CaptureSource other) =>
        IsPattern ? other.IsPattern : IsMonitor ? MonitorDevice == other.MonitorDevice :
        IsStream ? StreamUrl == other.StreamUrl && Label == other.Label :
        other.IsWindow && Window == other.Window && ProcessId == other.ProcessId;

    /// <summary>The monitors, then the app windows that are open and visible, in plain words.</summary>
    public static IReadOnlyList<CaptureSource> List()
    {
        var list = new List<CaptureSource>();
        foreach (var s in Screen.AllScreens.OrderBy(s => MonitorNumber(s.DeviceName)))
            list.Add(new CaptureSource($"Monitor {MonitorNumber(s.DeviceName)}: {s.Bounds.Width} × {s.Bounds.Height}{(s.Primary ? " (main)" : "")}",
                                       s.DeviceName, s.Bounds, IntPtr.Zero));
        var ownPid = (uint)Environment.ProcessId;
        var windows = new List<CaptureSource>();
        var appNames = new Dictionary<uint, string>();
        Win32.EnumWindows((hwnd, _) =>
        {
            if (IsAppWindow(hwnd, ownPid, out var title, out var pid))
            {
                if (!appNames.TryGetValue(pid, out var app)) appNames[pid] = app = AppName(pid);
                windows.Add(new CaptureSource($"Window: {WindowLabel(app, title)}", null, Rectangle.Empty, hwnd, pid, app));
            }
            return true;
        }, IntPtr.Zero);
        // Window titles alone cannot distinguish two instances showing the same document.
        list.AddRange(Disambiguate(windows)
                             .OrderBy(w => w.Label, StringComparer.CurrentCultureIgnoreCase));
        return list;
    }

    /// <summary>"Google Chrome — Inbox (199) - Gmail": the app's name first, then the title without the app name
    /// that many apps add at the end (" - Google Chrome"). For a browser the title is the tab in front.</summary>
    internal static IEnumerable<CaptureSource> Disambiguate(IEnumerable<CaptureSource> windows) =>
        windows.GroupBy(w => w.Label, StringComparer.CurrentCultureIgnoreCase)
            .SelectMany(g => g.Count() == 1 ? g.AsEnumerable() : g.Select(w => w with { OriginalTitle = w.Label, Label = $"{w.Label}  [{w.Window:X}]" }));

    // The picker shows a handle for identical titles. That handle can be recycled
    // by Windows and must never identify a window across sessions.
    private string? OriginalTitle { get; init; }
    private const string ChooseWindow = "choose-window-manually";
    internal string SavedKey => OriginalTitle != null ? ChooseWindow : MonitorDevice ?? Label;

    internal static int ResolveSaved(IReadOnlyList<CaptureSource> sources, string? key, out bool ambiguous)
    {
        ambiguous = false;
        if (key == null) return -1;
        // Older previews persisted the picker suffix, including the temporary HWND.
        if (key == ChooseWindow || (key.StartsWith("Window: ", StringComparison.Ordinal) &&
            Regex.IsMatch(key, @"  \[[0-9A-Fa-f]+\]$")))
        {
            ambiguous = true;
            return -1;
        }
        var match = -1;
        for (var i = 0; i < sources.Count; i++)
        {
            var source = sources[i];
            if (source.OriginalTitle != null && string.Equals(source.OriginalTitle, key, StringComparison.CurrentCultureIgnoreCase))
            {
                ambiguous = true;
                return -1;
            }
            if (source.SavedKey != key) continue;
            if (match >= 0) { ambiguous = true; return -1; }
            match = i;
        }
        return match;
    }

    public static string WindowLabel(string app, string title)
    {
        foreach (var sep in new[] { " - ", " — ", " – ", " | " })
            if (title.EndsWith(sep + app, StringComparison.OrdinalIgnoreCase)) { title = title[..^(sep.Length + app.Length)].TrimEnd(); break; }
        return title.Length == 0 || string.Equals(title, app, StringComparison.OrdinalIgnoreCase) ? app : $"{app} — {title}";
    }

    /// <summary>The app's own name ("Google Chrome", "Microsoft Teams") from its program file, else the program's
    /// file name ("chrome").</summary>
    private static string AppName(uint pid)
    {
        try
        {
            var handle = Win32.OpenProcess(Win32.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (handle != IntPtr.Zero)
            {
                try
                {
                    var path = new StringBuilder(1024);
                    var size = path.Capacity;
                    if (Win32.QueryFullProcessImageName(handle, 0, path, ref size))
                    {
                        var info = FileVersionInfo.GetVersionInfo(path.ToString());
                        var name = info.FileDescription?.Trim();
                        if (string.IsNullOrEmpty(name) || name.Length > 40) name = info.ProductName?.Trim();
                        if (!string.IsNullOrEmpty(name) && name.Length <= 40) return name;
                        return Path.GetFileNameWithoutExtension(path.ToString());
                    }
                }
                finally { Win32.CloseHandle(handle); }
            }
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch (Exception) { return "App"; }
    }

    /// <summary>"\\.\DISPLAY2" → 2, the number Windows uses for that display in most cases.</summary>
    public static int MonitorNumber(string deviceName)
    {
        var m = Regex.Match(deviceName, @"(\d+)\s*$");
        return m.Success && int.TryParse(m.Groups[1].Value, out var n) ? n : 0;
    }

    private static bool IsAppWindow(IntPtr hwnd, uint ownPid, out string title, out uint pid)
    {
        title = "";
        pid = 0;
        if (!Win32.IsWindowVisible(hwnd) || Win32.GetWindow(hwnd, Win32.GW_OWNER) != IntPtr.Zero) return false;
        if ((Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE).ToInt64() & Win32.WS_EX_TOOLWINDOW) != 0) return false;
        if (Win32.DwmGetWindowAttribute(hwnd, Win32.DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        var cls = new StringBuilder(64);
        Win32.GetClassName(hwnd, cls, cls.Capacity);
        if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd") return false;   // the desktop and taskbar
        if (!Win32.GetClientRect(hwnd, out var rc) || rc.Right - rc.Left < 16 || rc.Bottom - rc.Top < 16)
            if (!Win32.IsIconic(hwnd)) return false;                                        // nothing to show
        var length = Win32.GetWindowTextLength(hwnd);
        if (length == 0) return false;
        var sb = new StringBuilder(length + 1);
        Win32.GetWindowText(hwnd, sb, sb.Capacity);
        title = sb.ToString().Trim();
        if (title.Length == 0) return false;
        Win32.GetWindowThreadProcessId(hwnd, out pid);
        return pid != ownPid;
    }
}

/// <summary>What happened when a frame was captured. Anything but Ok and Gone keeps the last picture.</summary>
/// <summary>What happened when a frame was captured. Anything but Ok and Gone keeps the last picture.
/// StreamWaiting: a camera stream has no new picture (connecting, or it dropped out and is reconnecting).</summary>
public enum CaptureResult { Ok, Minimized, NotResponding, Failed, Gone, StreamWaiting }

/// <summary>
/// Captures a monitor or window with GDI and scales it into an exact Width × Height BGRA picture that keeps the
/// source's proportions (centred, black around it). The picture lives in a DIB section: <see cref="Bits"/> is valid
/// until disposal, rows top to bottom, <see cref="Stride"/> = Width × 4.
/// </summary>
public sealed class ScreenCapture : IDisposable
{
    private const int MonitorCheckEveryFrames = 15;   // about twice a second at 30 frames a second
    private readonly CaptureSource _source;
    private IntPtr _outDc, _outBitmap, _outOld;      // the picture that's sent (Bits)
    private IntPtr _workDc, _workBitmap, _workOld;   // each new picture is drawn here first, copied out only if it worked
    private IntPtr _workBits;
    private IntPtr _winDc, _winBitmap, _winOld, _winBits;
    private int _winW, _winH;
    private CameraStream? _stream;      // a camera source: the shared reader
    private long _streamPicture = -1;   // the camera picture already in the window buffer
    private IntPtr _rawBits;            // a camera's picture as it arrives, before turning and mirroring
    private int _rawW, _rawH;
    private PictureLook _shownLook;     // the look the window buffer has now

    /// <summary>A webcam's turn and mirror (see <see cref="PictureLook"/>); can change while capturing.</summary>
    public PictureLook Look { get; set; } = PictureLook.None;
    private Rectangle _monitorBounds;
    private int _framesSinceMonitorCheck;
    private bool _disposed;

    public int Width { get; }
    public int Height { get; }
    public int Stride => Width * 4;
    public IntPtr Bits { get; }

    /// <summary>Draw the mouse pointer into the picture when it's over the source.</summary>
    public bool ShowPointer { get; set; }

    /// <summary>The part of the source to send (Region of Interest), in the source's pixels; null for all of it.
    /// Set it before capturing starts.</summary>
    public Rectangle? Region { get; init; }

    /// <summary>True when the chosen part didn't fit the source on the last capture (e.g. the window got smaller),
    /// so less of it, or all of the source, was sent.</summary>
    public bool RegionClipped { get; private set; }

    /// <summary>True when almost none of the chosen part is left in the source. Then nothing new is sent (the last
    /// picture stays): widening to the whole window could put something on the board that the part was hiding.</summary>
    public bool RegionLost { get; private set; }

    private bool PartLost((Rectangle Area, bool Clipped) use, Size source) =>
        RegionLost = Region is { } r && RegionMath.IsLost(r, source);
    private IntPtr _pointerHandle;
    private (int X, int Y) _pointerHotspot;

    /// <summary>Why the last capture returned Gone, in plain words.</summary>
    public string? GoneReason { get; private set; }

    /// <summary>For a camera: why there's no new picture (connecting, can't reach it…), or null.</summary>
    public string? StreamProblem => _stream?.Problem;

    public ScreenCapture(CaptureSource source, int width, int height)
    {
        _source = source;
        _monitorBounds = source.MonitorBounds;
        Width = width;
        Height = height;
        try
        {
            _outDc = Win32.CreateCompatibleDC(IntPtr.Zero);
            if (_outDc == IntPtr.Zero) throw new InvalidOperationException("Windows couldn't start the capture.");
            _outBitmap = CreateDib(_outDc, width, height, out var bits);
            Bits = bits;
            _outOld = Win32.SelectObject(_outDc, _outBitmap);
            Win32.PatBlt(_outDc, 0, 0, width, height, Win32.BLACKNESS);
            MakeOpaque(Bits);
            _workDc = Win32.CreateCompatibleDC(IntPtr.Zero);
            if (_workDc == IntPtr.Zero) throw new InvalidOperationException("Windows couldn't start the capture.");
            _workBitmap = CreateDib(_workDc, width, height, out _workBits);
            _workOld = Win32.SelectObject(_workDc, _workBitmap);
            Win32.SetStretchBltMode(_workDc, Win32.HALFTONE);
            Win32.SetBrushOrgEx(_workDc, 0, 0, IntPtr.Zero);
        }
        catch
        {
            FreeOutput();
            throw;
        }
    }

    private bool _patternReady;
    /// <summary>Fills <see cref="Bits"/> with the next picture.</summary>
    public CaptureResult Capture()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_source.IsPattern)
        {
            if (!_patternReady) { ProgramOutput.TestCard(Bits, Width, Height); MakeOpaque(Bits); _patternReady = true; }
            return CaptureResult.Ok;
        }
        return _source.IsMonitor ? CaptureMonitor() : _source.IsStream ? CaptureStream() : CaptureWindow();
    }

    /// <summary>A camera: the newest picture from its stream, fitted (or its chosen part) like any other source. Until
    /// the first picture, and while it's reconnecting, the last picture stays.</summary>
    private CaptureResult CaptureStream()
    {
        _stream ??= CameraStream.Open(_source.StreamUrl!);
        var have = _streamPicture;
        var got = _stream.CopyTo(have, EnsureRawBuffer);
        if (got is not { } picture) return CaptureResult.StreamWaiting;
        var look = Look;
        if (picture.Number != have || look != _shownLook || _winDc == IntPtr.Zero)
        {
            // turned and mirrored into the window buffer (a plain copy when neither is set)
            var (w, h) = look.Size(_rawW, _rawH);
            EnsureWindowBuffer(w, h);
            look.Apply(_rawBits, _rawW, _rawH, _winBits);
            _shownLook = look;
        }
        _streamPicture = picture.Number;
        var source = new Size(_winW, _winH);
        var use = RegionMath.Use(Region, source);
        var (part, clipped) = use;
        RegionClipped = clipped;
        if (PartLost(use, source)) return CaptureResult.Failed;
        if (!Draw(part, Point.Empty)) return CaptureResult.Failed;
        return _stream.Age > 2 ? CaptureResult.StreamWaiting : CaptureResult.Ok;
    }

    private CaptureResult CaptureMonitor()
    {
        if (++_framesSinceMonitorCheck >= MonitorCheckEveryFrames || _monitorBounds.IsEmpty)
        {
            _framesSinceMonitorCheck = 0;
            var now = Win32.MonitorBounds(_source.MonitorDevice!);
            if (now is null) { GoneReason = "The monitor was disconnected, so the feed stopped."; return CaptureResult.Gone; }
            _monitorBounds = now.Value;   // follows resolution, scaling and layout changes
        }
        var whole = _monitorBounds;
        var use = RegionMath.Use(Region, whole.Size);
        var (part, clipped) = use;
        RegionClipped = clipped;
        if (PartLost(use, whole.Size)) return CaptureResult.Failed;
        var b = new Rectangle(whole.X + part.X, whole.Y + part.Y, part.Width, part.Height);
        // a plain copy of the part at full size (fast), then ImageScaler shrinks it on all cores; GDI's HALFTONE
        // stretch straight from the screen took about twice as long and held slower PCs under 30 frames a second
        EnsureWindowBuffer(b.Width, b.Height);
        var screen = Win32.GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) return CaptureResult.Failed;
        try { if (!Win32.BitBlt(_winDc, 0, 0, b.Width, b.Height, screen, b.X, b.Y, Win32.SRCCOPY)) return CaptureResult.Failed; }
        finally { Win32.ReleaseDC(IntPtr.Zero, screen); }
        return Draw(new Rectangle(0, 0, b.Width, b.Height), b.Location) ? CaptureResult.Ok : CaptureResult.Failed;
    }

    private CaptureResult CaptureWindow()
    {
        var hwnd = _source.Window;
        if (!Win32.IsWindow(hwnd) || Win32.GetWindowThreadProcessId(hwnd, out var pid) == 0 || pid != _source.ProcessId)
        {
            GoneReason = "The window was closed, so the feed stopped.";
            return CaptureResult.Gone;
        }
        if (Win32.IsIconic(hwnd)) return CaptureResult.Minimized;
        if (Win32.IsHungAppWindow(hwnd)) return CaptureResult.NotResponding;   // PrintWindow could wait on it
        if (!Win32.GetClientRect(hwnd, out var rc) || rc.Right - rc.Left <= 0 || rc.Bottom - rc.Top <= 0) return CaptureResult.Failed;
        EnsureWindowBuffer(rc.Right - rc.Left, rc.Bottom - rc.Top);
        // PW_RENDERFULLCONTENT also gets apps that draw with the GPU (browsers, video players) and windows behind others
        if (!Win32.PrintWindow(hwnd, _winDc, Win32.PW_CLIENTONLY | Win32.PW_RENDERFULLCONTENT)) return CaptureResult.Failed;
        var origin = new Win32.Point();
        Win32.ClientToScreen(hwnd, ref origin);
        // an app that doesn't know about display scaling draws at its unscaled size into the top-left of the buffer:
        // only that much is the picture (the rest would be black on the board)
        var drawn = Win32.DrawnSize(hwnd, _winW, _winH);
        var use = RegionMath.Use(Region, drawn);
        var (part, clipped) = use;
        RegionClipped = clipped;
        if (PartLost(use, drawn)) return CaptureResult.Failed;
        return Draw(part, new Point(origin.X + part.X, origin.Y + part.Y)) ? CaptureResult.Ok : CaptureResult.Failed;
    }

    /// <summary>Scales <paramref name="part"/> of the full-size source picture (the window buffer) into the work buffer,
    /// fitted with black bars, and only then copies it to the picture that's sent. A failed capture never gets here,
    /// so the board never gets a black or half-drawn frame.</summary>
    /// <param name="screenOrigin">Where the part's top-left corner is on the screen, to place the pointer.</param>
    private unsafe bool Draw(Rectangle part, Point screenOrigin)
    {
        if (_winBits == IntPtr.Zero || part.Width <= 0 || part.Height <= 0) return false;
        var (w, h) = (part.Width, part.Height);
        var fit = OutputFormat.Fit(w, h, Width, Height);
        if (fit.Width != Width || fit.Height != Height) Win32.PatBlt(_workDc, 0, 0, Width, Height, Win32.BLACKNESS);
        Win32.GdiFlush();   // the copy into the source buffer and the black bars are finished before the pixels are read
        ImageScaler.Scale(_winBits, _winW * 4, part, _workBits, Width * 4, new Rectangle(fit.X, fit.Y, fit.Width, fit.Height));
        if (ShowPointer && !_source.IsStream) DrawPointer(screenOrigin, w, h, fit);
        MakeOpaque(_workBits);
        var bytes = (long)Width * Height * 4;
        Buffer.MemoryCopy((void*)_workBits, (void*)Bits, bytes, bytes);
        return true;
    }

    /// <summary>Draws the pointer scaled with the picture (at least 12 pixels, so it stays visible on small boards).</summary>
    private void DrawPointer(Point origin, int sourceW, int sourceH, (int X, int Y, int Width, int Height) fit)
    {
        var info = new Win32.CursorInfo { Size = Marshal.SizeOf<Win32.CursorInfo>() };
        if (!Win32.GetCursorInfo(ref info) || (info.Flags & 1) == 0 || info.Cursor == IntPtr.Zero) return;   // hidden
        var px = info.X - origin.X;
        var py = info.Y - origin.Y;
        if (px < 0 || py < 0 || px >= sourceW || py >= sourceH) return;   // not over the source
        if (info.Cursor != _pointerHandle)
        {
            _pointerHandle = info.Cursor;
            _pointerHotspot = (0, 0);
            if (Win32.GetIconInfo(info.Cursor, out var icon))
            {
                _pointerHotspot = (icon.HotspotX, icon.HotspotY);
                if (icon.Mask != IntPtr.Zero) Win32.DeleteObject(icon.Mask);
                if (icon.Color != IntPtr.Zero) Win32.DeleteObject(icon.Color);
            }
        }
        var cursorPx = Math.Max(16, Win32.GetSystemMetrics(Win32.SM_CXCURSOR));
        var scale = (double)fit.Width / sourceW;
        var size = Math.Max(12, (int)Math.Round(cursorPx * scale));
        var s = (double)size / cursorPx;
        var dx = fit.X + (int)Math.Round(px * scale - _pointerHotspot.X * s);
        var dy = fit.Y + (int)Math.Round(py * scale - _pointerHotspot.Y * s);
        Win32.DrawIconEx(_workDc, dx, dy, info.Cursor, size, size, 0, IntPtr.Zero, Win32.DI_NORMAL);
    }

    /// <summary>GDI leaves the alpha byte at 0, which NDI would treat as see-through: set every pixel fully opaque.</summary>
    private unsafe void MakeOpaque(IntPtr bits)
    {
        Win32.GdiFlush();
        var pixels = new Span<uint>((void*)bits, Width * Height);
        foreach (ref var p in pixels) p |= 0xFF000000;
    }

    private void EnsureWindowBuffer(int w, int h)
    {
        if (_winDc != IntPtr.Zero && w == _winW && h == _winH) return;
        FreeWindowBuffer();
        var dc = Win32.CreateCompatibleDC(IntPtr.Zero);
        if (dc == IntPtr.Zero) throw new InvalidOperationException("Windows couldn't make a picture buffer for the capture.");
        try { _winBitmap = CreateDib(dc, w, h, out _winBits); }
        catch { Win32.DeleteDC(dc); throw; }
        _winDc = dc;
        _winOld = Win32.SelectObject(_winDc, _winBitmap);
        _winW = w;
        _winH = h;
    }

    /// <summary>The buffer a camera picture of <paramref name="w"/> × <paramref name="h"/> arrives in.</summary>
    private IntPtr EnsureRawBuffer(int w, int h)
    {
        if (_rawBits != IntPtr.Zero && w == _rawW && h == _rawH) return _rawBits;
        if (_rawBits != IntPtr.Zero) Marshal.FreeHGlobal(_rawBits);
        _rawBits = Marshal.AllocHGlobal((nint)w * h * 4);
        (_rawW, _rawH) = (w, h);
        return _rawBits;
    }

    private void FreeWindowBuffer()
    {
        if (_winDc == IntPtr.Zero) return;
        Win32.SelectObject(_winDc, _winOld);
        Win32.DeleteObject(_winBitmap);
        Win32.DeleteDC(_winDc);
        _winDc = _winBitmap = _winOld = _winBits = IntPtr.Zero;
        _streamPicture = -1;
    }

    private void FreeOutput()
    {
        if (_workDc != IntPtr.Zero && _workOld != IntPtr.Zero) Win32.SelectObject(_workDc, _workOld);
        if (_workBitmap != IntPtr.Zero) Win32.DeleteObject(_workBitmap);
        if (_workDc != IntPtr.Zero) Win32.DeleteDC(_workDc);
        _workDc = _workBitmap = _workOld = _workBits = IntPtr.Zero;
        if (_outDc != IntPtr.Zero && _outOld != IntPtr.Zero) Win32.SelectObject(_outDc, _outOld);
        if (_outBitmap != IntPtr.Zero) Win32.DeleteObject(_outBitmap);
        if (_outDc != IntPtr.Zero) Win32.DeleteDC(_outDc);
        _outDc = _outBitmap = _outOld = IntPtr.Zero;
    }

    private static IntPtr CreateDib(IntPtr dc, int w, int h, out IntPtr bits)
    {
        var info = new Win32.BitmapInfoHeader
        {
            Size = (uint)Marshal.SizeOf<Win32.BitmapInfoHeader>(), Width = w, Height = -h, // negative: rows top to bottom
            Planes = 1, BitCount = 32, Compression = 0,
        };
        var bmp = Win32.CreateDIBSection(dc, ref info, 0, out bits, IntPtr.Zero, 0);
        if (bmp == IntPtr.Zero || bits == IntPtr.Zero) throw new InvalidOperationException("Windows couldn't make a picture buffer for the capture.");
        return bmp;
    }

    /// <summary>A still picture of the whole source at its own size, for choosing a part of it. Null if it can't be
    /// captured (closed, minimized or not responding).</summary>
    public static Bitmap? Grab(CaptureSource source, PictureLook look = default)
    {
        try
        {
            if (source.IsStream)
            {
                var stream = CameraStream.Open(source.StreamUrl!);
                try
                {
                    var still = stream.Still(TimeSpan.FromSeconds(3.5));
                    if (still is not null) look.Apply(still);   // the same turn and mirror as the feed, so the part matches
                    return still;
                }
                finally { stream.Release(); }
            }
            if (source.IsMonitor)
            {
                if (Win32.MonitorBounds(source.MonitorDevice!) is not { } b) return null;
                var shot = new Bitmap(b.Width, b.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                using var g = Graphics.FromImage(shot);
                g.CopyFromScreen(b.Location, Point.Empty, b.Size);
                return shot;
            }
            var hwnd = source.Window;
            if (!Win32.IsWindow(hwnd) || Win32.IsIconic(hwnd) || Win32.IsHungAppWindow(hwnd)) return null;
            // the same app as when the list was made (Windows can reuse a closed window's handle)
            if (source.ProcessId != 0 && (Win32.GetWindowThreadProcessId(hwnd, out var pid) == 0 || pid != source.ProcessId)) return null;
            if (!Win32.GetClientRect(hwnd, out var rc) || rc.Right <= 0 || rc.Bottom <= 0) return null;
            var bmp = new Bitmap(rc.Right, rc.Bottom, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(bmp))
            {
                var dc = g.GetHdc();
                try { if (!Win32.PrintWindow(hwnd, dc, Win32.PW_CLIENTONLY | Win32.PW_RENDERFULLCONTENT)) { bmp.Dispose(); return null; } }
                finally { g.ReleaseHdc(dc); }
            }
            // the same picture the feed uses: an app that ignores display scaling only fills the top-left part
            var drawn = Win32.DrawnSize(hwnd, rc.Right, rc.Bottom);
            if (drawn.Width == rc.Right && drawn.Height == rc.Bottom) return bmp;
            using (bmp) return bmp.Clone(new Rectangle(Point.Empty, drawn), bmp.PixelFormat);
        }
        catch (Exception) { return null; }
    }

    /// <summary>A copy of the current picture for the preview.</summary>
    public Bitmap Snapshot()
    {
        var bmp = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        var data = bmp.LockBits(new Rectangle(0, 0, Width, Height), System.Drawing.Imaging.ImageLockMode.WriteOnly, bmp.PixelFormat);
        try
        {
            for (var row = 0; row < Height; row++)
                unsafe { Buffer.MemoryCopy((byte*)Bits + row * Stride, (byte*)data.Scan0 + row * data.Stride, data.Stride, Stride); }
        }
        finally { bmp.UnlockBits(data); }
        return bmp;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stream?.Release();
        _stream = null;
        if (_rawBits != IntPtr.Zero) { Marshal.FreeHGlobal(_rawBits); _rawBits = IntPtr.Zero; }
        FreeWindowBuffer();
        FreeOutput();
    }
}

internal static class Win32
{
    internal const int GW_OWNER = 4, GWL_EXSTYLE = -20, DWMWA_CLOAKED = 14, HALFTONE = 4;
    internal const long WS_EX_TOOLWINDOW = 0x80;
    internal const uint PW_CLIENTONLY = 1, PW_RENDERFULLCONTENT = 2, SRCCOPY = 0x00CC0020, BLACKNESS = 0x00000042;
    internal const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x1, ES_DISPLAY_REQUIRED = 0x2;

    [StructLayout(LayoutKind.Sequential)] internal struct Rect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] internal struct Point { internal int X, Y; }
    [StructLayout(LayoutKind.Sequential)] internal struct CursorInfo { internal int Size; internal int Flags; internal IntPtr Cursor; internal int X, Y; }
    [StructLayout(LayoutKind.Sequential)] internal struct IconInfo { internal int IsIcon; internal int HotspotX; internal int HotspotY; internal IntPtr Mask; internal IntPtr Color; }
    internal const int SM_CXCURSOR = 13, DI_NORMAL = 3;
    [DllImport("user32")] internal static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32")] internal static extern bool GetIconInfo(IntPtr icon, out IconInfo info);
    [DllImport("user32")] internal static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int w, int h, int step, IntPtr brush, int flags);
    [DllImport("user32")] internal static extern int GetSystemMetrics(int index);
    [DllImport("user32")] internal static extern bool ClientToScreen(IntPtr hwnd, ref Point point);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct MonitorInfoEx
    {
        internal int Size; internal Rect Monitor; internal Rect Work; internal uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Device;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BitmapInfoHeader
    {
        internal uint Size; internal int Width; internal int Height; internal ushort Planes; internal ushort BitCount;
        internal uint Compression; internal uint SizeImage; internal int XPelsPerMeter; internal int YPelsPerMeter;
        internal uint ClrUsed; internal uint ClrImportant;
    }

    internal delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
    internal delegate bool MonitorEnumProc(IntPtr monitor, IntPtr dc, ref Rect rect, IntPtr data);

    /// <summary>The monitor's current rectangle in physical pixels, or null if it's no longer connected. Asks Windows
    /// each time (no caching), so it's safe on the capture thread.</summary>
    internal static Rectangle? MonitorBounds(string device)
    {
        Rectangle? found = null;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr _, ref Rect _, IntPtr _) =>
        {
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfo(m, ref info) && string.Equals(info.Device, device, StringComparison.OrdinalIgnoreCase))
            {
                found = Rectangle.FromLTRB(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom);
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    [DllImport("user32")] internal static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32")] internal static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")] internal static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);
    [DllImport("user32")] internal static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32")] internal static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32")] internal static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32")] internal static extern bool IsHungAppWindow(IntPtr hwnd);
    [DllImport("user32")] internal static extern IntPtr GetWindow(IntPtr hwnd, int cmd);
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] internal static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32", CharSet = CharSet.Unicode)] internal static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32", CharSet = CharSet.Unicode)] internal static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32", CharSet = CharSet.Unicode)] internal static extern int GetClassName(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32")] internal static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32")] internal static extern bool GetClientRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32")] internal static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("user32")] internal static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32")] internal static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("dwmapi")] internal static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
    [DllImport("gdi32")] internal static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32")] internal static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32")] internal static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32")] internal static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32")] internal static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfoHeader info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32")] internal static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32")] internal static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr old);
    [DllImport("gdi32")] internal static extern bool StretchBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
    [DllImport("gdi32")] internal static extern bool PatBlt(IntPtr dc, int x, int y, int w, int h, uint rop);
    [DllImport("gdi32")] internal static extern bool BitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32")] internal static extern bool GdiFlush();
    [DllImport("kernel32")] internal static extern uint SetThreadExecutionState(uint flags);

    /// <summary>How much of a <paramref name="w"/> × <paramref name="h"/> PrintWindow picture the window really drew.
    /// An app that isn't aware of display scaling (or only of the scaling Windows had when it started) draws at its own
    /// smaller size, and Windows only stretches it on screen; PrintWindow then gives that smaller picture in the
    /// top-left corner. Everything else (and any error) means the whole picture.</summary>
    internal static Size DrawnSize(IntPtr hwnd, int w, int h)
    {
        try
        {
            var context = GetWindowDpiAwarenessContext(hwnd);
            if (context == IntPtr.Zero) return new Size(w, h);
            var awareness = GetAwarenessFromDpiAwarenessContext(context);   // 0 unaware, 1 system aware, 2 per monitor
            if (awareness is not (0 or 1)) return new Size(w, h);
            var drawnDpi = awareness == 0 ? 96 : (int)GetDpiFromDpiAwarenessContext(context);
            var monitor = MonitorFromWindow(hwnd, 2 /* nearest */);
            if (drawnDpi <= 0 || GetDpiForMonitor(monitor, 0 /* effective */, out var dpi, out _) != 0 || dpi == 0) return new Size(w, h);
            return DrawnSize(w, h, drawnDpi, (int)dpi);
        }
        catch (Exception) { return new Size(w, h); }   // Windows older than 10 (1803): as before
    }

    /// <summary>The size a window drawn at <paramref name="drawnDpi"/> fills in a picture of a window shown at
    /// <paramref name="monitorDpi"/>. Pure; tested.</summary>
    internal static Size DrawnSize(int w, int h, int drawnDpi, int monitorDpi)
    {
        if (drawnDpi >= monitorDpi) return new Size(w, h);
        var r = (double)drawnDpi / monitorDpi;
        return new Size(Math.Clamp((int)Math.Round(w * r), 1, w), Math.Clamp((int)Math.Round(h * r), 1, h));
    }

    [DllImport("user32")] internal static extern IntPtr GetWindowDpiAwarenessContext(IntPtr hwnd);
    [DllImport("user32")] internal static extern int GetAwarenessFromDpiAwarenessContext(IntPtr context);
    [DllImport("user32")] internal static extern uint GetDpiFromDpiAwarenessContext(IntPtr context);
    [DllImport("user32")] internal static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("shcore")] internal static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
    internal const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    [DllImport("kernel32")] internal static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    internal static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int size);
    [DllImport("kernel32")] internal static extern bool CloseHandle(IntPtr handle);
}
