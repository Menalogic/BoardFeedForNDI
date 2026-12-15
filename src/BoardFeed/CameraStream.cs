using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace BoardFeed;

/// <summary>A camera stream the user added (e.g. a Hudl Focus camera's RTSP or RTMP address), saved in settings.
/// An address with a password is saved with the password hidden (<see cref="Url"/>), and in full only encrypted for
/// this Windows user (<see cref="ProtectedUrl"/>), so the settings file never holds the password in plain text.</summary>
public sealed class SavedCamera
{
    public string Name { get; set; } = "";
    /// <summary>The address as shown, with any password replaced by •••.</summary>
    public string Url { get; set; } = "";
    /// <summary>The full address, encrypted with Windows (DPAPI, this user only); null when it has no password.</summary>
    public string? ProtectedUrl { get; set; }

    /// <summary>A camera with this address: a password is kept only in <see cref="ProtectedUrl"/>.</summary>
    public static SavedCamera Create(string name, string url)
    {
        if (!CameraUrl.NeedsProtection(url)) return new SavedCamera { Name = name, Url = url };
        // with a login: only the hidden form is saved in plain text, the full address only encrypted
        return new SavedCamera { Name = name, Url = CameraUrl.ForDisplay(url), ProtectedUrl = Secret.Protect(url) };
    }

    /// <summary>The full address to connect to (null if its password can't be read, e.g. the settings were copied
    /// from another Windows user).</summary>
    public string? FullUrl() => ProtectedUrl is null ? Url : Secret.Unprotect(ProtectedUrl);
}

/// <summary>Windows' own encryption for the signed-in user (DPAPI): only this Windows account on this PC can read it.</summary>
internal static class Secret
{
    public static string? Protect(string text) => Run(System.Text.Encoding.UTF8.GetBytes(text), protect: true) is { } b ? Convert.ToBase64String(b) : null;

    public static string? Unprotect(string base64)
    {
        try { return Run(Convert.FromBase64String(base64), protect: false) is { } b ? System.Text.Encoding.UTF8.GetString(b) : null; }
        catch (FormatException) { return null; }
    }

