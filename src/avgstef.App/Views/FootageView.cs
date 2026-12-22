using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using avgstef.App.Converters;
using avgstef.App.Services;
using avgstef.Core.Gaming;
using avgstef.Resources.Controls;

namespace avgstef.App.Views;

/// <summary>
/// Shows a game's real footage: its wide picture first, which slowly moves, then the silent video fades in. Changing the
/// game fades from one to the other. The video pauses while a game runs or the window is minimized.
/// </summary>
public sealed class FootageView : Grid
{
    public static readonly DependencyProperty MediaProperty = DependencyProperty.Register(nameof(Media), typeof(GameMedia), typeof(FootageView),
        new PropertyMetadata(null, (d, _) => ((FootageView)d).Show()));

    public static readonly DependencyProperty PlaysVideoProperty = DependencyProperty.Register(nameof(PlaysVideo), typeof(bool), typeof(FootageView),
        new PropertyMetadata(true, (d, _) => ((FootageView)d).Show()));

    private static readonly FileToThumbnailConverter Pictures = new();

    private readonly DispatcherTimer _watch = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
    private Image? _still;
    private string? _stillPath;
    private Image? _screen;
    private ClipPlayer? _clip;
    private string? _playing;

    public FootageView()
    {
        ClipToBounds = true;
        _watch.Tick += (_, _) => FollowWindow();
        Loaded += (_, _) => Show();
        Unloaded += (_, _) => StopVideo(false);
        IsVisibleChanged += (_, _) => Show();
    }

    /// <summary>Raised with the file when it could not be played.</summary>
    public static event EventHandler<string>? VideoFailed;

    /// <summary>Why the last video could not be played, for the log and the screenshot tool.</summary>
    public static string? LastProblem { get; private set; }

    /// <summary>The file that started last.</summary>
    public static string? NowPlaying { get; private set; }

    /// <summary>True once a video has really started.</summary>
    public static bool HasPlayed { get; private set; }

    /// <summary>Pictures of the current video that were really shown.</summary>
    public int ShownPictures => _clip?.Shown ?? 0;

    public GameMedia? Media { get => (GameMedia?)GetValue(MediaProperty); set => SetValue(MediaProperty, value); }

    public bool PlaysVideo { get => (bool)GetValue(PlaysVideoProperty); set => SetValue(PlaysVideoProperty, value); }

    private static Image Layer() => new()
    {
        Stretch = Stretch.UniformToFill,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private void Show()
    {
        var media = Media ?? GameMedia.Empty;
        ShowStill(media.Hero ?? media.Cover);
        var wanted = PlaysVideo && IsLoaded && IsVisible && MotionSettings.AnimationsEnabled ? media.Video : null;
        if (wanted == _playing)
        {
            return;
        }

        StopVideo(IsVisible);
        if (wanted is not null)
        {
            StartVideo(wanted);
        }
    }

    private void ShowStill(string? path)
    {
        if (path == _stillPath && (_still is not null || path is null))
        {
            return;
        }

        _stillPath = path;
        var old = _still;
        _still = null;
        if (path is not null && Pictures.Convert(path, typeof(ImageSource), "1920", CultureInfo.InvariantCulture) is ImageSource picture)
        {
            _still = Layer();
            _still.Source = picture;
            RenderOptions.SetBitmapScalingMode(_still, BitmapScalingMode.HighQuality);
            Children.Insert(old is null ? 0 : Children.IndexOf(old) + 1, _still);
            Drift(_still);
            if (old is not null && MotionSettings.AnimationsEnabled)
            {
                _still.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(520)));
            }
        }

        if (old is not null)
        {
            // Stays underneath until the new picture covers it.
            FadeAway(old, _still is null ? 300 : 620, keepOpaque: _still is not null);
        }
    }

    /// <summary>A very slow camera move, so a game without a video does not look frozen.</summary>
    private static void Drift(UIElement picture)
    {
        if (!MotionSettings.AnimationsEnabled)
        {
            return;
        }

        var zoom = new ScaleTransform(1, 1);
        picture.RenderTransformOrigin = new Point(0.5, 0.4);
        picture.RenderTransform = zoom;
        var move = new DoubleAnimation(1.0, 1.07, TimeSpan.FromSeconds(16)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        Timeline.SetDesiredFrameRate(move, 30);
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty, move);
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty, move);
    }

    private void StartVideo(string path)
    {
        _playing = path;
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var clip = new ClipPlayer(path, (int)Math.Max(960, ActualWidth * dpi), 1080, Dispatcher) { IsPaused = Pulse.IsSuspended };
        _clip = clip;
        clip.Started += (_, _) =>
        {
            if (_clip != clip)
            {
                return;
            }

            HasPlayed = true;
            NowPlaying = path;
            _screen = Layer();
            _screen.Source = clip.Picture;
            RenderOptions.SetBitmapScalingMode(_screen, BitmapScalingMode.Linear);
            Children.Add(_screen);
            _screen.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(700)));
        };
        clip.Failed += (_, reason) =>
        {
            if (_clip != clip)
            {
                return;
            }

            // The picture stays, so nothing is missing on screen.
            LastProblem = $"{path}: {reason}";
            StopVideo(true);
            _playing = path;
            VideoFailed?.Invoke(this, path);
        };
        clip.Play();
        _watch.Start();
    }

    private void FollowWindow()
    {
        if (_clip is not null && _clip.IsPaused != Pulse.IsSuspended)
        {
            _clip.IsPaused = Pulse.IsSuspended;
        }
    }

    private void StopVideo(bool fade)
    {
        _watch.Stop();
        _playing = null;
        _clip?.Dispose();
        _clip = null;
        if (_screen is { } screen)
        {
            _screen = null;
            FadeAway(screen, fade ? 420 : 0, keepOpaque: false);
        }
    }

    private void FadeAway(UIElement layer, double milliseconds, bool keepOpaque)
    {
        if (milliseconds <= 0 || !MotionSettings.AnimationsEnabled)
        {
            Children.Remove(layer);
            return;
        }

        var fade = new DoubleAnimation(keepOpaque ? 1 : 0, TimeSpan.FromMilliseconds(milliseconds));
        fade.Completed += (_, _) => Children.Remove(layer);
        layer.BeginAnimation(OpacityProperty, fade);
    }
}
