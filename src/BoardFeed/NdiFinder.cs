using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace BoardFeed;

/// <summary>An NDI source as the network advertises it. Name is the full name, e.g. "GYM-PC (Replay-Main)".</summary>
public sealed record NdiSource(string Name, string? Url);

/// <summary>
/// Finds NDI sources with the free NDI 6 runtime (Processing.NDI.Lib.x64.dll), located like NDI's own apps do:
/// the folder in NDI_RUNTIME_DIR_V6, else NDI_RUNTIME_DIR_V5. Nothing is sent anywhere; it only listens.
/// </summary>
public sealed class NdiFinder : IDisposable
{
    public const string RuntimeDll = "Processing.NDI.Lib.x64.dll";
    public const string DownloadPage = "https://ndi.video/tools/";
    private static string? _runtimeDir;
    private static bool _resolverSet;
    private bool _initialized;
    private bool _closed;
    private int _searching;                       // searches still running, so shutting NDI down can wait for them
    private readonly object _lock = new();

    /// <summary>The runtime folder, or null when the NDI runtime isn't installed.</summary>
    public static string? FindRuntimeDir()
    {
        // this process's copy first, then the saved machine and user values, so installing NDI Tools while the app is
        // open works without restarting it
        foreach (var target in new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.Machine, EnvironmentVariableTarget.User })
        foreach (var v in new[] { "NDI_RUNTIME_DIR_V6", "NDI_RUNTIME_DIR_V5" })
        {
            string? dir;
            try { dir = Environment.GetEnvironmentVariable(v, target); }
            catch (Exception) { continue; }   // the registry can't be read: try the next place
            if (!string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir.Trim(), RuntimeDll))) return dir.Trim();
        }
        return null;
    }

    /// <summary>Null when NDI can work on this PC, otherwise what to do about it.</summary>
    public static string? Problem()
    {
        if (!Environment.Is64BitProcess) return "This app needs 64-bit Windows.";
        if (FindRuntimeDir() is null)
            return "The NDI® Runtime isn't installed on this PC. Install \"NDI Tools\" (it includes the runtime) " +
                   "free from ndi.video, then try again.";
        return null;
    }

    /// <summary>Listens for NDI sources for about <paramref name="milliseconds"/> and returns them sorted by name.</summary>
    public IReadOnlyList<NdiSource> Find(int milliseconds = 3000)
    {
        if (Problem() is { } problem) throw new InvalidOperationException(problem);
        Interlocked.Increment(ref _searching);
        try { return Search(milliseconds); }
        finally { Interlocked.Decrement(ref _searching); }
    }

    private IReadOnlyList<NdiSource> Search(int milliseconds)
    {
        Initialize();
        var settings = new Native.FindCreate { ShowLocalSources = 1, Groups = IntPtr.Zero, ExtraIps = IntPtr.Zero };
        var finder = Native.NDIlib_find_create_v2(ref settings);
        if (finder == IntPtr.Zero) throw new InvalidOperationException("NDI couldn't start searching for sources.");
        try
        {
            // wait_for_sources returns early whenever the list changes, so keep listening until the time is up
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < milliseconds)
                Native.NDIlib_find_wait_for_sources(finder, (uint)Math.Max(1, milliseconds - clock.ElapsedMilliseconds));
            var list = Native.NDIlib_find_get_current_sources(finder, out var count);
            var size = Marshal.SizeOf<Native.Source>();
            var found = new List<NdiSource>();
            for (var i = 0; i < count && list != IntPtr.Zero; i++)
            {
                var s = Marshal.PtrToStructure<Native.Source>(list + i * size);
                var name = Marshal.PtrToStringUTF8(s.NdiName);
                if (!string.IsNullOrEmpty(name)) found.Add(new NdiSource(name, Marshal.PtrToStringUTF8(s.UrlAddress)));
            }
            return found.DistinctBy(s => s.Name).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
        finally { Native.NDIlib_find_destroy(finder); }
    }

    private void Initialize()
    {
        lock (_lock)
        {
            if (_closed) throw new InvalidOperationException("The app is closing.");
            if (_initialized) return;
            UseInstalledRuntime();
            if (!Native.NDIlib_initialize()) throw new InvalidOperationException("The NDI® Runtime couldn't start on this PC.");
            _initialized = true;
        }
    }

    /// <summary>Makes every NDI call in this app load the DLL from the runtime folder, the same way NDI's own apps
    /// find it. Used by the finder and the sender.</summary>
    internal static void UseInstalledRuntime()
    {
        lock (typeof(NdiFinder))
        {
            _runtimeDir = FindRuntimeDir();
            if (_resolverSet) return;
            NativeLibrary.SetDllImportResolver(typeof(NdiFinder).Assembly, Resolve);
            _resolverSet = true;
        }
    }

    private static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath) =>
        libraryName == RuntimeDll && _runtimeDir is not null
            ? NativeLibrary.Load(Path.Combine(_runtimeDir, RuntimeDll))
            : IntPtr.Zero;

    /// <summary>Shuts NDI down when the app closes. Waits up to 7 s for running searches and feeds still stopping;
    /// if one is still going, or a stuck feed may still be using NDI, it's left to Windows to clean up when the app
    /// exits.</summary>
    public void Dispose()
    {
        lock (_lock) _closed = true;
        // wait for running searches and for any feed's Stop (it may still be sending its last frames)
        var clock = Stopwatch.StartNew();
        while ((Volatile.Read(ref _searching) > 0 || NdiFeed.AnyStopping) && clock.ElapsedMilliseconds < 7000) Thread.Sleep(50);
        lock (_lock)
        {
            if (!_initialized) return;
            if (Volatile.Read(ref _searching) == 0 && !NdiFeed.AnyStopping && !NdiFeed.AnyAbandoned) Native.NDIlib_destroy();
            _initialized = false;
        }
    }

    private static class Native
    {
        // NDIlib_find_create_t { bool show_local_sources; const char* p_groups; const char* p_extra_ips; }
        [StructLayout(LayoutKind.Sequential)]
        internal struct FindCreate { internal byte ShowLocalSources; internal IntPtr Groups; internal IntPtr ExtraIps; }

        // NDIlib_source_t { const char* p_ndi_name; union { const char* p_url_address; const char* p_ip_address; }; }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Source { internal IntPtr NdiName; internal IntPtr UrlAddress; }

        [DllImport(RuntimeDll, CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.U1)]
        internal static extern bool NDIlib_initialize();

        [DllImport(RuntimeDll, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void NDIlib_destroy();

        [DllImport(RuntimeDll, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr NDIlib_find_create_v2(ref FindCreate settings);

        [DllImport(RuntimeDll, CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.U1)]
        internal static extern bool NDIlib_find_wait_for_sources(IntPtr finder, uint timeoutMs);

        [DllImport(RuntimeDll, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr NDIlib_find_get_current_sources(IntPtr finder, out uint count);

        [DllImport(RuntimeDll, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void NDIlib_find_destroy(IntPtr finder);
    }
}
