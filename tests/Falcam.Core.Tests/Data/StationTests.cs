using Falcam.Core.Data;
using Falcam.Core.Install;
using Xunit;

namespace Falcam.Core.Tests.Data;

public class StationTests
{
    private const int PylonModel = 710, RackModel = 712, BombModel = 720;

    /// <summary>A jet with a list on station 3, one tank on station 5, and a station 9 its model lacks.</summary>
    private static void With(Action<Fixture> body, Action<TestDatabase>? change = null) => SyntheticInstall.With(root =>
    {
        SyntheticInstall.PutBaseTdf(root);
        var db = new TestDatabase(root)
            .Aircraft(1, "Jet", "Jet", 12, "WpnOrHpIdx_0=9", "WpnCount_0=51", "WpnOrHpIdx_3=40", "WpnCount_3=255",
                      "WpnOrHpIdx_4=0", "WpnOrHpIdx_5=22", "WpnCount_5=1", "WpnOrHpIdx_9=40", "WpnCount_9=255")
            .Add("WLD", 40, "Name=Wing", "WpnIdx_0=20", "WpnCount_0=6", "WpnIdx_1=21", "WpnIdx_2=23", "WpnIdx_3=999", "WpnIdx_4=0")
            .Add("CT", 310, $"GraphicsNormal={PylonModel}").Add("CT", 312, $"GraphicsNormal={RackModel}")
            .Add("WCD", 0, "CtIdx=0", "Name=- No Weapon");
        Weapon(db, 20, "Bomb", 2, BombModel);
        Weapon(db, 21, "Bomb without a model", 2, 0);
        Weapon(db, 22, "Tank", 5, 722);
        Weapon(db, 23, "Torpedo", 8, 723);
        change?.Invoke(db);
        db.Save();
        SyntheticInstall.Put(root, @"Data\Sim\Acdata\Jet.txtpb", "  hardpoints {\r\n" + string.Concat(
            Enumerable.Range(0, 16).Select(i => $"    hardpoint_grp: \"{i switch { 3 or 9 => "wing-3", 5 => "su27_2", _ => "0" }}\"\r\n")) + "  }\r\n");
        TestDatabase.PutModel(root, 12);
        body(new Fixture(root));
    });

    private static void Weapon(TestDatabase db, int num, string name, int cls, int model) => db
        .Add("WCD", num, $"CtIdx={num + 500}", $"Name={name}", "SimWeaponDataIdx=0")
        .Add("CT", num + 500, $"GraphicsNormal={model}", $"MoverDefinitionData={num + 600}")
        .Add("SWD", num + 600, $"WpnClass={cls}");

    private sealed class Fixture
    {
        internal Fixture(string root)
        {
            BmsInstall install = BmsInstall.Open(root);
            BmsTables tables = BmsTables.Load(install, install.BaseTheater);
            AircraftEntry jet = AircraftCatalog.Load(install, install.BaseTheater, tables).Single();
            Stations = StationCatalog.Load(tables, jet, jet.Models[0]);
            Resolver = new StoreResolver(RackFile.Parse(RackFileTests.Text), tables, SlotsOf);
        }

        internal IReadOnlyList<Station> Stations { get; }
        internal StoreResolver Resolver { get; }
        internal Station Station(int n) => Stations.Single(s => s.Number == n);

        internal Placement Place(int station, string weapon, int count = 1, bool rackHasSlots = true)
        {
            _rackHasSlots = rackHasSlots;
            Station s = Station(station);
            return Resolver.Place(s, s.Weapons.Single(w => w.Name == weapon), count,
                new Dictionary<int, double[]> { [2] = At(6, 0, 1), [4] = At(0, -2, 0) });
        }

        private bool _rackHasSlots = true;

        private IReadOnlyDictionary<int, double[]> SlotsOf(int model) => model switch
        {
            PylonModel => new Dictionary<int, double[]> { [0] = At(0, -1, 0) },
            RackModel when _rackHasSlots => new Dictionary<int, double[]> { [0] = At(0, -0.5, 0.25), [1] = At(-1, 0, 0), [2] = At(1, 0, 0) },
            _ => new Dictionary<int, double[]>(),
        };
    }

    private static double[] At(double x, double y, double z) => [1, 0, 0, x, 0, 1, 0, y, 0, 0, 1, z];

    private static (double, double, double) Position(PlacedModel m) => (m.Matrix[3], m.Matrix[7], m.Matrix[11]);

    [Fact]
    public void AListStationOffersItsWeaponsAndSkipsWhatIsNotThere() => With(f =>
    {
        Station s = f.Station(3);
        Assert.Equal((2, "wing-3"), (s.Slot, s.RackGroup));
        Assert.Equal(["Bomb", "Bomb without a model", "Torpedo"], s.Weapons.Select(w => w.Name));
        Assert.Equal(new Weapon(20, "Bomb", "bomb", 620, BombModel, 6), s.Weapons[0]);
        Assert.Null(s.Weapons[1].ModelNumber);
    });

    [Fact]
    public void ASingleWeaponStationOffersThatWeapon() => With(f =>
    {
        Assert.Equal([3, 5, 9], f.Stations.Select(s => s.Number));
        Assert.Equal("tank", Assert.Single(f.Station(5).Weapons).Class);
    });

    [Fact]
    public void ChangingTheListInTheFilesChangesTheStation() => With(
        f => Assert.Equal(["Tank"], f.Station(3).Weapons.Select(w => w.Name)),
        db => db.Add("WLD", 40, "Name=Wing", "WpnIdx_0=22"));

