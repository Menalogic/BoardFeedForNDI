using System.Net;
using System.Text;

namespace BoardFeed;

/// <summary>
/// The DPF file (.dpf) that makes a Daktronics DMP player find an NDI stream by name.
/// One ASCII line ending in CRLF, no BOM:  src=ndi://*?name=SCHOOL-DAK01+%28Replay%29
/// Named "BF-Name SCHOOL-DAK01 (Replay).dpf" (owner's decision, 2026-12-02: the player ignores the file name, and the
/// "BF-" prefix keeps Board Feed's files apart from ones made elsewhere). The content is byte-for-byte the same as the
/// DPF files other tools make for these players.
/// </summary>
public static class DpfFile
{
    private static readonly char[] NotInFileNames = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    /// <summary>Form encoding as in the DMP's DPF files, byte by byte over UTF-8: space is "+", A–Z a–z 0–9 and
    /// * - . _ stay, every other byte is "%XX" (uppercase hex).</summary>
    public static string FormEncode(string text)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            if (b == 0x20) sb.Append('+');
            else if (b is >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z' or >= (byte)'0' and <= (byte)'9'
                     or (byte)'*' or (byte)'-' or (byte)'.' or (byte)'_') sb.Append((char)b);
            else sb.Append('%').Append(b.ToString("X2"));
        }
        return sb.ToString();
    }

    /// <summary>The file's text: one line, CRLF at the end.</summary>
    public static string Content(string sourceName) => $"src=ndi://*?name={FormEncode(sourceName)}\r\n";

    /// <summary>The file's bytes: plain ASCII (the encoded line is always ASCII), no byte-order mark.</summary>
    public static byte[] Bytes(string sourceName) => Encoding.ASCII.GetBytes(Content(sourceName));

    /// <summary>"BF-Name &lt;full source name&gt;.dpf", with characters Windows can't use in a file name replaced by spaces.</summary>
    public static string FileName(string sourceName) => $"BF-Name {Clean(sourceName)}.dpf";

    private static string Clean(string sourceName) =>
        new(sourceName.Select(c => c < 32 || Array.IndexOf(NotInFileNames, c) >= 0 ? ' ' : c).ToArray());

    /// <summary>A DPF file that points the player straight at the feed's address instead of searching for its name:
    /// <c>src=ndi://192.168.1.50:5961</c> (CRLF, ASCII). Some players connect more reliably this way. It stops working
    /// if the PC's IP address changes, or if the feed gets another port (another NDI program started first).</summary>
    public static string AddressContent(string address) =>
        AddressProblem(address) is null ? $"src=ndi://{address.Trim()}\r\n" : throw new ArgumentException(AddressProblem(address), nameof(address));

    public static byte[] AddressBytes(string address) => Encoding.ASCII.GetBytes(AddressContent(address));

    /// <summary>"BF-IP GYM-PC (Board).dpf", so it isn't mixed up with the file that finds the feed by name.</summary>
    public static string AddressFileName(string sourceName) => $"BF-IP {Clean(sourceName)}.dpf";

    /// <summary>Null if <paramref name="address"/> is a usable "host:port" (as NDI reports it, e.g. 192.168.1.50:5961).</summary>
    public static string? AddressProblem(string? address)
    {
        var a = address?.Trim() ?? "";
        var colon = a.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(a[(colon + 1)..], System.Globalization.NumberStyles.None, null, out var port) || port is < 1 or > 65535)
            return "NDI didn't report an address with a port for this feed.";
        var host = a[..colon];
        if (!host.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-'))
            return "NDI reported an address this file can't hold.";
        return null;
    }

    /// <summary>True when the source is sent by this computer: NDI names it "COMPUTER (name)".</summary>
    public static bool IsFromComputer(string sourceName, IEnumerable<string> computerNames) =>
        computerNames.Any(n => !string.IsNullOrWhiteSpace(n)
                               && sourceName.StartsWith(n.Trim().ToUpperInvariant() + " (", StringComparison.Ordinal));

    /// <summary>This PC's name the way NDI usually shows it: the DNS host name (not cut to 15 characters like the
    /// old Windows name), in capitals.</summary>
    public static string HostName()
    {
        try { var h = Dns.GetHostName(); if (!string.IsNullOrWhiteSpace(h)) return h.Trim().ToUpperInvariant(); }
        catch (Exception) { /* no network stack */ }
        return Environment.MachineName.ToUpperInvariant();
    }

    /// <summary>The names NDI may use for this PC (the Windows computer name and the DNS host name), in capitals.</summary>
    public static IReadOnlyList<string> ThisComputerNames()
    {
        var names = new List<string> { Environment.MachineName };
        try { names.Add(Dns.GetHostName()); } catch (Exception) { /* no network stack: the Windows name is enough */ }
        return names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim().ToUpperInvariant())
                    .Distinct(StringComparer.Ordinal).ToList();
    }
}
