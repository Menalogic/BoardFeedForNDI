using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BoardFeed;

/// <summary>Choices for a feed besides the picture: the sound source and whether the mouse pointer shows.</summary>
public sealed record FeedOptions(AudioChoice Audio, bool ShowPointer, bool Muted = false, Rectangle? Region = null, PictureLook Look = default)
{
    public static readonly FeedOptions Default = new(AudioChoice.Silence, false);
}

/// <summary>
/// Sends one live NDI® feed (NDI High Bandwidth, the normal NDI sender, not HX): captures a monitor or window, fits
/// it into the exact output size and sends those pixels with a frame descriptor of the same size. NDI's clock paces
/// the frames at the chosen rate. On Stop it sends a few fully transparent frames (as CueGem does), then removes the
/// feed. A blocked capture cannot hold up the sender or its shutdown.
/// </summary>
public sealed class NdiFeed : IDisposable
{
    public const int TransparentFramesOnStop = 5;
    private static int _abandoned;
    private static int _stopping_count;        // feeds whose Stop is still running (transparent frames, removal)
    private readonly object _stopLock = new();
    private Task? _stopTask;

    private readonly ScreenCapture _capture;
    private CaptureWorker? _worker;
    private readonly object _nativeLock = new();
    private readonly Thread _thread;
    private readonly IntPtr _sender;
    private readonly Action<NdiFeed>? _onEnded;
    private readonly AudioCapture? _audio;
    private float[] _planar = [];
    // two picture buffers for the asynchronous send: NDI compresses and sends one while the next is captured into
    // the other (NDI may use a buffer until the next send call, so they take turns)
    private readonly IntPtr[] _sendBuffers = new IntPtr[2];
    private int _nextBuffer;
    private bool _asyncPending;
    private readonly object _published = new();
    private IntPtr _lastBuffer;
    internal PictureControl Picture { get; } = new();
    public PictureMode Mode => Picture.Requested;
    private volatile PictureMode _publishedMode;
    public PictureMode PublishedMode => _publishedMode;
    public TimeSpan Elapsed => _clock.Elapsed;
    private long _lastSentMs;
    public double SecondsSinceSend => (_clock.ElapsedMilliseconds - Interlocked.Read(ref _lastSentMs)) / 1000d;
    private volatile float _level;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private volatile bool _stopping;
    private readonly object _exitLock = new();
    private bool _abandonedHere, _exited;   // guarded by _exitLock: who does the clean-up when Stop gave up waiting
    private int _cleanedUp;
    private long _framesSent;
    private long _lastGoodFrameMs;
    private volatile bool _hasPicture;
    public bool HasPicture => _hasPicture;

    public OutputFormat Format { get; }
    /// <summary>The name in brackets, e.g. "Board".</summary>
    public string Name { get; }
    /// <summary>The full name NDI is sending under, e.g. "GYM-PC (Board)", from the sender itself; null if
    /// this NDI runtime can't say.</summary>
    public string? SourceName { get; }
    public long FramesSent => Interlocked.Read(ref _framesSent);
    public CaptureResult LastResult { get; private set; } = CaptureResult.Ok;
    /// <summary>Seconds since a new picture was captured (the last one keeps being sent meanwhile).</summary>
    public double SecondsSinceGoodFrame => (_clock.ElapsedMilliseconds - Interlocked.Read(ref _lastGoodFrameMs)) / 1000.0;
    public string? Error { get; private set; }
    public bool Running => _thread.IsAlive && !_stopping;

    /// <summary>The sound being sent, or Silence (no sound is sent at all).</summary>
    public AudioChoice Audio { get; }
    /// <summary>Mute while sending: silence goes out instead of the sound, so receivers keep the same sound stream.</summary>
    private volatile bool _muted;
    public bool Muted { get => _muted; set => _muted = value; }
    internal bool AudioClosed => _stopping || Volatile.Read(ref _cleanedUp) != 0;
    /// <summary>True when the chosen part doesn't fit the source any more (see <see cref="ScreenCapture.RegionClipped"/>).</summary>
    public bool RegionClipped => _capture.RegionClipped;

