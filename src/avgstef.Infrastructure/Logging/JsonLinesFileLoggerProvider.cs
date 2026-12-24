using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using avgstef.Core.Configuration;
using Microsoft.Extensions.Logging;

namespace avgstef.Infrastructure.Logging;

/// <summary>Holds the minimum level for the file logger so it can change at runtime from Settings.</summary>
public sealed class LogLevelSwitch
{
    private volatile int _level = (int)LogLevel.Information;

    public LogLevel MinimumLevel
    {
        get => (LogLevel)_level;
        set => _level = (int)value;
    }

    public static LogLevel FromDiagnosticLevel(DiagnosticLevel level) => level switch
    {
        DiagnosticLevel.Debug => LogLevel.Debug,
        DiagnosticLevel.Information => LogLevel.Information,
        DiagnosticLevel.Warning => LogLevel.Warning,
        DiagnosticLevel.Error => LogLevel.Error,
        _ => LogLevel.Information,
    };
}

/// <summary>
/// Structured logger writing one JSON object per line to <c>logs\avgstef-yyyyMMdd.log</c>.
/// Message-template properties are kept as separate fields so logs can be filtered and parsed.
/// Logging failures never crash the application.
/// </summary>
public sealed class JsonLinesFileLoggerProvider : ILoggerProvider
{
    public const string FilePrefix = "avgstef-";
    private const string OriginalFormatKey = "{OriginalFormat}";

    private readonly string _directory;
    private readonly LogLevelSwitch _levelSwitch;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, JsonLinesFileLogger> _loggers = new(StringComparer.Ordinal);
    private readonly object _sync = new();
    private StreamWriter? _writer;
    private DateOnly _writerDate;
    private bool _disposed;

    public JsonLinesFileLoggerProvider(string directory, LogLevelSwitch levelSwitch, TimeProvider time)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = directory;
        _levelSwitch = levelSwitch ?? throw new ArgumentNullException(nameof(levelSwitch));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    public string Directory => _directory;

    /// <summary>Something that fails every second must not fill the disk: 20 MB a day are more than anybody reads.</summary>
    internal const long MaxFileBytes = 20 * 1024 * 1024;

    private bool _isFull;

    public string GetLogFilePath(DateOnly date)
        => Path.Combine(_directory, FilePrefix + date.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");

    public ILogger CreateLogger(string categoryName)
        => _loggers.GetOrAdd(categoryName, name => new JsonLinesFileLogger(name, this));

    public void Dispose()
    {
        lock (_sync)
        {
            _disposed = true;
            _writer?.Dispose();
            _writer = null;
        }
    }

    internal bool IsEnabled(LogLevel level)
        => level != LogLevel.None && level >= _levelSwitch.MinimumLevel && !_disposed;

    internal void Write(
        LogLevel level,
        string category,
        EventId eventId,
        string message,
        Exception? exception,
        IReadOnlyList<KeyValuePair<string, object?>>? properties)
    {
        var now = _time.GetLocalNow();
        var line = FormatLine(now, level, category, eventId, message, exception, properties);

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                EnsureWriter(DateOnly.FromDateTime(now.DateTime));
                var size = _writer!.BaseStream.Length;
                if (size < MaxFileBytes || (level == LogLevel.Critical && size < 2 * MaxFileBytes))
                {
                    _writer.WriteLine(line);
                }
                else if (!_isFull)
                {
                    _isFull = true;
                    _writer.WriteLine(FormatLine(now, LogLevel.Warning, category, default, "The log of today is full; only critical errors follow", null, null));
                }
            }
            catch (IOException)
            {
                // The log file may be locked or the disk full; the application must keep running.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    public static string FormatLine(
        DateTimeOffset timestamp,
        LogLevel level,
        string category,
        EventId eventId,
        string message,
        Exception? exception,
        IReadOnlyList<KeyValuePair<string, object?>>? properties)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("timestamp", timestamp);
            json.WriteString("level", level.ToString());
            json.WriteString("category", category);
            if (eventId.Id != 0)
            {
                json.WriteNumber("eventId", eventId.Id);
            }

            if (!string.IsNullOrEmpty(eventId.Name))
            {
                json.WriteString("eventName", eventId.Name);
            }

            json.WriteString("message", message);

            if (properties is { Count: > 0 })
            {
                var template = properties.FirstOrDefault(p => p.Key == OriginalFormatKey).Value;
                if (template is not null)
                {
                    json.WriteString("template", Convert.ToString(template, CultureInfo.InvariantCulture));
                }

                if (properties.Any(p => p.Key != OriginalFormatKey))
                {
                    json.WriteStartObject("properties");
                    foreach (var property in properties)
                    {
                        if (property.Key != OriginalFormatKey)
                        {
                            WriteValue(json, property.Key, property.Value);
                        }
                    }

                    json.WriteEndObject();
                }
            }

            if (exception is not null)
            {
                json.WriteStartObject("exception");
                json.WriteString("type", exception.GetType().FullName);
                json.WriteString("message", exception.Message);
                json.WriteString("details", exception.ToString());
                json.WriteEndObject();
            }

            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteValue(Utf8JsonWriter json, string name, object? value)
    {
        switch (value)
        {
            case null:
                json.WriteNull(name);
                break;
            case bool b:
                json.WriteBoolean(name, b);
                break;
            case int i:
                json.WriteNumber(name, i);
                break;
            case long l:
                json.WriteNumber(name, l);
                break;
            case double d when double.IsFinite(d):
                json.WriteNumber(name, d);
                break;
            case float f when float.IsFinite(f):
                json.WriteNumber(name, f);
                break;
            case decimal m:
                json.WriteNumber(name, m);
                break;
            default:
                json.WriteString(name, Convert.ToString(value, CultureInfo.InvariantCulture));
                break;
        }
    }

    private void EnsureWriter(DateOnly date)
    {
        if (_writer is not null && _writerDate == date)
        {
            return;
        }

        _writer?.Dispose();
        _writer = null;
        System.IO.Directory.CreateDirectory(_directory);
        var stream = new FileStream(GetLogFilePath(date), FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { AutoFlush = true };
        _writerDate = date;
        _isFull = false;
    }
}

internal sealed class JsonLinesFileLogger(string category, JsonLinesFileLoggerProvider provider) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => provider.IsEnabled(logLevel);

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(formatter);
        var message = formatter(state, exception);
        var properties = state as IReadOnlyList<KeyValuePair<string, object?>>;
        provider.Write(logLevel, category, eventId, message, exception, properties);
    }
}
