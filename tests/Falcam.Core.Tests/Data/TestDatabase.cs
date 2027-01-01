using Falcam.Core.Data;
using Falcam.Core.Install;

namespace Falcam.Core.Tests.Data;

/// <summary>A small BMS database in a throwaway installation, written the way BMS writes its own.</summary>
internal sealed class TestDatabase(string root)
{
    private readonly Dictionary<string, List<string>> _records = [];
    private readonly List<string> _files = [];

    internal string Root { get; } = root;

    /// <summary>Adds a record: <c>Add("CT", 5, "Domain=2", "Class=7")</c>.</summary>
    internal TestDatabase Add(string table, int num, params string[] fields)
    {
        if (!_records.TryGetValue(table, out List<string>? list)) _records[table] = list = [];
        list.Add($"    <{table} Num=\"{num}\">\r\n" + string.Concat(fields.Select(f => f.Split('=', 2))
            .Select(f => $"        <{f[0]}>{System.Net.WebUtility.HtmlEncode(f[1])}</{f[0]}>\r\n")) + $"    </{table}>\r\n");
        return this;
    }

    /// <summary>An aircraft: its file, its place in the list, and the records between it and a model.</summary>
    internal TestDatabase Aircraft(int num, string name, string file, int model, params string[] vehicleFields)
    {
        int at = _files.IndexOf(file);
        if (at < 0) { at = _files.Count; _files.Add(file); }
        return Add("VCD", num, [$"CtIdx={num + 100}", $"Name={name}", .. vehicleFields])
            .Add("CT", num + 100, "Domain=2", "Class=7", $"GraphicsNormal={model}", $"MoverDefinitionData={num + 200}")
            .Add("ACD", num + 200, $"AirframeDatIdx={at}");
    }

    internal TestDatabase Save()
    {
        foreach (string table in new[] { "CT", "VCD", "ACD", "WCD", "WLD", "SWD" })
        {
            SyntheticInstall.Put(Root, $@"Data\Terrdata\objects\Falcon4_{table}.xml",
                $"<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<{table}Records>\r\n" +
                string.Concat(_records.GetValueOrDefault(table) ?? []) + $"</{table}Records>\r\n");
        }
        SyntheticInstall.Put(Root, @"Data\Sim\Acdata\AcTypes.lst",
            _files.Count + "\r\n" + string.Concat(_files.Select(f => f + "\r\n")));
        return this;
    }

    internal static void PutModel(string root, int number) =>
        SyntheticInstall.Put(root, $@"Data\Terrdata\objects\Models\{number}\Parent.dat", "TextureSets = 1\r\n");

    internal static void PutFile(string root, string name, string sim = @"Data\Sim") =>
        SyntheticInstall.Put(root, $@"{sim}\Acdata\{name}.txtpb", "airframe {\r\n}\r\n");
}