    private static byte[]? Run(byte[] data, bool protect)
    {
        var input = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var inBlob = new Blob { Size = data.Length, Data = input.AddrOfPinnedObject() };
            var ok = protect
                ? CryptProtectData(ref inBlob, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out var outBlob)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out outBlob);
            if (!ok || outBlob.Data == IntPtr.Zero) return null;
            try
            {
                var result = new byte[outBlob.Size];
                Marshal.Copy(outBlob.Data, result, 0, outBlob.Size);
                return result;
            }
            finally { LocalFree(outBlob.Data); }
        }
        finally { input.Free(); }
    }

    private const int UiForbidden = 0x1;
    [StructLayout(LayoutKind.Sequential)] private struct Blob { public int Size; public IntPtr Data; }
    [DllImport("crypt32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptProtectData(ref Blob data, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob result);
    [DllImport("crypt32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptUnprotectData(ref Blob data, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob result);
    [DllImport("kernel32")] private static extern IntPtr LocalFree(IntPtr memory);
}

/// <summary>Finds FFmpeg, which reads webcams and camera streams. The Board Feed download includes ffmpeg.exe next to
/// BoardFeed.exe (keep the two together); one on the PATH or in a usual install folder works too.</summary>
public static class Ffmpeg
{
    /// <summary>Where to get it again: the Board Feed download, which includes the right ffmpeg.exe (picking a build
    /// on ffmpeg.org is easy to get wrong).</summary>
    public const string DownloadPage = "https://boardfeed.menalogic.com";
    public const string Missing =
        "Webcams and camera streams need FFmpeg (free). Put ffmpeg.exe in the same folder as BoardFeed.exe, then try again.";
    /// <summary>The line under the Webcams heading when there's no FFmpeg (webcams can't be listed without it).</summary>
    public const string WebcamsNeedIt = "Webcams need ffmpeg.exe next to BoardFeed.exe";

    /// <summary>ffmpeg.exe next to the app, on the PATH, or in a usual install folder; null if there isn't one.
    /// The current folder is never searched.</summary>
    public static string? Find()
    {
        // for checking the "no FFmpeg" screens on a PC that has it: BOARDFEED_NO_FFMPEG=1
        if (Environment.GetEnvironmentVariable("BOARDFEED_NO_FFMPEG") == "1") return null;
        var places = new List<string> { AppContext.BaseDirectory };
        places.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        places.Add(@"C:\ffmpeg\bin");
        places.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ffmpeg", "bin"));
        places.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links"));
        foreach (var dir in places)
        {
            try
            {
                if (!Path.IsPathFullyQualified(dir)) continue;
                var exe = Path.Combine(dir, "ffmpeg.exe");
                if (File.Exists(exe)) return exe;
            }
            catch (Exception) { /* a bad PATH entry */ }
        }
        return null;
    }
}

/// <summary>Camera stream addresses: which are allowed, and how they're shown. Pure; tested.</summary>
public static class CameraUrl
{
    private static readonly string[] Schemes = ["rtsp", "rtsps", "rtmp", "rtmps", "srt", "http", "https", "udp", "rtp"];

    /// <summary>Null if <paramref name="url"/> is a camera stream address Board Feed can open; else what's wrong.
    /// Only network streams are allowed (no files or other FFmpeg inputs).</summary>
    public static string? Problem(string? url)
    {
        url = url?.Trim() ?? "";
        if (url.Length == 0) return "Paste the camera's stream address (it starts with rtsp:// or rtmp://).";
        if (url.Length > 1000) return "That address is too long.";
        if (url.Any(char.IsWhiteSpace) || url.Any(char.IsControl)) return "The address can't have spaces in it.";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !Schemes.Contains(uri.Scheme.ToLowerInvariant()))
            return "That doesn't look like a camera stream address. It should start with rtsp:// or rtmp://.";
        if (string.IsNullOrEmpty(uri.Host)) return "The address needs the camera's IP address or name after ://.";
        return null;
    }

    /// <summary>The login part ("user:password") of an address, read from the text itself (not from .NET's
    /// normalised version, which can differ for accented or %-escaped passwords); null when there is none.</summary>
    internal static (int Start, int Length)? Login(string url)
    {
        var scheme = url.IndexOf("://", StringComparison.Ordinal);
        if (scheme < 0) return null;
        var start = scheme + 3;
        var end = url.IndexOfAny(['/', '?', '#'], start);
        if (end < 0) end = url.Length;
        var at = url.LastIndexOf('@', end - 1, end - start);
        return at < start ? null : (start, at - start);
    }

    /// <summary>True when the address has a login part (user:password@), which must never be saved in plain text.</summary>
    public static bool HasLogin(string url) => Login(url) is not null;

    /// <summary>The address with any password hidden, for showing on screen and for saving in plain text:
    /// "rtsp://admin:•••@10.0.0.5/stream".</summary>
    public static bool NeedsProtection(string url) => HasLogin(url) || url.IndexOfAny(['?', '#']) >= 0;

    public static string RegionId(string url) => url.IndexOfAny(['?', '#']) < 0 ? ForDisplay(url) :
        "id-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(url)));

    public static string ForDisplay(string url)
    {
        var suffix = url.IndexOfAny(['?', '#']);
        if (suffix >= 0) url = url[..suffix] + "?•••";
        return MaskLogin(url);
    }

    // Also used to recognize the old display form when upgrading saved areas.
    internal static string MaskLogin(string url)
    {
        if (Login(url) is not { } login) return url;
        var user = url.Substring(login.Start, login.Length).Split(':')[0];
        return url[..login.Start] + (user.Length > 0 ? user + ":•••" : "•••") + url[(login.Start + login.Length)..];
    }

    /// <summary>A camera's name: up to 40 letters, digits, spaces and - _ . ( ) #; null if it's fine.</summary>
    public static string? NameProblem(string? name)
    {
        name = name?.Trim() ?? "";
        if (name.Length == 0) return "Give the camera a name, e.g. Focus Indoor.";
        if (name.Length > 40) return "Keep the name to 40 characters or fewer.";
        if (!name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' or '(' or ')' or '#'))
            return "Use letters, digits, spaces and - _ . ( ) # in the name.";
        return null;
    }

    /// <summary>The picture size FFmpeg reports for its output, from a line like
    /// "  Stream #0:0: Video: rawvideo (BGRA / 0x41524742), bgra(pc, progressive), 1920x1080 [SAR 1:1 DAR 16:9], …".</summary>
    public static (int W, int H)? OutputSize(string line)
    {
        if (!line.Contains("Video:", StringComparison.Ordinal)) return null;
        var m = Regex.Match(line, @"(?<![\w])(\d{2,5})x(\d{2,5})(?!\d)");
        if (!m.Success) return null;
        var (w, h) = (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value));
        return w is >= 16 and <= 8192 && h is >= 16 and <= 8192 ? (w, h) : null;
    }

    /// <summary>FFmpeg's arguments: read the stream with little delay, turn it into BGRA pictures at most 1920 wide,
    /// 30 a second, written to standard output. No sound (yet).</summary>
    public static IReadOnlyList<string> FfmpegArguments(string url, IReadOnlyList<string>? input = null)
    {
        var args = new List<string> { "-hide_banner", "-nostdin", "-loglevel", "info", "-fflags", "nobuffer", "-flags", "low_delay" };
        if (input is not null) args.AddRange(input);   // a webcam: its own input (see Webcams.InputArguments)
        else
        {
            var scheme = url.Split(':')[0].ToLowerInvariant();
            if (scheme is "rtsp" or "rtsps") args.AddRange(["-rtsp_transport", "tcp"]);   // steadier than UDP on school networks
            args.AddRange(["-i", url]);
        }
        args.AddRange(["-an", "-sn", "-dn", "-vf", "fps=30,scale='min(1920,iw)':-2", "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1"]);
        return args;
    }
}

/// <summary>
/// Reads one camera stream with FFmpeg and keeps its newest picture. The preview, the larger view, the part picker
/// and the feed all share it (<see cref="Open"/> / <see cref="Release"/>). If the camera drops out, FFmpeg is started
/// again every few seconds; the last picture stays meanwhile. FFmpeg is tied to Board Feed (a Windows job object),
/// so it can never be left running after the app closes.
/// </summary>
public sealed class CameraStream
{
    private const int StallSeconds = 12;       // no picture for this long: FFmpeg is restarted
    private const int RetrySeconds = 3;
    private const int LingerSeconds = 20;      // kept open a while after the last user, so switching views is quick

    private static readonly Dictionary<string, CameraStream> Streams = new();
    private static readonly object StreamsLock = new();

    private readonly string _url;
    private readonly object _lock = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Thread _thread;
    private int _users;
    private System.Threading.Timer? _linger;
    private volatile bool _closed;
    private Process? _process;

    private byte[]? _frame;                    // newest picture, BGRA, rows top to bottom
    private int _w, _h;
    private long _number;
    private long _frameAtMs = -1;
    private long _activityMs;
    private volatile string? _problem = "Connecting to the camera…";
    private Webcams.Mode? _webcamMode;

    private CameraStream(string url)
    {
        _url = url;
        _thread = new Thread(Run) { IsBackground = true, Name = "Camera stream" };
        _thread.Start();
    }

    /// <summary>The shared reader for this address (started if needed). Call <see cref="Release"/> when done.</summary>
    public static CameraStream Open(string url)
    {
        lock (StreamsLock)
        {
            if (!Streams.TryGetValue(url, out var s)) Streams[url] = s = new CameraStream(url);
            s._users++;
            s._linger?.Dispose();
            s._linger = null;
            return s;
        }
    }

    public void Release()
    {
        lock (StreamsLock)
        {
            if (--_users > 0) return;
            _linger?.Dispose();
            _linger = new System.Threading.Timer(_ =>
            {
                lock (StreamsLock)
                {
                    if (_users > 0 || _closed) return;
                    Streams.Remove(_url);
                    Close();
                }
            }, null, LingerSeconds * 1000, Timeout.Infinite);
        }
    }

    /// <summary>Stops every camera stream (the app is closing).</summary>
    public static void CloseAll()
    {
        lock (StreamsLock)
        {
            foreach (var s in Streams.Values) s.Close();
            Streams.Clear();
        }
    }

    private void Close()
    {
        _closed = true;
        _linger?.Dispose();
        Kill();
    }

    /// <summary>Why there's no new picture ("Connecting…", "Can't reach the camera…"), or null while pictures arrive.</summary>
    public string? Problem => _problem;

    /// <summary>Seconds since the newest picture arrived; null before the first one.</summary>
    public double? Age { get { var at = Interlocked.Read(ref _frameAtMs); return at < 0 ? null : (_clock.ElapsedMilliseconds - at) / 1000.0; } }

    /// <summary>Copies the newest picture to the buffer <paramref name="target"/> gives for its size (W × H × 4 bytes),
    /// unless it's picture <paramref name="have"/> already. Returns the picture's number and size, or null if there's
    /// no picture yet.</summary>
    public (long Number, int W, int H)? CopyTo(long have, Func<int, int, IntPtr> target)
    {
        lock (_lock)
        {
            if (_frame is null) return null;
            if (_number != have) Marshal.Copy(_frame, 0, target(_w, _h), _w * _h * 4);
            return (_number, _w, _h);
        }
    }

    /// <summary>Waits up to <paramref name="timeout"/> for a picture and returns a copy of it, or null.</summary>
    public Bitmap? Still(TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < timeout)
        {
            lock (_lock)
            {
                if (_frame is not null)
                {
                    var bmp = new Bitmap(_w, _h, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                    var data = bmp.LockBits(new Rectangle(0, 0, _w, _h), System.Drawing.Imaging.ImageLockMode.WriteOnly, bmp.PixelFormat);
                    try
                    {
                        for (var row = 0; row < _h; row++) Marshal.Copy(_frame, row * _w * 4, data.Scan0 + row * data.Stride, _w * 4);
                    }
                    finally { bmp.UnlockBits(data); }
                    return bmp;
                }
            }
            Thread.Sleep(100);
        }
        return null;
    }

    private void Run()
    {
        while (!_closed)
        {
            try { ReadOnce(); }
            catch (Exception ex) { _problem = $"Camera stream problem: {ex.Message}"; }
            finally { Kill(); }
            for (var i = 0; i < RetrySeconds * 10 && !_closed; i++) Thread.Sleep(100);
        }
    }

    /// <summary>Runs FFmpeg until the stream ends or stalls, keeping each picture.</summary>
    private void ReadOnce()
    {
        if (Ffmpeg.Find() is not { } exe) { _problem = Ffmpeg.Missing; return; }
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = false,
        };
        IReadOnlyList<string> arguments;
        if (Webcams.FromAddress(_url) is { } webcam)
        {
            // asked once: the sharpest size the webcam sends smoothly
            _webcamMode ??= Webcams.ChooseMode(exe, webcam);
            arguments = CameraUrl.FfmpegArguments(_url, Webcams.InputArguments(webcam, _webcamMode));
        }
        else arguments = CameraUrl.FfmpegArguments(_url);
        foreach (var a in arguments) info.ArgumentList.Add(a);
        var process = new Process { StartInfo = info };
        if (!process.Start()) { _problem = "FFmpeg didn't start."; return; }
        KillWithApp.Add(process);
        lock (_lock) _process = process;
        if (_closed) return;
        Interlocked.Exchange(ref _activityMs, _clock.ElapsedMilliseconds);

        // FFmpeg's messages: the output picture size, and the last error to show if the camera can't be reached
        var size = new TaskCompletionSource<(int W, int H)>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? lastError = null;
        var output = false;
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not { } line) { size.TrySetCanceled(); return; }
            if (line.StartsWith("Output #0", StringComparison.Ordinal)) output = true;
            else if (output && CameraUrl.OutputSize(line) is { } s) size.TrySetResult(s);
            if (IsError(line)) lastError = line.Trim();
        };
        process.BeginErrorReadLine();

        // a watchdog: no picture (or, while connecting, nothing at all) for a while means the camera has stalled
        using var watchdog = new System.Threading.Timer(_ =>
        {
            if (_clock.ElapsedMilliseconds - Interlocked.Read(ref _activityMs) > StallSeconds * 1000)
            {
                lastError ??= "The camera stopped sending pictures.";
                Kill();
            }
        }, null, 1000, 1000);

        (int W, int H) frame;
        try { frame = size.Task.GetAwaiter().GetResult(); }
        catch (Exception) { _problem = Explain(lastError, Webcams.IsWebcam(_url)); return; }

        var stream = process.StandardOutput.BaseStream;
        var bytes = frame.W * frame.H * 4;
        var back = new byte[bytes];
        while (!_closed)
        {
            try { stream.ReadExactly(back, 0, bytes); }
            catch (Exception) { break; }   // FFmpeg ended (camera gone, stalled, or closing)
            lock (_lock)
            {
                (_frame, back) = (back, _frame is { Length: var n } old && n == bytes ? old : new byte[bytes]);
                (_w, _h) = frame;
                _number++;
            }
            var now = _clock.ElapsedMilliseconds;
            Interlocked.Exchange(ref _frameAtMs, now);
            Interlocked.Exchange(ref _activityMs, now);
            _problem = null;
        }
        if (!_closed) _problem = Explain(lastError, Webcams.IsWebcam(_url));
    }

    private static bool IsError(string line) =>
        Regex.IsMatch(line, @"error|refused|timed out|unauthori|not found|forbidden|unreachable|invalid data|no route|failed|denied|404|401|403",
                      RegexOptions.IgnoreCase);

    /// <summary>FFmpeg's last error in plain words, for the line under the preview.</summary>
    internal static string Explain(string? error, bool webcam = false)
    {
        var e = error ?? "";
        if (webcam)
            return Regex.IsMatch(e, "Could not find|not found", RegexOptions.IgnoreCase)
                ? "Webcam not found (unplugged?). Trying again…"
                : "Webcam busy or unplugged (close Teams, Zoom or Camera). Trying again…";
        string why =
            Regex.IsMatch(e, "401|unauthori|denied|forbidden|403", RegexOptions.IgnoreCase) ? "the camera wants a user name and password (put them in the address)" :
            Regex.IsMatch(e, "refused", RegexOptions.IgnoreCase) ? "the camera refused the connection (is it streaming? is the address right?)" :
            Regex.IsMatch(e, "timed out|unreachable|no route", RegexOptions.IgnoreCase) ? "no answer from the camera (is this PC on the same network?)" :
            Regex.IsMatch(e, "404|not found", RegexOptions.IgnoreCase) ? "the camera doesn't know that address (check the part after the IP address)" :
            // Windows' error numbers: -138 timed out, -107 refused, -10060/-10061 the same from sockets
            Regex.IsMatch(e, @"Error number -(138|10060)(?!\d)") ? "no answer from the camera (is it on, and is this PC on the same network?)" :
            Regex.IsMatch(e, @"Error number -(107|10061)(?!\d)") ? "the camera refused the connection (is it streaming? is the address right?)" :
            Regex.IsMatch(e, "I/O error|end of file|demuxing|stopped sending", RegexOptions.IgnoreCase) ? "the camera stopped sending" :
            Regex.IsMatch(e, "invalid data", RegexOptions.IgnoreCase) ? "the address answered, but not with video (check the address)" :
            "the camera didn't answer (is it on, and is the address right?)";
        return $"Can't get the camera's picture: {why}. Trying again…";
    }

    private void Kill()
    {
        Process? p;
        lock (_lock) { p = _process; _process = null; }
        if (p is null) return;
        try { if (!p.HasExited) p.Kill(); } catch (Exception) { /* already gone */ }
        try { p.Dispose(); } catch (Exception) { }
    }
}

