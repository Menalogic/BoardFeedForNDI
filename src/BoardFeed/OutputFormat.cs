using System.Globalization;

namespace BoardFeed;

/// <summary>Output sizes offered for a feed: CueGem's presets plus Custom.</summary>
public enum OutputSize { FullHd1080, Hd720, Sd480, Sd360, Sd240, Sd144, Custom }

/// <summary>Frame rates offered for a feed. 29.97 stays the exact fraction 30000/1001.</summary>
public enum OutputRate { Fps30, Fps2997, Fps60, Fps5994 }

/// <summary>
/// The exact picture a feed sends: width × height pixels at a fixed rate. Same limits as CueGem's NDI output:
/// custom sizes are even, 16–1920 wide and 16–1080 high.
/// </summary>
public sealed record OutputFormat(int Width, int Height, int RateNumerator, int RateDenominator)
{
    public const int MinimumDimension = 16;
    public const int MaximumWidth = 1920;
    public const int MaximumHeight = 1080;

    public static readonly IReadOnlyList<OutputSize> Choices =
        [OutputSize.FullHd1080, OutputSize.Hd720, OutputSize.Sd480, OutputSize.Sd360, OutputSize.Sd240, OutputSize.Sd144, OutputSize.Custom];

    public static (int Width, int Height) PresetSize(OutputSize size) => size switch
    {
        OutputSize.FullHd1080 => (1920, 1080),
        OutputSize.Hd720 => (1280, 720),
        OutputSize.Sd480 => (854, 480),
        OutputSize.Sd360 => (640, 360),
        OutputSize.Sd240 => (426, 240),
        OutputSize.Sd144 => (256, 144),
        _ => throw new ArgumentOutOfRangeException(nameof(size), "Custom has no preset size."),
    };

    public static string Label(OutputSize size)
    {
        if (size == OutputSize.Custom) return "Custom size";
        var (w, h) = PresetSize(size);
        return $"{h}p — {w} × {h}";
    }

    public static readonly IReadOnlyList<OutputRate> Rates = [OutputRate.Fps30, OutputRate.Fps2997, OutputRate.Fps60, OutputRate.Fps5994];

    public static (int Numerator, int Denominator) Rate(OutputRate rate) => rate switch
    {
        OutputRate.Fps2997 => (30000, 1001),
        OutputRate.Fps60 => (60, 1),
        OutputRate.Fps5994 => (60000, 1001),
        _ => (30, 1),
    };

    /// <summary>"30", "29.97", "60", "59.94".</summary>
    public static string RateText(int numerator, int denominator) =>
        denominator == 1 ? $"{numerator}" : ((double)numerator / denominator).ToString("0.00", CultureInfo.InvariantCulture);

    public static string Label(OutputRate rate)
    {
        var (n, d) = Rate(rate);
        return $"{RateText(n, d)} frames a second";
    }

    /// <summary>Builds a format from the window's choices. Returns null and a plain-words reason when it isn't valid.</summary>
    public static (OutputFormat? Format, string? Error) Create(OutputSize size, OutputRate rate, string? widthText, string? heightText)
    {
        int width, height;
        if (size == OutputSize.Custom)
        {
            if (!int.TryParse(widthText?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out width) ||
                !int.TryParse(heightText?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out height))
                return (null, "Enter the width and height as whole numbers of pixels.");
            if (width is < MinimumDimension or > MaximumWidth || height is < MinimumDimension or > MaximumHeight ||
                width % 2 != 0 || height % 2 != 0)
                return (null, $"Enter an even width from {MinimumDimension} to {MaximumWidth} pixels and an even height " +
                              $"from {MinimumDimension} to {MaximumHeight} pixels.");
        }
        else (width, height) = PresetSize(size);
        var (n, d) = Rate(rate);
        return (new OutputFormat(width, height, n, d), null);
    }

    /// <summary>
    /// Where a source picture goes inside the output so its proportions are kept: as large as fits, centred, the rest
    /// left black. Returns (x, y, width, height) in output pixels.
    /// </summary>
    public static (int X, int Y, int Width, int Height) Fit(int sourceWidth, int sourceHeight, int outputWidth, int outputHeight)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0) return (0, 0, 0, 0);
        // compare sourceW/sourceH with outputW/outputH without rounding
        int w, h;
        if ((long)sourceWidth * outputHeight >= (long)outputWidth * sourceHeight)
        {
            w = outputWidth;   // wider than the output: full width, bars above and below
            h = (int)Math.Round((double)outputWidth * sourceHeight / sourceWidth, MidpointRounding.AwayFromZero);
        }
        else
        {
            h = outputHeight;  // taller than the output: full height, bars left and right
            w = (int)Math.Round((double)outputHeight * sourceWidth / sourceHeight, MidpointRounding.AwayFromZero);
        }
        w = Math.Clamp(w, 1, outputWidth);
        h = Math.Clamp(h, 1, outputHeight);
        return ((outputWidth - w) / 2, (outputHeight - h) / 2, w, h);
    }
}

/// <summary>The name part of a feed this app sends. NDI shows it as "COMPUTER (name)".</summary>
public static class FeedName
{
    public const int MaximumLength = 64;
    public const string Default = "Board";

    /// <summary>Null when the name can be used, otherwise what's wrong in plain words. Letters, digits, spaces and
    /// - _ . only (as CueGem allows), so the feed name, the DPF file name and the DPF line all stay predictable.</summary>
    public static string? Problem(string? name)
    {
        var n = name?.Trim() ?? "";
        if (n.Length == 0) return "Type a name for the feed.";
        if (n.Length > MaximumLength) return $"Use at most {MaximumLength} characters for the feed name.";
        if (n.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is ' ' or '-' or '_' or '.')))
            return "Use only letters, numbers, spaces, - _ and . in the feed name.";
        return null;
    }

    /// <summary>The full NDI name other computers will see, e.g. "GYM-PC (Board)".</summary>
    public static string FullName(string computerName, string name) => $"{computerName.Trim().ToUpperInvariant()} ({name.Trim()})";
}
