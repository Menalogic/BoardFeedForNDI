using System.Text.Json;
using System.Text.Json.Serialization;

namespace BoardFeed;

/// <summary>
/// Remembers the last save folder and the last feed choices in %LOCALAPPDATA%\BoardFeed\settings.json. Settings from
/// the app's earlier name (%LOCALAPPDATA%\NdiDpfFiles) are carried over the first time.
/// </summary>
public sealed class Settings
{
    public string? LastFolder { get; set; }
    public string? FeedName { get; set; }
    public OutputSize? OutputSize { get; set; }
    public OutputRate? OutputRate { get; set; }
    public int? CustomWidth { get; set; }
    public int? CustomHeight { get; set; }
    /// <summary>The monitor's device name (e.g. \\.\DISPLAY1) or the window's label, to pick it again next time.</summary>
    public string? LastSource { get; set; }
    /// <summary>The app of the last window sent, to find it again when only its title changed.</summary>
    public string? LastSourceApp { get; set; }
    /// <summary>The sound choice's key (see <see cref="AudioChoice"/>); null means silence.</summary>
    public string? AudioSource { get; set; }
    public bool ShowPointer { get; set; }
    /// <summary>The chosen part of each source (Region of Interest) as [x, y, width, height], keyed by
    /// <see cref="CaptureSource.RegionKey"/>. A source without an entry is sent whole.</summary>
    public Dictionary<string, int[]> Regions { get; set; } = new();
    /// <summary>Sources whose saved part is kept but not in use ("All of it" is chosen), so switching back to "Part of
    /// it" doesn't mean choosing the part again.</summary>
    public List<string> RegionsOff { get; set; } = new();
    /// <summary>Each webcam's turn and mirror, by its address (webcam:&lt;n&gt;:&lt;name&gt;).</summary>
    public Dictionary<string, PictureLook> WebcamLooks { get; set; } = new();

    /// <summary>The turn and mirror for this source (only webcams have one).</summary>
    public PictureLook LookFor(CaptureSource source) =>
        source.IsWebcam && WebcamLooks.TryGetValue(source.StreamUrl!, out var look) ? look : PictureLook.None;

    /// <summary>Saves a webcam's turn and mirror. A part chosen before is forgotten: it was chosen on the picture
    /// as it was, and would now be the wrong part (or the wrong shape).</summary>
    public void SetLook(CaptureSource source, PictureLook look)
    {
        if (!source.IsWebcam) return;
        if (look.IsNone) WebcamLooks.Remove(source.StreamUrl!); else WebcamLooks[source.StreamUrl!] = look;
        Regions.Remove(source.RegionKey);
        RegionsOff.Remove(source.RegionKey);
        Save();
    }

    /// <summary>Camera streams the user added (name and address), in the order they were added.</summary>
    public List<SavedCamera> Cameras { get; set; } = new();

    /// <summary>The part being sent for this source, or null when all of it is sent.</summary>
    public Rectangle? RegionFor(CaptureSource source) => RegionsOff.Contains(source.RegionKey) ? null : SavedRegionFor(source);

    /// <summary>The part saved for this source, whether it's in use or not.</summary>
    public Rectangle? SavedRegionFor(CaptureSource source) =>
        Regions.TryGetValue(source.RegionKey, out var r) && r is { Length: 4 } &&
        r[2] >= RegionMath.MinimumSize && r[3] >= RegionMath.MinimumSize && r[0] >= 0 && r[1] >= 0
            ? new Rectangle(r[0], r[1], r[2], r[3]) : null;

    /// <summary>Saves the part for this source and uses it.</summary>
    public void SetRegion(CaptureSource source, Rectangle region)
    {
        Regions[source.RegionKey] = [region.X, region.Y, region.Width, region.Height];
        RegionsOff.Remove(source.RegionKey);
        Save();
    }

