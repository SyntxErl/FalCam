using Falcam.Core.Models;

namespace Falcam.Core.Data;

/// <summary>
/// One model to draw. The matrix is 3 rows of 4, in the aircraft model's axes. Without a model number
/// a box marks the place.
/// </summary>
public sealed record PlacedModel(int? ModelNumber, double[] Matrix, string Label);

/// <summary>What to draw for a loaded station.</summary>
/// <param name="Models">Pylon, rack and weapons; empty when there is nowhere to put them.</param>
/// <param name="Capacity">The most of this weapon the station takes.</param>
/// <param name="Problem">A sentence for the user, or null.</param>
public sealed record Placement(IReadOnlyList<PlacedModel> Models, int Capacity, string? Problem);

/// <summary>
/// Hangs weapons on stations: aircraft, pylon, rack, weapon, each at the slot of the one before.
/// </summary>
/// <param name="racks">The theater's rack file.</param>
/// <param name="tables">The theater's database.</param>
/// <param name="slotsOfModel">The slots of a 3D model by number; empty when it has none.</param>
public sealed class StoreResolver(RackFile racks, BmsTables tables, Func<int, IReadOnlyDictionary<int, double[]>> slotsOfModel)
{
    /// <summary>What to draw for <paramref name="count"/> of a weapon on a station.</summary>
    /// <param name="station">The station.</param>
    /// <param name="weapon">One of its weapons.</param>
    /// <param name="count">How many; held between 1 and what fits.</param>
    /// <param name="aircraftSlots">The slots of the aircraft's own model.</param>
    public Placement Place(Station station, Weapon weapon, int count, IReadOnlyDictionary<int, double[]> aircraftSlots)
    {
        ArgumentNullException.ThrowIfNull(station);
        ArgumentNullException.ThrowIfNull(weapon);
        ArgumentNullException.ThrowIfNull(aircraftSlots);

        if (!aircraftSlots.TryGetValue(station.Slot, out double[]? at))
            return new Placement([], 0, $"The 3D model has no position for station {station.Number}.");
        if (racks.Group(station.RackGroup) is not IReadOnlyList<Pylon> pylons)
            return Bare(weapon, at, $"Rack group \"{station.RackGroup}\" is not in BmsRack.dat.");

        List<(Pylon Pylon, Rack Rack)> fitting = Fitting(pylons, weapon);
        if (fitting.Count == 0) return Bare(weapon, at, "No rack on this station takes it.");

        int capacity = Math.Min(fitting.Max(f => f.Rack.Stations), weapon.Most);
        count = Math.Clamp(count, 1, capacity);
        (Pylon chosenPylon, Rack chosenRack) = fitting.First(f => f.Rack.Stations >= count);

        var models = new List<PlacedModel>();
        at = Attach(models, chosenPylon.ModelCt, "Pylon", at, out IReadOnlyDictionary<int, double[]> slots);
        if (slots.TryGetValue(0, out double[]? hanger)) at = Matrix34.Multiply(at, hanger);
        at = Attach(models, chosenRack.ModelCt, chosenRack.Name, at, out slots);
        List<int> order = Order(chosenRack, count).ToList();
        foreach (int slot in order)
        {
            double[] place = slots.TryGetValue(slot, out double[]? offset) ? Matrix34.Multiply(at, offset) : at;
            models.Add(new PlacedModel(weapon.ModelNumber, place, weapon.Name));
        }
        IReadOnlyDictionary<int, double[]> places = slots;
        return new Placement(models, capacity, count > 1 && order.Any(slot => !places.ContainsKey(slot))
            ? "The rack's 3D model has no place for each weapon, so some are drawn inside each other." : null);
    }

    /// <summary>The most of a weapon that a station takes, without reading any model.</summary>
    public int Capacity(Station station, Weapon weapon)
    {
        ArgumentNullException.ThrowIfNull(station);
        ArgumentNullException.ThrowIfNull(weapon);
        int room = Fitting(racks.Group(station.RackGroup) ?? [], weapon).Select(f => f.Rack.Stations).DefaultIfEmpty(1).Max();
        return Math.Min(room, weapon.Most);
    }

    private List<(Pylon Pylon, Rack Rack)> Fitting(IReadOnlyList<Pylon> pylons, Weapon weapon) =>
        (from pylon in pylons
         from name in pylon.Racks
         let rack = racks.Rack(name)
         where rack is not null && Takes(rack, weapon)
         select (pylon, rack)).ToList();

    private static Placement Bare(Weapon weapon, double[] at, string problem) =>
        new([new PlacedModel(weapon.ModelNumber, at, weapon.Name)], 1, problem);

    private static bool Takes(Rack rack, Weapon weapon) =>
        rack.Any || rack.Weapons.Contains(weapon.Num) || rack.SimWeapons.Contains(weapon.SimWeapon) ||
        rack.Classes.Contains(weapon.Class);

    /// <summary>Adds a pylon or rack, unless BMS names none, and gives the slots it offers.</summary>
    private double[] Attach(List<PlacedModel> models, int classRecord, string label, double[] at,
                            out IReadOnlyDictionary<int, double[]> slots)
    {
        int model = classRecord > 0 ? tables.Get("CT", classRecord)?.Int("GraphicsNormal") ?? 0 : 0;
        slots = model > 0 ? slotsOfModel(model) : new Dictionary<int, double[]>();
        if (model > 0) models.Add(new PlacedModel(model, at, label));
        return at;
    }

    /// <summary>
    /// The rack slots to fill: the file's order for exactly this many, else the start of its longest
    /// order, with the remaining slots in turn after that.
    /// </summary>
    private static IEnumerable<int> Order(Rack rack, int count)
    {
        IReadOnlyList<int> order = rack.LoadOrders.FirstOrDefault(o => o.Count == count)
            ?? rack.LoadOrders.MaxBy(o => o.Count) ?? [];
        return order.Concat(Enumerable.Range(0, rack.Stations)).Distinct().Take(count);
    }
}
