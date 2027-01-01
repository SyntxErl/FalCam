using Falcam.Core.Data;

namespace Falcam.Core.Setup;

/// <summary>Changes a setup, and reads a remembered one against what the aircraft has today.</summary>
public static class SetupResolver
{
    /// <summary>
    /// What of a setup this aircraft can show, and a sentence about the weapons it cannot. States it does
    /// not have are dropped without a word, as there is nothing to see.
    /// </summary>
    public static (AircraftSetup Setup, string? Missing) Resolve(AircraftSetup setup, IReadOnlyList<PlacedStation> stations, StateControls controls,
                                                                     Func<Station, Weapon, int>? most = null)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(stations);
        ArgumentNullException.ThrowIfNull(controls);
        AircraftStates states = controls.Supported.Aggregate(AircraftStates.InFlight, (s, c) => s.Set(c, setup.States[c]));
        var loads = new List<Load>();
        var missing = new List<string>();
        foreach (Load l in setup.Loads.DistinctBy(l => l.Station))
        {
            // A station without a place in the model can show nothing.
            Station? station = stations.FirstOrDefault(s => s.Station.Number == l.Station && s.Problem is null)?.Station;
            IReadOnlyList<Weapon> takes = station?.Weapons ?? [];
            // Numbers can change with a BMS update. A name that fits is what the user chose.
            Weapon? weapon = takes.FirstOrDefault(w => w.Num == l.Weapon && w.Name == l.Name) ?? takes.FirstOrDefault(w => w.Name == l.Name);
            if (weapon is null) missing.Add($"{l.Name} on station {l.Station}");
            else loads.Add(new Load(l.Station, weapon.Num, weapon.Name, Math.Clamp(l.Count, 1, Room(station!, weapon, most))));
        }
        return (new AircraftSetup(states, loads), missing.Count == 0 ? null : $"This aircraft does not take: {string.Join(", ", missing)}.");
    }

    private static int Room(Station s, Weapon w, Func<Station, Weapon, int>? most) => Math.Max(most?.Invoke(s, w) ?? w.Most, 1);

    /// <summary>Hangs a weapon on a station, or empties it, and does the same on the other side when wanted.</summary>
    /// <returns>The new setup, and a sentence when the other side did not get the same.</returns>
    public static (AircraftSetup Setup, string? Said) Hang(AircraftSetup setup, int station, Weapon? weapon, int count, bool bothSides,
                                                           IReadOnlyList<PlacedStation> stations, Func<Station, Weapon, int>? most = null)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(stations);
        var on = new List<int> { station };
        string? said = null;
        if (bothSides && stations.FirstOrDefault(s => s.Station.Number == station)?.Opposite is int other)
        {
            if (weapon is null || stations.First(s => s.Station.Number == other).Station.Weapons.Any(w => w.Num == weapon.Num)) on.Add(other);
            else said = $"Station {other} does not take it.";
        }
        IEnumerable<Load> loads = setup.Loads.Where(l => !on.Contains(l.Station));
        if (weapon is not null)
        {
            if (stations.FirstOrDefault(p => p.Station.Number == station)?.Station is Station own) count = Math.Clamp(count, 1, Room(own, weapon, most));
            foreach (int n in on)
            {
                Station? s = stations.FirstOrDefault(p => p.Station.Number == n)?.Station;
                int fits = s?.Weapons.FirstOrDefault(w => w.Num == weapon.Num) is Weapon there ? Room(s, there, most) : count;
                // The other side can take fewer.
                if (n != station && fits < count) said = $"Station {n} takes only {fits}.";
                loads = loads.Append(new Load(n, weapon.Num, weapon.Name, Math.Clamp(count, 1, Math.Max(fits, 1))));
            }
        }
        return (setup with { Loads = loads.OrderBy(l => l.Station).ToList() }, said);
    }
}
