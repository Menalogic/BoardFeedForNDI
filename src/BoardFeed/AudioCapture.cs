using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BoardFeed;

/// <summary>
/// A sound source for a feed, as the user picks it. <see cref="Key"/> is what's saved in the settings:
/// "silence", "app" (only the sound of the app being sent), "out:default", "out:&lt;device id&gt;" (what a speaker or
/// headphone output is playing) or "in:&lt;device id&gt;" (a microphone or line-in).
/// </summary>
public sealed record AudioChoice(string Key, string Label)
{
    public const string SilenceKey = "silence", AppKey = "app", DefaultOutputKey = "out:default";
    public static readonly AudioChoice Silence = new(SilenceKey, "Silence (no sound)");
    public static readonly AudioChoice AppOnly = new(AppKey, "Only this app's sound");
    public bool IsSilence => Key == SilenceKey;
    public override string ToString() => Label;

    /// <summary>"Only this app's sound" needs Windows 10 version 2004 (build 19041) or later.</summary>
    public static bool AppOnlySupported => Environment.OSVersion.Version.Build >= 19041;

    /// <summary>The choices on this PC: silence, the default speakers, each output, each microphone or line-in.
    /// "Only this app's sound" is added by the window when an app window is the source.</summary>
    public static IReadOnlyList<AudioChoice> List()
    {
        var list = new List<AudioChoice> { Silence, new(DefaultOutputKey, "Everything this PC plays (default speakers)") };
        try
        {
            foreach (var (id, name) in Wasapi.Devices(Wasapi.Render)) list.Add(new($"out:{id}", $"Sound playing on {name}"));
            foreach (var (id, name) in Wasapi.Devices(Wasapi.Capture)) list.Add(new($"in:{id}", $"Microphone or line-in: {name}"));
        }
        catch (Exception) { /* no sound devices or the audio service isn't running: silence and default still listed */ }
        return list;
    }
}

/// <summary>
/// Captures sound with Windows' own audio API (WASAPI, no extra libraries) on its own thread and hands it on as
/// 48 kHz stereo float blocks of about 10 ms. Speaker outputs use loopback (what's playing); "only this app's sound"
/// uses process loopback. When nothing is playing, Windows sends nothing, so silence is filled in to keep the sound
/// continuous for receivers.
/// </summary>
public sealed class AudioCapture : IDisposable
{
    public const int SampleRate = 48000, Channels = 2;
    private const int BlockFrames = SampleRate / 100;   // 10 ms

    private readonly AudioChoice _choice;
    private readonly uint _processId;
    private readonly Action<float[], int> _onBlock;     // interleaved stereo samples, frame count
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private volatile bool _stopping;
    private Exception? _startError;
    private volatile bool _lost;

    /// <summary>True when the sound source stopped working after it started (e.g. a USB microphone was unplugged).
    /// The sound stops; the picture carries on.</summary>
    public bool Lost => _lost;

    private AudioCapture(AudioChoice choice, uint processId, Action<float[], int> onBlock)
    {
        _choice = choice;
        _processId = processId;
        _onBlock = onBlock;
        _thread = new Thread(Run) { IsBackground = true, Name = "Sound capture", Priority = ThreadPriority.AboveNormal };
        _thread.SetApartmentState(ApartmentState.MTA);
    }

    /// <summary>Starts capturing. Throws with a plain message if the sound source can't be opened.</summary>
    public static AudioCapture Start(AudioChoice choice, uint processId, Action<float[], int> onBlock)
    {
        var capture = new AudioCapture(choice, processId, onBlock);
        capture._thread.Start();
        if (!capture._ready.Wait(TimeSpan.FromSeconds(5)))
        {
            capture.Dispose();
            throw new InvalidOperationException("Windows didn't open the sound source in time.");
        }
        if (capture._startError is { } error)
        {
            capture.Dispose();
            throw new InvalidOperationException($"Couldn't open the sound source: {error.Message}", error);
        }
        return capture;
    }

    private void Run()
    {
        Wasapi.IAudioClient? client = null;
        Wasapi.IAudioCaptureClient? capture = null;
        IntPtr wake = IntPtr.Zero;
        try
        {
            (client, var format) = Open(out wake);
            var guid = typeof(Wasapi.IAudioCaptureClient).GUID;
            Wasapi.Check(client.GetService(ref guid, out var service), "GetService");
            capture = (Wasapi.IAudioCaptureClient)service;
            Wasapi.Check(client.Start(), "Start");
            _ready.Set();
            Pump(capture, format, wake);
            client.Stop();
        }
        catch (Exception ex)
        {
            if (!_ready.IsSet) { _startError = ex; _ready.Set(); }
            // after start: the sound stops (and the window says so); the picture carries on
            else if (!_stopping) _lost = true;
        }
        finally
        {
            if (capture is not null) Marshal.ReleaseComObject(capture);
            if (client is not null) Marshal.ReleaseComObject(client);
            if (wake != IntPtr.Zero) Wasapi.CloseHandle(wake);
        }
    }

