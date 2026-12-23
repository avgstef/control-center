using System.Data.Common;
using System.Runtime.InteropServices;
using System.Security;

namespace avgstef.Core.Results;

/// <summary>Says in plain words what went wrong and, where possible, what helps. Unknown errors keep Windows' own text.</summary>
public static class PlainError
{
    public static string Explain(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var error = exception is AggregateException all ? all.GetBaseException() : exception;
        return ByCode(error.HResult) ?? error switch
        {
            UnauthorizedAccessException or SecurityException => "Windows did not allow it. avgstef may need administrator rights for this.",
            FileNotFoundException or DirectoryNotFoundException => "A file or folder that is needed is missing.",
            PathTooLongException => "A folder name is too long for Windows.",
            TimeoutException or TaskCanceledException => "It took too long, so avgstef stopped waiting. Try it again.",
            HttpRequestException => "The address does not answer. Check the internet connection.",
            DbException => "avgstef's saved data could not be read. Another program may be using it.",
            _ => FirstLine(error.Message),
        };
    }

    private static string? ByCode(int code) => unchecked((uint)code) switch
    {
        0x80070005 => "Windows did not allow it. avgstef may need administrator rights for this.",
        0x80070020 or 0x80070021 => "Another program is using the file. Close it and try again.",
        0x80070070 or 0x80070027 => "The drive is full.",
        0x80070422 => "The Windows service for this is turned off.",
        0x800706BA or 0x800706BE => "The Windows service for this does not answer. A restart of the PC usually helps.",
        0x80040154 => "This part of Windows is missing on this PC.",
        0x80080005 => "Windows could not start the part that does this. Try it again.",
        0x800401D0 => "Another program is using the clipboard. Try it again.",
        _ => null,
    };

    private static string FirstLine(string message)
        => message.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "Windows gave no reason.";
}

/// <summary>Decides what avgstef does after an error that no page expected.</summary>
public sealed class CrashPolicy
{
    private const int Most = 3;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly Queue<DateTimeOffset> _recent = new();

    public enum Step
    {
        /// <summary>One error in one place: say so and go on.</summary>
        GoOn,

        /// <summary>avgstef cannot rely on itself any more: put the hardware back and start again.</summary>
        StartAgain,
    }

    public Step Decide(Exception exception, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is OutOfMemoryException or AccessViolationException or SEHException or InvalidProgramException or TypeInitializationException)
        {
            return Step.StartAgain;
        }

        while (_recent.TryPeek(out var first) && now - first > Window)
        {
            _recent.Dequeue();
        }

        _recent.Enqueue(now);
        return _recent.Count >= Most ? Step.StartAgain : Step.GoOn;
    }
}
