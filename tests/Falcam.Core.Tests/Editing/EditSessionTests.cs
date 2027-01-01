using System.Text;
using Falcam.Core.Camera;
using Falcam.Core.Data;
using Falcam.Core.Editing;
using Falcam.Core.Files;
using Falcam.Core.Install;
using Falcam.Core.Library;
using Xunit;

namespace Falcam.Core.Tests.Editing;

/// <summary>A folder with aircraft files, and the session that edits them.</summary>
internal sealed class Bench
{
    internal static readonly BmsView Fin = new(-20, 0, -12, -10, 0, 0, 70);

    internal Bench(string root)
    {
        Root = root;
        Acdata = SyntheticInstall.Dir(root, @"Data\Sim\Acdata");
        Restart();
    }

    internal string Root { get; }
    internal string Acdata { get; }
    internal bool Running { get; set; }
    internal ViewLibrary Library { get; private set; } = new();
    internal AppliedStore Applied { get; private set; } = null!;
    internal BackupStore Backups { get; private set; } = null!;
    internal EditSession Session { get; private set; } = null!;

    /// <summary>As if FalCam had been closed and opened, with an empty library.</summary>
    internal void Restart()
    {
        string user = Path.Combine(Root, "user");
        Library = new ViewLibrary();
        Applied = new AppliedStore(user);
        Backups = new BackupStore(user, () => Running);
        Session = new EditSession(Library, Applied, Backups);
    }

