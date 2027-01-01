using System.Globalization;
using System.Text;
using Falcam.Core.Files;
using Falcam.Core.Install;
using Xunit;

namespace Falcam.Core.Tests.Files;

public class AircraftViewsTests
{
    private static string Block(string x, string y, string z, string yaw, string pitch, string roll, string fov) =>
        $"    top_gun_camera {{\r\n      x: {x}\r\n      y: {y}\r\n      z: {z}\r\n      yaw: {yaw}\r\n" +
        $"      pitch: {pitch}\r\n      roll: {roll}\r\n      fov: {fov}\r\n    }} \r\n";

    private static byte[] With(int views) => Bytes(
        "# caf\u00e9\r\nauxaero {\r\n  gun {\r\n    x: 1\r\n    fov: 9\r\n  }\r\n  camera_views {\r\n" +
        string.Concat(new[]
        {
            Block("-4.72", "-15.63", "-4.4", "0", "45", "0", "60"),
            Block("19.38", "-8.16", "-3.77", "-5", "135", "0", "60"),
            Block("19", "0", "3.08", "-2", "-180", "0", "60"),
            Block("43", "0", "-9", "-16", "180", "0", "47"),
            Block("1", "2", "3", "4", "5", "6", "70"),
        }.Take(views)) +
        "  } \r\n  lights {\r\n    roll: 0\r\n  }\r\n}\r\n");

    private static readonly byte[] Sample = With(4);

    private static byte[] Bytes(string s) => Encoding.Latin1.GetBytes(s);
    private static string Text(byte[] b) => Encoding.Latin1.GetString(b);

    private static byte[] Replace(byte[] file, string from, string to)
    {
        string s = Text(file);
        int at = s.IndexOf(from, StringComparison.Ordinal);
        Assert.True(at >= 0);
        return Bytes(s[..at] + to + s[(at + from.Length)..]);
    }

    private static string[] ChangedLines(byte[] before, byte[] after)
    {
        string[] a = Text(before).Split("\r\n"), b = Text(after).Split("\r\n");
        Assert.Equal(a.Length, b.Length);
        return b.Where((line, i) => line != a[i]).ToArray();
    }

    [Fact]
    public void ReadsAllFourViews()
    {
        var views = AircraftViews.Parse(Sample).Views;
        Assert.Equal(new BmsView(-4.72, -15.63, -4.4, 0, 45, 0, 60), views[0]);
        Assert.Equal(new BmsView(43, 0, -9, -16, 180, 0, 47), views[3]);
    }

    [Fact]
    public void WritingTheSameViewsChangesNoByte()
    {
        var a = AircraftViews.Parse(Sample);
        Assert.Equal(Sample, a.WithViews(a.Views));
    }

    [Fact]
    public void ChangingOneValueChangesOnlyThatLine()
    {
        var a = AircraftViews.Parse(Sample);
        BmsView[] v = [.. a.Views];
        v[1] = v[1] with { Fov = 47.5 };
        Assert.Equal(["      fov: 47.5"], ChangedLines(Sample, a.WithViews(v)));
    }

    [Fact]
    public void WorksWithADecimalCommaCulture()
    {
        CultureInfo old = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
        try
        {
            var a = AircraftViews.Parse(Sample);
            Assert.Equal(-4.72, a.Views[0].X);
            BmsView[] v = [.. a.Views];
            v[0] = v[0] with { X = 1.25 };
            Assert.Equal(["      x: 1.25"], ChangedLines(Sample, a.WithViews(v)));
        }
        finally { CultureInfo.CurrentCulture = old; }
    }

    [Fact]
    public void BracesAndFieldsInACommentAreText()
    {
        byte[] f = Replace(Sample, "top_gun_camera {", "top_gun_camera {  # old } fov: 10 {");
        f = Replace(f, "      z: -4.4", "      z: -4.4  # was } -5");
        var a = AircraftViews.Parse(f);
        Assert.Equal(60, a.Views[0].Fov);
        Assert.Equal("old } fov: 10 {", a.Comments[0]);
        Assert.Null(a.Comments[1]);
        Assert.Equal(f, a.WithViews(a.Views));

        BmsView[] v = [.. a.Views];
        v[0] = v[0] with { Z = -6 };
        Assert.Equal(["      z: -6  # was } -5"], ChangedLines(f, a.WithViews(v)));
    }

