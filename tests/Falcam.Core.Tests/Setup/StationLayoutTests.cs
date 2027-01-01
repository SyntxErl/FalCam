using Falcam.Core.Data;
using Falcam.Core.Setup;
using Xunit;

namespace Falcam.Core.Tests.Setup;

public class StationLayoutTests
{
    private static readonly Weapon Missile = new(7, "AIM-120C AMRAAM", "aim", 7, 100);

    /// <summary>Stations by number and place: right, up, forward.</summary>
    internal static IReadOnlyList<PlacedStation> Of(params (int Number, double X, double Y, double Z)[] at) => StationLayout.Of(
        at.Select(a => new Station(a.Number, a.Number - 1, "", [Missile])).ToList(),
        at.Where(a => double.IsFinite(a.X)).ToDictionary(a => a.Number - 1, a => new double[] { 1, 0, 0, a.X, 0, 1, 0, a.Y, 0, 0, 1, a.Z }));

    private static int[] Numbers(IReadOnlyList<PlacedStation> s) => s.Select(p => p.Station.Number).ToArray();
    private static int? Opposite(IReadOnlyList<PlacedStation> s, int n) => s.Single(p => p.Station.Number == n).Opposite;

    [Fact]
    public void StationsStandLeftToRight() => Assert.Equal([1, 4, 10, 5, 11, 6, 9],
        Numbers(Of((1, -15.7, 0, 0), (4, -6, 0, 0), (5, 0, -2, 0), (6, 6, 0, 0), (9, 15.7, 0, 0), (10, -1.9, 0, 3), (11, 1.9, 0, 3))));

    [Fact]
    public void StationsAtTheSamePlaceKeepTheirNumbers() => Assert.Equal([1, 2, 3], Numbers(Of((3, 0, 0, 9), (1, 0.1, 0, 20), (2, 0, 0, 2))));

    [Fact]
    public void TheOppositeIsFoundByPlaceNotNumber()
    {
        var eagle = Of((1, -10.6, 0, 0), (5, -9.6, -1, 0), (6, 0, -2, 0), (7, 9.6, -1, 0), (11, 10.6, 0, 0));
        Assert.Equal((11, 7, 5, 1), (Opposite(eagle, 1), Opposite(eagle, 5), Opposite(eagle, 7), Opposite(eagle, 11)));
        Assert.Null(Opposite(eagle, 6));
    }

    [Fact]
    public void OneAboveTheOtherIsNotMixedUp()
    {
        var eagle = Of((3, -4.8, 0, 9), (4, -4.5, 0, -4), (8, 4.5, 0, -4), (9, 4.8, 0, 9));
        Assert.Equal((9, 8), (Opposite(eagle, 3), Opposite(eagle, 4)));
    }

    [Fact]
    public void AStationHalfAFootOffHasNoOpposite() => Assert.Null(Opposite(Of((1, -5, 0, 0), (2, 5.6, 0, 0)), 1));

    [Fact]
    public void OnlyMutualNeighboursAreOpposites()
    {
        var s = Of((1, -5, 0, 0), (2, 5, 0, 0), (3, 5.2, 0, 0));
        Assert.Equal((2, 1, null), (Opposite(s, 1), Opposite(s, 2), Opposite(s, 3)));
    }

    [Fact]
    public void AStationWithoutAPlaceSaysWhyAndComesLast()
    {
        var s = Of((1, double.NaN, 0, 0), (2, 5, 0, 0));
        Assert.Equal([2, 1], Numbers(s));
        Assert.Equal("The 3D model has no position for station 1.", s[1].Problem);
        Assert.Null(s[0].Problem);
    }

    [Fact]
    public void AStationThatTakesNothingIsLeftOut() => Assert.Empty(StationLayout.Of([new Station(1, 0, "", [])], new Dictionary<int, double[]>()));
}
