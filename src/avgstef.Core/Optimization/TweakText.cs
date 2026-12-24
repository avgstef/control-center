using System.Globalization;
using System.Text.RegularExpressions;

namespace avgstef.Core.Optimization;

/// <summary>What one line of a tweak from the internet does.</summary>
public abstract record TextAction;

/// <summary>Writes a value into the registry.</summary>
public sealed record SetValue(RegistryHive? Hive, string Key, string Name, object? Value) : TextAction;

/// <summary>Deletes a value, or a whole key when <paramref name="Name"/> is null.</summary>
public sealed record DeleteValue(RegistryHive? Hive, string Key, string? Name) : TextAction;

/// <summary>Changes a boot setting. A null value deletes it.</summary>
public sealed record SetBoot(string Target, string? Value) : TextAction;

/// <summary>Any other command; <paramref name="Program"/> is its first word in small letters.</summary>
public sealed record RunCommand(string Program, string Arguments) : TextAction;

/// <summary>Text for people, or something that has no effect by itself.</summary>
public sealed record NoEffect : TextAction;

/// <param name="Number">The line in the text, counted from 1.</param>
public sealed record TextLine(int Number, string Text, TextAction Action);

/// <summary>
/// Reads registry files, batch files and PowerShell scripts line by line. It only reads the text; nothing in it is ever run.
/// </summary>
public static partial class TweakText
{
    /// <summary>Longer texts are no tweak lists.</summary>
    public const int MostCharacters = 400_000;

    private const string ServicesKey = @"SYSTEM\CurrentControlSet\Services\";

