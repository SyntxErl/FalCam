using Falcam.App.Dialogs;
using Falcam.Core.Editing;
using Falcam.Core.Files;
using Xunit;

namespace Falcam.App.Tests;

public class ApplyTextTests
{
    private static string Text(BmsView before, BmsView after) => ApplyWindow.Differences(new SlotState(0, after, before, "Fin top"));

    [Fact]
    public void NumbersAreShownToTwoDecimals()
    {
        BmsView before = new(1, 2, 3, 0, 0, 0, 60);
        Assert.Equal("FOV 60 \u2192 42.12", Text(before, before with { Fov = 42.1234 }));
        // A change too small for that is still told, and not as from 60 to 60.
        Assert.Equal("FOV 60 \u2192 60.0012", Text(before, before with { Fov = 60.0012 }));
    }
}