    /// <summary>True when almost none of the chosen part is in the source any more (the last picture is being sent).</summary>
    public bool RegionLost => _capture.RegionLost;

    /// <summary>The loudest sample of the last moment, 0–1 (before Mute), for a level meter.</summary>
    public float AudioLevel => _level;

    /// <summary>True when the chosen sound source stopped working while sending (the picture carries on).</summary>
    public bool AudioLost => _audio?.Lost ?? false;

    /// <summary>For a camera: why no new picture is arriving (connecting, can't reach it…), or null.</summary>
    public string? StreamProblem => _capture.StreamProblem;

    /// <summary>The source being sent.</summary>
    public CaptureSource Source { get; }

    /// <summary>True while a feed couldn't be stopped cleanly yet (its sender was stuck), so NDI mustn't be shut
    /// down under it; NdiFinder.Dispose checks this.</summary>
    public static bool AnyAbandoned => Volatile.Read(ref _abandoned) > 0;

    /// <summary>True while any feed's Stop is still running; NDI mustn't be shut down until it's done.</summary>
    public static bool AnyStopping => Volatile.Read(ref _stopping_count) > 0;

    private NdiFeed(CaptureSource source, OutputFormat format, string name, Action<NdiFeed>? onEnded, FeedOptions options)
    {
        Format = format;
        Name = name;
        _onEnded = onEnded;
        Source = source;
        Audio = options.Audio;
        Muted = options.Muted;
        try
        {
            _sendBuffers[0] = Marshal.AllocHGlobal(format.Width * format.Height * 4);
            _sendBuffers[1] = Marshal.AllocHGlobal(format.Width * format.Height * 4);
            _capture = new ScreenCapture(source, format.Width, format.Height) { ShowPointer = options.ShowPointer && !source.IsStream, Region = options.Region, Look = options.Look };
            NdiFinder.UseInstalledRuntime();
            if (!Native.NDIlib_initialize()) throw new InvalidOperationException("The NDI® Runtime couldn't start on this PC.");
            var nameUtf8 = Marshal.StringToCoTaskMemUTF8(name);
            try
            {
                var settings = new Native.SendCreate { NdiName = nameUtf8, Groups = IntPtr.Zero, ClockVideo = 1, ClockAudio = 0 };
                _sender = Native.NDIlib_send_create(ref settings);
            }
            finally { Marshal.FreeCoTaskMem(nameUtf8); }
            if (_sender == IntPtr.Zero) throw new InvalidOperationException("NDI® couldn't create the feed.");
            SourceName = ReadSourceName(_sender);
            if (!options.Audio.IsSilence)
            {
                try { _audio = AudioCapture.Start(options.Audio, source.ProcessId, SendAudio); }
                catch { Native.NDIlib_send_destroy(_sender); throw; }
            }
        }
        catch { _capture?.Dispose(); FreeSendBuffers(); throw; }
        _thread = new Thread(Run) { IsBackground = true, Name = "NDI feed", Priority = ThreadPriority.AboveNormal };
    }

    /// <summary>Starts sending. <paramref name="name"/> is the part NDI shows in brackets, e.g. "Board".
    /// <paramref name="onEnded"/> runs on the sending thread if the feed stops by itself (window closed, monitor
    /// disconnected, error); it's in place before the first frame, so an immediate stop is never missed.</summary>
    public static NdiFeed Start(CaptureSource source, OutputFormat format, string name, Action<NdiFeed>? onEnded = null,
                                FeedOptions? options = null)
    {
        if (NdiFinder.Problem() is { } problem) throw new InvalidOperationException(problem);
        if (FeedName.Problem(name) is { } bad) throw new ArgumentException(bad, nameof(name));
        var feed = new NdiFeed(source, format, name.Trim(), onEnded, options ?? FeedOptions.Default);
        feed._thread.Start();
        return feed;
    }

