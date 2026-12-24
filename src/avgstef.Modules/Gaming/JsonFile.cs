using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace avgstef.Modules.Gaming;

/// <summary>Tells the app when a settings file could not be read and was put aside.</summary>
public static class DamagedFiles
{
    private static readonly ConcurrentQueue<string> Kept = new();

    /// <summary>Raised with the path of the copy, on the thread that read the file.</summary>
    public static event Action<string>? Found;

    /// <summary>The copies made since the start.</summary>
    public static IReadOnlyCollection<string> Copies => Kept;

    internal static void Report(string copy)
    {
        Kept.Enqueue(copy);
        Found?.Invoke(copy);
    }
}

/// <summary>
/// Small JSON files, written atomically (temporary file, then replace) so a crash never leaves half a file. A file that
/// cannot be understood is kept as a copy before anything is written over it.
/// </summary>
internal static class JsonFile
{
    private const int MostCopies = 3;

    /// <summary>Files that exist but could not be read; they must not be written over without a copy.</summary>
    private static readonly ConcurrentDictionary<string, bool> Unread = new(StringComparer.OrdinalIgnoreCase);

    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new TolerantEnumConverter() },
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    public static T? Read<T>(string path, ILogger logger)
        where T : class
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var value = File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) : null;
                Unread.TryRemove(path, out _);
                return value;
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                logger.LogWarning(ex, "Could not understand {File}; using defaults", path);
                Unread[path] = true;
                TryKeepCopy(path, logger);
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Often only a backup program or a virus scanner that is done in a moment.
                if (attempt < 5)
                {
                    Thread.Sleep(40);
                    continue;
                }

                logger.LogWarning(ex, "Could not read {File}; using defaults", path);
                Unread[path] = true;
                return null;
            }
        }
    }

    /// <exception cref="IOException">The file could not be written, or an unreadable one could not be kept as a copy first.</exception>
    public static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (Unread.ContainsKey(path))
        {
            KeepCopy(path);
        }

        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Options));
        File.Move(temp, path, overwrite: true);
    }

    private static void TryKeepCopy(string path, ILogger logger)
    {
        try
        {
            KeepCopy(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "{File} could not be kept as a copy yet", path);
        }
    }

    private static void KeepCopy(string path)
    {
        if (!File.Exists(path))
        {
            Unread.TryRemove(path, out _);
            return;
        }

        var folder = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path) + ".unreadable-";
        var copy = Path.Combine(folder, name + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + Path.GetExtension(path));
        File.Copy(path, copy, overwrite: true);
        Unread.TryRemove(path, out _);
        foreach (var old in Directory.GetFiles(folder, name + "*").OrderDescending(StringComparer.OrdinalIgnoreCase).Skip(MostCopies))
        {
            File.Delete(old);
        }

        DamagedFiles.Report(copy);
    }

    /// <summary>
    /// Enums as words. A word this avgstef does not know, for example from a newer version, costs one value and not the
    /// whole file: it becomes the first value of the enum, or nothing where nothing is allowed.
    /// </summary>
    private sealed class TolerantEnumConverter : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) => (Nullable.GetUnderlyingType(typeToConvert) ?? typeToConvert).IsEnum;

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
            => (JsonConverter)Activator.CreateInstance(Nullable.GetUnderlyingType(typeToConvert) is { } inner
                ? typeof(OfNullable<>).MakeGenericType(inner)
                : typeof(Of<>).MakeGenericType(typeToConvert))!;

        private static TEnum? Parse<TEnum>(ref Utf8JsonReader reader)
            where TEnum : struct, Enum
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.String:
                    return Enum.TryParse<TEnum>(reader.GetString(), ignoreCase: true, out var word) ? word : null;
                case JsonTokenType.Number when reader.TryGetInt32(out var number):
                    return (TEnum)Enum.ToObject(typeof(TEnum), number);
                case JsonTokenType.Null:
                    return null;
                default:
                    throw new JsonException();
            }
        }

        private sealed class Of<TEnum> : JsonConverter<TEnum>
            where TEnum : struct, Enum
        {
            public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => Parse<TEnum>(ref reader) ?? default;

            public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());

            public override TEnum ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
                => Enum.TryParse<TEnum>(reader.GetString(), ignoreCase: true, out var word) ? word : default;

            public override void WriteAsPropertyName(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options) => writer.WritePropertyName(value.ToString());
        }

        private sealed class OfNullable<TEnum> : JsonConverter<TEnum?>
            where TEnum : struct, Enum
        {
            public override TEnum? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => Parse<TEnum>(ref reader);

            public override void Write(Utf8JsonWriter writer, TEnum? value, JsonSerializerOptions options)
            {
                if (value is { } known)
                {
                    writer.WriteStringValue(known.ToString());
                }
                else
                {
                    writer.WriteNullValue();
                }
            }
        }
    }
}
