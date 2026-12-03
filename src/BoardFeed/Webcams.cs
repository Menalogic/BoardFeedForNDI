using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace BoardFeed;

/// <summary>
/// USB webcams (and virtual cameras such as OBS Virtual Camera or NDI Webcam), read with FFmpeg's DirectShow input,
/// like NDI Screen Capture offers them. They're listed in the Source list on their own (nothing to type) and then
/// handled exactly like a camera stream (<see cref="CameraStream"/>): the address is "webcam:&lt;n&gt;:&lt;name&gt;".
/// Each webcam is asked which sizes it can send, and the sharpest one that still runs smoothly is used (many default
/// to 640 × 480, or send 1080p uncompressed at only 5 frames a second).
/// </summary>
public static class Webcams
{
    public const string Prefix = "webcam:";

    /// <summary>A webcam: its name as Windows lists it, and which one when two have the same name (0, 1…).</summary>
    public sealed record Device(string Name, int Number)
    {
        public string Address => $"{Prefix}{Number}:{Name}";
        public string Label => Number == 0 ? Name : $"{Name} ({Number + 1})";
    }

    /// <summary>A way the webcam can send pictures: compressed (Codec, e.g. mjpeg) or raw (PixelFormat).</summary>
    public sealed record Mode(string? Codec, string? PixelFormat, int Width, int Height, double Fps);

    /// <summary>The webcams found by the last <see cref="Find"/> (empty until then, or without FFmpeg).</summary>
    public static IReadOnlyList<Device> Cached { get; private set; } = [];

    public static bool IsWebcam(string? address) => address?.StartsWith(Prefix, StringComparison.Ordinal) == true;

    /// <summary>The webcam an address names, or null.</summary>
    public static Device? FromAddress(string address)
    {
        if (!IsWebcam(address)) return null;
        var rest = address[Prefix.Length..];
        var colon = rest.IndexOf(':');
        return colon > 0 && int.TryParse(rest[..colon], NumberStyles.None, CultureInfo.InvariantCulture, out var n) && colon + 1 < rest.Length
            ? new Device(rest[(colon + 1)..], n) : null;
    }

    /// <summary>Asks FFmpeg which webcams Windows has (about half a second). Never throws; empty without FFmpeg.</summary>
    public static IReadOnlyList<Device> Find()
    {
        try
        {
            if (Ffmpeg.Find() is not { } exe) return Cached = [];
            var output = RunFfmpeg(exe, ["-hide_banner", "-list_devices", "true", "-f", "dshow", "-i", "dummy"], TimeSpan.FromSeconds(8));
            return Cached = output is null ? Cached : ParseDevices(output);
        }
        catch (Exception) { return Cached; }
    }

    /// <summary>The video devices in FFmpeg's "-list_devices" output: lines like  [in#0 @ …] "HD Webcam USB" (video).
    /// Two with the same name get numbers 0 and 1, the way FFmpeg tells them apart. Pure; tested.</summary>
    internal static IReadOnlyList<Device> ParseDevices(string output)
    {
        var list = new List<Device>();
        foreach (Match m in Regex.Matches(output, @"\]\s+""([^""]+)""\s+\(video\)"))
        {
            var name = m.Groups[1].Value;
            list.Add(new Device(name, list.Count(d => d.Name == name)));
        }
        return list;
    }

    /// <summary>The sharpest mode that runs at 24 frames a second or more (1080p at most), preferring compressed
    /// modes, which reach higher sizes at full speed; else the fastest one. Null when none are listed. Pure; tested.</summary>
    internal static Mode? BestMode(string output)
    {
        var modes = new List<Mode>();
        foreach (Match m in Regex.Matches(output, @"(vcodec|pixel_format)=(\S+)\s+min s=(\d+)x(\d+) fps=([\d.]+)\s+max s=(\d+)x(\d+) fps=([\d.]+)"))
        {
            var codec = m.Groups[1].Value == "vcodec" ? m.Groups[2].Value : null;
            var pixel = codec is null ? m.Groups[2].Value : null;
            modes.Add(new Mode(codec, pixel, int.Parse(m.Groups[6].Value), int.Parse(m.Groups[7].Value),
                               double.Parse(m.Groups[8].Value, CultureInfo.InvariantCulture)));
        }
        var smooth = modes.Where(m => m.Fps >= 24 && m.Width <= 1920 && m.Height <= 1080).ToList();
        if (smooth.Count > 0)
            return smooth.OrderByDescending(m => (long)m.Width * m.Height).ThenByDescending(m => m.Fps).ThenBy(m => m.Codec is null).First();
        return modes.OrderByDescending(m => m.Fps).ThenByDescending(m => (long)m.Width * m.Height).FirstOrDefault();
    }

    /// <summary>Asks the webcam for its modes and picks one (null: let the webcam choose).</summary>
    public static Mode? ChooseMode(string exe, Device device)
    {
        var args = new List<string> { "-hide_banner", "-list_options", "true", "-f", "dshow" };
        if (device.Number > 0) args.AddRange(["-video_device_number", device.Number.ToString(CultureInfo.InvariantCulture)]);
        args.AddRange(["-i", "video=" + device.Name]);
        return RunFfmpeg(exe, args, TimeSpan.FromSeconds(8)) is { } output ? BestMode(output) : null;
    }

    /// <summary>FFmpeg's input arguments for the webcam in that mode (the output part is the same as for any camera).</summary>
    public static IReadOnlyList<string> InputArguments(Device device, Mode? mode)
    {
        var args = new List<string> { "-f", "dshow", "-rtbufsize", "64M" };
        if (mode is not null)
        {
            if (mode.Codec is { } codec) args.AddRange(["-vcodec", codec]);
            if (mode.PixelFormat is { } pixel) args.AddRange(["-pixel_format", pixel]);
            args.AddRange(["-video_size", $"{mode.Width}x{mode.Height}", "-framerate", mode.Fps.ToString("0.###", CultureInfo.InvariantCulture)]);
        }
        if (device.Number > 0) args.AddRange(["-video_device_number", device.Number.ToString(CultureInfo.InvariantCulture)]);
        args.AddRange(["-i", "video=" + device.Name]);
        return args;
    }

    /// <summary>Runs FFmpeg and returns what it printed (its lists go to standard error); null on a timeout.</summary>
    private static string? RunFfmpeg(string exe, IEnumerable<string> args, TimeSpan timeout)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var p = Process.Start(info);
        if (p is null) return null;
        KillWithApp.Add(p);
        var err = p.StandardError.ReadToEndAsync();
        _ = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit((int)timeout.TotalMilliseconds)) { try { p.Kill(); } catch (Exception) { } return null; }
        return err.Wait(TimeSpan.FromSeconds(2)) ? err.Result : null;
    }
}
