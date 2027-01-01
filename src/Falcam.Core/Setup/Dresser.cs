using Falcam.Core.Data;

namespace Falcam.Core.Setup;

/// <summary>Everything needed to dress one aircraft: what it can do, where things hang, and with what.</summary>
/// <param name="Parts">Its model's parts, which also tell whose model it is.</param>
/// <param name="Controls">Its states.</param>
/// <param name="Stations">Its stations, left to right.</param>
/// <param name="Slots">The places in its model.</param>
/// <param name="Resolver">Finds pylons and racks.</param>
public sealed record Dresser(ModelParts Parts, StateControls Controls, IReadOnlyList<PlacedStation> Stations, IReadOnlyDictionary<int, double[]> Slots, StoreResolver Resolver)
{
    /// <summary>What to draw for a setup. It reads models, so call it away from the UI thread.</summary>
    public IReadOnlyList<PlacedModel> StoresOf(AircraftSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        return setup.Loads.SelectMany(l => Find(l) is (Station s, Weapon w) ? Resolver.Place(s, w, l.Count, Slots).Models : []).ToList();
    }

    /// <summary>The most of a weapon that a station takes.</summary>
    public int Capacity(Station station, Weapon weapon) => Resolver.Capacity(station, weapon);

    private (Station, Weapon)? Find(Load l) =>
        Stations.FirstOrDefault(s => s.Station.Number == l.Station && s.At is not null)?.Station is Station s && s.Weapons.FirstOrDefault(w => w.Num == l.Weapon) is Weapon w ? (s, w) : null;
}
