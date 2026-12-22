using System.Windows;
using System.Windows.Media;

namespace avgstef.Resources.Controls;

/// <summary>
/// Drawn cover art for games that have no picture: one of seven simple scenes in the game's own colours. With
/// <see cref="IsAnimated"/> the layers float, and the road scene drives.
/// </summary>
public sealed class GameScene : LiveElement
{
    public const int SceneCount = 7;

    private static readonly (string Back, string Front)[] Shapes =
    [
        ("M0,100 V62 H170 V100 Z", "M92,62 A18,18 0 1 1 128,62 Z M104,70 H112 L118,100 H98 Z"),
        ("M-10,112 V62 L40,30 72,60 104,22 180,78 V112 Z", "M104,22 L118,34 104,40 92,36 Z M40,30 L50,40 38,44 30,38 Z"),
        ("M-10,112 V70 H180 V112 Z M36,70 V48 H44 V70 Z M120,70 V44 H128 V70 Z", "M40,18 A17,17 0 1 1 39.9,18 Z M124,14 A17,17 0 1 1 123.9,14 Z"),
        ("M50,30 H82 V62 H50 Z M82,62 H114 V94 H82 Z M130,30 H162 V62 H130 Z", "M82,30 H114 V62 H82 Z M130,62 H162 V94 H130 Z"),
        ("M-10,-10 H60 L116,112 H-10 Z M130,-10 H180 V112 H176 Z", "M60,-10 H70 L126,112 H116 Z"),
        ("M-10,112 V66 Q42,50 85,66 T180,66 V112 Z", "M100,58 V16 L132,54 Z"),
        ("F0 M115,12 A38,38 0 1 1 114.9,12 Z M115,30 A20,20 0 1 1 114.9,30 Z", "M115,40 A10,10 0 1 1 114.9,40 Z"),
    ];

    private static readonly (Geometry Back, Geometry Front)[] Geometries = Shapes.Select(s => (Freeze(s.Back), Freeze(s.Front))).ToArray();
    private static readonly Geometry FarRidge = Freeze("M0,190 L90,140 170,178 270,112 360,176 450,150 540,196 640,134 720,172 800,138 V260 H0 Z");
    private static readonly Geometry NearRidge = Freeze("M0,232 L120,196 240,226 380,188 500,228 640,194 800,230 V300 H0 Z");
    private static readonly Geometry Road = Freeze("M548,244 H572 L830,390 H310 Z");
    private static readonly Geometry CenterDash = Freeze("M552,320 H568 L574,356 H546 Z");
    private static readonly Geometry SidePosts = Freeze("M400,322 H410 L396,350 H382 Z M710,322 H720 L738,350 H724 Z");
    private static readonly Geometry Car = Freeze("M478,300 L492,280 H532 L548,300 556,306 V324 H470 V306 Z");

