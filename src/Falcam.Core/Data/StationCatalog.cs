using System.Text;
using System.Text.RegularExpressions;

namespace Falcam.Core.Data;

/// <summary>A weapon, tank or pod of the BMS database.</summary>
/// <param name="Num">Its number in the weapon table.</param>
/// <param name="Name">Its name.</param>
/// <param name="Class">What the rack file calls its kind, or empty when BMS gives it none.</param>
/// <param name="SimWeapon">Its number in the simulation weapon table, or -1.</param>
/// <param name="ModelNumber">Its 3D model, or null when it has none.</param>
/// <param name="Most">How many its station takes at most, whatever the rack has room for.</param>
public sealed record Weapon(int Num, string Name, string Class, int SimWeapon, int? ModelNumber, int Most = int.MaxValue);

/// <summary>A place under an aircraft that takes weapons.</summary>
public sealed record Station(int Number, int Slot, string RackGroup, IReadOnlyList<Weapon> Weapons);

/// <summary>The stations of an aircraft, read from the database and the aircraft file every time.</summary>
public static partial class StationCatalog
{
    /// <summary>The database has room for this many places per vehicle. Place 0 is the built-in gun.</summary>
    private const int Places = 16;

    /// <summary>A count of 255 says that the number beside it is a list of weapons, not a weapon.</summary>
    private const int IsList = 255;

    private const int WeaponsInList = 64;

    /// <summary>What <c>BmsRack.dat</c> calls the weapon classes the database numbers.</summary>
    private static readonly string[] Classes =
        ["aim", "rocket", "bomb", "gun", "ecm", "tank", "agm", "harm", "sam", "gbu", "camera"];

    /// <summary>The stations that take something, by number.</summary>
    public static IReadOnlyList<Station> Load(BmsTables tables, AircraftEntry aircraft, AircraftModel model)
    {
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(aircraft);
        ArgumentNullException.ThrowIfNull(model);
        if (tables.Get("VCD", model.VehicleNum) is not DbRecord vehicle) return [];

        string[] groups = RackGroup().Matches(Encoding.Latin1.GetString(File.ReadAllBytes(aircraft.File.FullPath)))
            .Select(m => m.Groups[1].Value).ToArray();

        var stations = new List<Station>();
        for (int n = 1; n < Places; n++)
        {
            int index = vehicle.Int($"WpnOrHpIdx_{n}");
            if (index <= 0) continue;
            int count = vehicle.Int($"WpnCount_{n}");
            IEnumerable<(int Number, int Most)> listed = count == IsList ? InList(tables, index) : [(index, count)];
            List<Weapon> weapons = listed.DistinctBy(w => w.Number).Select(w => ToWeapon(tables, w.Number, w.Most)).OfType<Weapon>().ToList();
            stations.Add(new Station(n, n - 1, n < groups.Length ? groups[n] : "", weapons));
        }
        return stations;
    }

    private static IEnumerable<(int Number, int Most)> InList(BmsTables tables, int list) =>
        tables.Get("WLD", list) is DbRecord record
            ? Enumerable.Range(0, WeaponsInList).Select(i => (Number: record.Int($"WpnIdx_{i}"), Most: record.Int($"WpnCount_{i}"))).Where(w => w.Number > 0)
            : [];

    private static Weapon? ToWeapon(BmsTables tables, int number, int most)
    {
        if (tables.Get("WCD", number) is not DbRecord record) return null;
        DbRecord? type = tables.Get("CT", record.Int("CtIdx", -1));

        // The class record leads to the simulation weapon. The weapon record's own SimWeaponDataIdx
        // looks like the same thing and is not: most weapons hold 0 there.
        int sim = type?.Int("MoverDefinitionData", -1) ?? -1;
        int kind = tables.Get("SWD", sim)?.Int("WpnClass", -1) ?? -1;
        int model = type?.Int("GraphicsNormal") ?? 0;
        return new Weapon(number, record.Text("Name"), kind >= 0 && kind < Classes.Length ? Classes[kind] : "",
            sim, model > 0 ? model : null, most > 0 ? most : int.MaxValue);
    }

    [GeneratedRegex(@"^\s*hardpoint_grp\s*:\s*""([^""]*)""", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex RackGroup();
}
