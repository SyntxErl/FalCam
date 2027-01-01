using Falcam.Core.Data;

namespace Falcam.Core.Setup;

/// <summary>A station and where it is on the aircraft.</summary>
/// <param name="Station">The station.</param>
/// <param name="At">Its place as 3 rows of 4 in the model's axes, or null when the model has none.</param>
/// <param name="Opposite">The number of the station at the same place on the other side, or null.</param>
/// <param name="Problem">Why it cannot be used, or null.</param>
public sealed record PlacedStation(Station Station, double[]? At, int? Opposite, string? Problem);

/// <summary>Puts stations in the order the pilot sees them, and finds which ones face each other.</summary>
public static class StationLayout
{
    /// <summary>How far from the mirrored place an opposite may stand, and what still counts as the middle, in feet.</summary>
    private const double Near = 0.5, Middle = 0.3;

    /// <summary>The stations that take something, left to right. Those without a place come last.</summary>
    public static IReadOnlyList<PlacedStation> Of(IReadOnlyList<Station> stations, IReadOnlyDictionary<int, double[]> slots)
    {
        ArgumentNullException.ThrowIfNull(stations);
        ArgumentNullException.ThrowIfNull(slots);
        List<(Station Station, double[]? At)> all = stations.Where(s => s.Weapons.Count > 0).Select(s => (s, slots.GetValueOrDefault(s.Slot))).ToList();
        List<(Station Station, double[] At)> sides = all.Where(s => s.At is not null && Math.Abs(s.At[3]) >= Middle).Select(s => (s.Station, s.At!)).ToList();

        // Some aircraft number their two sides differently, so only the place decides.
        Station? Facing(double[] at) => sides.Select(o => (o.Station, Off: Off(at, o.At))).Where(o => o.Off <= Near).OrderBy(o => o.Off).FirstOrDefault().Station;
        int? Opposite(Station s, double[]? at) =>
            at is not null && Math.Abs(at[3]) >= Middle && Facing(at) is Station other && other != s &&
            Facing(sides.First(o => o.Station == other).At) == s ? other.Number : null;

        return all.OrderBy(s => s.At is null).ThenBy(s => s.At is null || Math.Abs(s.At[3]) < Middle ? 0 : s.At[3]).ThenBy(s => s.Station.Number)
            .Select(s => new PlacedStation(s.Station, s.At, Opposite(s.Station, s.At),
                s.At is null ? $"The 3D model has no position for station {s.Station.Number}." : null)).ToList();
    }

    /// <summary>How far one place is from the mirror image of another.</summary>
    private static double Off(double[] a, double[] b) =>
        Math.Sqrt(Math.Pow(a[3] + b[3], 2) + Math.Pow(a[7] - b[7], 2) + Math.Pow(a[11] - b[11], 2));
}
