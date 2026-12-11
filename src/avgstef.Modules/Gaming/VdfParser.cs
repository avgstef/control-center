using System.Text;

namespace avgstef.Modules.Gaming;

/// <summary>A node of Valve's KeyValues (VDF/ACF) text format: either a string value or a block of children.</summary>
public sealed class VdfNode
{
    private readonly List<KeyValuePair<string, VdfNode>> _children = [];

    public string? Value { get; init; }

    public IReadOnlyList<KeyValuePair<string, VdfNode>> Children => _children;

    internal void Add(string key, VdfNode node) => _children.Add(new(key, node));

    /// <summary>The first child with this key (case-insensitive), or null.</summary>
    public VdfNode? this[string key] => _children.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase)).Value;

    public string? Text(string key) => this[key]?.Value;
}

/// <summary>
/// Parses Valve's KeyValues text (libraryfolders.vdf, appmanifest_*.acf). Tolerant: comments, unquoted tokens and
/// escape sequences are handled, and a damaged file yields what could be read instead of throwing.
/// </summary>
public static class VdfParser
{
    public const int MaxDepth = 32;

    public static VdfNode Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var root = new VdfNode();
        var position = 0;
        ParseBlock(text, ref position, root, 0);
        return root;
    }

    private static void ParseBlock(string text, ref int position, VdfNode parent, int depth)
    {
        while (true)
        {
            var key = NextToken(text, ref position, out var isBrace);
            if (key is null || (isBrace && key == "}"))
            {
                return;
            }

            if (isBrace)
            {
                continue; // stray "{": skip it
            }

            var value = NextToken(text, ref position, out var valueIsBrace);
            if (value is null)
            {
                return;
            }

            if (valueIsBrace && value == "{")
            {
                var child = new VdfNode();
                if (depth < MaxDepth)
                {
                    ParseBlock(text, ref position, child, depth + 1);
                }

                parent.Add(key, child);
            }
            else if (!valueIsBrace)
            {
                parent.Add(key, new VdfNode { Value = value });
            }
            else
            {
                return; // "}" right after a key: malformed, stop this block
            }
        }
    }

    private static string? NextToken(string text, ref int position, out bool isBrace)
    {
        isBrace = false;
        while (position < text.Length)
        {
            var ch = text[position];
            if (char.IsWhiteSpace(ch))
            {
                position++;
            }
            else if (ch == '/' && position + 1 < text.Length && text[position + 1] == '/')
            {
                while (position < text.Length && text[position] != '\n')
                {
                    position++;
                }
            }
            else
            {
                break;
            }
        }

        if (position >= text.Length)
        {
            return null;
        }

        var c = text[position];
        if (c is '{' or '}')
        {
            position++;
            isBrace = true;
            return c.ToString();
        }

        var builder = new StringBuilder();
        if (c == '"')
        {
            position++;
            while (position < text.Length && text[position] != '"')
            {
                if (text[position] == '\\' && position + 1 < text.Length)
                {
                    var next = text[position + 1];
                    builder.Append(next switch { 'n' => '\n', 't' => '\t', _ => next });
                    position += 2;
                    continue;
                }

                builder.Append(text[position]);
                position++;
            }

            position++; // closing quote
            return builder.ToString();
        }

        while (position < text.Length && !char.IsWhiteSpace(text[position]) && text[position] is not ('{' or '}' or '"'))
        {
            builder.Append(text[position]);
            position++;
        }

        return builder.ToString();
    }
}