/// <summary>Ties child processes (FFmpeg) to Board Feed: Windows ends them when Board Feed ends, even if it crashes.</summary>
internal static class KillWithApp
{
    private static readonly IntPtr Job = Create();

    public static void Add(Process p)
    {
        try { if (Job != IntPtr.Zero) Native.AssignProcessToJobObject(Job, p.Handle); }
        catch (Exception) { /* it still ends when the stream is closed */ }
    }

    private static IntPtr Create()
    {
        var job = Native.CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero) return IntPtr.Zero;
        var info = new Native.ExtendedLimit { Basic = new Native.BasicLimit { LimitFlags = Native.KillOnJobClose } };
        var size = Marshal.SizeOf<Native.ExtendedLimit>();
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(info, ptr, false);
            if (!Native.SetInformationJobObject(job, Native.ExtendedLimitInformation, ptr, (uint)size)) { Native.CloseHandle(job); return IntPtr.Zero; }
        }
        finally { Marshal.FreeHGlobal(ptr); }
        return job;   // kept open until Board Feed ends; Windows then ends everything in it
    }

    internal static class Native
    {
        internal const int ExtendedLimitInformation = 9;
        internal const uint KillOnJobClose = 0x2000;

        [StructLayout(LayoutKind.Sequential)]
        internal struct BasicLimit
        {
            internal long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            internal uint LimitFlags;
            internal UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            internal uint ActiveProcessLimit;
            internal UIntPtr Affinity;
            internal uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct IoCounters { internal ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct ExtendedLimit
        {
            internal BasicLimit Basic;
            internal IoCounters Io;
            internal UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode)] internal static extern IntPtr CreateJobObject(IntPtr attributes, string? name);
        [DllImport("kernel32")] internal static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length);
        [DllImport("kernel32")] internal static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32")] internal static extern bool CloseHandle(IntPtr handle);
    }
}
