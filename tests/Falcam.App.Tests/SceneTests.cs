using System.IO;
using Falcam.App.Scene;
using Falcam.Core.Camera;
using Xunit;

namespace Falcam.App.Tests;

public class SceneTests
{
    private const int W = 0x11, Shift = 0x2A, RightShift = 0x36, Ctrl = 0x1D, N = 0x31;
    private static readonly CameraPose Start = new(19.38, -8.16, 3.77, 135, -5, 25, 80);

    [Fact]
    public void KeysAreHeldUntilReleased()
    {
        var keys = new KeyState();
        Assert.True(keys.Press(W));
        Assert.True(keys.Press(Shift));
        Assert.False(keys.Press(N));
        Assert.Equal(FlyKeys.Forward | FlyKeys.Up, keys.Held);
        keys.Release(W);
        Assert.Equal(FlyKeys.Up, keys.Held);
        keys.Press(Ctrl);
        Assert.Equal(FlyKeys.Up | FlyKeys.Down, keys.Held);
    }

    [Fact]
    public void EitherShiftHoldsUp()
    {
        var keys = new KeyState();
        keys.Press(Shift); keys.Press(RightShift); keys.Release(Shift);
        Assert.Equal(FlyKeys.Up, keys.Held);
        keys.Release(RightShift);
        Assert.Equal(FlyKeys.None, keys.Held);
    }

    [Fact]
    public void LosingFocusReleasesEveryKey()
    {
        var keys = new KeyState();
        keys.Press(W); keys.Press(Shift);
        keys.Clear();
        Assert.Equal(FlyKeys.None, keys.Held);
    }

    [Fact]
    public void TheMouseAimsUntilPaused()
    {
        var edit = new CameraEdit(Start);
        Assert.False(edit.IsPaused);
        edit.Aim(100, 0, 1, false);
        CameraPose aimed = edit.Pose;
        Assert.NotEqual(Start, aimed);
        edit.Pause();
        edit.Aim(100, 0, 1, false);
        Assert.Equal(aimed, edit.Pose);
        edit.Resume();
        edit.Aim(100, 0, 1, false);
        Assert.NotEqual(aimed, edit.Pose);
    }

    [Fact]
    public void PausingKeepsTheEdit()
    {
        var edit = new CameraEdit(Start);
        edit.Aim(100, 50, 1, false);
        CameraPose aimed = edit.Pose;
        edit.Pause();
        Assert.Equal(aimed, edit.End(keep: true));
    }

    [Fact]
    public void EscGivesBackTheExactStartingView()
    {
        var edit = new CameraEdit(Start);
        edit.Aim(123, -45, 1, false);
        Assert.Equal(Start, edit.End(keep: false));
    }

    private sealed class Windows : IShiftPrompts
    {
        public (uint Sticky, uint Filter) Flags { get; set; } = (0x1FE, 0x7E);
    }

    private static void InFolder(Action<string> body)
    {
        string dir = Directory.CreateTempSubdirectory("FalcamTests").FullName;
        try { body(Path.Combine(dir, "shift.txt")); }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void OnlyTheShortcutsAreSwitchedOffAndThenPutBack() => InFolder(file =>
    {
        var windows = new Windows();
        var guard = new ShiftPromptGuard(windows, file);
        guard.Begin();
        guard.Begin();
        Assert.Equal((0x1FAu, 0x7Au), windows.Flags);
        Assert.True(File.Exists(file));
        guard.End();
        Assert.Equal((0x1FEu, 0x7Eu), windows.Flags);
        Assert.False(File.Exists(file));
        guard.End();
        Assert.Equal((0x1FEu, 0x7Eu), windows.Flags);
    });

    [Fact]
    public void ValuesLeftByACrashArePutBackAtStart() => InFolder(file =>
    {
        var windows = new Windows();
        new ShiftPromptGuard(windows, file).Begin();
        new ShiftPromptGuard(windows, file).RepairAfterCrash();
        Assert.Equal((0x1FEu, 0x7Eu), windows.Flags);
        Assert.False(File.Exists(file));
    });

    [Fact]
    public void ADamagedNoteChangesNothing() => InFolder(file =>
    {
        File.WriteAllText(file, "??");
        var windows = new Windows();
        new ShiftPromptGuard(windows, file).RepairAfterCrash();
        Assert.Equal((0x1FEu, 0x7Eu), windows.Flags);
        Assert.False(File.Exists(file));
    });

    [Fact]
    public void WithoutANoteNothingIsSwitchedOff() => InFolder(file =>
    {
        var windows = new Windows();
        Directory.CreateDirectory(file);
        new ShiftPromptGuard(windows, file).Begin();
        Assert.Equal((0x1FEu, 0x7Eu), windows.Flags);
    });
}
