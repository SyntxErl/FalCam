using System.Text;
using Falcam.Core.Data;
using Falcam.Core.Editing;
using Falcam.Core.Files;
using Falcam.Core.Library;
using Falcam.Core.Setup;
using Falcam.Core.Tests.Editing;
using Xunit;
using static Falcam.Core.Setup.StateControl;

namespace Falcam.Core.Tests.Setup;

public class SetupTests
{
    private static readonly Weapon Amraam = new(40, "AIM-120C AMRAAM", "aim", 7, 100), Bomb = new(50, "Mk-84", "bomb", 8, 101), Tank = new(60, "Tank 300gal", "tank", 9, null);
    private static readonly StateControls Controls = StateControlsTests.Of([19, 30], [(1, 0), (60, 0)]);

    private static IReadOnlyList<PlacedStation> Stations(params (int Number, double X, Weapon[] Takes)[] s) => StationLayout.Of(
        s.Select(a => new Station(a.Number, a.Number - 1, "", a.Takes)).ToList(),
        s.ToDictionary(a => a.Number - 1, a => new double[] { 1, 0, 0, a.X, 0, 1, 0, 0, 0, 0, 1, 0 }));

    private static readonly IReadOnlyList<PlacedStation> Jet = Stations((2, -8, [Amraam]), (3, -5, [Amraam, Bomb]), (5, 0, [Tank]), (7, 5, [Amraam, Bomb]), (8, 8, [Bomb]));

    private static AircraftSetup With(params Load[] loads) => new(AircraftStates.InFlight, loads);
    private static AircraftSetup Hang(AircraftSetup s, int station, Weapon? w, int count = 1, bool both = true) => SetupResolver.Hang(s, station, w, count, both, Jet).Setup;

