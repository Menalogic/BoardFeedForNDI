namespace BoardFeed;

/// <summary>
/// A small local log, %LOCALAPPDATA%\BoardFeed\log.txt, so a problem at a game ("the board went black at 7:42") can be
/// traced afterwards: feeds started and stopped and why, receivers connecting, cameras dropping out, DPF files saved,
/// errors. It's never sent anywhere. Camera addresses are left out (they can hold passwords): cameras are logged by
/// name. At 1 MB it starts again, keeping the previous one as log.old.txt.
/// </summary>
public static class Log
{
    private const long MaxBytes = 1_000_000;
    private static readonly object Lock = new();

    public static string Folder => Path.GetDirectoryName(Settings.FilePath)!;
    public static string FilePath => Path.Combine(Folder, "log.txt");

    public static void Write(string line)
    {
        try
        {
            lock (Lock)
            {
                Directory.CreateDirectory(Folder);
                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length > MaxBytes)
                    File.Move(FilePath, Path.Combine(Folder, "log.old.txt"), overwrite: true);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {OneLine(line)}\r\n");
            }
        }
        catch (Exception) { /* a log that can't be written is not worth an error message */ }
    }

    /// <summary>Keeps each entry on one line, so the log reads top to bottom.</summary>
    internal static string OneLine(string text) => text.Replace("\r", " ").Replace("\n", " ").Trim();
}
