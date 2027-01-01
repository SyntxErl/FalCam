using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Falcam.Core.Camera;
using Falcam.Core.Files;
using Falcam.Core.Setup;

namespace Falcam.Core.Library;

/// <summary>A view out of a pack, with its picture as a PNG file or null.</summary>
public sealed record PackedView(SavedView View, byte[]? Picture);

/// <summary>
/// Views in one file, to give to others: a zip with <c>pack.json</c> and a picture for each view. A pack
/// comes from strangers, so nothing in it is believed: not its sizes, its names or its numbers.
/// </summary>
public static partial class ViewPack
{
    private const int Version = 1, MostViews = 2000, MostText = 8 << 20, MostPicture = 1 << 20, MostPictures = 128 << 20, LongestName = 200, LargestSide = 1024;

    /// <summary>No aircraft reaches further, in feet.</summary>
    private const double Furthest = 10_000;

    private static readonly byte[] PngStart = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>What a pack says of a view. When it was changed is the sender's own business.</summary>
    private sealed record Packed(Guid Id, string? Name, string? Category, BmsView View, string? Aircraft, AircraftSetup? Setup);

    private sealed record Contents(int Version, List<Packed?>? Views);

    private sealed class TooLargeException : Exception;

    /// <summary>Writes a pack through a temporary file, so that a failure leaves nothing behind.</summary>
    /// <param name="file">Where to.</param>
    /// <param name="views">What goes in.</param>
    /// <param name="pictureOf">The picture file of a view, which may be missing.</param>
    /// <exception cref="IOException">It could not be written, or a picture not read.</exception>
    /// <exception cref="UnauthorizedAccessException">It could not be written, or a picture not read.</exception>
    public static void Write(string file, IReadOnlyList<SavedView> views, Func<Guid, string> pictureOf)
    {
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(pictureOf);
        if (views.Count > MostViews) throw new IOException("A pack holds at most 2,000 views.");
        string temporary = $"{file}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (ZipArchive zip = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                var contents = new Contents(Version, views.Select(v => (Packed?)new Packed(v.Id, v.Name, v.Category, v.View, v.Aircraft, v.Setup)).ToList());
                using (Stream s = zip.CreateEntry("pack.json").Open()) JsonSerializer.Serialize(s, contents, JsonFile.Options);
                foreach (SavedView v in views)
                {
                    if (pictureOf(v.Id) is not string picture || !File.Exists(picture)) continue;
                    byte[] png = File.ReadAllBytes(picture);
                    using Stream s = zip.CreateEntry(PictureName(v.Id), CompressionLevel.NoCompression).Open();
                    s.Write(png);
                }
            }
            File.Move(temporary, file, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    /// <summary>Reads a pack whole or not at all. The problem is a sentence for the user, or null.</summary>
    public static (IReadOnlyList<PackedView>? Views, string? Problem) Read(string file)
    {
        string name = Path.GetFileName(file);
        try
        {
            using ZipArchive zip = ZipFile.OpenRead(file);
            if (zip.GetEntry("pack.json") is not ZipArchiveEntry text) return (null, $"{name} is not a FalCam pack.");
            byte[] json = Unpack(text, MostText);
            using (JsonDocument all = JsonDocument.Parse(json))
            {
                if (all.RootElement.ValueKind != JsonValueKind.Object || !all.RootElement.TryGetProperty("version", out JsonElement v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int version))
                    return (null, $"{name} is not a FalCam pack.");
                if (version > Version) return (null, "This pack was made by a newer FalCam.");
            }
            if (JsonSerializer.Deserialize<Contents>(json, JsonFile.Options)?.Views is not { } views) return (null, $"{name} is not a FalCam pack.");
            if (views.Count > MostViews) return (null, $"{name} is too large for a pack.");

            // All pictures together have a limit too, and each is taken once, however many views name it.
            var read = new List<PackedView>();
            var pictured = new HashSet<Guid>();
            long room = MostPictures;
            foreach (Packed p in views.OfType<Packed>())
            {
                if (Clean(p) is not SavedView view) continue;
                byte[]? picture = pictured.Add(p.Id) ? Picture(zip, p.Id, (int)Math.Min(room, MostPicture)) : null;
                room -= picture?.Length ?? 0;
                read.Add(new PackedView(view, picture));
            }
            return (read, null);
        }
        catch (TooLargeException) { return (null, $"{name} is too large for a pack."); }
        catch (Exception e) when (e is InvalidDataException or JsonException or NotSupportedException or EndOfStreamException) { return (null, $"{name} is not a FalCam pack."); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (null, $"{name} could not be read: {e.Message}"); }
    }

    private static string PictureName(Guid id) => $"pictures/{id:N}.png";

    /// <summary>The view if it makes sense, with names fit for one line.</summary>
    private static SavedView? Clean(Packed p)
    {
        BmsView v = p.View;
        bool sound = new[] { v.X, v.Y, v.Z }.All(n => Math.Abs(n) <= Furthest) && new[] { v.Yaw, v.Pitch, v.Roll }.All(n => Math.Abs(n) <= 3600) &&
            v.Fov is >= CameraMath.MinFov and <= CameraMath.MaxFov && !v.IsUnused;
        string name = OneLine(p.Name);
        if (!sound || name.Length == 0) return null;
        AircraftSetup? setup = p.Setup?.IsWhole == true ? p.Setup with { Loads = p.Setup.Loads.Take(64).Select(l => l with { Name = OneLine(l.Name) }).ToList() } : null;
        return new SavedView(p.Id, name, OneLine(p.Category), v, OneLine(p.Aircraft), DateTimeOffset.Now, setup);
    }

    private static string OneLine(string? text)
    {
        string line = Blank().Replace(text ?? "", " ").Trim();
        return line.Length <= LongestName ? line : line[..LongestName];
    }

    private static byte[]? Picture(ZipArchive zip, Guid id, int most)
    {
        if (zip.GetEntry(PictureName(id)) is not ZipArchiveEntry entry) return null;
        try { return Unpack(entry, most) is { } png && IsSmallPicture(png) ? png : null; }
        catch (TooLargeException) { return null; }
    }

    /// <summary>Whether it is a PNG of a sensible size. A file of a few bytes can hold a picture of gigabytes.</summary>
    private static bool IsSmallPicture(byte[] png)
    {
        if (png.Length < 24 || !png.AsSpan().StartsWith(PngStart) || !png.AsSpan(12, 4).SequenceEqual("IHDR"u8)) return false;
        uint width = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16)), height = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20));
        return width is > 0 and <= LargestSide && height is > 0 and <= LargestSide;
    }

    /// <summary>Unpacks an entry, counting what really comes out: a zip can claim any size.</summary>
    private static byte[] Unpack(ZipArchiveEntry entry, int most)
    {
        using Stream from = entry.Open();
        using var to = new MemoryStream();
        var part = new byte[81920];
        for (int n; (n = from.Read(part)) > 0;)
        {
            if (to.Length + n > most) throw new TooLargeException();
            to.Write(part, 0, n);
        }
        return to.ToArray();
    }

    [GeneratedRegex(@"[\s\p{Cc}]+")]
    private static partial Regex Blank();
}