    /// <summary>Opens the audio client for the choice. Asks Windows for 48 kHz stereo float directly (it converts);
    /// if a device refuses, uses the device's own format and converts here.</summary>
    private (Wasapi.IAudioClient, Wasapi.Format) Open(out IntPtr wake)
    {
        wake = IntPtr.Zero;
        const long bufferTicks = 2_000_000;   // 200 ms
        if (_choice.Key == AudioChoice.AppKey)
        {
            var client = Wasapi.ActivateProcessLoopback(_processId);
            var fmt = Wasapi.Format.Float(SampleRate, Channels);
            var ptr = fmt.Alloc();
            try
            {
                Wasapi.Check(client.Initialize(0, Wasapi.FlagLoopback | Wasapi.FlagEventCallback | Wasapi.FlagAutoConvertPcm,
                                               bufferTicks, 0, ptr, IntPtr.Zero), "Initialize");
            }
            finally { Marshal.FreeHGlobal(ptr); }
            wake = Wasapi.CreateEvent(IntPtr.Zero, false, false, null);
            Wasapi.Check(client.SetEventHandle(wake), "SetEventHandle");
            return (client, fmt);
        }

        var device = Wasapi.Device(_choice.Key);
        var loopback = _choice.Key.StartsWith("out:");
        var flags = loopback ? Wasapi.FlagLoopback : 0;
        var c = Wasapi.Activate(device);
        var want = Wasapi.Format.Float(SampleRate, Channels);
        var wantPtr = want.Alloc();
        int hr;
        try { hr = c.Initialize(0, flags | Wasapi.FlagAutoConvertPcm | Wasapi.FlagSrcDefaultQuality, bufferTicks, 0, wantPtr, IntPtr.Zero); }
        finally { Marshal.FreeHGlobal(wantPtr); }
        if (hr >= 0) return (c, want);

        // the device's own mix format, converted here
        Marshal.ReleaseComObject(c);
        c = Wasapi.Activate(device);
        Wasapi.Check(c.GetMixFormat(out var mixPtr), "GetMixFormat");
        try
        {
            var mix = Wasapi.Format.Read(mixPtr);
            Wasapi.Check(c.Initialize(0, flags, bufferTicks, 0, mixPtr, IntPtr.Zero), "Initialize");
            return (c, mix);
        }
        finally { Marshal.FreeCoTaskMem(mixPtr); }
    }

    private void Pump(Wasapi.IAudioCaptureClient capture, Wasapi.Format format, IntPtr wake)
    {
        var block = new float[BlockFrames * Channels];
        var filled = 0;
        var clock = Stopwatch.StartNew();
        long framesOut = 0;   // frames handed on, to fill silence when Windows sends nothing
        var resample = new Resampler(format.SampleRate, SampleRate);

        void Emit(float left, float right)
        {
            block[filled * 2] = left;
            block[filled * 2 + 1] = right;
            if (++filled == BlockFrames)
            {
                _onBlock(block, BlockFrames);
                framesOut += BlockFrames;
                filled = 0;
            }
        }

        while (!_stopping)
        {
            if (wake != IntPtr.Zero) Wasapi.WaitForSingleObject(wake, 20);
            else Thread.Sleep(10);
            while (!_stopping)
            {
                // a failure here means the device is gone (unplugged, disabled): stop, rather than send silence forever
                Wasapi.Check(capture.GetNextPacketSize(out var packet), "GetNextPacketSize");
                if (packet == 0) break;
                Wasapi.Check(capture.GetBuffer(out var data, out var frames, out var bufferFlags, out _, out _), "GetBuffer");
                var silent = (bufferFlags & Wasapi.BufferSilent) != 0;
                for (var i = 0; i < frames; i++)
                {
                    var (l, r) = silent ? (0f, 0f) : format.ReadFrame(data, i);
                    resample.Push(l, r, Emit);
                }
                capture.ReleaseBuffer(frames);
            }
            // nothing is playing (loopback sends no packets then): keep the sound going with silence, 100 ms behind
            var expected = clock.ElapsedMilliseconds * SampleRate / 1000 - SampleRate / 10;
            while (!_stopping && framesOut + filled < expected) Emit(0, 0);
        }
    }

    public void RequestStop() => _stopping = true;

    public void Dispose()
    {
        RequestStop();
        var stopped = !_thread.IsAlive || Thread.CurrentThread == _thread || _thread.Join(TimeSpan.FromSeconds(2));
        if (stopped) _ready.Dispose();   // a stuck sound thread may still use it: leave it for the app's exit
    }