    [Theory]
    [InlineData(3, "This file has 3 TopGun views; BMS needs 4.")]
    [InlineData(5, "This file has 5 TopGun views; BMS needs 4.")]
    public void AWrongNumberOfViewsIsRefused(int n, string reason) =>
        Assert.Equal(reason, Assert.Throws<ViewFormatException>(() => AircraftViews.Parse(With(n))).Message);

    [Theory]
    [InlineData("      roll: 0\r\n", "")]                    // a field missing
    [InlineData("      roll: 0\r\n", "      roll: 0\r\n      roll: 1\r\n")]  // a field twice
    [InlineData("roll: 0", "roll: none")]                    // not a number
    [InlineData("roll: 0", "tilt: 0")]                       // an unknown field
    [InlineData("      yaw: 0\r\n      pitch: 45", "      yaw: 0 pitch: 45")]
    public void AViewThatIsNotPlainlyLaidOutIsRefused(string from, string to) =>
        Assert.Throws<ViewFormatException>(() => AircraftViews.Parse(Replace(Sample, from, to)));

    [Fact]
    public void AFileCutShortIsRefused()
    {
        string s = Text(Sample);
        byte[] cut = Bytes(s[..s.LastIndexOf("fov: 47", StringComparison.Ordinal)] + "fov: 47\r\n");
        Assert.Throws<ViewFormatException>(() => AircraftViews.Parse(cut));
    }

    [Fact]
    public void ThreeViewsOrANumberThatIsNotFiniteCannotBeWritten()
    {
        var a = AircraftViews.Parse(Sample);
        Assert.Throws<ArgumentException>(() => a.WithViews(a.Views.Take(3).ToList()));
        Assert.Throws<ArgumentException>(() => a.WithViews([a.Views[0] with { X = double.NaN }, .. a.Views.Skip(1)]));
    }

    [Fact]
    public void ASlotCanBeCleared()
    {
        var a = AircraftViews.Parse(Sample);
        BmsView[] v = [.. a.Views];
        v[2] = BmsView.Unused;
        BmsView read = AircraftViews.Parse(a.WithViews(v)).Views[2];
        Assert.True(read.IsUnused);
        Assert.Equal(BmsView.Unused, read);
    }

    [Fact]
    public void NumbersAreWrittenPlainly()
    {
        var a = AircraftViews.Parse(Sample);
        BmsView[] v = [.. a.Views];
        v[0] = new BmsView(0.00001, -0.00001, 12345.678901, 0, 45, 0, 60);
        Assert.Equal(["      x: 0", "      y: 0", "      z: 12345.6789"], ChangedLines(Sample, a.WithViews(v)));
    }

    [Fact]
    public void AFileWithStrayCarriageReturnsIsRefusedOnOpening() =>
        Assert.Equal("This file has damaged line endings, so FalCam only shows it.", Assert.Throws<ViewFormatException>(
            () => AircraftViews.Parse(Replace(Sample, "x: -4.72\r\n", "x: -4.72\r\r\n"))).Message);

    [Theory]
    [InlineData(998.99999)]
    [InlineData(999.00001)]
    public void AnXBeside999StaysAUsedSlot(double x)
    {
        var a = AircraftViews.Parse(Sample);
        BmsView[] v = [.. a.Views];
        v[0] = v[0] with { X = x };
        BmsView read = AircraftViews.Parse(a.WithViews(v)).Views[0];
        Assert.False(read.IsUnused);
        Assert.Equal(x, read.X, 3);
    }

    [BmsFact]
    public void EveryInstalledAircraftFileRoundTrips()
    {
        BmsInstall install = BmsInstall.Open(BmsFactAttribute.Root!);
        var files = install.Theaters.SelectMany(install.ListAircraftData).Select(p => p.FullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Assert.NotEmpty(files);
        Assert.All(files, f =>
        {
            byte[] bytes = File.ReadAllBytes(f);
            var a = AircraftViews.Parse(bytes);
            Assert.Equal(bytes, a.WithViews(a.Views));
        });
    }
}
