using Xunit;

namespace Falcam.App.Tests;

public class StartTests
{
    [Fact]
    public void AnotherDataFolderCanBeNamed()
    {
        string usual = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FalCam");
        Assert.Equal(usual, App.FolderFrom([]));
        Assert.Throws<ArgumentException>(() => App.FolderFrom(["--data"]));
        Assert.Equal(Path.GetFullPath(@"C:\Try out"), App.FolderFrom(["--data", @"C:\Try out"]));
    }

    [Fact]
    public void TwoDataFoldersAreTwoFalcams()
    {
        Assert.Equal(App.InstanceName(@"C:\One"), App.InstanceName(@"c:\one\"));
        Assert.NotEqual(App.InstanceName(@"C:\One"), App.InstanceName(@"C:\Two"));
        Assert.DoesNotContain('\\', App.InstanceName(@"C:\One"));
    }

    [Fact]
    public void AMissingGraphicsCardIsNamed()
    {
        string said = App.WhyNot3D(new InvalidOperationException("outer", new InvalidOperationException("HRESULT: [0x887A0004]")));
        Assert.StartsWith("FalCam needs a graphics card with Direct3D 11.", said);
        Assert.Contains("0x887A0004", said);
        Assert.StartsWith("The 3D view could not start under Wine.\n\nHRESULT", App.WhyNot3D(new InvalidOperationException("HRESULT: [0x80004001]"), wine: true));
        Assert.Equal("FalCam could not start.\n\nNo such font.", App.WhyNot3D(new InvalidOperationException("No such font.")));
    }

    [Fact]
    public void TheNoticesAreInTheProgram()
    {
        string notices = App.Notices();
        Assert.All(["GPL-3.0", "HelixToolkit", "SharpDX", "BENCHMARKSIMS.COM", "Roslyn", "GNU GENERAL PUBLIC LICENSE", "END OF TERMS AND CONDITIONS"], n => Assert.Contains(n, notices));
        Assert.DoesNotContain("**", notices);
        Assert.DoesNotContain("#", notices);
        Assert.Matches(@"^\d+\.\d+\.\d+$", App.Version);
    }
}
