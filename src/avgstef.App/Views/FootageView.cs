using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using avgstef.App.Converters;
using avgstef.Core.Gaming;
using avgstef.Resources.Controls;

namespace avgstef.App.Views;

/// <summary>
/// Shows a game's real footage: its wide picture first, then the silent video loop fades in once it is ready. The video
/// pauses when avgstef is not the window in use, and only the picture is shown when motion is turned off.
/// </summary>
public sealed class FootageView : Grid
{
    public static readonly DependencyProperty MediaProperty = DependencyProperty.Register(nameof(Media), typeof(GameMedia), typeof(FootageView),
        new PropertyMetadata(null, (d, _) => ((FootageView)d).Show()));

    public static readonly DependencyProperty PlaysVideoProperty = DependencyProperty.Register(nameof(PlaysVideo), typeof(bool), typeof(FootageView),
        new PropertyMetadata(true, (d, _) => ((FootageView)d).Show()));

    private static readonly FileToThumbnailConverter Pictures = new();

    private readonly Image _still = new() { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _watch = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
    private MediaElement? _video;
    private string? _playing;
    private bool _paused;

    public FootageView()
    {
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(_still, BitmapScalingMode.HighQuality);
        Children.Add(_still);
        _watch.Tick += (_, _) => FollowWindow();
        Loaded += (_, _) => Show();
        Unloaded += (_, _) => StopVideo();
        IsVisibleChanged += (_, _) => Show();
    }

    /// <summary>Why the last video could not be played, for the log and the screenshot tool.</summary>
    public static string? LastProblem { get; private set; }

    /// <summary>Raised with the file when Windows could not play it.</summary>
    public static event EventHandler<string>? VideoFailed;

    /// <summary>The file that started last.</summary>
    public static string? NowPlaying { get; private set; }

    /// <summary>True once a video has really started.</summary>
    public static bool HasPlayed { get; private set; }

    public GameMedia? Media { get => (GameMedia?)GetValue(MediaProperty); set => SetValue(MediaProperty, value); }

    public bool PlaysVideo { get => (bool)GetValue(PlaysVideoProperty); set => SetValue(PlaysVideoProperty, value); }

    private void Show()
    {
        var media = Media ?? GameMedia.Empty;
        var picture = media.Hero ?? media.Cover;
        _still.Source = picture is null ? null : Pictures.Convert(picture, typeof(ImageSource), "1600", System.Globalization.CultureInfo.InvariantCulture) as ImageSource;
        var wanted = PlaysVideo && IsLoaded && IsVisible && MotionSettings.AnimationsEnabled ? media.Video : null;
        if (wanted == _playing)
        {
            return;
        }

        StopVideo();
        if (wanted is null)
        {
            return;
        }

        _playing = wanted;
        var video = new MediaElement
        {
            Source = new Uri(wanted, UriKind.Absolute),
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Close,
            IsMuted = true,
            ScrubbingEnabled = false,
            Stretch = Stretch.UniformToFill,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0,
        };
        video.MediaOpened += (_, _) =>
        {
            HasPlayed = true;
            NowPlaying = wanted;
            video.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(500)));
        };
        video.MediaEnded += (_, _) =>
        {
            video.Position = TimeSpan.Zero;
            video.Play();
        };
        video.MediaFailed += (_, e) =>
        {
            // The picture stays, so nothing is missing on screen.
            LastProblem = $"{wanted}: {e.ErrorException?.Message}";
            StopVideo();
            _playing = wanted;
            VideoFailed?.Invoke(this, wanted);
        };
        _video = video;
        _paused = false;
        Children.Add(video);
        video.Play();
        _watch.Start();
    }

    private void FollowWindow()
    {
        if (_video is null || _paused == Pulse.IsSuspended)
        {
            return;
        }

        _paused = Pulse.IsSuspended;
        if (_paused)
        {
            _video.Pause();
        }
        else
        {
            _video.Play();
        }
    }

    private void StopVideo()
    {
        _watch.Stop();
        _playing = null;
        if (_video is { } video)
        {
            _video = null;
            video.Close();
            Children.Remove(video);
        }
    }
}
