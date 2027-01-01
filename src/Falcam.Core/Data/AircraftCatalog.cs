using Falcam.Core.Install;

namespace Falcam.Core.Data;

/// <summary>A vehicle in the BMS database and the 3D model it is drawn with.</summary>
public sealed record AircraftModel(string Name, int VehicleNum, int ModelNumber);

/// <summary>One aircraft file, every vehicle that flies with it, and what stops it being shown.</summary>
/// <param name="Name">The file's name without its extension.</param>
/// <param name="File">Where the theater takes the file from.</param>
/// <param name="Models">The vehicles whose 3D model is installed, by name.</param>
/// <param name="Problem">A sentence for the user when <paramref name="Models"/> is empty, else null.</param>
public sealed record AircraftEntry(string Name, ResolvedPath File, IReadOnlyList<AircraftModel> Models, string? Problem);

/// <summary>
/// The aircraft of a theater. Nothing here knows an aircraft: the files, the list, and the records
/// that join them to a 3D model are read from BMS every time.
/// </summary>
public static class AircraftCatalog
{
    private const string ListFile = "AcTypes.lst";
    private const int AirDomain = 2, VehicleClass = 7;

    /// <summary>Every aircraft file the theater sees, by name.</summary>
    public static IReadOnlyList<AircraftEntry> Load(BmsInstall install, Theater theater, BmsTables tables)
    {
        ArgumentNullException.ThrowIfNull(install);
        ArgumentNullException.ThrowIfNull(tables);

        ILookup<string, AircraftModel> byFile = Vehicles(tables, FileNames(install, theater))
            .ToLookup(v => v.File, v => v.Model, StringComparer.OrdinalIgnoreCase);

        return install.ListAircraftData(theater).Select(file =>
        {
            string name = Path.GetFileNameWithoutExtension(file.FullPath);
            List<AircraftModel> all = byFile[name].OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
            List<AircraftModel> here = all
                .Where(m => install.ResolveModelFile(theater, m.ModelNumber, "Parent.dat") is not null).ToList();
            string? problem = here.Count > 0 ? null
                : all.Count == 0 ? "No aircraft in the BMS database uses this file."
                : $"Its 3D model ({all[0].ModelNumber}) is not installed.";
            return new AircraftEntry(name, file, here, problem);
        }).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Vehicle to class record, class record to aircraft record, aircraft record to a place in the
    /// list of files. A link that leads nowhere leaves that vehicle out.
    /// </summary>
    private static IEnumerable<(string File, AircraftModel Model)> Vehicles(BmsTables tables, string[] files)
    {
        foreach (DbRecord vehicle in tables.All("VCD"))
        {
            DbRecord? type = tables.Get("CT", vehicle.Int("CtIdx", -1));
            if (type is null || type.Int("Domain") != AirDomain || type.Int("Class") != VehicleClass) continue;
            int at = tables.Get("ACD", type.Int("MoverDefinitionData", -1))?.Int("AirframeDatIdx", -1) ?? -1;
            if (at < 0 || at >= files.Length) continue;
            yield return (files[at], new AircraftModel(vehicle.Text("Name"), vehicle.Num, type.Int("GraphicsNormal", -1)));
        }
    }

    /// <summary>The names in <c>AcTypes.lst</c>. Its first line is a count.</summary>
    private static string[] FileNames(BmsInstall install, Theater theater) =>
        install.ResolveAircraftData(theater, ListFile) is ResolvedPath list
            ? File.ReadAllLines(list.FullPath).Skip(1).Select(l => l.Trim()).ToArray()
            : throw new FileNotFoundException($"The BMS file {ListFile} was not found.", ListFile);
}
