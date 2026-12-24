using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace avgstef.App.Services;

/// <summary>
/// Plays a short clip in a loop, without sound, into <see cref="Picture"/>. It uses avgstef's own decoder (see the folder
/// "native"), so it does not matter whether Windows Media Player is installed. Decoding runs on its own thread.
/// </summary>
public sealed class ClipPlayer : IDisposable
{
    private const double FastestStep = 1 / 32.0;
    private const string Library = "avgstef_video.dll";

    private readonly string _path;
    private readonly int _maxWidth;
    private readonly int _maxHeight;
    private readonly Dispatcher _dispatcher;
    private readonly CancellationTokenSource _end = new();
    private readonly ManualResetEventSlim _running = new(true);
    private readonly object _gate = new();
    private bool _closed;

    public ClipPlayer(string path, int maxWidth, int maxHeight, Dispatcher dispatcher)
    {
        _path = path ?? throw new ArgumentNullException(nameof(path));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        (_maxWidth, _maxHeight) = (Math.Clamp(maxWidth, 320, 1920), Math.Clamp(maxHeight, 180, 1080));
    }

    /// <summary>Raised on the UI thread with the first picture.</summary>
    public event EventHandler? Started;

    /// <summary>Raised on the UI thread when the clip cannot be played, with the reason.</summary>
    public event EventHandler<string>? Failed;

    public WriteableBitmap? Picture { get; private set; }

    /// <summary>Pictures shown so far.</summary>
    public int Shown { get; private set; }

    public bool IsPaused
    {
        get => !_running.IsSet;
        set
        {
            if (value)
            {
                _running.Reset();
            }
            else
            {
                _running.Set();
            }
        }
    }

    public void Play() => new Thread(Run) { IsBackground = true, Name = "avgstef clip", Priority = ThreadPriority.BelowNormal }.Start();

    public void Dispose()
    {
        lock (_gate)
        {
            _closed = true;
        }

        _end.Cancel();
    }

    /// <summary>
    /// The length of one line and of the whole picture in bytes. The converter works in blocks of pixels and may write up to 32
    /// bytes behind the last pixel of a line, so every line is rounded up and the end gets spare room.
    /// </summary>
    internal static (int Stride, int Size) Memory(int width, int height)
    {
        const int block = 64;
        var stride = ((width * 4) + block - 1) / block * block;
        return (stride, checked((stride * height) + block));
    }

    private void Run()
    {
        var clip = IntPtr.Zero;
        var pixels = IntPtr.Zero;
        try
        {
            clip = Open(_path, _maxWidth, _maxHeight, Math.Clamp(Environment.ProcessorCount / 2, 1, 4), out var width, out var height, out _, out var error);
            if (clip == IntPtr.Zero)
            {
                Fail($"The file could not be opened ({error}).");
                return;
            }

            var (stride, size) = Memory(width, height);
            pixels = Marshal.AllocHGlobal(size);
            var shown = new SemaphoreSlim(1);
            var clock = Stopwatch.StartNew();
            var origin = double.NaN;
            while (!_end.IsCancellationRequested)
            {
                if (!_running.IsSet)
                {
                    _running.Wait(_end.Token);
                    origin = double.NaN;
                }

                // The same memory is used for every picture, so the last one must have been taken over first.
                shown.Wait(_end.Token);

                var result = Next(clip, pixels, stride, FastestStep, out var time);
                if (result < 0)
                {
                    Fail($"The video stopped ({result}).");
                    return;
                }

                var now = clock.Elapsed.TotalSeconds;
                if (result == 2 || double.IsNaN(origin) || now - origin - time > 0.25)
                {
                    // A new round, or the PC was busy: go on from here instead of hurrying after the clock.
                    origin = now - time + (result == 2 ? FastestStep : 0);
                }

                var wait = origin + time - now;
                if (wait > 0.001 && _end.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(Math.Min(wait, 1))))
                {
                    break;
                }

                var source = pixels;
                _dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
                {
                    lock (_gate)
                    {
                        if (_closed)
                        {
                            return;
                        }

                        Picture ??= new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
                        Picture.WritePixels(new Int32Rect(0, 0, width, height), source, stride * height, stride);
                    }

                    shown.Release();
                    if (Shown++ == 0)
                    {
                        Started?.Invoke(this, EventArgs.Empty);
                    }
                });
            }
        }
        catch (OperationCanceledException)
        {
            // Closed while paused.
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or OutOfMemoryException)
        {
            Fail(ex.Message);
        }
        finally
        {
            lock (_gate)
            {
                // From here on nothing on the UI thread touches the memory any more.
                _closed = true;
                if (pixels != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(pixels);
                }
            }

            if (clip != IntPtr.Zero)
            {
                Close(clip);
            }
        }
    }

    private void Fail(string reason) => _dispatcher.BeginInvoke(() =>
    {
        if (!_end.IsCancellationRequested)
        {
            Failed?.Invoke(this, reason);
        }
    });

    [DllImport(Library, EntryPoint = "avgstef_clip_open", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int maxWidth, int maxHeight, int threads, out int width, out int height, out double seconds, out int error);

    [DllImport(Library, EntryPoint = "avgstef_clip_next", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Next(IntPtr clip, IntPtr pixels, int stride, double minStep, out double time);

    [DllImport(Library, EntryPoint = "avgstef_clip_close", CallingConvention = CallingConvention.Cdecl)]
    private static extern void Close(IntPtr clip);
}
