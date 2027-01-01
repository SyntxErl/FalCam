using System.Text;

namespace Falcam.Core.Install;

/// <summary>
/// A parsed theater definition (<c>.tdf</c>): a flat <c>key value</c> text file whose directory
/// values are relative to <c>Data\</c>.
/// <para>
/// Every key is kept as a string, including keys this tool never reads. The key schema inside the
/// BMS executable covers 21 keys, while real files also carry <c>name</c>, <c>desc</c>,
/// <c>campaigndir</c>, <c>terraindir</c> and <c>tileset</c>, so a parser that only accepted a
/// known list would drop information it cannot account for. Nothing is rejected and nothing is
/// dropped; callers ask for the keys they understand.
/// </para>
/// </summary>
public sealed class TheaterDefinition
{
    private readonly Dictionary<string, string> _keys;
    private readonly IReadOnlyDictionary<string, string> _readOnlyKeys;

    private TheaterDefinition(string tdfPath, Dictionary<string, string> keys)
    {
        TdfPath = tdfPath;
        _keys = keys;
        _readOnlyKeys = keys.AsReadOnly();
    }

    /// <summary>The file this definition was parsed from.</summary>
    public string TdfPath { get; }

    /// <summary>
    /// The theater's <c>name</c> value, or the file name without its extension when the file
    /// declares no name.
    /// </summary>
    public string Name =>
        _keys.TryGetValue("name", out string? n) && n.Length > 0 ? n : Path.GetFileNameWithoutExtension(TdfPath);

    /// <summary>
    /// Every key in the file, keyed case-insensitively. Values are verbatim, and a key declared
    /// with no value at all is here with an empty one.
    /// </summary>
    public IReadOnlyDictionary<string, string> AllKeys => _readOnlyKeys;

    /// <summary>
    /// The value declared for <paramref name="key"/>, exactly as written (Windows separators,
    /// whatever casing the file uses), or null when the key is absent or empty.
    /// </summary>
    public string? Dir(string key) =>
        _keys.TryGetValue(key, out string? v) && v.Length > 0 ? v : null;

    /// <summary>
    /// Parses the bytes of a <c>.tdf</c>. Blank lines and lines starting with <c>#</c> or
    /// <c>//</c> are skipped; a key is the first whitespace-delimited token and the value is the
    /// rest of the line, so a directory value may contain spaces. A line holding only a key is
    /// recorded with an empty value rather than dropped. The first occurrence of a key wins,
    /// matching how BMS reads the file top down.
    /// </summary>
    public static TheaterDefinition Parse(string tdfPath, byte[] bytes)
    {
        var keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in Decode(bytes).Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("//", StringComparison.Ordinal)) continue;
            // A key on a line of its own carries no value and is kept with an empty one: this
            // class promises that nothing is dropped, and a consumer asking about a key it does
            // not understand has to be able to see that the file declares it at all. Dir() still
            // reports it as absent, because an empty value names no directory.
            int split = line.IndexOfAny([' ', '\t']);
            string key = split < 0 ? line : line[..split].Trim();
            string value = split < 0 ? string.Empty : line[(split + 1)..].Trim();
            if (key.Length == 0) continue;
            keys.TryAdd(key, value);
        }
        return new TheaterDefinition(tdfPath, keys);
    }

    /// <summary>
    /// The files are 8-bit text. Latin-1 never throws and round-trips every byte, so it is the
    /// default; a UTF-8 byte-order mark, which an editor may have added, is honoured.
    /// </summary>
    private static string Decode(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF
            ? Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3)
            : Encoding.Latin1.GetString(bytes);
}

/// <summary>
/// One installed theater. A theater is a <c>.tdf</c> file, not a folder: the three installed
/// add-ons put theirs in three different places.
/// </summary>
/// <param name="Name">The theater's display name.</param>
/// <param name="TdfPath">The full path of the <c>.tdf</c>.</param>
/// <param name="Def">The parsed definition.</param>
public sealed record Theater(string Name, string TdfPath, TheaterDefinition Def);
