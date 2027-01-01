using System.Diagnostics;
using Falcam.Core.Data;
using Falcam.Core.Install;
using Xunit;

namespace Falcam.Core.Tests.Data;

public class AircraftCatalogTests
{
    private static void With(Action<string, TestDatabase> body) => SyntheticInstall.With(root =>
    {
        SyntheticInstall.PutBaseTdf(root);
        body(root, new TestDatabase(root));
    });

    private static IReadOnlyList<AircraftEntry> Load(string root, string? theater = null)
    {
        BmsInstall install = BmsInstall.Open(root);
        Theater t = theater is null ? install.BaseTheater : install.Theaters.Single(x => x.Name == theater);
        return AircraftCatalog.Load(install, t, BmsTables.Load(install, t));
    }

    [Fact]
    public void FindsTheFileAndTheModel() => With((root, db) =>
    {
        db.Aircraft(1, "Other", "Other", 11).Aircraft(2, "Jet <A>", "Jet A+", 12).Save();
        TestDatabase.PutFile(root, "Other"); TestDatabase.PutFile(root, "Jet A+");
        TestDatabase.PutModel(root, 11); TestDatabase.PutModel(root, 12);

        AircraftEntry e = Load(root).Single(x => x.Name == "Jet A+");
        Assert.Equal(new AircraftModel("Jet <A>", 2, 12), Assert.Single(e.Models));
        Assert.Equal("Jet A+.txtpb", Path.GetFileName(e.File.FullPath));
        Assert.Null(e.Problem);
    });

    [Fact]
    public void OneFileUsedByTwoVehiclesIsOneEntry() => With((root, db) =>
    {
        db.Aircraft(1, "Jet Z", "Jet", 12).Aircraft(2, "Jet A", "Jet", 13).Save();
        TestDatabase.PutFile(root, "Jet"); TestDatabase.PutModel(root, 12); TestDatabase.PutModel(root, 13);
        Assert.Equal(["Jet A", "Jet Z"], Assert.Single(Load(root)).Models.Select(m => m.Name));
    });

    [Fact]
    public void AMissingModelIsAProblemNotAnError() => With((root, db) =>
    {
        db.Aircraft(1, "Jet B", "Jet B", 99).Save();
        TestDatabase.PutFile(root, "Jet B");
        AircraftEntry e = Assert.Single(Load(root));
        Assert.Empty(e.Models);
        Assert.Equal("Its 3D model (99) is not installed.", e.Problem);
    });

    [Fact]
    public void AFileNoVehicleUsesIsListedWithAProblem() => With((root, db) =>
    {
        db.Save();
        TestDatabase.PutFile(root, "Spare");
        Assert.Equal("No aircraft in the BMS database uses this file.", Assert.Single(Load(root)).Problem);
    });

    [Fact]
    public void BrokenLinksAreSkipped() => With((root, db) =>
    {
        db.Aircraft(1, "Jet", "Jet", 12)
          .Add("VCD", 5, "CtIdx=999", "Name=No class record")
          .Add("VCD", 6, "CtIdx=106", "Name=No aircraft record").Add("CT", 106, "Domain=2", "Class=7", "MoverDefinitionData=999")
          .Add("VCD", 7, "CtIdx=107", "Name=Beyond the list").Add("CT", 107, "Domain=2", "Class=7", "MoverDefinitionData=207")
          .Add("ACD", 207, "AirframeDatIdx=50")
          .Add("VCD", 8, "CtIdx=108", "Name=A tank").Add("CT", 108, "Domain=3", "Class=7", "GraphicsNormal=12", "MoverDefinitionData=201")
          .Save();
        TestDatabase.PutFile(root, "Jet"); TestDatabase.PutModel(root, 12);
        Assert.Equal("Jet", Assert.Single(Assert.Single(Load(root)).Models).Name);
    });

    [Fact]
    public void AnAddOnFileWorksWithTheBaseDatabase() => With((root, db) =>
    {
        db.Aircraft(1, "Jet A", "Jet A", 12).Aircraft(2, "Jet B", "Jet B", 12).Save();
        SyntheticInstall.Put(root, @"Data\Add-On X\TerrData\TheaterDefinition\x.tdf", "name X\r\nsimdatadir Add-On X\\Sim\r\n");
        TestDatabase.PutFile(root, "Jet A"); TestDatabase.PutFile(root, "Jet B");
        TestDatabase.PutFile(root, "Jet A", @"Data\Add-On X\Sim"); TestDatabase.PutModel(root, 12);

        var entries = Load(root, "X").ToDictionary(e => e.Name);
        Assert.False(entries["Jet A"].File.FromBase);
        Assert.True(entries["Jet B"].File.FromBase);
        Assert.Equal(12, Assert.Single(entries["Jet A"].Models).ModelNumber);
    });

    [Fact]
    public void ANewAircraftInTheFilesAppears() => With((root, db) =>
    {
        db.Aircraft(1, "Jet A", "Jet A", 12).Save();
        TestDatabase.PutFile(root, "Jet A"); TestDatabase.PutModel(root, 12);
        Assert.Single(Load(root));

        db.Aircraft(2, "Brand New", "Brand New", 13).Save();
        TestDatabase.PutFile(root, "Brand New"); TestDatabase.PutModel(root, 13);
        Assert.Equal(["Brand New", "Jet A"], Load(root).Select(e => e.Name));
    });

    [Fact]
    public void AMissingDatabaseFileIsNamed() => With((root, _) =>
    {
        TestDatabase.PutFile(root, "Jet");
        SyntheticInstall.Put(root, @"Data\Sim\Acdata\AcTypes.lst", "0\r\n");
        Assert.Contains("Falcon4_VCD.xml", Assert.Throws<FileNotFoundException>(() => Load(root)).Message);
    });

    [BmsFact]
    public void EveryInstalledAircraftFileHasAModelAndLoadsQuickly()
    {
        BmsInstall install = BmsInstall.Open(BmsFactAttribute.Root!);
        var clock = Stopwatch.StartNew();
        var entries = AircraftCatalog.Load(install, install.BaseTheater, BmsTables.Load(install, install.BaseTheater));
        clock.Stop();
        Assert.True(entries.Count > 100);
        Assert.All(entries, e => Assert.True(e.Models.Count > 0, $"{e.Name}: {e.Problem}"));
        Assert.True(clock.ElapsedMilliseconds < 2000, $"took {clock.ElapsedMilliseconds} ms");
    }
}