    [Fact]
    public void OneWeaponTakesTheFirstRackThatFits() => With(f =>
    {
        // "single" has no model of its own, so the bomb hangs from the pylon.
        Placement p = f.Place(3, "Bomb");
        Assert.Null(p.Problem);
        Assert.Equal(3, p.Capacity);
        Assert.Equal([PylonModel, BombModel], p.Models.Select(m => m.ModelNumber));
        Assert.Equal((6, 0, 1), Position(p.Models[0]));
        Assert.Equal((6, -1, 1), Position(p.Models[1]));
    });

    [Fact]
    public void SeveralWeaponsStandAtAircraftPylonAndRackTogether() => With(f =>
    {
        Placement p = f.Place(3, "Bomb", 2);
        Assert.Equal([PylonModel, RackModel, BombModel, BombModel], p.Models.Select(m => m.ModelNumber));
        Assert.Equal((6, -1, 1), Position(p.Models[1]));
        Assert.Equal((7, -1, 1), Position(p.Models[2]));     // the file's order for two is 2, then 1
        Assert.Equal((5, -1, 1), Position(p.Models[3]));
    });

    [Fact]
    public void WithoutItsOwnOrderTheRackFillsFromItsLongestOne() => With(f =>
    {
        Placement p = f.Place(3, "Bomb", 3);
        Assert.Equal([(7, -1, 1), (5, -1, 1), (6, -1.5, 1.25)], p.Models.Skip(2).Select(Position));
    });

    [Fact]
    public void WeaponsThatWouldStandInsideEachOtherAreReported() => With(f =>
    {
        Placement p = f.Place(3, "Bomb", 2, rackHasSlots: false);
        Assert.Equal(2, p.Models.Count(m => m.ModelNumber == BombModel));
        Assert.Equal("The rack's 3D model has no place for each weapon, so some are drawn inside each other.", p.Problem);
        Assert.Null(f.Place(3, "Bomb", 1, rackHasSlots: false).Problem);
    });

    [Theory]
    [InlineData(0, 1)]
    [InlineData(50, 3)]
    public void TheCountStaysWithinWhatFits(int asked, int hung) => With(f =>
        Assert.Equal(hung, f.Place(3, "Bomb", asked).Models.Count(m => m.ModelNumber == BombModel)));

    [Fact]
    public void AWeaponNoRackTakesIsShownWithTheReason() => With(f =>
    {
        Placement p = f.Place(3, "Torpedo");
        Assert.Equal("No rack on this station takes it.", p.Problem);
        Assert.Equal((6, 0, 1), Position(Assert.Single(p.Models)));
    });

    [Fact]
    public void AMissingRackGroupIsNamed() => With(f =>
    {
        Placement p = f.Place(5, "Tank");
        Assert.Equal("Rack group \"su27_2\" is not in BmsRack.dat.", p.Problem);
        Assert.Equal((0, -2, 0), Position(Assert.Single(p.Models)));
    });

    [Fact]
    public void AWeaponWithoutAModelIsABox() => With(f =>
    {
        Placement p = f.Place(3, "Bomb without a model");
        Assert.Null(p.Problem);
        Assert.Null(p.Models[^1].ModelNumber);
        Assert.Equal("Bomb without a model", p.Models[^1].Label);
    });

    [Fact]
    public void AStationWithoutAPositionPlacesNothing() => With(f =>
    {
        Placement p = f.Place(9, "Bomb");
        Assert.Empty(p.Models);
        Assert.Equal("The 3D model has no position for station 9.", p.Problem);
    });

    [BmsFact]
    public void MostInstalledWeaponsFindARack()
    {
        BmsInstall install = BmsInstall.Open(BmsFactAttribute.Root!);
        BmsTables tables = BmsTables.Load(install, install.BaseTheater);
        RackFile racks = RackFile.Parse(File.ReadAllText(install.ResolveObjectFile(install.BaseTheater, "BmsRack.dat")!.FullPath));
        var none = new Dictionary<int, double[]>();
        var all = Enumerable.Range(0, 15).ToDictionary(i => i, _ => At(0, 0, 0));
        var resolver = new StoreResolver(racks, tables, _ => none);

        var problems = (from a in AircraftCatalog.Load(install, install.BaseTheater, tables)
                        from m in a.Models
                        from s in StationCatalog.Load(tables, a, m)
                        from w in s.Weapons
                        select resolver.Place(s, w, 1, all).Problem).ToList();
        Assert.True(problems.Count > 10000, $"only {problems.Count} pairs");
        Assert.True(problems.Count(p => p is null) > 0.95 * problems.Count, $"{problems.Count(p => p is null)} of {problems.Count}");
    }

    /// <summary>A rack of three takes three Mk-84 as far as it is concerned. The list of the station says one.</summary>
    [BmsFact]
    public void TheStationsListLimitsTheRack()
    {
        BmsInstall install = BmsInstall.Open(BmsFactAttribute.Root!);
        BmsTables tables = BmsTables.Load(install, install.BaseTheater);
        AircraftEntry jet = AircraftCatalog.Load(install, install.BaseTheater, tables).Single(a => a.Name == "F-16CM-50");
        var resolver = new StoreResolver(RackFile.Parse(File.ReadAllText(install.ResolveObjectFile(install.BaseTheater, "BmsRack.dat")!.FullPath)), tables, _ => new Dictionary<int, double[]>());
        Station three = StationCatalog.Load(tables, jet, jet.Models[0]).Single(s => s.Number == 3);
        int Most(string weapon) => resolver.Capacity(three, three.Weapons.First(w => w.Name == weapon));
        Assert.Equal((1, 2, 3), (Most("Mk-84"), Most("GBU-12B/B /HE"), Most("Mk-82")));
        var slots = new Dictionary<int, double[]> { [2] = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0] };
        Assert.Single(resolver.Place(three, three.Weapons.First(w => w.Name == "Mk-84"), 3, slots).Models, m => m.Label == "Mk-84");
    }
}
