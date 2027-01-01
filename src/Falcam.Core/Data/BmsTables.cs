using System.Collections.Concurrent;
using System.Globalization;
using System.Xml;
using Falcam.Core.Install;

namespace Falcam.Core.Data;

/// <summary>One record of the BMS database, with its fields as the file spells them.</summary>
public sealed class DbRecord(int num, IReadOnlyDictionary<string, string> fields)
{
    /// <summary>The record's number, which other records refer to.</summary>
    public int Num { get; } = num;

    /// <summary>A field as text; empty when the record does not have it.</summary>
    public string Text(string field) => fields.GetValueOrDefault(field, "");

    /// <summary>A field as a whole number, or <paramref name="missing"/> when there is none to read.</summary>
    public int Int(string field, int missing = 0) =>
        int.TryParse(Text(field), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : missing;
}

/// <summary>
/// The database of one theater: the <c>Falcon4_*.xml</c> files. Each table is read when it is first
/// asked for, and kept as long as this object is.
/// </summary>
public sealed class BmsTables
{
    private readonly BmsInstall _install;
    private readonly Theater _theater;
    private readonly ConcurrentDictionary<string, Lazy<IReadOnlyDictionary<int, DbRecord>>> _tables = new(StringComparer.Ordinal);

    private BmsTables(BmsInstall install, Theater theater) => (_install, _theater) = (install, theater);

    /// <summary>Opens the database a theater uses.</summary>
    public static BmsTables Load(BmsInstall install, Theater theater) => new(install, theater);

    /// <summary>A record by table code ("CT", "VCD"...) and number, or null.</summary>
    /// <exception cref="FileNotFoundException">Neither the theater nor base BMS has the table.</exception>
    public DbRecord? Get(string table, int num) => Table(table).GetValueOrDefault(num);

    /// <summary>Every record of a table, in file order.</summary>
    /// <exception cref="FileNotFoundException">Neither the theater nor base BMS has the table.</exception>
    public IEnumerable<DbRecord> All(string table) => Table(table).Values;

    private IReadOnlyDictionary<int, DbRecord> Table(string code) =>
        _tables.GetOrAdd(code, c => new Lazy<IReadOnlyDictionary<int, DbRecord>>(() => Read(c))).Value;

    private IReadOnlyDictionary<int, DbRecord> Read(string code)
    {
        string name = $"Falcon4_{code}.xml";
        ResolvedPath file = _install.ResolveObjectFile(_theater, name)
            ?? throw new FileNotFoundException($"The BMS database file {name} was not found.", name);

        var records = new Dictionary<int, DbRecord>();
        using var xml = XmlReader.Create(file.FullPath, new XmlReaderSettings
        {
            IgnoreWhitespace = true, IgnoreComments = true, DtdProcessing = DtdProcessing.Prohibit,
        });
        xml.MoveToContent();
        xml.Read();
        while (!xml.EOF)
        {
            if (xml.NodeType != XmlNodeType.Element || xml.Name != code) { xml.Read(); continue; }

            bool numbered = int.TryParse(xml.GetAttribute("Num"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int num);
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            bool empty = xml.IsEmptyElement;
            xml.Read();
            while (!empty && xml.NodeType == XmlNodeType.Element)
            {
                string field = xml.Name;
                fields[field] = xml.ReadElementContentAsString();
            }
            if (numbered) records[num] = new DbRecord(num, fields);
        }
        return records;
    }
}