    private static void InFolder(Action<string> body)
    {
        string folder = Directory.CreateTempSubdirectory("FalcamTests").FullName;
        try { body(folder); } finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void ASetupSurvivesARestart() => InFolder(folder =>
    {
        AircraftSetup setup = new(Controls.With(Controls.Parked, Canopy, 0.4), [new Load(3, 40, "AIM-120C AMRAAM", 2)]);
        new SetupStore(folder).Put("Korea", "Jet", setup);
        Assert.Equal(setup, new SetupStore(folder).Get("Korea", "Jet"));
        Assert.Null(new SetupStore(folder).Get("Korea", "Other"));
    });

    [Fact]
    public void TwoTheatersKeepTheirOwnSetup() => InFolder(folder =>
    {
        var store = new SetupStore(folder);
        store.Put("Korea", "Jet", With(new Load(3, 40, "A", 1)));
        store.Put("Balkans", "Jet", With(new Load(3, 50, "B", 1)));
        Assert.Equal("A", store.Get("Korea", "Jet")!.Loads[0].Name);
    });

    [Fact]
    public void ALockedFileDoesNotLoseTheOtherSetups() => InFolder(folder =>
    {
        new SetupStore(folder).Put("Korea", "One", With(new Load(3, 40, "A", 1)));
        var store = new SetupStore(folder);
        using (File.Open(Path.Combine(folder, "setups.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store.Put("Korea", "Two", With(new Load(3, 50, "B", 1)));
            Assert.Contains("setups.json", store.Problem);
            Assert.Equal("B", store.Get("Korea", "Two")!.Loads[0].Name);
        }
        store.Put("Korea", "Three", AircraftSetup.Plain);
        Assert.Null(store.Problem);
        var again = new SetupStore(folder);
        Assert.Equal(("A", "B"), (again.Get("Korea", "One")!.Loads[0].Name, again.Get("Korea", "Two")!.Loads[0].Name));
    });

    [Fact]
    public void AWeaponThatMovedInTheDatabaseIsFoundByName()
    {
        var (setup, missing) = SetupResolver.Resolve(With(new Load(3, 50, "AIM-120C AMRAAM", 2)), Jet, Controls);
        Assert.Equal(new Load(3, 40, "AIM-120C AMRAAM", 2), Assert.Single(setup.Loads));
        Assert.Null(missing);
    }

    [Fact]
    public void WhatIsGoneIsNamed()
    {
        var (setup, missing) = SetupResolver.Resolve(With(new Load(2, 1, "AIM-9X", 1), new Load(3, 50, "Mk-84", 1), new Load(9, 40, "AIM-120C AMRAAM", 1)), Jet, Controls);
        Assert.Equal([3], setup.Loads.Select(l => l.Station));
        Assert.Equal("This aircraft does not take: AIM-9X on station 2, AIM-120C AMRAAM on station 9.", missing);
    }

    [Fact]
    public void AStationThatLostItsPlaceIsNamed()
    {
        var stations = StationLayout.Of([new Station(3, 2, "", [Bomb])], new Dictionary<int, double[]>());
        var (setup, missing) = SetupResolver.Resolve(With(new Load(3, 50, "Mk-84", 1)), stations, Controls);
        Assert.Empty(setup.Loads);
        Assert.Equal("This aircraft does not take: Mk-84 on station 3.", missing);
    }

    [Fact]
    public void NoStationHoldsMoreThanItTakes()
    {
        static int Most(Station s, Weapon w) => s.Number == 7 ? 2 : 3;
        var (setup, said) = SetupResolver.Hang(AircraftSetup.Plain, 3, Bomb, 3, true, Jet, Most);
        Assert.Equal([(3, 3), (7, 2)], setup.Loads.Select(l => (l.Station, l.Count)));
        Assert.Equal("Station 7 takes only 2.", said);
        Assert.Equal([(3, 3), (7, 2)], SetupResolver.Resolve(With(new Load(3, 50, "Mk-84", 9), new Load(7, 50, "Mk-84", 9)), Jet, Controls, Most).Setup.Loads.Select(l => (l.Station, l.Count)));
    }

    [Fact]
    public void AStateFromANewerFalcamCostsNothing() => InFolder(folder =>
    {
        var store = new LibraryStore(folder);
        (ViewLibrary library, _) = store.Load();
        library.Add("Tail", "", Bench.Fin, "Jet", new AircraftSetup(Controls.With(AircraftStates.InFlight, Canopy, 0.4), []));
        store.Save(library);
        string file = Path.Combine(folder, "library.json");
        string text = File.ReadAllText(file);
        Assert.Contains("\"Canopy\": 0.4", text);
        File.WriteAllText(file, text.Replace("\"Canopy\": 0.4", "\"Smoke\": 1, \"Canopy\": 0.4, \"Doors\": { \"left\": [1] }", StringComparison.Ordinal));
        (library, string? problem) = new LibraryStore(folder).Load();
        Assert.Null(problem);
        Assert.Equal([Canopy], Assert.Single(library.Views).Setup!.States.Values.Keys);
    });

    [Fact]
    public void AStateTheModelLostIsDropped()
    {
        var states = new AircraftStates(new Dictionary<StateControl, double> { [Canopy] = 1, [Hook] = 1 });
        var (setup, missing) = SetupResolver.Resolve(new AircraftSetup(states, []), Jet, Controls);
        Assert.Equal([Canopy], setup.States.Values.Keys);
        Assert.Null(missing);
    }

    [Fact]
    public void BothSidesAreFilled()
    {
        AircraftSetup s = Hang(AircraftSetup.Plain, 3, Bomb, 2);
        Assert.Equal([(3, 50, 2), (7, 50, 2)], s.Loads.Select(l => (l.Station, l.Weapon, l.Count)));
        Assert.Equal([3], Hang(AircraftSetup.Plain, 3, Bomb, 2, both: false).Loads.Select(l => l.Station));
    }

    [Fact]
    public void TheOtherSideIsLeftAloneWhenItCannotTakeIt()
    {
        AircraftSetup before = With(new Load(8, 50, "Mk-84", 1));
        var (setup, said) = SetupResolver.Hang(before, 2, Amraam, 1, true, Jet);
        Assert.Equal([(2, 40), (8, 50)], setup.Loads.Select(l => (l.Station, l.Weapon)));
        Assert.Equal("Station 8 does not take it.", said);
    }

    [Fact] public void EmptyClearsBothSides() => Assert.Empty(Hang(Hang(AircraftSetup.Plain, 3, Bomb), 7, null).Loads);

    [Fact] public void AnotherWeaponReplacesTheOldOne() => Assert.Equal([40, 40], Hang(Hang(AircraftSetup.Plain, 3, Bomb), 3, Amraam).Loads.Select(l => l.Weapon));

    [Fact]
    public void AViewKeepsItsSetupAndAnOlderLibraryStillOpens() => InFolder(folder =>
    {
        var store = new LibraryStore(folder);
        (ViewLibrary library, _) = store.Load();
        library.Add("Tail", "", Bench.Fin, "Jet", With(new Load(3, 40, "A", 1)));
        library.Add("Nose", "", Bench.Fin, "Jet");
        store.Save(library);
        string text = File.ReadAllText(Path.Combine(folder, "library.json"));
        var again = new LibraryStore(folder).Load().Library.Views;
        Assert.Equal("A", again.Single(v => v.Name == "Tail").Setup!.Loads[0].Name);
        Assert.Null(again.Single(v => v.Name == "Nose").Setup);

        File.WriteAllText(Path.Combine(folder, "library.json"), text.Replace("\"setup\"", "\"unknown\"", StringComparison.Ordinal));
        (library, string? problem) = new LibraryStore(folder).Load();
        Assert.Equal((2, null), (library.Views.Count, problem));
    });

    [Fact]
    public void ADamagedSetupDoesNotTakeTheLibraryWithIt() => InFolder(folder =>
    {
        var store = new LibraryStore(folder);
        (ViewLibrary library, _) = store.Load();
        library.Add("Tail", "", Bench.Fin, "Jet", With());
        store.Save(library);
        string file = Path.Combine(folder, "library.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"loads\": []", "\"loads\": null", StringComparison.Ordinal));
        (library, string? problem) = new LibraryStore(folder).Load();
        Assert.Null(problem);
        Assert.Null(Assert.Single(library.Views).Setup);
    });

    [Fact]
    public void SavingAViewStoresTheSetup() => Bench.With(b =>
    {
        b.Session.AddToLibrary("Tail", "", Bench.Fin, "Jet", out SavedView v, setup: With(new Load(3, 40, "A", 1)));
        Assert.Equal("A", v.Setup!.Loads[0].Name);
    });
}
