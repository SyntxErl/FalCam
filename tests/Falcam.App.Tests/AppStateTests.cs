using System.IO;
using Falcam.Core.Data;
using Falcam.Core.Files;
using Falcam.Core.Install;
using Falcam.Core.Setup;
using Falcam.Core.Tests;
using Falcam.Core.Tests.Data;
using Xunit;

namespace Falcam.App.Tests;

/// <summary>A small installation with two F-16s, an F-15 without a model and a file that cannot be read.</summary>
internal sealed class Hangar
{
    internal Hangar(string root)
    {
        Root = root;
        SyntheticInstall.PutBaseTdf(root);
        SyntheticInstall.Put(root, @"Data\Add-On X\TerrData\TheaterDefinition\x.tdf", "name X\r\nsimdatadir Add-On X\\Sim\r\n");
        new TestDatabase(root).Aircraft(1, "F-16CM-50", "F-16CM-50", 11, "WpnOrHpIdx_1=20", "WpnCount_1=1", "WpnOrHpIdx_2=40", "WpnCount_2=255", "WpnOrHpIdx_3=40", "WpnCount_3=255")
            .Add("WLD", 40, "WpnIdx_0=20", "WpnIdx_1=21").Add("WCD", 20, "CtIdx=0", "Name=AIM-120C").Add("WCD", 21, "CtIdx=0", "Name=Mk-84")
            .Aircraft(2, "F-16CM-52", "F-16CM-52", 12)
            .Aircraft(3, "F-16CM-52 TB", "F-16CM-52", 13).Aircraft(4, "F-15C", "F-15C", 99).Aircraft(5, "Su-27", "Su-27", 11).Aircraft(6, "F-16CM-50 IAF", "F-16CM-50 IAF", 11).Save();
        foreach (int model in new[] { 11, 12, 13 }) TestDatabase.PutModel(root, model);
        SyntheticInstall.Put(root, @"Data\Terrdata\objects\Models\12\Parent.dat", "TextureSets = 3\r\n");
        foreach (string jet in new[] { "F-16CM-50", "F-16CM-50 IAF", "F-16CM-52", "F-15C" }) SyntheticInstall.Put(root, $@"Data\Sim\Acdata\{jet}.txtpb", Jet());
        SyntheticInstall.Put(root, @"Data\Add-On X\Sim\Acdata\F-16CM-50.txtpb", Jet("33"));
        SyntheticInstall.Put(root, @"Data\Sim\Acdata\Su-27.txtpb", "airframe {\r\n}\r\n");
        State = NewState();
    }

    internal string Root { get; }
    internal string UserFolder => Path.Combine(Root, "user");
    internal AppState State { get; }
    internal List<(AircraftModel Model, int Livery)> Shown { get; } = [];
    internal bool Running { get; set; }

    /// <summary>How often the setup on screen was changed.</summary>
    internal int Dressed { get; private set; }

    /// <summary>A model with gear, canopy and chocks, and stations 2 and 3 facing each other.</summary>
    internal ModelParts Parts { get; set; } = new(new HashSet<int> { 19, 30 }, new HashSet<(int, int)> { (5, 0), (60, 0) });
    internal Dictionary<int, double[]> Slots { get; } = new() { [0] = At(0), [1] = At(-5), [2] = At(5) };
    private static double[] At(double x) => [1, 0, 0, x, 0, 1, 0, 0, 0, 0, 1, 0];

    internal AppState NewState()
    {
        var s = new AppState(UserFolder, () => Running);
        s.ShowModel = (m, livery, _) => { Shown.Add((m, livery)); s.TakeModel(Parts, Slots); return Task.CompletedTask; };
        s.ShowSetup = _ => { Dressed++; return Task.CompletedTask; };
        return s;
    }

    internal static string Jet(string fov = "60") => "airframe {\r\n  gear {\r\n    range_deg: 86\r\n  }\r\n}\r\nauxaero {\r\n  canopy {\r\n    canopy_max_angle_deg: 30\r\n  }\r\n}\r\n  camera_views {\r\n" + string.Concat(Enumerable.Range(0, 4).Select(i =>
        $"    top_gun_camera {{\r\n      x: {i}\r\n      y: 0\r\n      z: 0\r\n      yaw: 0\r\n      pitch: 0\r\n      roll: 0\r\n      fov: {fov}\r\n    }} \r\n")) + "  } \r\n";

    internal AircraftEntry Entry(string name, AppState? state = null) => (state ?? State).All.Single(e => e.Name == name);

    internal static async Task With(Func<Hangar, Task> body)
    {
        string root = Directory.CreateTempSubdirectory("FalcamTests").FullName;
        try { await body(new Hangar(root)); }
        finally { Directory.Delete(root, true); }
    }
}