    /// <summary>Switches between the saved part (true) and all of the source (false); the saved part is kept.</summary>
    public void UsePart(CaptureSource source, bool use)
    {
        if (use) RegionsOff.Remove(source.RegionKey);
        else if (!RegionsOff.Contains(source.RegionKey)) RegionsOff.Add(source.RegionKey);
        Save();
    }

    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() }, WriteIndented = true };

    private static string Folder(string name) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name);

    internal static string FilePath => Path.Combine(Folder("BoardFeed"), "settings.json");
    private static string OldFilePath => Path.Combine(Folder("NdiDpfFiles"), "settings.json");

    public static Settings Load()
    {
        foreach (var path in new[] { FilePath, OldFilePath })
        {
            try
            {
                if (!File.Exists(path)) continue;
                var s = Clean(JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json) ?? new());
                if (s.HidLogins) s.Save();   // a password saved in plain text by an earlier version is gone from the file now
                return s;
            }
            catch (Exception) { return new(); }   // a damaged settings file just means starting fresh
        }
        return new();
    }

    /// <summary>Drops values that can't be right (e.g. a size the app doesn't have), so the normal defaults apply.</summary>
    internal static Settings Clean(Settings s)
    {
        if (s.OutputSize is { } size && !Enum.IsDefined(size)) s.OutputSize = null;
        if (s.OutputRate is { } rate && !Enum.IsDefined(rate)) s.OutputRate = null;
        if (s.CustomWidth is < OutputFormat.MinimumDimension or > OutputFormat.MaximumWidth) s.CustomWidth = null;
        if (s.CustomHeight is < OutputFormat.MinimumDimension or > OutputFormat.MaximumHeight) s.CustomHeight = null;
        if (BoardFeed.FeedName.Problem(s.FeedName) is not null) s.FeedName = null;
        s.Regions ??= new();
        s.WebcamLooks = (s.WebcamLooks ?? new()).Where(kv => Webcams.IsWebcam(kv.Key) && PictureLook.ValidTurn(kv.Value.Turn))
                                                .ToDictionary(kv => kv.Key, kv => kv.Value);
        s.RegionsOff ??= new();
        s.Cameras = (s.Cameras ?? new()).Where(c => c is not null && CameraUrl.NameProblem(c.Name) is null && CameraUrl.Problem(c.FullUrl() ?? c.Url) is null)
                                         .DistinctBy(c => c.Name.Trim(), StringComparer.OrdinalIgnoreCase).ToList();
        // a camera address with its password in plain text (saved by an earlier version): encrypt it now
        for (var i = 0; i < s.Cameras.Count; i++)
        {
            var c = s.Cameras[i];
            if (c.ProtectedUrl is null && CameraUrl.HasLogin(c.Url) && !c.Url.Contains('•'))
            {
                s.Cameras[i] = SavedCamera.Create(c.Name, c.Url);
                s.HidLogins = true;
            }
        }
        // saved parts keyed by a camera address with its password: keyed by the hidden form instead
        foreach (var key in s.Regions.Keys.Where(k => k.StartsWith("camera:") && HasPlainLogin(k[7..])).ToList())
        {
            var safe = "camera:" + CameraUrl.ForDisplay(key[7..]);
            s.Regions.TryAdd(safe, s.Regions[key]);
            s.Regions.Remove(key);
            s.HidLogins = true;
        }
        for (var i = 0; i < s.RegionsOff.Count; i++)
            if (s.RegionsOff[i].StartsWith("camera:") && HasPlainLogin(s.RegionsOff[i][7..]))
            {
                s.RegionsOff[i] = "camera:" + CameraUrl.ForDisplay(s.RegionsOff[i][7..]);
                s.HidLogins = true;
            }
        return s;
    }

    private static bool HasPlainLogin(string url) => CameraUrl.HasLogin(url) && CameraUrl.ForDisplay(url) != url;

    /// <summary>True when loading found camera passwords in plain text and hid them (the file is then saved again).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool HidLogins { get; private set; }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception) { /* not remembering the choices is not worth an error message */ }
    }
}
