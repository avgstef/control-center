namespace avgstef.Core.Hud;

public enum CrosshairShape
{
    Cross,
    Dot,
    Circle,
    T,
}

/// <summary>avgstef's own crosshair, drawn in the middle of the screen the game runs on. It is a normal window; the game is not touched.</summary>
public sealed class CrosshairConfig
{
    public bool Enabled { get; set; }

    public bool OnlyInGames { get; set; } = true;

    public CrosshairShape Shape { get; set; }

    /// <summary>Length of a line, or the size of the dot or circle, in pixels.</summary>
    public int Size { get; set; } = 6;

    public int Gap { get; set; } = 3;

    public int Thickness { get; set; } = 2;

    public bool CenterDot { get; set; }

    public bool Outline { get; set; } = true;

    public int Opacity { get; set; } = 100;

    public string Color { get; set; } = "#00FF7F";

    public CrosshairConfig Clone() => (CrosshairConfig)MemberwiseClone();

    public void Normalize()
    {
        if (!Enum.IsDefined(Shape))
        {
            Shape = CrosshairShape.Cross;
        }

        Size = Math.Clamp(Size, 1, 40);
        Gap = Math.Clamp(Gap, 0, 30);
        Thickness = Math.Clamp(Thickness, 1, 10);
        Opacity = Math.Clamp(Opacity, 20, 100);
        if (Color is not { Length: 7 } || Color[0] != '#' || !Color.Skip(1).All(Uri.IsHexDigit))
        {
            Color = "#00FF7F";
        }
    }

    /// <summary>The bars as left, top, width and height around the middle (0, 0). Circles are drawn by the view.</summary>
    public IReadOnlyList<(double Left, double Top, double Width, double Height)> Bars()
    {
        double t = Thickness;
        double half = t / 2;
        var bars = new List<(double, double, double, double)>();
        if (Shape is CrosshairShape.Cross or CrosshairShape.T)
        {
            bars.Add((-half - Gap - Size, -half, Size, t));
            bars.Add((half + Gap, -half, Size, t));
            bars.Add((-half, half + Gap, t, Size));
            if (Shape == CrosshairShape.Cross)
            {
                bars.Add((-half, -half - Gap - Size, t, Size));
            }
        }

        if (CenterDot && Shape != CrosshairShape.Dot)
        {
            bars.Add((-half, -half, t, t));
        }

        return bars;
    }
}

/// <summary>What a shortcut can do.</summary>
public enum HotkeyAction
{
    Overlay,
    Crosshair,
    Boost,
    NextProfile,
    FrameTest,
    Open,
}

/// <summary>Shortcuts as text ("Alt+O"). Empty means none.</summary>
public static class Hotkeys
{
    public static IReadOnlyDictionary<HotkeyAction, string> Defaults { get; } = new Dictionary<HotkeyAction, string>
    {
        [HotkeyAction.Overlay] = "Alt+O",
        [HotkeyAction.Crosshair] = "Alt+X",
        [HotkeyAction.Boost] = string.Empty,
        [HotkeyAction.NextProfile] = "Alt+P",
        [HotkeyAction.FrameTest] = "Ctrl+F11",
        [HotkeyAction.Open] = string.Empty,
    };

    private static readonly string[] Modifiers = ["Ctrl", "Alt", "Shift", "Win"];

    /// <summary>"shift + ctrl+k" becomes "Ctrl+Shift+K". Null when it is not a usable shortcut.</summary>
    public static string? Clean(string? text)
    {
        var parts = (text ?? string.Empty).Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return string.Empty;
        }

        var modifiers = Modifiers.Where(m => parts.Contains(m, StringComparer.OrdinalIgnoreCase)).ToList();
        var keys = parts.Where(p => !Modifiers.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
        if (keys.Count != 1 || keys[0].Length > 20 || !keys[0].All(char.IsAsciiLetterOrDigit))
        {
            return null;
        }

        var key = keys[0].Length == 1 ? keys[0].ToUpperInvariant() : char.ToUpperInvariant(keys[0][0]) + keys[0][1..];
        var isFunctionKey = key.Length is 2 or 3 && key[0] == 'F' && int.TryParse(key[1..], out var number) && number is >= 1 and <= 24;

        // Without Ctrl, Alt or Win a letter would be taken away from every program, including the game's chat.
        return !isFunctionKey && !modifiers.Exists(m => m != "Shift") ? null : string.Join('+', [.. modifiers, key]);
    }
}
