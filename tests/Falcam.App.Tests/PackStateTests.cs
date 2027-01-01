using System.Buffers.Binary;
using Falcam.Core.Files;
using Falcam.Core.Library;
using Xunit;

namespace Falcam.App.Tests;

public class PackStateTests
{
    private static readonly BmsView Fin = new(-20, 0, -12, -10, 0, 0, 70);

    private static Task With(Func<Hangar, AppState, Task> body) => Hangar.With(async h =>
    {
        await h.State.StartAsync([h.Root]);
        await h.State.ChooseAircraftAsync(h.Entry("F-16CM-50"));
        await body(h, h.State);
    });

    private static byte[] Png()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, .. "IHDR"u8, .. new byte[13]];
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(16), 320);
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(20), 180);
        return png;
    }

    /// <summary>A pack of three views, two of them in a category, one with a picture.</summary>
    private static string Pack(Hangar h, AppState s)
    {
        s.SaveView("Tail", "Close", Fin, null, out SavedView? tail);
        s.SaveView("Nose", "Close", Fin with { X = 30 }, null, out _);
        s.SaveView("Side", "", Fin with { Y = 40 }, null, out _);
        Directory.CreateDirectory(Path.GetDirectoryName(s.Library.ThumbnailPath(tail!.Id))!);
        File.WriteAllBytes(s.Library.ThumbnailPath(tail.Id), Png());
        string file = Path.Combine(h.Root, "my.falcam");
        Assert.Equal("3 views are in my.falcam.", s.Export(file, s.Session.Library.Views));
        return file;
    }

    [Fact]
    public Task ImportedViewsAreNewOnes() => With(async (h, s) =>
    {
        string file = Pack(h, s);
        List<Guid> old = s.Session.Library.Views.Select(v => v.Id).ToList();
        foreach (SavedView v in s.Session.Library.Views) s.Session.RemoveFromLibrary(v);
        await s.ImportAsync([file]);
        Assert.Equal(("3 views added.", true), (s.Status, s.StatusHasUndo));
        Assert.Equal(["Nose", "Tail", "Side"], s.Session.Library.Views.Select(v => v.Name));
        Assert.Empty(old.Intersect(s.Session.Library.Views.Select(v => v.Id)));
        SavedView tail = s.Session.Library.Views.Single(v => v.Name == "Tail");
        Assert.Equal(("Close", "F-16CM-50", s.Setup), (tail.Category, tail.Aircraft, tail.Setup));
        Assert.Equal(Png(), File.ReadAllBytes(s.Library.ThumbnailPath(tail.Id)));
    });

    [Fact]
    public Task NothingIsReplacedAndNothingComesTwice() => With(async (h, s) =>
    {
        string file = Pack(h, s);
        SavedView nose = s.Session.Library.Views.Single(v => v.Name == "Nose");
        s.Session.ChangeInLibrary(nose.Id, v => v with { View = Fin with { X = 31 } });
        await s.ImportAsync([file]);
        Assert.Equal("1 view added. 2 were here already.", s.Status);
        Assert.Equal([30, 31], s.Session.Library.Views.Where(v => v.Name.StartsWith("Nose", StringComparison.Ordinal)).Select(v => v.View.X).Order());
        Assert.Contains(s.Session.Library.Views, v => v.Name == "Nose 2");
        await s.ImportAsync([file]);
        Assert.Equal("All 3 views were here already.", s.Status);
    });

    [Fact]
    public Task OneUndoTakesTheWholeImportBack() => With(async (h, s) =>
    {
        string file = Pack(h, s);
        foreach (SavedView v in s.Session.Library.Views) s.Session.RemoveFromLibrary(v);
        await s.ImportAsync([file]);
        s.Undo();
        Assert.Empty(s.Session.Library.Views);
        AppState again = h.NewState();
        await again.StartAsync([h.Root]);
        Assert.Empty(again.Session.Library.Views);
    });

    [Fact]
    public Task ARefusedPackChangesNothing() => With(async (h, s) =>
    {
        string good = Pack(h, s), bad = Path.Combine(h.Root, "bad.falcam");
        File.WriteAllText(bad, "no");
        bool could = s.Session.CanUndo;
        await s.ImportAsync([bad]);
        Assert.Equal(("bad.falcam is not a FalCam pack.", false), (s.Status, s.StatusHasUndo));
        Assert.Equal((3, could), (s.Session.Library.Views.Count, s.Session.CanUndo));
        foreach (SavedView v in s.Session.Library.Views) s.Session.RemoveFromLibrary(v);
        await s.ImportAsync([bad, good]);
        Assert.Equal("3 views added. bad.falcam is not a FalCam pack.", s.Status);
    });

    [Fact]
    public Task AnExportThatFailsSaysWhy() => With((h, s) =>
    {
        s.SaveView("Tail", "", Fin, null, out _);
        Assert.StartsWith("The pack could not be written:", s.Export(Path.Combine(h.Root, "none", "my.falcam"), s.Session.Library.Views));
        Assert.Equal("1 view is in one.falcam.", s.Export(Path.Combine(h.Root, "one.falcam"), s.Session.Library.Views));
        return Task.CompletedTask;
    });
}
