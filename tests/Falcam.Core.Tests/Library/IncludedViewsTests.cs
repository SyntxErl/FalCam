using Falcam.Core.Camera;
using Falcam.Core.Files;
using Falcam.Core.Library;
using Xunit;

namespace Falcam.Core.Tests.Library;

public class IncludedViewsTests
{
    [Fact]
    public void AListIsReadWithItsNames()
    {
        var views = IncludedViews.Parse("#Nose, Left\r\n\ttop_gun_camera {\r\n x: 16\r\n y: -3\r\n z: -4.5\r\n yaw: -20\r\n pitch: 20\r\n roll: 0\t\r\n fov: 70\r\n }\t\r\n# Two\ntop_gun_camera {\nx: 1\ny: 2\nz: 3\nyaw: 4\npitch: 5\nroll: 6\nfov: 7\n}");
        Assert.Equal([("Nose, Left", new BmsView(16, -3, -4.5, -20, 20, 0, 70)), ("Two", new BmsView(1, 2, 3, 4, 5, 6, 7))], views);
    }

    [Theory]
    [InlineData("# One\ntop_gun_camera {\nx: 1\n}")]
    [InlineData("top_gun_camera {\nx: 1\ny: 2\nz: 3\nyaw: 4\npitch: 5\nroll: 6\nfov: 7\n}")]
    public void AListWithAGapIsRefused(string text) => Assert.Throws<FormatException>(() => IncludedViews.Parse(text));

    [Fact]
    public void SyntaxViewsAreInTheProgram()
    {
        IReadOnlyList<SavedView> all = IncludedViews.All;
        Assert.Equal(55, all.Count);
        Assert.All(all, v => Assert.Equal(("", "F-16CM-50"), (v.Category, v.Aircraft)));
        Assert.Equal(55, all.Select(v => v.Id).Distinct().Count());
        Assert.Equal(55, all.Select(v => v.Name).Distinct().Count());
        Assert.Equal(new BmsView(9.7, -5.5, -2.5, -8, 30, 0, 70), all.Single(v => v.Name == "Gunport, Forward").View);
        Assert.Equal(("Nozzle, Right", new BmsView(-31.3, 13, 4, 10, -20, 0, 60)), (all[^1].Name, all[^1].View));
        Assert.All(all, v => Assert.InRange(v.View.Fov, CameraMath.MinFov, CameraMath.MaxFov));
        // A saved choice or picture must still find its view after an update.
        Assert.Equal(all.Select(v => v.Id), IncludedViews.All.Select(v => v.Id));
    }
}