    public static IReadOnlyList<TextLine> Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > MostCharacters)
        {
            throw new ArgumentException("The text is too long for a list of tweaks.", nameof(text));
        }

        var lines = Join(text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').TrimStart('\uFEFF').Split('\n'));
        return IsRegistryFile(text) ? RegistryFile(lines) : Script(lines);
    }

    private static bool IsRegistryFile(string text) => RegistryHeader().IsMatch(text) || (KeyLine().IsMatch(text) && !CommandLine().IsMatch(text));

    /// <summary>Puts lines together that continue on the next one, with the number of their first line.</summary>
    private static List<(int Number, string Text)> Join(string[] raw)
    {
        var result = new List<(int, string)>();
        for (var i = 0; i < raw.Length; i++)
        {
            var number = i + 1;
            var line = raw[i].Trim();
            while (i + 1 < raw.Length && line.Length > 0 && !line.StartsWith('#') && (line[^1] is '^' or '`' || (line[^1] == '\\' && line.Contains("=hex", StringComparison.OrdinalIgnoreCase)) || (line[^1] == '\\' && HexOnly().IsMatch(line))))
            {
                line = line[..^1].TrimEnd() + (line[^1] == '\\' ? string.Empty : " ") + raw[++i].Trim();
            }

            result.Add((number, line));
        }

        return result;
    }

    private static List<TextLine> RegistryFile(List<(int Number, string Text)> lines)
    {
        var result = new List<TextLine>();
        (RegistryHive? Hive, string Key)? place = null;
        foreach (var (number, line) in lines)
        {
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith(';') || RegistryHeader().IsMatch(line))
            {
                result.Add(new TextLine(number, line, new NoEffect()));
            }
            else if (line.StartsWith('[') && line.EndsWith(']'))
            {
                var deleted = line.StartsWith("[-", StringComparison.Ordinal);
                place = Place(line[(deleted ? 2 : 1)..^1]);
                result.Add(new TextLine(number, line, deleted ? new DeleteValue(place.Value.Hive, place.Value.Key, null) : new NoEffect()));
            }
            else if (place is { } at && ValueLine().Match(line) is { Success: true } value)
            {
                var name = value.Groups[1].Success ? value.Groups[1].Value.Replace("\\\\", "\\", StringComparison.Ordinal).Replace("\\\"", "\"", StringComparison.Ordinal) : string.Empty;
                var data = value.Groups[2].Value.Trim();
                result.Add(new TextLine(number, line, data == "-" ? new DeleteValue(at.Hive, at.Key, name) : new SetValue(at.Hive, at.Key, name, FileValue(data))));
            }
            else
            {
                result.Add(new TextLine(number, line, new RunCommand(string.Empty, line)));
            }
        }

        return result;
    }

    private static object? FileValue(string data)
    {
        if (data.StartsWith('"') && data.LastIndexOf('"') is var end and > 0)
        {
            return data[1..end].Replace("\\\\", "\\", StringComparison.Ordinal).Replace("\\\"", "\"", StringComparison.Ordinal);
        }

        if (data.StartsWith("dword:", StringComparison.OrdinalIgnoreCase) && uint.TryParse(data[6..].Split(';')[0].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var number))
        {
            return unchecked((int)number);
        }

        if (HexValue().Match(data) is { Success: true } hex)
        {
            try
            {
                var bytes = Convert.FromHexString(hex.Groups[2].Value.Replace(",", string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal));
                return hex.Groups[1].Value switch
                {
                    "(4)" when bytes.Length == 4 => BitConverter.ToInt32(bytes),
                    "(b)" or "(B)" when bytes.Length == 8 => BitConverter.ToInt64(bytes),
                    "(1)" or "(2)" => System.Text.Encoding.Unicode.GetString(bytes).TrimEnd('\0'),
                    _ => bytes,
                };
            }
            catch (FormatException)
            {
            }
        }

        return null;
    }

    private static List<TextLine> Script(List<(int Number, string Text)> lines)
    {
        var result = new List<TextLine>();
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var inComment = false;
        foreach (var (number, line) in lines)
        {
            if (line.Length == 0)
            {
                continue;
            }

            if (inComment || line.StartsWith("<#", StringComparison.Ordinal))
            {
                inComment = !line.Contains("#>", StringComparison.Ordinal);
                result.Add(new TextLine(number, line, new NoEffect()));
                continue;
            }

            foreach (var part in Commands(line))
            {
                var command = Fill(part, names);
                result.Add(new TextLine(number, part, Understand(command, names)));
            }
        }

        return result;
    }

    /// <summary>Several commands can stand in one line, separated by &amp;, &amp;&amp; or a semicolon outside of quotes.</summary>
    private static List<string> Commands(string line)
    {
        var parts = new List<string>();
        if (line.StartsWith("::", StringComparison.Ordinal) || line.StartsWith('#') || line.StartsWith("rem ", StringComparison.OrdinalIgnoreCase) || line.StartsWith("echo", StringComparison.OrdinalIgnoreCase))
        {
            return [line];
        }

        var start = 0;
        char? quote = null;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quote is not null)
            {
                quote = c == quote ? null : quote;
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == ';' || (c == '&' && (i == 0 || line[i - 1] != '>')))
            {
                parts.Add(line[start..i]);
                start = i + 1;
            }
        }

        parts.Add(line[start..]);
        return parts.Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
    }

    /// <summary>Fills in simple names such as $path or %key% that the text itself set before.</summary>
    private static string Fill(string command, Dictionary<string, string> names)
    {
        foreach (var (name, value) in names.OrderByDescending(n => n.Key.Length))
        {
            command = command.Replace("%" + name + "%", value, StringComparison.OrdinalIgnoreCase);
            command = Regex.Replace(command, @"\$\{?" + Regex.Escape(name) + @"\}?(?!\w)", _ => value, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
        }

        return command;
    }

    private static TextAction Understand(string command, Dictionary<string, string> names)
    {
        if (Comment().IsMatch(command))
        {
            return new NoEffect();
        }

        if (Assignment().Match(command) is { Success: true } set)
        {
            var name = set.Groups[1].Success ? set.Groups[1].Value : set.Groups[3].Value;
            var value = (set.Groups[2].Success ? set.Groups[2].Value : set.Groups[4].Value).Trim();
            if (Literal().Match(value) is { Success: true } literal)
            {
                names[name] = literal.Groups[1].Success ? literal.Groups[1].Value : literal.Groups[2].Success ? literal.Groups[2].Value : value;
                return new NoEffect();
            }
        }

        command = Redirection().Replace(command, string.Empty).Trim().TrimStart('@').Trim();
        command = Prefix().Replace(command, string.Empty);
        var words = Words(command);
        if (words.Count == 0)
        {
            return new NoEffect();
        }

        var program = Path(words[0]);
        return program switch
        {
            "reg" => Reg(words) ?? new RunCommand(program, Rest(words)),
            "bcdedit" => Boot(words) ?? new RunCommand(program, Rest(words)),
            "sc" => Service(words) ?? new RunCommand(program, Rest(words)),
            "set-itemproperty" or "new-itemproperty" or "sp" => PowerShellSet(words) ?? new RunCommand(program, Rest(words)),
            "remove-itemproperty" or "rp" when Option(words, "path", 1) is { } path && Option(words, "name", 2) is { } name => Place(path) is var (hive, key) ? new DeleteValue(hive, key, name) : new NoEffect(),
            "set-service" when Option(words, "name", 1) is { } name && Option(words, "startuptype", -1) is { } type => Start(name, type) ?? new RunCommand(program, Rest(words)),
            _ => new RunCommand(program, Rest(words)),
        };
    }

    private static string Rest(List<string> words) => string.Join(' ', words.Skip(1));

    private static string Path(string word)
    {
        var name = word[(word.LastIndexOfAny(['\\', '/']) + 1)..].ToLowerInvariant();
        return name.EndsWith(".exe", StringComparison.Ordinal) ? name[..^4] : name;
    }

    private static TextAction? Reg(List<string> words)
    {
        if (words.Count < 3 || Place(words[2]) is not { Key.Length: > 0 } place)
        {
            return null;
        }

        var isDefault = words.Skip(3).Any(w => w.Equals("/ve", StringComparison.OrdinalIgnoreCase));
        var name = isDefault ? string.Empty : After(words, "/v");
        if (words[1].Equals("delete", StringComparison.OrdinalIgnoreCase))
        {
            return new DeleteValue(place.Hive, place.Key, name);
        }

        if (!words[1].Equals("add", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (name is null)
        {
            return new NoEffect(); // an empty key alone changes nothing
        }

        var data = After(words, "/d") ?? string.Empty;
        var type = After(words, "/t")?.ToUpperInvariant() ?? "REG_SZ";
        return new SetValue(place.Hive, place.Key, name, type switch
        {
            "REG_DWORD" => Number(data) is { } number ? unchecked((int)number) : null,
            "REG_QWORD" => Number(data),
            "REG_BINARY" => Bytes(data),
            _ => data,
        });
    }

    private static TextAction? PowerShellSet(List<string> words)
    {
        if (Option(words, "path", 1) is not { } path || Option(words, "name", 2) is not { } name || Option(words, "value", 3) is not { } value || Place(path) is not { Hive: not null } place)
        {
            return null;
        }

        var type = Option(words, "type", -1) ?? Option(words, "propertytype", -1);
        var isText = type is not null && (type.Equals("String", StringComparison.OrdinalIgnoreCase) || type.Equals("ExpandString", StringComparison.OrdinalIgnoreCase));
        return new SetValue(place.Hive, place.Key, name, !isText && Number(value) is { } number ? Whole(number) : value);
    }

    /// <summary>A number as Windows keeps it: 32 bits when it fits.</summary>
    private static object Whole(long number) => number is >= int.MinValue and <= uint.MaxValue ? (object)unchecked((int)number) : number;

    private static TextAction? Boot(List<string> words)
    {
        var at = words.FindIndex(w => w.Equals("/set", StringComparison.OrdinalIgnoreCase) || w.Equals("-set", StringComparison.OrdinalIgnoreCase));
        var delete = words.FindIndex(w => w.Equals("/deletevalue", StringComparison.OrdinalIgnoreCase));
        var from = Math.Max(at, delete) + 1;
        if (from == 0)
        {
            return null;
        }

        var rest = words.Skip(from).SkipWhile(w => w.StartsWith('{')).ToList();
        return delete >= 0 && rest.Count >= 1 ? new SetBoot(rest[0].ToLowerInvariant(), null)
            : at >= 0 && rest.Count >= 2 ? new SetBoot(rest[0].ToLowerInvariant(), rest[1])
            : null;
    }

    private static TextAction? Service(List<string> words)
    {
        if (words.Count < 5 || !words[1].Equals("config", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var at = words.FindIndex(w => w.StartsWith("start=", StringComparison.OrdinalIgnoreCase));
        return at < 0 ? null : Start(words[2], words[at].Length > 6 ? words[at][6..] : words.ElementAtOrDefault(at + 1) ?? string.Empty);
    }

    private static TextAction? Start(string service, string type) => type.ToLowerInvariant() switch
    {
        "disabled" => 4,
        "demand" or "manual" => 3,
        "auto" or "automatic" or "delayed-auto" => 2,
        _ => (int?)null,
    } is { } start ? new SetValue(RegistryHive.LocalMachine, ServicesKey + service, "Start", start) : null;

    private static string? After(List<string> words, string option)
    {
        var at = words.FindIndex(w => w.Equals(option, StringComparison.OrdinalIgnoreCase));
        return at >= 0 && at + 1 < words.Count ? words[at + 1] : null;
    }

    /// <summary>A PowerShell value by its name, or by its place when the names are left out.</summary>
    private static string? Option(List<string> words, string name, int place)
    {
        for (var i = 1; i < words.Count - 1; i++)
        {
            if (words[i].Length >= 4 && words[i][0] == '-' && name.StartsWith(words[i][1..], StringComparison.OrdinalIgnoreCase) || (name == "path" && words[i].Equals("-LiteralPath", StringComparison.OrdinalIgnoreCase)))
            {
                return words[i + 1];
            }
        }

        if (place < 0)
        {
            return null;
        }

        var free = new List<string>();
        for (var i = 1; i < words.Count; i++)
        {
            if (words[i].StartsWith('-') && !Number(words[i]).HasValue)
            {
                if (!words[i].Equals("-Force", StringComparison.OrdinalIgnoreCase))
                {
                    i++;
                }

                continue;
            }

            free.Add(words[i]);
        }

        return free.ElementAtOrDefault(place - 1);
    }

    private static long? Number(string text)
    {
        text = text.Trim();
        return text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? long.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) ? hex : null
            : long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    private static byte[]? Bytes(string text)
    {
        try
        {
            return Convert.FromHexString(text.Trim());
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static List<string> Words(string command) => Word().Matches(command).Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Value).ToList();

    private static (RegistryHive? Hive, string Key) Place(string path)
    {
        path = path.Trim().Replace("Registry::", string.Empty, StringComparison.OrdinalIgnoreCase);
        var end = path.IndexOf('\\', StringComparison.Ordinal);
        var root = (end < 0 ? path : path[..end]).TrimEnd(':').ToUpperInvariant();
        var key = end < 0 ? string.Empty : path[(end + 1)..].Trim('\\');
        key = ControlSet().Replace(key, @"SYSTEM\CurrentControlSet");
        return root switch
        {
            "HKLM" or "HKEY_LOCAL_MACHINE" => (RegistryHive.LocalMachine, key),
            "HKCU" or "HKEY_CURRENT_USER" => (RegistryHive.CurrentUser, key),
            _ => (null, $"{root}\\{key}"),
        };
    }

    [GeneratedRegex(@"^\s*\uFEFF?(?:Windows Registry Editor Version|REGEDIT4)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RegistryHeader();

    [GeneratedRegex(@"^\s*\[-?HK", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex KeyLine();

    [GeneratedRegex(@"^\s*(?:reg|bcdedit|sc|powercfg|netsh|powershell|set-|new-)\b", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex CommandLine();

    [GeneratedRegex(@"^(?:""((?:[^""\\]|\\.)*)""|@)\s*=\s*(.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex ValueLine();

    [GeneratedRegex(@"^hex(\([0-9a-f]\))?:([0-9a-f, ]*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HexValue();

    [GeneratedRegex(@"^[0-9a-f, ]+\\$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HexOnly();

    [GeneratedRegex(@"^\s*(?:#|::|@?rem\b|@?echo\b|@?title\b|@?color\b|@?cls\b|@?pause\b|@?timeout\b|@?exit\b|write-host\b|write-output\b|read-host\b|:\w+$|[(){}]+$|\)\s*else\s*\($|@?setlocal\b|@?endlocal\b|@?chcp\b|clear-host\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Comment();

    [GeneratedRegex(@"^(?:\$(?:global:|script:)?(\w+)\s*=\s*(.+)|@?set\s+""?(\w+)=([^""]*)""?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Assignment();

    [GeneratedRegex(@"^(?:""([^""$`]*)""|'([^']*)'|[\w:\\. -]+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Literal();

    [GeneratedRegex(@"\s*(?:\d?>{1,2}\s*(?:&\d|nul\b|\$null\b|""?NUL""?)|\|\s*Out-Null\b|-ErrorAction\s+\w+|-EA\s+\w+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Redirection();

    [GeneratedRegex(@"^(?:cmd(?:\.exe)?\s+/c\s+|start\s+(?:""""\s+)?(?:/\w+\s+)*|call\s+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Prefix();

    [GeneratedRegex(@"""([^""]*)""|'([^']*)'|[^\s""']+", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    [GeneratedRegex(@"^SYSTEM\\ControlSet\d{3}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ControlSet();
}
