using System.Globalization;
using System.Text.Json;

namespace Falcam.Core.Models;

/// <summary>The pictures a surface is drawn with, and how it glows.</summary>
/// <param name="Albedo">Its colours.</param>
/// <param name="Armw">Shade, roughness and metal in red, green and blue.</param>
/// <param name="Normal">Its small bumps.</param>
/// <param name="Emissive">Where it glows.</param>
/// <param name="EmissionIntensity">How strongly.</param>
/// <param name="EmissiveOnly">Whether the glow is all there is to see of it.</param>
/// <param name="Alpha">Whether one can see through parts of it.</param>
public sealed record SurfaceMaps(string? Albedo, string? Armw, string? Normal, string? Emissive, double EmissionIntensity, bool EmissiveOnly, bool Alpha);

/// <summary>A material of a version 2 model.</summary>
internal sealed record Surface(SurfaceMaps Maps, bool IsGlass, bool IsLight);

/// <summary>
/// What <c>Parent.dat</c> says of a model: its files and how many liveries it has. The first file is the one
/// for close up, also where the distances beside them say otherwise.
/// </summary>
public sealed record ModelParent(string Folder, int TextureSets, IReadOnlyList<string> Lods)
{
    /// <summary>Reads it from a model's folder, or gives null when it is not there.</summary>
    public static ModelParent? Read(string folder)
    {
        string file = Path.Combine(folder, "Parent.dat");
        if (!File.Exists(file)) return null;
        int sets = 1;
        var lods = new List<string>();
        foreach (string line in File.ReadLines(file))
        {
            string[] parts = line.Split("//")[0].Split('=', 2, StringSplitOptions.TrimEntries);
            if (parts.Length < 2) continue;
            if (parts[0].Equals("TextureSets", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)) sets = Math.Max(n, 1);
            }
            else if (parts[0].Equals("AddLOD", StringComparison.OrdinalIgnoreCase))
            {
                // The name, and up to what distance it is drawn.
                int space = parts[1].LastIndexOfAny([' ', '\t']);
                lods.Add(space < 0 ? parts[1] : parts[1][..space].Trim());
            }
        }
        return new ModelParent(folder, sets, lods);
    }
}

/// <summary>Finds the materials and textures that lie beside a model.</summary>
internal static class ModelFolder
{
    /// <summary>The materials' names for one livery. Without a list of liveries, and for the first, they are the model's own.</summary>
    internal static IReadOnlyList<string> NamesFor(string modelFile, IReadOnlyList<string> own, int sets, int livery)
    {
        string list = Path.ChangeExtension(modelFile, ".mti");
        if (own.Count == 0 || !File.Exists(list)) return own;
        string[] names = File.ReadAllLines(list);
        int each = names.Length / Math.Max(sets, 1), from = Math.Clamp(livery, 0, Math.Max(sets, 1) - 1) * each;
        // One that does not fit this model is worse than none. A few models come with the list of another.
        return each != own.Count ? own : own.Select((_, i) => names[from + i].Trim()).ToList();
    }

    /// <summary>Every material in the folder's <c>Materials.mtl</c>. None when it is missing or cannot be read.</summary>
    internal static IReadOnlyDictionary<string, Surface> Surfaces(string folder, IReadOnlyList<string> textureFolders)
    {
        var all = new Dictionary<string, Surface>(StringComparer.OrdinalIgnoreCase);
        string file = Path.Combine(folder, "Materials.mtl");
        if (!File.Exists(file)) return all;
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(file).AsMemory(Mark(file)), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            foreach (JsonElement m in Items(json.RootElement, "Materials")) if (Text(m, "Name") is string name) all[name] = Of(m, [.. Upwards(folder), .. textureFolders]);
        }
        catch (JsonException) { }
        return all;
    }

    /// <summary>A numbered texture, as version 1 models have them, from the first folder that has it.</summary>
    internal static string? Numbered(int number, IReadOnlyList<string> folders) =>
        folders.Select(f => Path.Combine(f, string.Create(CultureInfo.InvariantCulture, $"{number}.dds"))).FirstOrDefault(File.Exists);

    private static Surface Of(JsonElement m, IReadOnlyList<string> folders)
    {
        var maps = new string?[4];
        foreach (JsonElement t in Items(m, "Textures"))
            if (t.TryGetProperty("Slot", out JsonElement s) && s.TryGetInt32(out int slot) && slot is >= 0 and < 4 && Text(t, "File") is string name) maps[slot] = Find(folders, name);

        string kind = m.TryGetProperty("Template", out JsonElement template) ? Text(template, "Material") ?? "" : "";
        bool Is(string part) => kind.Contains(part, StringComparison.OrdinalIgnoreCase);
        double strength = Items(m, "ShaderParams").Select(p => p.TryGetProperty("Constants", out JsonElement c) && c.ValueKind == JsonValueKind.Object
            && c.TryGetProperty("emissionIntensity", out JsonElement e) && e.TryGetDouble(out double v) ? v : (double?)null).FirstOrDefault(v => v is not null) ?? 1;

        // What is drawn as nothing but light.
        bool glows = Is("Pure-PBR-Emissive") || Is("AfterBurner") || Is("GlowLight");
        return new Surface(new SurfaceMaps(maps[0], maps[1], maps[2], maps[3], strength, glows, Is("Alpha")), Is("Glass") || Is("Canopy"), glows);
    }

    /// <summary>
    /// A texture beside the model; or as "1700/wing.dds" beside another, counted from the folder of all models, and
    /// in some files as "Data/..." from the folder of BMS itself; or one of the numbered ones.
    /// </summary>
    private static string? Find(IReadOnlyList<string> folders, string name)
    {
        try
        {
            return folders.Select(f => Path.GetFullPath(Path.Combine(f, name))).FirstOrDefault(File.Exists);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    /// <summary>A folder and those it lies in, as far up as that of BMS.</summary>
    private static IEnumerable<string> Upwards(string folder)
    {
        DirectoryInfo? d = new(folder);
        for (int i = 0; i < 7 && d is not null; i++, d = d.Parent) yield return d.FullName;
    }

    /// <summary>The length of the mark that some programs put before UTF-8 text.</summary>
    private static int Mark(string file)
    {
        using FileStream s = File.OpenRead(file);
        return s.ReadByte() == 0xEF && s.ReadByte() == 0xBB && s.ReadByte() == 0xBF ? 3 : 0;
    }

    private static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object) : [];

    private static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
}