    private static string? ReadSourceName(IntPtr sender)
    {
        try
        {
            var p = Native.NDIlib_send_get_source_name(sender);
            if (p == IntPtr.Zero) return null;
            var source = Marshal.PtrToStructure<Native.Source>(p);
            return Marshal.PtrToStringUTF8(source.NdiName);
        }
        catch (Exception) { return null; }   // an older runtime without this call: discovery still finds the name
    }

    private unsafe void Run()
    {
        try
        {
            var bytes = checked(Format.Width * Format.Height * 4);
            var latest = GC.AllocateUninitializedArray<uint>(bytes / 4, pinned: true);
            latest.AsSpan().Fill(0xff000000);
            _worker = new CaptureWorker(_capture.Capture, _capture.Dispose);
            fixed (uint* data = latest)
            {
                var pixels = (IntPtr)data;
                Action copy = () => Buffer.MemoryCopy((void*)_capture.Bits, (void*)pixels, bytes, bytes);
                while (!_stopping)
                {
                    // Prefetch during the clocked NDI send. Give a late capture a short
                    // grace period, but never wait for one to apply a picture change.
                    var result = _worker.Read(Mode != PublishedMode ? 0 : FramesSent == 0 ? 16 : 3, copy);
                    if (result == CaptureResult.Gone) { Error = _capture.GoneReason; break; }
                    if (result.HasValue) LastResult = result.Value;
                    if (result == CaptureResult.Ok)
                    {
                        _hasPicture = true;
                        Interlocked.Exchange(ref _lastGoodFrameMs, _clock.ElapsedMilliseconds);
                    }
                    else if (result == null && SecondsSinceGoodFrame > 2)
                        LastResult = Source.IsWindow ? CaptureResult.NotResponding :
                            Source.IsStream ? CaptureResult.StreamWaiting : CaptureResult.Failed;
                    if (_stopping) break;
                    SendFrameAsync(pixels);
                    Interlocked.Increment(ref _framesSent);
                }
            }
        }
        catch (Exception ex) { Error = $"The feed stopped: {ex.Message}"; }
        finally
        {
            _worker?.Dispose();
            bool mine;
            lock (_exitLock) { _exited = true; mine = _abandonedHere; }
            if (mine)
            {
                // Stop gave up waiting for this thread; finish the clean-up now that the sender has returned
                Cleanup();
                Interlocked.Decrement(ref _abandoned);
            }
        }
        if (!_stopping)
        {
            try { _onEnded?.Invoke(this); }
            catch (Exception) { /* the window may be closing; nothing left to tell */ }
        }
    }

    /// <summary>The synchronous send has finished with the pixels when it returns; the clocked sender blocks to pace
    /// frames at the declared rate, so there's no second clock here.</summary>
    private void SendFrame(IntPtr pixels)
    {
        var frame = Frame(pixels);
        Native.NDIlib_send_send_video_v2(_sender, ref frame);
    }

    /// <summary>Copies the picture into the next send buffer and hands it to NDI without waiting for the compression,
    /// so the next capture overlaps it. The clocked sender still paces the frames at the declared rate.</summary>
    private unsafe void SendFrameAsync(IntPtr pixels)
    {
        var buffer = _sendBuffers[_nextBuffer];
        _nextBuffer ^= 1;
        var bytes = (long)Format.Width * Format.Height * 4;
        var mode = Picture.Render(buffer, pixels, _lastBuffer, (int)bytes);
        var frame = Frame(buffer);
        Native.NDIlib_send_send_video_async_v2(_sender, ref frame);
        _asyncPending = true;
        // The next write uses the other buffer. Publish only after NDI accepts this one.
        lock (_published) { _lastBuffer = buffer; _publishedMode = mode; }
        Interlocked.Exchange(ref _lastSentMs, _clock.ElapsedMilliseconds);
    }

    private Native.VideoFrameV2 Frame(IntPtr pixels) => new()
    {
        Xres = Format.Width, Yres = Format.Height, FourCC = Native.FourCcBgra,
        FrameRateN = Format.RateNumerator, FrameRateD = Format.RateDenominator,
        PictureAspectRatio = (float)Format.Width / Format.Height,   // square pixels
        FrameFormatType = Native.FrameFormatProgressive,
        Timecode = Native.TimecodeSynthesize,
        Data = pixels, LineStrideInBytes = Format.Width * 4,
    };

