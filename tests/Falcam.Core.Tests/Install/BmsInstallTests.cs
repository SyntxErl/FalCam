using Falcam.Core.Install;
using Xunit;

namespace Falcam.Core.Tests.Install;

/// <summary>
/// Layered resolution against synthetic installs built in code. No test here reads a real BMS
/// install; the fixtures reproduce the shapes measured in one (three .tdf locations, declared
/// directories that do not exist, casing drift, partial add-on trees).
/// </summary>
public class BmsInstallTests
{
    /// <summary>Runs <paramref name="body"/> with an empty throwaway install root, then deletes it.</summary>
    private static void WithTempInstall(Action<string> body)
    {
        string root = Path.Combine(Path.GetTempPath(), "FalcamTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            body(root);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Writes a file, creating its directory. Path segments are joined with the platform separator.</summary>
    private static string Put(string root, string relative, string content = "x")
    {
        string full = Path.Combine(root, relative.Replace('\\', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    private static string Dir(string root, string relative)
    {
        string full = Path.Combine(root, relative.Replace('\\', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(full);
        return full;
    }

    /// <summary>
    /// The base theater: it lives outside any Add-On folder and declares base's own defaults. The
    /// directories it declares are created too, so a fixture's only missing directories are the
    /// ones a test deliberately leaves out.
    /// </summary>
    private static void PutBaseTdf(string root, string name = "Korea")
    {
        Put(root, @"Data\TerrData\TheaterDefinition\korea.tdf",
            $"# base\r\nname {name}\r\nartdir Art\r\nsimdatadir Sim\r\n3ddatadir Terrdata\\objects\r\nobjectdir Terrdata\\objects\r\n");
        Dir(root, @"Data\Art");
        Dir(root, @"Data\Sim");
        Dir(root, @"Data\Terrdata\objects");
    }

    private static Theater Addon(BmsInstall install, string name) =>
        install.Theaters.Single(t => t.Name == name);

    [Fact]
    public void DiscoversTheaterDefinitionsWhereverTheyLive()
    {
        // All THREE shapes the real install uses. Discovery is therefore a recursive search for
        // *.tdf under Data, not a pair of hardcoded paths; base is the one outside any Add-On folder.
        WithTempInstall(root =>
        {
            PutBaseTdf(root);
            Put(root, @"Data\Add-On Hellas WCP\Theaterdefinition\hellas.tdf", "name Hellas WCP\r\n");
            Put(root, @"Data\Add-On Korea TvT\TerrData\TheaterDefinition\tvt.tdf", "name Korea TvT\r\n");

            var install = BmsInstall.Open(root);

            Assert.Equal(
                new[] { "Hellas WCP", "Korea", "Korea TvT" },
                install.Theaters.Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal));
            Assert.Equal("Korea", install.BaseTheater.Name);
            Assert.Equal("korea.tdf", Path.GetFileName(install.BaseTheater.TdfPath));
        });
    }

    [Fact]
    public void TheBaseDefaultIsATailLayerSoFallbackStaysPerFile()
    {
        // The base theater declares a simdatadir that exists but does not hold the file. The
        // hardcoded base default is a further layer, not an alternative taken only when the
        // declared directory is missing, so fallback stays per file everywhere.
        WithTempInstall(root =>
        {
            Put(root, @"Data\TerrData\TheaterDefinition\korea.tdf", "name Korea\r\nsimdatadir AltSim\r\n");
            Dir(root, @"Data\AltSim\Acdata");
            string theDefault = Put(root, @"Data\Sim\Acdata\F-16CM-50.txtpb", "default");

            var install = BmsInstall.Open(root);
            var hit = install.ResolveAircraftData(install.BaseTheater, "F-16CM-50.txtpb");

            Assert.NotNull(hit);
            Assert.Equal(theDefault, hit!.FullPath, ignoreCase: true);
            Assert.True(hit.FromBase);

            // Enumeration unions the same layers.
            Assert.Single(install.ListAircraftData(install.BaseTheater));
        });
    }

    [Fact]
    public void ATheaterDeclaringBasesOwnDirectoryStillReportsFromBase()
    {
        // Korea TvT declares "simdatadir Sim" and "3ddatadir Terrdata\objects", character for
        // character what base declares, while supplying its own objectdir. FromBase is a property
        // of the directory the bytes came from, not of which declaration named it: those files are
        // shared base content, and FromBase is what later tasks consult before editing.
        WithTempInstall(root =>
        {
            PutBaseTdf(root);
            Put(root, @"Data\Add-On Korea TvT\TerrData\TheaterDefinition\tvt.tdf",
                "name Korea TvT\r\nsimdatadir Sim\r\n3ddatadir Terrdata\\objects\r\nobjectdir Add-On Korea TvT\\Terrdata\\objects\r\n");
            Dir(root, @"Data\Add-On Korea TvT\Terrdata\objects");
            Put(root, @"Data\Sim\Acdata\F-16CM-50.txtpb", "base");
            Put(root, @"Data\Terrdata\objects\Models\734\Parent.dat", "base 734");

            var install = BmsInstall.Open(root);
            var theater = Addon(install, "Korea TvT");

            var aircraft = install.ResolveAircraftData(theater, "F-16CM-50.txtpb");
            Assert.NotNull(aircraft);
            Assert.True(aircraft!.FromBase);

            var model = install.ResolveModelFile(theater, 734, "Parent.dat");
            Assert.NotNull(model);
            Assert.True(model!.FromBase);

            // Enumeration must not report base's files as theater-supplied either.
            var listed = Assert.Single(install.ListAircraftData(theater));
            Assert.True(listed.FromBase);
        });
    }

    [Fact]
    public void AircraftDataUsesSimdatadirPlusAcdata()
    {
        WithTempInstall(root =>
        {
            PutBaseTdf(root);
            Put(root, @"Data\Add-On X\TerrData\TheaterDefinition\x.tdf", "name X\r\nsimdatadir Add-On X\\Sim\r\n");
            string theaterFile = Put(root, @"Data\Add-On X\Sim\Acdata\F-16CM-50.txtpb", "theater");
            Put(root, @"Data\Sim\Acdata\F-16CM-50.txtpb", "base");

            var install = BmsInstall.Open(root);
            var hit = install.ResolveAircraftData(Addon(install, "X"), "F-16CM-50.txtpb");

            Assert.NotNull(hit);
            Assert.Equal(theaterFile, hit!.FullPath, ignoreCase: true);
            Assert.False(hit.FromBase);
            Assert.EndsWith(Path.Combine("Add-On X", "Sim", "Acdata"), hit.ResolvedDir, StringComparison.OrdinalIgnoreCase);

            // The base theater resolves the same file through base's own Sim\Acdata.
            var fromBase = install.ResolveAircraftData(install.BaseTheater, "F-16CM-50.txtpb");
            Assert.NotNull(fromBase);
            Assert.True(fromBase!.FromBase);
            Assert.Equal("base", File.ReadAllText(fromBase.FullPath));
        });
    }

    [Fact]
    public void ModelsUse3ddatadirNotObjectdir()
    {
        // 3ddatadir and objectdir pointing at DIFFERENT folders, only the 3ddatadir one holding
        // Models/ -> the model resolves from 3ddatadir. (Korea TvT's objectdir has no Models/ at all.)
        WithTempInstall(root =>
        {
            PutBaseTdf(root);
            Put(root, @"Data\Add-On X\TerrData\TheaterDefinition\x.tdf",
                "name X\r\n3ddatadir Add-On X\\Terrdata\\objects\r\nobjectdir Add-On X\\Other\\objects\r\n");
            string theaterModel = Put(root, @"Data\Add-On X\Terrdata\objects\Models\734\Parent.dat", "theater 734");
            // objectdir exists but has no Models folder, exactly as Korea TvT's does not.
            Dir(root, @"Data\Add-On X\Other\objects");
            Put(root, @"Data\Terrdata\objects\Models\734\Parent.dat", "base 734");

            var install = BmsInstall.Open(root);
            var hit = install.ResolveModelFile(Addon(install, "X"), 734, "Parent.dat");

            Assert.NotNull(hit);
            Assert.Equal(theaterModel, hit!.FullPath, ignoreCase: true);
            Assert.False(hit.FromBase);
            Assert.DoesNotContain("Other", hit.FullPath);
            Assert.Empty(install.DeclaredDirectoriesNotPresent);
        });
    }

    [Fact]
    public void FallbackToBaseIsPerFileNotPerDirectory()
    {
        // theater's Models/ holds model 1 only; model 2 exists only in base.
        // Measured: Add-On UOAF 80s ships 4 models against base's 4414.
        WithTempInstall(root =>
        {
            PutBaseTdf(root);
            Put(root, @"Data\Add-On X\TerrData\TheaterDefinition\x.tdf",
                "name X\r\n3ddatadir Add-On X\\Terrdata\\objects\r\n");
            Put(root, @"Data\Add-On X\Terrdata\objects\Models\1\Parent.dat", "theater 1");
            Put(root, @"Data\Terrdata\objects\Models\1\Parent.dat", "base 1");
            Put(root, @"Data\Terrdata\objects\Models\2\Parent.dat", "base 2");

            var install = BmsInstall.Open(root);
            var theater = Addon(install, "X");

            var one = install.ResolveModelFile(theater, 1, "Parent.dat");
            var two = install.ResolveModelFile(theater, 2, "Parent.dat");

            Assert.NotNull(one);
            Assert.False(one!.FromBase);
            Assert.Equal("theater 1", File.ReadAllText(one.FullPath));

            Assert.NotNull(two);
            Assert.True(two!.FromBase);
            Assert.Equal("base 2", File.ReadAllText(two.FullPath));
        });
    }

    [Fact]
    public void DeclaredPathsAreMatchedWithEitherSeparatorAndCaseIsNotThisCodesToDecide()
    {
        // tdf says "Add-on X/Sim", disk has "Add-On X\Sim" -> resolves.
        // Measured: UOAF 80s declares artdir "Add-on UOAF 80s" while the folder is "Add-On UOAF 80s".
        //
        // Only the SEPARATOR half is pinned here, and the name says so. The casing half cannot be
        // pinned on Windows: NTFS matches a path without regard to case by itself, so
        // FindDirectory's enumeration fallback - which exists for a case-sensitive file system -
        // is unreachable from a test on this platform, and deleting it would leave this test
        // green. Claiming otherwise in the name would be the test promising what it cannot show.
        WithTempInstall(root =>
        {
            PutBaseTdf(root);
            Put(root, @"Data\Add-On X\TerrData\TheaterDefinition\x.tdf", "name X\r\nsimdatadir Add-on X/Sim\r\n");
            string theaterFile = Put(root, @"Data\Add-On X\Sim\Acdata\F-16CM-50.txtpb", "theater");

            var install = BmsInstall.Open(root);
            var hit = install.ResolveAircraftData(Addon(install, "X"), "F-16CM-50.txtpb");

            Assert.NotNull(hit);
            Assert.Equal(theaterFile, hit!.FullPath, ignoreCase: true);
            Assert.False(hit.FromBase);
            Assert.Empty(install.DeclaredDirectoriesNotPresent);
        });
    }

    [Fact]
    public void EnumerationUnionsTheTheaterWithBaseAndTheTheaterWinsPerName()
    {
        // base Acdata has a.txtpb and b.txtpb; the theater's has only a.txtpb -> two entries,
        // a from the theater (FromBase false), b from base (true). Measured: Add-On UOAF 80s ships
        // 199 of base's 200 aircraft files, so a theater-only listing would lose one aircraft.
        WithTempInstall(root =>
        {
            PutBaseTdf(root);
            Put(root, @"Data\Add-On X\TerrData\TheaterDefinition\x.tdf", "name X\r\nsimdatadir Add-On X\\Sim\r\n");
            Put(root, @"Data\Add-On X\Sim\Acdata\a.txtpb", "theater a");
            Put(root, @"Data\Sim\Acdata\a.txtpb", "base a");
            Put(root, @"Data\Sim\Acdata\b.txtpb", "base b");

            var install = BmsInstall.Open(root);
            var listed = install.ListAircraftData(Addon(install, "X"));

            Assert.Equal(2, listed.Count);
            var a = listed.Single(p => Path.GetFileName(p.FullPath).Equals("a.txtpb", StringComparison.OrdinalIgnoreCase));
            var b = listed.Single(p => Path.GetFileName(p.FullPath).Equals("b.txtpb", StringComparison.OrdinalIgnoreCase));
            Assert.False(a.FromBase);
            Assert.Equal("theater a", File.ReadAllText(a.FullPath));
            Assert.True(b.FromBase);
            Assert.Equal("base b", File.ReadAllText(b.FullPath));
        });
    }

    /// <summary>An add-on that declares its own objects folder, holding only what a test puts there.</summary>
    private static void WithAddOnObjects(Action<string, BmsInstall, Theater> body) => SyntheticInstall.With(root =>
    {
        SyntheticInstall.PutBaseTdf(root);
        SyntheticInstall.Put(root, @"Data\Add-On X\TerrData\TheaterDefinition\x.tdf",
            "name X\r\nobjectdir Add-on x/TERRDATA/Objects\r\ncockpitdir Add-On Gone\\Art\r\n");
        SyntheticInstall.Dir(root, @"Data\Add-On X\TerrData\Objects");
        BmsInstall install = SyntheticInstall.Open(root);
        body(root, install, install.Theaters.Single(t => t.Name == "X"));
    });

    [Fact]
    public void ObjectFilesFallBackToBasePerFile() => WithAddOnObjects((root, install, x) =>
    {
        SyntheticInstall.Put(root, @"Data\Terrdata\objects\Falcon4_CT.xml", "base");
        SyntheticInstall.Put(root, @"Data\Terrdata\objects\BmsRack.dat", "base");
        string own = SyntheticInstall.Put(root, @"Data\Add-On X\TerrData\Objects\BmsRack.dat", "own");

        Assert.True(install.ResolveObjectFile(x, "Falcon4_CT.xml")!.FromBase);
        ResolvedPath rack = install.ResolveObjectFile(x, "bmsrack.dat")!;
        Assert.False(rack.FromBase);
        Assert.Equal(own, rack.FullPath, ignoreCase: true);
        Assert.Null(install.ResolveObjectFile(x, "Falcon4_VCD.xml"));
    });

    [Fact]
    public void ADirectoryOfARemovedTheaterIsListedAndHarmless() => WithAddOnObjects((_, install, _) =>
        Assert.Equal("cockpitdir", Assert.Single(install.DeclaredDirectoriesNotPresent, d => d.Theater == "X").Key));

    [Fact]
    public void BaseIsTheTheaterInTheEnginesOwnFolder() => WithAddOnObjects((_, install, _) =>
        Assert.Equal("Korea", install.BaseTheater.Name));
}
