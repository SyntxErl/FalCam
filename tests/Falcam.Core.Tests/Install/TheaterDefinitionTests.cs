using System.Text;
using Falcam.Core.Install;
using Xunit;

namespace Falcam.Core.Tests.Install;

public class TheaterDefinitionTests
{
    // A .tdf is a flat "key value" text file; the value is the rest of the line. The fixtures here
    // are written in code and carry no BMS data, only the shapes the real files use.
    private const string TdfPath = @"C:\BMS\Data\TerrData\TheaterDefinition\synthetic.tdf";

    private static TheaterDefinition Parse(string text, string path = TdfPath) =>
        TheaterDefinition.Parse(path, Encoding.Latin1.GetBytes(text));

    [Fact]
    public void ParsesKeyValueLinesAndIgnoresCommentsAndBlanks()
    {
        // "# comment" and blank lines skipped; "name UOAF 80s" -> Name "UOAF 80s"
        var def = Parse("# the theater definition\r\n\r\nname UOAF 80s\r\n\tartdir Add-on UOAF 80s\r\n\r\n");

        Assert.Equal("UOAF 80s", def.Name);
        Assert.Equal(new[] { "artdir", "name" }, def.AllKeys.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal("Add-on UOAF 80s", def.Dir("artdir"));
    }

    [Fact]
    public void ADirectoryValueMayContainSpaces()
    {
        // "simdatadir Add-on UOAF 80s\Sim" -> Dir("simdatadir") is the whole rest of the line
        var def = Parse(@"simdatadir Add-on UOAF 80s\Sim");

        Assert.Equal(@"Add-on UOAF 80s\Sim", def.Dir("simdatadir"));
    }

    [Fact]
    public void UnknownKeysArePreservedNotRejected()
    {
        // "magneticdeclination 0" and "tileset POLAK" survive in AllKeys.
        // The key schema inside the executable covers 21 keys and does not include "name",
        // "campaigndir", "terraindir" or "tileset", which real .tdf files nonetheless carry, so
        // the parser keeps every key as a string and never rejects or drops one.
        var def = Parse("name Polska\r\nmagneticdeclination 0\r\ntileset POLAK\r\nnosuchkeyatall whatever\r\n");

        Assert.Equal("0", def.AllKeys["magneticdeclination"]);
        Assert.Equal("POLAK", def.AllKeys["tileset"]);
        Assert.Equal("whatever", def.AllKeys["nosuchkeyatall"]);
        Assert.Equal(4, def.AllKeys.Count);
    }

    [Fact]
    public void AnAbsentKeyReturnsNull()
    {
        // Dir("cockpitdir") is null when the file has no cockpitdir line
        var def = Parse("name Korea\r\nartdir Art\r\n");

        Assert.Null(def.Dir("cockpitdir"));
        Assert.False(def.AllKeys.ContainsKey("cockpitdir"));
    }

    [Fact]
    public void KeyLookupIsCaseInsensitive()
    {
        // The .tdf files disagree about casing for both keys and values ("Theaterdefinition" against
        // "TheaterDefinition", "Add-on" against "Add-On"), so every key lookup is case-insensitive.
        var def = Parse("NAME Korea TvT\r\nSimDataDir Sim\r\n");

        Assert.Equal("Korea TvT", def.Name);
        Assert.Equal("Sim", def.Dir("simdatadir"));
        Assert.Equal("Sim", def.Dir("SIMDATADIR"));
        Assert.True(def.AllKeys.ContainsKey("simdatadir"));
    }
}