    private void FreeSendBuffers()
    {
        for (var i = 0; i < _sendBuffers.Length; i++)
        {
            if (_sendBuffers[i] != IntPtr.Zero) Marshal.FreeHGlobal(_sendBuffers[i]);
            _sendBuffers[i] = IntPtr.Zero;
        }
    }

    /// <summary>Sends one block of sound (interleaved stereo floats in −1…1) as NDI planar float audio. NDI's
    /// reference level maps ±10.0 to full scale (as CueGem does), so samples are multiplied by 10. Runs on the sound
    /// thread; NDI allows sending sound and pictures from different threads.</summary>
    private void SendAudio(float[] interleaved, int frames)
    {
        if (AudioClosed) return;
        var peak = 0f;
        for (var i = 0; i < frames * 2; i++) peak = Math.Max(peak, Math.Abs(interleaved[i]));
        _level = Math.Max(peak, _level * 0.9f);
        var gain = Muted || Mode == PictureMode.Blackout || PublishedMode == PictureMode.Blackout ? 0f : 10f;
        if (_planar.Length != frames * 2) _planar = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            _planar[i] = interleaved[i * 2] * gain;
            _planar[frames + i] = interleaved[i * 2 + 1] * gain;
        }
        var pin = GCHandle.Alloc(_planar, GCHandleType.Pinned);
        // under the same lock as removing the sender, so sound is never sent to a sender being destroyed
        Monitor.Enter(_nativeLock);
        try
        {
            if (AudioClosed) return;
            var frame = new Native.AudioFrameV3
            {
                SampleRate = AudioCapture.SampleRate, Channels = AudioCapture.Channels, Samples = frames,
                Timecode = Native.TimecodeSynthesize, FourCC = Native.FourCcFltp,
                Data = pin.AddrOfPinnedObject(), ChannelStrideInBytes = frames * sizeof(float),
            };
            Native.NDIlib_send_send_audio_v3(_sender, ref frame);
        }
        finally { Monitor.Exit(_nativeLock); pin.Free(); }
    }

    /// <summary>Connections reported by NDI. A single receiving app can open more than one.</summary>
    public int Receivers
    {
        get { lock (_nativeLock) return Volatile.Read(ref _cleanedUp) != 0 ? 0 : Native.NDIlib_send_get_no_connections(_sender, 0); }
    }

    /// <summary>Copy the last submitted buffer without waiting on the capture thread.</summary>
    public Bitmap? Snapshot()
    {
        lock (_published)
        {
            if (_lastBuffer == IntPtr.Zero || Volatile.Read(ref _cleanedUp) != 0) return null;
            using var view = new Bitmap(Format.Width, Format.Height, Format.Width * 4,
                System.Drawing.Imaging.PixelFormat.Format32bppRgb, _lastBuffer);
            return new Bitmap(view);
        }
    }

    public void Dispose() => StopAsync().Wait();

    /// <summary>Stops sending: waits up to 5 s for the last frame, sends transparent frames, removes the feed. Every
    /// caller (Stop, closing the window, the feed ending by itself) gets the same task, so nothing can shut NDI down
    /// while the clean-up is still running. If the native send itself stalls, cleanup runs when it returns.</summary>
    public Task StopAsync()
    {
        lock (_stopLock)
        {
            if (_stopTask is not null) return _stopTask;
            _stopping = true;
            _audio?.RequestStop();
            Interlocked.Increment(ref _stopping_count);
            _stopTask = Task.Run(() =>
            {
                try { StopCore(); }
                finally { Interlocked.Decrement(ref _stopping_count); }
            });
            return _stopTask;
        }
    }

    private void StopCore()
    {
        if (Thread.CurrentThread != _thread && _thread.IsAlive && !_thread.Join(TimeSpan.FromSeconds(5)))
        {
            lock (_exitLock)
            {
                if (!_exited)
                {
                    _abandonedHere = true;             // the thread cleans up when it gets out
                    Interlocked.Increment(ref _abandoned);
                    return;
                }
            }
        }
        Cleanup();
    }

    private void Cleanup()
    {
        if (Interlocked.Exchange(ref _cleanedUp, 1) != 0) return;
        _audio?.Dispose();   // the sound thread stops before the feed goes
        var size = Format.Width * Format.Height * 4;
        var transparent = Marshal.AllocHGlobal(size);
        try
        {
            // NDI is done with the last asynchronous picture once this returns (a null frame waits for it)
            if (_asyncPending) Native.NDIlib_send_send_video_async_v2(_sender, IntPtr.Zero);
            unsafe { new Span<byte>((void*)transparent, size).Clear(); }
            for (var i = 0; i < TransparentFramesOnStop; i++) SendFrame(transparent);
        }
        catch (Exception) { /* removing the feed below matters more than the clean-up frames */ }
        finally { Marshal.FreeHGlobal(transparent); }
        lock (_nativeLock) Native.NDIlib_send_destroy(_sender);
        lock (_published) FreeSendBuffers();   // only now: NDI may use a buffer until the sender is flushed or gone
        // NDIlib_destroy is left to NdiFinder.Dispose when the window closes (initialize may be called many times)
        if (_worker == null) _capture.Dispose(); // worker owns capture once started
    }

    internal static class Native
    {
        private const string Dll = NdiFinder.RuntimeDll;
        internal const int FourCcBgra = 0x41524742;              // 'BGRA'
        internal const int FrameFormatProgressive = 1;
        internal const int FourCcFltp = 0x70544C46;              // 'FLTp': planar 32-bit float
        internal const long TimecodeSynthesize = long.MaxValue;   // NDIlib_send_timecode_synthesize

        // NDIlib_send_create_t { const char* p_ndi_name; const char* p_groups; bool clock_video; bool clock_audio; }
        [StructLayout(LayoutKind.Sequential)]
        internal struct SendCreate { internal IntPtr NdiName; internal IntPtr Groups; internal byte ClockVideo; internal byte ClockAudio; }

        // NDIlib_video_frame_v2_t
        [StructLayout(LayoutKind.Sequential)]
        internal struct VideoFrameV2
        {
            internal int Xres; internal int Yres; internal int FourCC; internal int FrameRateN; internal int FrameRateD;
            internal float PictureAspectRatio; internal int FrameFormatType; internal long Timecode; internal IntPtr Data;
            internal int LineStrideInBytes; internal IntPtr Metadata; internal long Timestamp;
        }

        // NDIlib_audio_frame_v3_t
        [StructLayout(LayoutKind.Sequential)]
        internal struct AudioFrameV3
        {
            internal int SampleRate; internal int Channels; internal int Samples; internal long Timecode; internal int FourCC;
            internal IntPtr Data; internal int ChannelStrideInBytes; internal IntPtr Metadata; internal long Timestamp;
        }

        // NDIlib_source_t { const char* p_ndi_name; const char* p_url_address; }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Source { internal IntPtr NdiName; internal IntPtr UrlAddress; }

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.U1)]
        internal static extern bool NDIlib_initialize();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern IntPtr NDIlib_send_create(ref SendCreate settings);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void NDIlib_send_destroy(IntPtr sender);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void NDIlib_send_send_video_v2(IntPtr sender, ref VideoFrameV2 frame);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void NDIlib_send_send_video_async_v2(IntPtr sender, ref VideoFrameV2 frame);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void NDIlib_send_send_video_async_v2(IntPtr sender, IntPtr frame);   // null: wait for the last one
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int NDIlib_send_get_no_connections(IntPtr sender, uint timeoutMs);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void NDIlib_send_send_audio_v3(IntPtr sender, ref AudioFrameV3 frame);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern IntPtr NDIlib_send_get_source_name(IntPtr sender);
    }
}