    /// <summary>Linear resampling from the device rate to 48 kHz (only used when Windows didn't convert).</summary>
    private sealed class Resampler(int from, int to)
    {
        private readonly double _step = (double)from / to;
        private double _pos;
        private float _lastL, _lastR;
        private bool _started;

        public void Push(float l, float r, Action<float, float> emit)
        {
            if (from == to) { emit(l, r); return; }
            if (!_started) { _lastL = l; _lastR = r; _started = true; }
            while (_pos < 1.0)
            {
                emit((float)(_lastL + (l - _lastL) * _pos), (float)(_lastR + (r - _lastR) * _pos));
                _pos += _step;
            }
            _pos -= 1.0;
            _lastL = l;
            _lastR = r;
        }
    }
}

/// <summary>Just enough of Windows' Core Audio API (WASAPI) for capture, declared by hand so builds stay offline.</summary>
internal static class Wasapi
{
    internal const int Render = 0, Capture = 1, DeviceStateActive = 1, ClsctxAll = 23;
    internal const int FlagLoopback = 0x00020000, FlagEventCallback = 0x00040000;
    internal const int FlagSrcDefaultQuality = 0x08000000;
    internal const int FlagAutoConvertPcm = unchecked((int)0x80000000);
    internal const int BufferSilent = 0x2;

    internal static void Check(int hr, string what)
    {
        if (hr < 0) throw new InvalidOperationException($"{what} failed (0x{hr:X8})");
    }

