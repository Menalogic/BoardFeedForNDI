using System.Text.Json;
using System.Text.Json.Serialization;

namespace BoardFeed;

/// <summary>
/// Remembers the last save folder and the last feed choices in %LOCALAPPDATA%\BoardFeed\settings.json.
/// Keep support for settings from the earlier NdiDpfFiles app.
/// </summary>
public sealed class Settings
{
    public List<BoardSetup> Setups { get; set; } = [];
    public bool NightMode { get; set; }
    public int[]? WindowPosition { get; set; }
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

    public static Settings Load() => LoadFrom(FilePath, Path.Combine(Folder("NdiDpfFiles"), "settings.json"));

    internal static Settings LoadFrom(string path, string legacyPath)
    {
        try
        {
            var from = File.Exists(path) ? path : legacyPath;
            if (!File.Exists(from)) return new();
            var s = Clean(JsonSerializer.Deserialize<Settings>(File.ReadAllText(from), Json) ?? new());
            if (s.HidLogins) s.SaveTo(path);
            return s;
        }
        catch (Exception) { return new(); }
    }

    /// <summary>Drops values that can't be right (e.g. a size the app doesn't have), so the normal defaults apply.</summary>
    internal static Settings Clean(Settings s)
    {
        if (s.OutputSize is { } size && !Enum.IsDefined(size)) s.OutputSize = null;
        if (s.OutputRate is { } rate && !Enum.IsDefined(rate)) s.OutputRate = null;
        if (s.CustomWidth is < OutputFormat.MinimumDimension or > OutputFormat.MaximumWidth) s.CustomWidth = null;
        if (s.CustomHeight is < OutputFormat.MinimumDimension or > OutputFormat.MaximumHeight) s.CustomHeight = null;
        if (BoardFeed.FeedName.Problem(s.FeedName) is not null) s.FeedName = null;
        s.Setups = (s.Setups ?? []).Where(x => x is not null && x.Valid).DistinctBy(x => x.Title, StringComparer.OrdinalIgnoreCase).ToList();
        s.Regions ??= new();
        s.WebcamLooks = (s.WebcamLooks ?? new()).Where(kv => Webcams.IsWebcam(kv.Key) && PictureLook.ValidTurn(kv.Value.Turn))
                                                .ToDictionary(kv => kv.Key, kv => kv.Value);
        s.RegionsOff ??= new();
        s.Cameras = (s.Cameras ?? new()).Where(c => c is not null && CameraUrl.NameProblem(c.Name) is null && CameraUrl.Problem(c.FullUrl() ?? c.Url) is null)
                                         .DistinctBy(c => c.Name.Trim(), StringComparer.OrdinalIgnoreCase).ToList();
        // 1.2.2 masked a password but left URL parameters in the display name
        // and used that name for crops. Move both keys before changing the name.
        for (var i = 0; i < s.Cameras.Count; i++)
        {
            var camera = s.Cameras[i];
            var full = camera.FullUrl();
            if (full is null || !CameraUrl.NeedsProtection(full)) continue;
            var display = CameraUrl.ForDisplay(full);
            if (camera.ProtectedUrl is null)
            {
                var secured = SavedCamera.Create(camera.Name, full);
                // Never overwrite a working address with just a masked placeholder.
                if (secured.FullUrl() != full) continue;
                s.Cameras[i] = secured;
                s.HidLogins = true;
            }
            else if (camera.Url != display)
            {
                camera.Url = display;
                s.HidLogins = true;
            }
            s.MoveCameraRegion(CameraUrl.MaskLogin(full), CameraUrl.RegionId(full));
        }
        // Clean up legacy crop keys even for a camera that has since been removed.
        s.RegionsOff.RemoveAll(string.IsNullOrWhiteSpace);
        foreach (var key in s.Regions.Keys.Concat(s.RegionsOff).Distinct().ToArray())
        {
            if (!key.StartsWith("camera:", StringComparison.Ordinal)) continue;
            var url = key[7..];
            if (CameraUrl.NeedsProtection(url)) s.MoveCameraRegion(url, CameraUrl.RegionId(url));
        }
        return s;
    }

    private void MoveCameraRegion(string oldId, string newId)
    {
        if (oldId == newId) return;
        var oldKey = "camera:" + oldId;
        var newKey = "camera:" + newId;
        if (Regions.Remove(oldKey, out var crop))
        {
            Regions.TryAdd(newKey, crop);
            HidLogins = true;
        }
        if (RegionsOff.RemoveAll(key => key == oldKey) > 0)
        {
            if (!RegionsOff.Contains(newKey)) RegionsOff.Add(newKey);
            HidLogins = true;
        }
    }

    /// <summary>True when loading found camera passwords in plain text and hid them (the file is then saved again).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool HidLogins { get; private set; }

    public event Action? SaveFailed;
    public bool Save() => SaveTo(FilePath);

    internal bool SaveTo(string path)
    {
        var tmp = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, path, true);
            return true;
        }
        catch (Exception)
        {
            try { File.Delete(tmp); } catch (Exception) { }
            SaveFailed?.Invoke();
            return false;
        }
    }
}
