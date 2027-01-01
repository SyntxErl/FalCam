using System.Text.Encodings.Web;
using System.Text.Json;

namespace Falcam.Core.Library;

/// <summary>FalCam's own small files: written whole or not at all, and never thrown away when damaged.</summary>
internal static class JsonFile
{
    internal static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        // These files are read by people and by FalCam, never by a browser.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Reads a file. Null without a problem when there is none. A damaged one is renamed, so that saving
    /// cannot destroy what may still be saved by hand.
    /// </summary>
    internal static T? Read<T>(string path, Func<T, bool> isWhole, out string? problem) where T : class
    {
        problem = null;
        if (!File.Exists(path)) return null;
        try
        {
            if (JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), Options) is T value && isWhole(value)) return value;
        }
        catch (JsonException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problem = $"{Path.GetFileName(path)} could not be read: {e.Message}";
            return null;
        }

        string aside = $"{path}.damaged-{DateTime.Now:yyyyMMdd-HHmmss}";
        for (int n = 2; File.Exists(aside); n++) aside = $"{path}.damaged-{DateTime.Now:yyyyMMdd-HHmmss}-{n}";
        try { File.Move(path, aside); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problem = $"{Path.GetFileName(path)} is damaged and in use: {e.Message}";
            return null;
        }
        problem = $"{Path.GetFileName(path)} was damaged. It is kept as {Path.GetFileName(aside)}.";
        return null;
    }

    /// <summary>Writes a file through a temporary one, so a failure leaves the old file as it was.</summary>
    internal static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(value, Options));
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }
}