public class AppStateTests
{
    private static readonly BmsView Fin = new(-20, 0, -12, -10, 0, 0, 70);

    [Theory]
    [InlineData("F-16CM-50", "F-16")] [InlineData("Su-30MKK", "Su-30")] [InlineData("Mirage 2000-5", "Mirage 2000")]
    [InlineData("Rafale C", "Rafale")] [InlineData("AC-130H", "AC-130")] [InlineData("Tornado GR4", "Tornado GR4")] [InlineData("Saetbyol-9", "Saetbyol-9")]
    public void Family(string name, string family) => Assert.Equal(family, AircraftGroup.FamilyOf(name));

    [Fact]
    public Task TheFirstStartShowsAnAircraftWithoutAsking() => Hangar.With(async h =>
    {
        Assert.Null(await h.State.StartAsync([h.Root]));
        Assert.Equal("Korea", h.State.Theater!.Name);
        Assert.NotNull(h.State.Current);
        Assert.Null(h.State.Current.Problem);
        Assert.Single(h.Shown);
        Assert.Equal(["F-15", "F-16", "Su-27"], h.State.Aircraft.Select(g => g.Family));
    });

    [Fact]
    public Task ASecondStartOpensWhatWasOpen() => Hangar.With(async h =>
    {
        await h.State.StartAsync([h.Root]);
        await h.State.ChooseTheaterAsync(h.State.Install!.Theaters.Single(t => t.Name == "X"));
        await h.State.ChooseAircraftAsync(h.Entry("F-16CM-52"));
        h.State.Settings.Save(h.UserFolder);
        AppState again = h.NewState();
        await again.StartAsync();
        Assert.Equal(("X", "F-16CM-52"), (again.Theater!.Name, again.Current!.Entry.Name));
    });

    [Fact]
    public Task SearchKeepsOnlyWhatFits() => Hangar.With(async h =>
    {
        await h.State.StartAsync([h.Root]);
        h.State.Search = "f16 52";
        Assert.Equal(["F-16CM-52"], h.State.Aircraft.SelectMany(g => g.Aircraft).Select(a => a.Name));
        h.State.Search = "f16";
        Assert.Equal(["F-16CM-50", "F-16CM-50 IAF", "F-16CM-52"], h.State.Aircraft.SelectMany(g => g.Aircraft).Select(a => a.Name));
        h.State.Search = "nothing";
        Assert.Empty(h.State.Aircraft);
    });

    [Fact]
    public Task AnAircraftWithoutAModelCanBeChosenAndSaysWhy() => Hangar.With(async h =>
    {
        await h.State.StartAsync([h.Root]);
        int cleared = 0;
        h.State.ShowNothing = () => cleared++;
        await h.State.ChooseAircraftAsync(h.Entry("F-15C"));
        Assert.Equal(4, h.State.Current!.Slots.Count);
        Assert.Equal("Its 3D model (99) is not installed.", h.State.ModelProblem);
        Assert.Equal(1, cleared);
        await h.State.ChooseAircraftAsync(h.Entry("Su-27"));
        Assert.Equal("This file has no camera_views section.", h.State.Current!.Problem);
        await h.State.ChooseAircraftAsync(h.Entry("F-16CM-50"));
        Assert.Null(h.State.ModelProblem);
    });

    [Fact]
    public Task AModelThatCannotBeDrawnIsSaidNotThrown() => Hangar.With(async h =>
    {
        await h.State.StartAsync([h.Root]);
        h.State.ShowModel = (_, _, _) => throw new InvalidDataException("not a BML file");
        await h.State.ChooseAircraftAsync(h.Entry("F-16CM-52"));
        Assert.Contains("not a BML file", h.State.ModelProblem);
        Assert.Null(h.State.Busy);
    });

    [Fact]
    public Task ChoosingAnotherAircraftWhileOneLoadsShowsTheLastChosen() => Hangar.With(async h =>
    {
        await h.State.StartAsync([h.Root]);
        var gate = new TaskCompletionSource();
        var finished = new List<string>();
        h.State.ShowModel = async (m, _, cancel) =>
        {
            if (m.Name == "F-16CM-52") await gate.Task;
            cancel.ThrowIfCancellationRequested();
            finished.Add(m.Name);
        };
        Task slow = h.State.ChooseAircraftAsync(h.Entry("F-16CM-52"));
        Task quick = h.State.ChooseAircraftAsync(h.Entry("F-16CM-50"));
        gate.SetResult();
        await Task.WhenAll(slow, quick);
        Assert.Equal(["F-16CM-50"], finished);
        Assert.Equal("F-16CM-50", h.State.Current!.Entry.Name);
        Assert.Null(h.State.Busy);
        Assert.Null(h.State.ModelProblem);
    });

