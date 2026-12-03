namespace BoardFeed;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Diagnostics: "BoardFeed.exe --list <file>" writes the NDI sources it finds to <file> and exits.
        if (args.Length >= 2 && args[0] == "--list") return ListTo(args[1]);

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        // a plain message instead of .NET's crash dialog
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Write($"Error: {e.Exception}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"Error: {e.ExceptionObject}");
        Application.ThreadException += (_, e) => ShowError(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception ex) ShowError(ex); };

        // One copy per exe: starting it again (e.g. while it's hidden in the notification area) brings back the copy
        // that's running, so two copies can't send feeds with the same name. Keyed on the exe's path, so a test build
        // in another folder still starts on its own.
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(Environment.ProcessPath?.ToUpperInvariant() ?? "BoardFeed")))[..16];
        using var showMe = new EventWaitHandle(false, EventResetMode.AutoReset, $"Local\\BoardFeed.Show.{key}", out var first);
        if (!first)
        {
            showMe.Set();   // the running copy shows its window
            return 0;
        }
        Log.Write($"Board Feed {typeof(Program).Assembly.GetName().Version?.ToString(3)} started");
        var form = new MainForm();
        var listener = new Thread(() =>
        {
            while (showMe.WaitOne())
            {
                // a second start in the first moment: wait for the window to exist rather than lose the request
                while (!form.IsHandleCreated && !form.IsDisposed) Thread.Sleep(50);
                try { form.BeginInvoke(form.ShowFromTray); }
                catch (InvalidOperationException)
                {
                    if (form.IsDisposed) return;   // the app is closing
                    // the window isn't open yet (a second start in the first moment): keep listening
                }
            }
        }) { IsBackground = true, Name = "show-me" };
        listener.Start();
        Application.Run(form);
        return 0;
    }

    private static void ShowError(Exception ex)
    {
        try
        {
            MessageBox.Show($"Something went wrong: {ex.Message}\n\nIf a feed was running, check that it's still being sent, " +
                            "or restart Board Feed.", MainForm.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (Exception) { /* nothing more we can do */ }
    }

    private static int ListTo(string file)
    {
        try
        {
            if (NdiFinder.Problem() is { } problem) { File.WriteAllText(file, "ERROR " + problem + "\n"); return 1; }
            using var finder = new NdiFinder();
            var pc = DpfFile.ThisComputerNames();
            var lines = finder.Find().Select(s => $"{(DpfFile.IsFromComputer(s.Name, pc) ? "local" : "other")}\t{s.Name}\t{s.Url}");
            File.WriteAllLines(file, new[] { "this-pc\t" + string.Join(",", pc) }.Concat(lines));
            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(file, "ERROR " + ex.Message + "\n");
            return 1;
        }
    }
}
