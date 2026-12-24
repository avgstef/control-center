using System.Runtime.InteropServices;
using System.Text;

namespace avgstef.WindowsIntegration.Software;

/// <summary>
/// Reads what a console program printed. WinGet and PowerShell write UTF-8, while older Windows tools such as bcdedit use the
/// console's code page, where "Sí" or "Não" are not valid UTF-8. So a line is UTF-8 when it can be, and the code page's
/// otherwise.
/// </summary>
internal static class ToolText
{
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly Lazy<Encoding> Console = new(FindConsole);

    /// <param name="raw">One line, read as Latin-1, so every character is one byte.</param>
    public static string Decode(string raw) => Decode(raw, Console.Value);

    internal static string Decode(string raw, Encoding console)
    {
        ArgumentNullException.ThrowIfNull(raw);
        if (!raw.Any(c => c > 0x7F))
        {
            return raw;
        }

        var bytes = Encoding.Latin1.GetBytes(raw);
        try
        {
            return Strict.GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            return console.GetString(bytes);
        }
    }

    private static Encoding FindConsole()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try
        {
            return Encoding.GetEncoding((int)GetOEMCP());
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or DllNotFoundException or EntryPointNotFoundException)
        {
            return Encoding.UTF8;
        }
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetOEMCP();
}