    [Fact]
    public Task AFileWithTwoModelsOffersBothAndLiveriesAreCounted() => Hangar.With(async h =>
    {
        await h.State.StartAsync([h.Root]);
        await h.State.ChooseAircraftAsync(h.Entry("F-16CM-52"));
        Assert.Equal(("F-16CM-52", 3, 0), (h.State.Model!.Name, h.State.LiveryCount, h.State.Livery));
        await h.State.ChooseLiveryAsync(2);
        Assert.Equal((12, 2), (h.Shown[^1].Model.ModelNumber, h.Shown[^1].Livery));
        await h.State.ChooseAircraftAsync(h.Entry("F-16CM-52"), h.Entry("F-16CM-52").Models[1]);
        Assert.Equal(("F-16CM-52 TB", 1, 0), (h.State.Model!.Name, h.State.LiveryCount, h.State.Livery));
    });

    [Fact]
    public Task ChangesStayWhenAnotherTheaterIsChosen() => Hangar.With(async h =>
    {
        await h.State.StartAsync([h.Root]);
        await h.State.ChooseAircraftAsync(h.Entry("F-16CM-50"));
        h.State.Do(h.State.Session.SetSlot(h.State.Current!, 0, Fin, "Fin top"));
        Assert.Equal(("Slot 1 of F-16CM-50 is now \"Fin top\".", true), (h.State.Status, h.State.StatusHasUndo));
        await h.State.ChooseTheaterAsync(h.State.Install!.Theaters.Single(t => t.Name == "X"));
        Assert.Equal("F-16CM-50", h.State.Current!.Entry.Name);
        Assert.Equal(33, h.State.Current.Slots[0].View.Fov);
        Assert.Single(h.State.Session.ChangedAircraft);
        await h.State.ChooseTheaterAsync(h.State.Install.BaseTheater);
        Assert.Equal("Fin top", h.State.Current!.Slots[0].Name);
        h.State.Undo();
        Assert.StartsWith("Undone:", h.State.Status);
        Assert.False(h.State.Current.IsChanged);
    });

    [Fact]
    public Task TheLibraryIsSavedAsItChanges() => Hangar.With(async h =>
    {
        await h.State.StartAsync([h.Root]);
        h.State.Do(h.State.Session.AddToLibrary("Fin top", "Tail", Fin, "F-16CM-50", out _));
        AppState again = h.NewState();
        await again.StartAsync([h.Root]);
        Assert.Equal("Fin top", again.Session.Library.Views.Single().Name);
    });

    [Fact]
    public Task DamagedSettingsStartWithDefaults() => Hangar.With(async h =>
    {
        Directory.CreateDirectory(h.UserFolder);
        File.WriteAllText(Path.Combine(h.UserFolder, "settings.json"), "{ \"aspect\": ");
        Assert.Null(await h.State.StartAsync([h.Root]));
        Assert.Contains("settings.json was damaged", h.State.Status);
        Assert.Equal(16 / 9.0, h.State.Settings.Aspect);
    });

    [Fact]
    public Task AnOldBmsIsNamedAsTheReason() => Hangar.With(async h =>
    {
        foreach (string f in Directory.GetFiles(h.Root, "*.txtpb", SearchOption.AllDirectories)) File.Move(f, Path.ChangeExtension(f, ".dat"));
        Assert.Equal("FalCam needs Falcon BMS 4.38 or newer.", await h.State.StartAsync([h.Root]));
        Assert.Equal("Falcon BMS was not found.", await h.State.StartAsync([Path.Combine(h.Root, "nowhere")]));
        Assert.Null(h.State.Current);
    });

    [Fact]
    public Task ADamagedDatabaseIsAReasonNotACrash() => Hangar.With(async h =>
    {
        SyntheticInstall.Put(h.Root, @"Data\Terrdata\objects\Falcon4_VCD.xml", "<VCDRecords><VCD Num=\"1\">");
        Assert.Contains("could not be read", await h.State.StartAsync([h.Root]));
    });

    [Theory]
    [InlineData(new double[] { 5000, 100, 1200, 800 }, new double[] { 720, 100, 1200, 800 })]
    [InlineData(new double[] { -300, -50, 1200, 800 }, new double[] { 0, 0, 1200, 800 })]
    [InlineData(new double[] { 10, 10, 9000, 9000 }, new double[] { 0, 0, 1920, 1080 })]
    [InlineData(new double[] { 10, 10, 5, 5 }, new double[] { 10, 10, 800, 560 })]
    [InlineData(new double[] { 1 }, new double[] { 40, 40, 1400, 850 })]
    public void AWindowPlaceOffTheScreenIsMovedBack(double[] window, double[] expected) =>
        Assert.Equal(expected, Settings.OnScreen(window, [0, 0, 1920, 1080]));
}