    internal static byte[] File1(string fov = "60", string mass = "1") => Encoding.Latin1.GetBytes(
        $"airframe {{\r\n  mass: {mass}\r\n}}\r\n  camera_views {{\r\n" + string.Concat(Enumerable.Range(0, 4).Select(i =>
            $"    top_gun_camera {{{(i == 0 ? "  #Left wing" : "")}\r\n      x: {(i == 3 ? "999" : i)}\r\n      y: 0\r\n      z: 0\r\n      yaw: 0\r\n      pitch: 0\r\n      roll: 0\r\n      fov: {(i == 0 ? fov : i == 3 ? "0" : "60")}\r\n    }} \r\n")) + "  } \r\n");

    internal string PathOf(string name) => Path.Combine(Acdata, name + ".txtpb");

    internal AircraftEntry Entry(string name, byte[]? file = null)
    {
        if (!File.Exists(PathOf(name))) File.WriteAllBytes(PathOf(name), file ?? File1());
        return new AircraftEntry(name, new ResolvedPath(PathOf(name), Acdata, true), [new AircraftModel(name, 1, 1)], null);
    }

    internal OpenAircraft Open(string name, byte[]? file = null) => Session.Open(Entry(name, file));

    internal static void With(Action<Bench> body) => SyntheticInstall.With(root => body(new Bench(root)));
}

public class EditSessionTests
{
    private static readonly BmsView Fin = Bench.Fin;

    [Fact]
    public void AnAircraftOpensWithNamedSlots() => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("Jet");
        Assert.Null(jet.Problem);
        Assert.Equal(["Left wing", "Slot 2", "Slot 3", "Empty"], jet.Slots.Select(s => s.Name));
        Assert.Equal([0, 1, 2, 3], jet.Slots.Select(s => s.Index));
        Assert.False(jet.IsChanged);
    });

    [Fact]
    public void SettingASlotSaysSo() => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("Jet");
        Assert.Equal("Slot 4 of Jet is now \"Fin top\".", b.Session.SetSlot(jet, 3, Fin, "Fin top"));
        Assert.Equal((Fin, "Fin top", true), (jet.Slots[3].View, jet.Slots[3].Name, jet.Slots[3].IsChanged));
        Assert.Equal([jet], b.Session.ChangedAircraft);
        Assert.Equal("Slot 1 of Jet is now empty.", b.Session.ClearSlot(jet, 0));
        Assert.True(jet.Slots[0].View.IsUnused);
    });

    [Fact]
    public void UndoRestoresTheExactNumbersAndTheName() => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("Jet");
        SlotState before = jet.Slots[0];
        b.Session.SetSlot(jet, 0, Fin, "Fin top");
        Assert.True(b.Session.CanUndo);
        Assert.Equal("Undone: Slot 1 of Jet is now \"Fin top\".", b.Session.Undo());
        Assert.Equal(before, jet.Slots[0]);
        Assert.Equal((false, true), (b.Session.CanUndo, b.Session.CanRedo));
        Assert.Equal("Slot 1 of Jet is now \"Fin top\".", b.Session.Redo());
        Assert.Equal("Fin top", jet.Slots[0].Name);
        Assert.Null(b.Session.Redo());
    });

    [Fact]
    public void ANewChangeAfterUndoDropsRedo() => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("Jet");
        b.Session.SetSlot(jet, 0, Fin, "A");
        b.Session.Undo();
        b.Session.SetSlot(jet, 1, Fin, "B");
        Assert.False(b.Session.CanRedo);
    });

    [Fact]
    public void PuttingTheOldValueBackLeavesNothingToApply() => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("Jet");
        BmsView old = jet.Slots[0].View;
        b.Session.SetSlot(jet, 0, Fin, null);
        b.Session.SetSlot(jet, 0, old, null);
        Assert.False(jet.IsChanged);
        Assert.Empty(b.Session.ChangedAircraft);
        Assert.Equal("Left wing", jet.Slots[0].Name);
    });

    [Fact]
    public void SettingWhatIsThereAlreadyIsNotAStep() => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("Jet");
        Assert.Equal("Slot 1 of Jet already holds this view.", b.Session.SetSlot(jet, 0, jet.Slots[0].View, null));
        Assert.False(b.Session.CanUndo);
    });

    [Fact]
    public void CopyingToTenAircraftIsOneUndo() => Bench.With(b =>
    {
        OpenAircraft from = b.Open("Jet");
        b.Session.SetSlot(from, 3, Fin, "Fin top");
        List<OpenAircraft> to = Enumerable.Range(0, 10).Select(i => b.Open($"Jet {i}", Bench.File1("50"))).ToList();
        Assert.Equal("The four views of Jet are now on 10 aircraft.", b.Session.CopyAll(from, to));
        Assert.All(to, t => Assert.Equal(from.Slots.Select(s => (s.View, s.Name)), t.Slots.Select(s => (s.View, s.Name))));
        b.Session.Undo();
        Assert.All(to, t => Assert.False(t.IsChanged));
        Assert.True(from.IsChanged);
    });

    [Fact]
    public void ChangesSurviveOpeningAnotherAircraft() => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("Jet");
        b.Session.SetSlot(jet, 0, Fin, "Fin top");
        b.Open("Other");
        Assert.Same(jet, b.Open("Jet"));
        Assert.Equal("Fin top", jet.Slots[0].Name);
    });

    [Fact]
    public void ALibraryViewNamesTheSlotsThatHoldIt() => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("Jet");
        Assert.Equal("Slot 1 of Jet is changed.", b.Session.SetSlot(jet, 0, Fin, null));
        Assert.Equal("Slot 1", jet.Slots[0].Name);
        b.Session.AddToLibrary("Fin top", "Tail", Fin, "Jet", out SavedView v);
        Assert.Equal("Fin top", jet.Slots[0].Name);
        Assert.Equal("\"Fin top\" is now \"Tail fin\".", b.Session.ChangeInLibrary(v.Id, now => now with { Name = "Tail fin" }));
        Assert.Equal("Tail fin", jet.Slots[0].Name);
        b.Session.Undo();
        Assert.Equal("Fin top", jet.Slots[0].Name);
    });

    [Fact]
    public void ARemovedLibraryViewComesBackWithItsCategory() => Bench.With(b =>
    {
        Assert.Equal("\"Fin top\" is in the library.", b.Session.AddToLibrary("Fin top", "Tail", Fin, "Jet", out SavedView v));
        Assert.Equal("\"Fin top\" is deleted.", b.Session.RemoveFromLibrary(v));
        Assert.Empty(b.Library.Views);
        b.Session.Undo();
        Assert.Equal(v, b.Library.Views.Single());
    });

    [Fact]
    public void SavingWithASlotIsOneStep() => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("Jet");
        Assert.Equal("\"Fin top\" is in the library and in slot 4 of Jet.",
            b.Session.AddToLibrary("Fin top", "", Fin, "Jet", out _, jet, 3));
        Assert.Equal("Fin top", jet.Slots[3].Name);
        b.Session.Undo();
        Assert.Empty(b.Library.Views);
        Assert.False(jet.IsChanged);
        Assert.False(b.Session.CanUndo);
        b.Session.Redo();
        Assert.Single(b.Library.Views);
        Assert.True(jet.IsChanged);
    });

    [Fact]
    public void ADiscardedEditCanBeReopened() => Bench.With(b =>
    {
        BmsView? reopened = null;
        Assert.Equal("The changes to slot 1 are discarded.", b.Session.NoteDiscardedEdit("slot 1", Fin, v => reopened = v));
        b.Session.Undo();
        Assert.Equal(Fin, reopened);
        Assert.False(b.Session.CanRedo);
    });

    [Theory]
    [InlineData("nothing", "This file has no camera_views section.")]
    [InlineData(null, "could not be read")]
    public void AnUnreadableFileOpensWithAProblem(string? text, string problem) => Bench.With(b =>
    {
        AircraftEntry e = b.Entry("Bad");
        if (text is null) File.Delete(e.File.FullPath); else File.WriteAllText(e.File.FullPath, text);
        OpenAircraft bad = b.Session.Open(e);
        Assert.Contains(problem, bad.Problem);
        Assert.Empty(bad.Slots);
        Assert.False(bad.IsChanged);
    });

    [Fact]
    public void AnUnreadableAircraftTakesNoViews() => Bench.With(b =>
    {
        OpenAircraft bad = b.Open("Bad", Encoding.Latin1.GetBytes("nothing"));
        Assert.Equal("This file has no camera_views section.", b.Session.SetSlot(bad, 0, Fin, null));
        Assert.Equal("\"Fin top\" is in the library.", b.Session.AddToLibrary("Fin top", "", Fin, "Bad", out _, bad, 0));
        Assert.Single(b.Library.Views);
    });

    [Fact]
    public void ACommentNamesASlotOnlyWhileItsNumbersAreTheOriginal() => Bench.With(b =>
    {
        AircraftEntry e = b.Entry("Jet");
        b.Backups.Save(e.File);
        byte[] now = File.ReadAllBytes(e.File.FullPath);
        BmsView[] views = [.. AircraftViews.Parse(now).Views];
        views[0] = Fin;
        File.WriteAllBytes(e.File.FullPath, AircraftViews.Parse(now).WithViews(views));
        Assert.Equal("Slot 1", b.Session.Open(e).Slots[0].Name);
    });

    [Fact]
    public void CategoriesCanBeUndone() => Bench.With(b =>
    {
        b.Session.AddToLibrary("Fin top", "Tail", Fin, "Jet", out _);
        Assert.Equal("Category \"Tail\" is now \"Fin\".", b.Session.RenameCategory("Tail", "Fin"));
        Assert.Equal("Category \"Fin\" is deleted. Its views have no category now.", b.Session.RemoveCategory("Fin"));
        Assert.Equal("", b.Library.Views.Single().Category);
        b.Session.Undo();
        b.Session.Undo();
        Assert.Equal("Tail", b.Library.Views.Single().Category);
        b.Session.Undo();
        Assert.Equal([""], b.Library.Categories);
    });

    [Fact]
    public void CopyingSkipsAircraftThatCannotBeEdited() => Bench.With(b =>
    {
        OpenAircraft from = b.Open("Jet"), good = b.Open("Good", Bench.File1("50"));
        OpenAircraft bad = b.Open("Bad", Encoding.Latin1.GetBytes("nothing"));
        Assert.Equal("The four views of Jet are now on Good.", b.Session.CopyAll(from, [from, bad, good]));
        Assert.Empty(bad.Slots);
    });

    [Fact]
    public void EveryChangeIsAnnouncedOnce() => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("Jet");
        int n = 0;
        b.Session.Changed += () => n++;
        b.Session.SetSlot(jet, 0, Fin, "A"); Assert.Equal(1, n);
        b.Session.AddToLibrary("Fin top", "", Fin, "Jet", out _, jet, 3); Assert.Equal(2, n);
        b.Session.Undo(); Assert.Equal(3, n);
    });

    [Fact]
    public void MirroringTwiceGivesTheSameView()
    {
        var p = new CameraPose(-4.72, -15.63, 4.4, 45, -5, 10, 60);
        Assert.Equal(new CameraPose(-4.72, 15.63, 4.4, -45, -5, -10, 60), CameraMath.Mirror(p));
        Assert.Equal(p, CameraMath.Mirror(CameraMath.Mirror(p)));
    }
}
