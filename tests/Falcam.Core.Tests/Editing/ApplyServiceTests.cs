using Falcam.Core.Data;
using Falcam.Core.Editing;
using Falcam.Core.Files;
using Falcam.Core.Install;
using Xunit;

namespace Falcam.Core.Tests.Editing;

public class ApplyServiceTests
{
    private static readonly BmsView Fin = Bench.Fin;

    private static ApplyService Service(Bench b, bool baseTheater = true) =>
        new(b.Session, new SafeWriter(b.Backups, () => b.Running), b.Applied, baseTheater);

    private static BmsView OnDisk(Bench b, string name, int slot) =>
        AircraftViews.Parse(File.ReadAllBytes(b.PathOf(name))).Views[slot];

    [Fact]
    public void OnlyChangedAircraftAreWritten() => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("Jet");
        b.Open("Other");
        b.Session.SetSlot(jet, 3, Fin, "Fin top");
        ApplyItem item = Assert.Single(Service(b).Plan());
        Assert.Equal([3], item.Changed.Select(s => s.Index));
        ApplyResult r = Assert.Single(Service(b).Apply([item]));
        Assert.True(r.Written, r.Problem);
        Assert.Equal(Fin, OnDisk(b, "Jet", 3));
        Assert.Equal(Bench.File1(), File.ReadAllBytes(r.Backup!.CopyPath));
        Assert.Single(b.Backups.List());
    });

    [Fact]
    public void AfterApplyNothingIsLeftToApply() => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("Jet");
        b.Session.SetSlot(jet, 3, Fin, "Fin top");
        int announced = 0;
        b.Session.Changed += () => announced++;
        Service(b).Apply(Service(b).Plan());
        Assert.False(jet.IsChanged);
        Assert.Equal("Fin top", jet.Slots[3].Name);
        Assert.Equal(File.ReadAllBytes(b.PathOf("Jet")), jet.Opened);
        Assert.True(announced > 0);
    });

    [Fact]
    public void UndoAfterApplyIsANewChange() => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("Jet");
        b.Session.SetSlot(jet, 0, Fin, "Fin top");
        Service(b).Apply(Service(b).Plan());
        b.Session.Undo();
        Assert.True(jet.IsChanged);
        Assert.True(Assert.Single(Service(b).Apply(Service(b).Plan())).Written);
        Assert.Equal(Bench.File1(), File.ReadAllBytes(b.PathOf("Jet")));
    });

    [Fact]
    public void OneFailureDoesNotStopTheOthers() => Bench.With(b =>
    {
        foreach (string n in new[] { "A", "B", "C" }) b.Session.SetSlot(b.Open(n), 0, Fin, null);
        File.SetAttributes(b.PathOf("B"), FileAttributes.ReadOnly);
        try
        {
            var results = Service(b).Apply(Service(b).Plan());
            Assert.Equal([true, false, true], results.Select(r => r.Written));
            Assert.Contains("could not be written", results[1].Problem);
            Assert.False(results[1].FileChanged);
            Assert.Equal(["B"], b.Session.ChangedAircraft.Select(a => a.Entry.Name));
        }
        finally { File.SetAttributes(b.PathOf("B"), FileAttributes.Normal); }
    });

    [Fact]
    public void NothingIsWrittenOrLostWhileBmsRuns() => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("Jet");
        b.Session.SetSlot(jet, 0, Fin, null);
        b.Running = true;
        ApplyResult r = Assert.Single(Service(b).Apply(Service(b).Plan()));
        Assert.False(r.Written);
        Assert.Contains("Falcon BMS is running", r.Problem);
        Assert.True(jet.IsChanged);
        Assert.Equal(Bench.File1(), File.ReadAllBytes(b.PathOf("Jet")));
    });

    [Fact]
    public void AFileChangedOnDiskKeepsBothChanges() => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("Jet");
        b.Session.SetSlot(jet, 0, jet.Slots[0].View with { Fov = 47 }, "Closer");
        File.WriteAllBytes(b.PathOf("Jet"), Bench.File1(mass: "2"));
        ApplyResult r = Assert.Single(Service(b).Apply(Service(b).Plan()));
        Assert.Equal((false, true), (r.Written, r.FileChanged));

        Assert.Equal("Jet is loaded again. Your changes are kept.", b.Session.ReloadAndKeepChanges(jet));
        Assert.Equal("Closer", jet.Slots[0].Name);
        Assert.True(Assert.Single(Service(b).Apply(Service(b).Plan())).Written);
        Assert.Equal(Bench.File1("47", "2"), File.ReadAllBytes(b.PathOf("Jet")));
    });

    [Fact]
    public void ReloadingTakesSlotsTheUserDidNotTouchFromTheFile() => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("Jet");
        b.Session.SetSlot(jet, 3, Fin, null);
        File.WriteAllBytes(b.PathOf("Jet"), Bench.File1("33"));
        b.Session.ReloadAndKeepChanges(jet);
        Assert.Equal((33, false), (jet.Slots[0].View.Fov, jet.Slots[0].IsChanged));
        Assert.Equal((Fin, true), (jet.Slots[3].View, jet.Slots[3].IsChanged));
    });

    [Fact]
    public void NamesThatCouldNotBeReadAtFirstAreNotOverwritten() => Bench.With(b =>
    {
        b.Applied.Record(b.PathOf("One"), Named("Fin top"));
        b.Restart();
        string file = Path.Combine(b.Root, "user", "applied.json");
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Null(b.Applied.Get(b.PathOf("One")));
            Assert.Contains("could not be read", b.Applied.Problem);
            Assert.ThrowsAny<IOException>(() => b.Applied.Record(b.PathOf("Two"), Named("Intake")));
        }
        b.Applied.Record(b.PathOf("Two"), Named("Intake"));
        b.Restart();
        Assert.Equal("Fin top", b.Applied.Get(b.PathOf("One"))?.Slots[0].Name);
        Assert.Equal("Intake", b.Applied.Get(b.PathOf("Two"))?.Slots[0].Name);

        static List<SlotState> Named(string name) => [.. Enumerable.Range(0, 4).Select(i => new SlotState(i, Fin, Fin, name))];
    });

    [Fact]
    public void AFileThatCannotBeReadAgainKeepsTheChanges() => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("Jet");
        b.Session.SetSlot(jet, 0, Fin, "Fin top");
        using (File.Open(b.PathOf("Jet"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Contains("could not be read", b.Session.ReloadAndKeepChanges(jet));
            Assert.Equal((Fin, "Fin top", true), (jet.Slots[0].View, jet.Slots[0].Name, jet.IsChanged));
        }
        Assert.Equal("Jet is loaded again. Your changes are kept.", b.Session.ReloadAndKeepChanges(jet));
        Assert.Equal(Fin, jet.Slots[0].View);
        Assert.Null(jet.Problem);
    });

    [Fact]
    public void OtherVehiclesAndBaseBmsAreNamed() => Bench.With(b =>
    {
        AircraftEntry e = b.Entry("F-15C") with { Models = [new("F-15C", 1, 1), new("F-15C AGRS", 2, 2)] };
        b.Session.SetSlot(b.Session.Open(e), 0, Fin, null);
        Assert.Equal(["F-15C AGRS"], Assert.Single(Service(b).Plan()).AlsoUsedBy);
        Assert.False(Assert.Single(Service(b).Plan()).ChangesBaseBms);
        Assert.True(Assert.Single(Service(b, baseTheater: false).Plan()).ChangesBaseBms);
    });

    [Fact]
    public void AppliedNamesAreUsedAfterARestart() => Bench.With(b =>
    {
        b.Session.SetSlot(b.Open("Jet"), 3, Fin, "Fin top");
        Service(b).Apply(Service(b).Plan());
        b.Restart();
        Assert.Equal(["Left wing", "Slot 2", "Slot 3", "Fin top"], b.Open("Jet").Slots.Select(s => s.Name));
    });

    [Fact]
    public void ANameThatCannotBeRememberedDoesNotUndoTheWrite() => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("Jet");
        b.Session.SetSlot(jet, 3, Fin, "Fin top");
        Directory.CreateDirectory(Path.Combine(b.Root, "user", "applied.json"));
        ApplyResult r = Assert.Single(Service(b).Apply(Service(b).Plan()));
        Assert.True(r.Written);
        Assert.Contains("names", r.Problem);
        Assert.False(jet.IsChanged);
    });
}