    internal static IMMDeviceEnumerator Enumerator() => (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();

    internal static List<(string Id, string Name)> Devices(int flow)
    {
        var list = new List<(string, string)>();
        var e = Enumerator();
        try
        {
            Check(e.EnumAudioEndpoints(flow, DeviceStateActive, out var devices), "EnumAudioEndpoints");
            Check(devices.GetCount(out var count), "GetCount");
            for (var i = 0; i < count; i++)
            {
                if (devices.Item(i, out var d) < 0) continue;
                try
                {
                    if (d.GetId(out var id) < 0) continue;
                    list.Add((id, FriendlyName(d) ?? id));
                }
                finally { Marshal.ReleaseComObject(d); }
            }
            Marshal.ReleaseComObject(devices);
        }
        finally { Marshal.ReleaseComObject(e); }
        return list.OrderBy(x => x.Item2, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>The device for a choice key ("out:default", "out:&lt;id&gt;", "in:&lt;id&gt;").</summary>
    internal static IMMDevice Device(string key)
    {
        var e = Enumerator();
        try
        {
            IMMDevice d;
            if (key == AudioChoice.DefaultOutputKey) Check(e.GetDefaultAudioEndpoint(Render, 0, out d), "GetDefaultAudioEndpoint");
            else Check(e.GetDevice(key[(key.IndexOf(':') + 1)..], out d), "That sound device isn't connected any more; GetDevice");
            return d;
        }
        finally { Marshal.ReleaseComObject(e); }
    }

    internal static IAudioClient Activate(IMMDevice device)
    {
        var iid = typeof(IAudioClient).GUID;
        Check(device.Activate(ref iid, ClsctxAll, IntPtr.Zero, out var o), "Activate");
        return (IAudioClient)o;
    }

    private static string? FriendlyName(IMMDevice d)
    {
        if (d.OpenPropertyStore(0, out var props) < 0) return null;
        try
        {
            var key = new PropertyKey { Fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 14 };   // PKEY_Device_FriendlyName
            if (props.GetValue(ref key, out var value) < 0) return null;
            try { return value.Vt == 31 ? Marshal.PtrToStringUni(value.Pointer) : null; }   // VT_LPWSTR
            finally { PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(props); }
    }

    /// <summary>An audio client that hears only one process (and its children): Windows 10 2004 and later.</summary>
    internal static IAudioClient ActivateProcessLoopback(uint processId)
    {
        var p = Marshal.AllocHGlobal(12);   // AUDIOCLIENT_ACTIVATION_PARAMS
        try
        {
            Marshal.WriteInt32(p, 0, 1);                       // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
            Marshal.WriteInt32(p, 4, unchecked((int)processId));
            Marshal.WriteInt32(p, 8, 0);                       // PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE
            var blob = new PropVariant { Vt = 65, BlobSize = 12, BlobData = p };   // VT_BLOB
            var handler = new ActivationHandler();
            var iid = typeof(IAudioClient).GUID;
            Check(ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref iid, ref blob, handler, out var op), "ActivateAudioInterfaceAsync");
            try
            {
                if (!handler.Done.Wait(TimeSpan.FromSeconds(5))) throw new InvalidOperationException("Windows didn't answer in time.");
                Check(op.GetActivateResult(out var hr, out var client), "GetActivateResult");
                Check(hr, "Activate the app's sound");
                return (IAudioClient)client;
            }
            finally { Marshal.ReleaseComObject(op); }
        }
        finally { Marshal.FreeHGlobal(p); }
    }

    private sealed class ActivationHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public readonly ManualResetEventSlim Done = new();
        public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation) { Done.Set(); return 0; }
    }

    /// <summary>A sound format: what Windows delivers, and how to read one stereo frame of it as floats.</summary>
    internal sealed record Format(int SampleRate, int Channels, int Bits, bool IsFloat)
    {
        public static Format Float(int rate, int channels) => new(rate, channels, 32, true);

        public int BlockAlign => Channels * Bits / 8;

        /// <summary>A WAVEFORMATEX in unmanaged memory (free with FreeHGlobal).</summary>
        public IntPtr Alloc()
        {
            var p = Marshal.AllocHGlobal(18);
            Marshal.WriteInt16(p, 0, (short)(IsFloat ? 3 : 1));   // WAVE_FORMAT_IEEE_FLOAT or PCM
            Marshal.WriteInt16(p, 2, (short)Channels);
            Marshal.WriteInt32(p, 4, SampleRate);
            Marshal.WriteInt32(p, 8, SampleRate * BlockAlign);
            Marshal.WriteInt16(p, 12, (short)BlockAlign);
            Marshal.WriteInt16(p, 14, (short)Bits);
            Marshal.WriteInt16(p, 16, 0);
            return p;
        }

        public static Format Read(IntPtr p)
        {
            var tag = (ushort)Marshal.ReadInt16(p, 0);
            var channels = Marshal.ReadInt16(p, 2);
            var rate = Marshal.ReadInt32(p, 4);
            var bits = Marshal.ReadInt16(p, 14);
            var isFloat = tag == 3;
            if (tag == 0xFFFE)   // WAVE_FORMAT_EXTENSIBLE: the sub-format GUID says float or PCM
            {
                var sub = new Guid(Enumerable.Range(0, 16).Select(i => Marshal.ReadByte(p, 24 + i)).ToArray());
                isFloat = sub == new Guid("00000003-0000-0010-8000-00aa00389b71");
            }
            return new Format(rate, channels, bits, isFloat);
        }

        /// <summary>Frame <paramref name="i"/> as left and right floats in −1…1 (mono is copied to both sides; extra
        /// channels are left out).</summary>
        public unsafe (float, float) ReadFrame(IntPtr data, int i)
        {
            var b = (byte*)data + i * BlockAlign;
            float Sample(int ch)
            {
                var s = b + ch * (Bits / 8);
                return (IsFloat, Bits) switch
                {
                    (true, 32) => *(float*)s,
                    (false, 16) => *(short*)s / 32768f,
                    (false, 24) => ((s[0] << 8 | s[1] << 16 | s[2] << 24) >> 8) / 8388608f,
                    (false, 32) => *(int*)s / 2147483648f,
                    _ => 0f,
                };
            }
            var left = Sample(0);
            return (left, Channels > 1 ? Sample(1) : left);
        }
    }

    [StructLayout(LayoutKind.Sequential)] internal struct PropertyKey { internal Guid Fmtid; internal int Pid; }

    // PROPVARIANT (24 bytes on x64): vt, three reserved words, then the value (a pointer, or a BLOB size + pointer)
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct PropVariant
    {
        [FieldOffset(0)] internal ushort Vt;
        [FieldOffset(8)] internal IntPtr Pointer;    // VT_LPWSTR
        [FieldOffset(8)] internal int BlobSize;      // VT_BLOB: cbSize ...
        [FieldOffset(16)] internal IntPtr BlobData;  // ... pBlobData
    }

    [DllImport("ole32")] internal static extern int PropVariantClear(ref PropVariant value);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] internal static extern IntPtr CreateEvent(IntPtr attributes, bool manualReset, bool initialState, string? name);
    [DllImport("kernel32")] internal static extern uint WaitForSingleObject(IntPtr handle, uint ms);
    [DllImport("kernel32")] internal static extern bool CloseHandle(IntPtr handle);
    [DllImport("Mmdevapi", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int ActivateAudioInterfaceAsync(string path, ref Guid iid, ref PropVariant parameters,
        IActivateAudioInterfaceCompletionHandler handler, out IActivateAudioInterfaceAsyncOperation operation);

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] internal class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out int frames, out int flags, out long devicePosition, out long qpcPosition);
        [PreserveSig] int ReleaseBuffer(int frames);
        [PreserveSig] int GetNextPacketSize(out int frames);
    }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IActivateAudioInterfaceCompletionHandler
    {
        [PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation);
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IActivateAudioInterfaceAsyncOperation
    {
        [PreserveSig] int GetActivateResult(out int activateResult, [MarshalAs(UnmanagedType.IUnknown)] out object activatedInterface);
    }

    // marks the completion handler as callable from any thread, which ActivateAudioInterfaceAsync requires
    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAgileObject { }
}