    public static readonly DependencyProperty SceneProperty = DependencyProperty.Register(
        nameof(Scene), typeof(int), typeof(GameScene), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender, null, (_, v) => Math.Abs((int)v) % SceneCount));

    public static readonly DependencyProperty SkyProperty = DependencyProperty.Register(
        nameof(Sky), typeof(Color), typeof(GameScene), new FrameworkPropertyMetadata(Color.FromRgb(0x2A, 0x15, 0x24), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BackProperty = DependencyProperty.Register(
        nameof(Back), typeof(Color), typeof(GameScene), new FrameworkPropertyMetadata(Color.FromRgb(0x7A, 0x2C, 0x2A), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FrontProperty = DependencyProperty.Register(
        nameof(Front), typeof(Color), typeof(GameScene), new FrameworkPropertyMetadata(Color.FromRgb(0xFF, 0xB0, 0x67), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsAnimatedProperty = DependencyProperty.Register(
        nameof(IsAnimated), typeof(bool), typeof(GameScene), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    private double _time;

    public GameScene()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
    }

    public int Scene { get => (int)GetValue(SceneProperty); set => SetValue(SceneProperty, value); }

    public Color Sky { get => (Color)GetValue(SkyProperty); set => SetValue(SkyProperty, value); }

    public Color Back { get => (Color)GetValue(BackProperty); set => SetValue(BackProperty, value); }

    public Color Front { get => (Color)GetValue(FrontProperty); set => SetValue(FrontProperty, value); }

    public bool IsAnimated { get => (bool)GetValue(IsAnimatedProperty); set => SetValue(IsAnimatedProperty, value); }

    protected override void Advance(double seconds)
    {
        if (IsAnimated)
        {
            _time += seconds;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        drawingContext.DrawRectangle(Solid(Sky), null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (Scene == 0 && IsAnimated)
        {
            Fill(drawingContext, 800, 380);
            DrawRoad(drawingContext);
        }
        else
        {
            Fill(drawingContext, 170, 100);
            var float1 = IsAnimated ? Math.Sin(_time * 0.7) * 2 : 0;
            var float2 = IsAnimated ? Math.Sin((_time * 0.9) + 1.3) * 2 : 0;
            drawingContext.PushTransform(new TranslateTransform(0, float1));
            drawingContext.DrawGeometry(Solid(Back), null, Geometries[Scene].Back);
            drawingContext.Pop();
            drawingContext.PushTransform(new TranslateTransform(0, Scene == 1 ? float1 : float2));
            drawingContext.DrawGeometry(Solid(Front), null, Geometries[Scene].Front);
            drawingContext.Pop();
        }

        drawingContext.Pop();
        if (IsAnimated)
        {
            DrawEmbers(drawingContext);
        }
    }

    private void DrawRoad(DrawingContext drawingContext)
    {
        var sun = new Point(560, 172);
        var pulse = 1 + (Math.Sin(_time * 1.2) * 0.05);
        drawingContext.DrawRectangle(Solid(Mix(Sky, Back, 0.35)), null, new Rect(0, 70, 800, 72));
        drawingContext.DrawRectangle(Solid(Back), null, new Rect(0, 140, 800, 52));
        drawingContext.DrawRectangle(Solid(Mix(Back, Front, 0.45)), null, new Rect(0, 190, 800, 42));
        drawingContext.DrawEllipse(Glow(Front, 0.55), null, sun, 190 * pulse, 190 * pulse);
        drawingContext.DrawEllipse(Solid(Front), null, sun, 64, 64);
        drawingContext.DrawGeometry(Solid(Mix(Sky, Back, 0.18)), null, FarRidge);
        drawingContext.DrawGeometry(Solid(Mix(Sky, Colors.Black, 0.2)), null, NearRidge);
        var ground = Mix(Sky, Colors.Black, 0.6);
        drawingContext.DrawRectangle(Solid(ground), null, new Rect(0, 244, 800, 180));
        drawingContext.DrawGeometry(Solid(Mix(ground, Colors.White, 0.07)), null, Road);

        var accent = Mix(Back, Color.FromRgb(0xFF, 0x7A, 0x1A), 0.8);
        for (var i = 0; i < 5; i++)
        {
            var t = ((_time / 1.7) + (i / 5.0)) % 1;
            var scale = 0.04 + (1.7 * t * t * t);
            drawingContext.PushTransform(new ScaleTransform(scale, scale, 560, 244));
            drawingContext.DrawGeometry(Solid(Front, Math.Min(1, t * 3)), null, CenterDash);
            drawingContext.DrawGeometry(Solid(accent, Math.Min(1, t * 3)), null, SidePosts);
            drawingContext.Pop();
        }

        drawingContext.PushTransform(new TranslateTransform(0, Math.Sin(_time * 7) * 0.9));
        drawingContext.DrawGeometry(Solid(Color.FromRgb(0x0A, 0x07, 0x09)), null, Car);
        var tail = Color.FromRgb(0xFF, 0x4D, 0x3A);
        foreach (var x in new[] { 482.0, 544.0 })
        {
            drawingContext.DrawEllipse(Glow(tail, 0.7), null, new Point(x, 311), 34, 18);
            drawingContext.DrawRectangle(Solid(tail), null, new Rect(x - 8, 308, 16, 6));
        }

        drawingContext.Pop();
    }

    private void DrawEmbers(DrawingContext drawingContext)
    {
        for (var i = 0; i < 16; i++)
        {
            var seed = ((i * 73) % 100) / 100.0;
            var life = ((_time / (4 + (seed * 4))) + (((i * 37) % 100) / 100.0)) % 1;
            var x = ActualWidth * (0.36 + (seed * 0.62)) + (life * 46);
            var y = ActualHeight * (1.02 - (life * 0.8));
            var alpha = Math.Sin(life * Math.PI) * 0.8;
            var r = 1.4 + (((i * 29) % 10) / 6.0);
            drawingContext.DrawEllipse(Solid(Front, alpha * 0.25), null, new Point(x, y), r * 3, r * 3);
            drawingContext.DrawEllipse(Solid(Front, alpha), null, new Point(x, y), r, r);
        }
    }

    /// <summary>Scales a scene drawn on a w × h page so it covers the element, centred.</summary>
    private void Fill(DrawingContext drawingContext, double width, double height)
    {
        var scale = Math.Max(ActualWidth / width, ActualHeight / height);
        var matrix = new Matrix(scale, 0, 0, scale, (ActualWidth - (width * scale)) / 2, (ActualHeight - (height * scale)) / 2);
        drawingContext.PushTransform(new MatrixTransform(matrix));
    }

    private static Geometry Freeze(string data)
    {
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        return geometry;
    }
}
