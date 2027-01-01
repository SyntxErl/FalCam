using System.Text;
using Falcam.Core.Data;
using Falcam.Core.Editing;
using Falcam.Core.Files;
using Falcam.Core.Install;
using Xunit;
using static Falcam.Core.Tests.Editing.Bench;

namespace Falcam.Core.Tests.Editing;

public class AppliedCheckTests
{
    /// <summary>Jet's fourth slot holds a view the user applied; the first three are stock.</summary>
    private static void With(Action<Bench, AircraftEntry> body) => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("Jet");
        b.Session.SetSlot(jet, 3, Fin, "Fin top");
        var apply = new ApplyService(b.Session, new SafeWriter(b.Backups, () => false), b.Applied, true);
        Assert.True(apply.Apply(apply.Plan()).Single().Written);
        body(b, jet.Entry);
    });

    private static IReadOnlyList<LostViews> Find(Bench b, params AircraftEntry[] entries) => AppliedCheck.Find(AppliedCheck.ToCheck(entries, b.Applied, b.Backups));

    /// <summary>A BMS update: the file is new, with another FOV in stock slot 1 and nothing in slot 4.</summary>
    private static void Update(Bench b, string fov = "75") => File.WriteAllBytes(b.PathOf("Jet"), File1(fov));

    [Fact] public void AFileThatStillHoldsMineIsNotLost() => With((b, jet) => Assert.Empty(Find(b, jet)));

    [Fact]
    public void OnlySlotsTheUserChangedAreMine() => With((b, jet) =>
    {
        Update(b);
        LostViews lost = Assert.Single(Find(b, jet));
        Assert.Equal([null, null, null, "Fin top"], lost.Mine.Select(m => m?.Name));
        Assert.Equal(Fin, lost.Mine[3]!.View);
    });

    [Fact]
    public void AStockViewThatChangedIsNoLoss() => With((b, jet) =>
    {
        byte[] now = File.ReadAllBytes(b.PathOf("Jet"));
        File.WriteAllBytes(b.PathOf("Jet"), Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(now).Replace("fov: 60", "fov: 61", StringComparison.Ordinal)));
        Assert.Empty(Find(b, jet));
    });

    [Fact]
    public void WhatWasAppliedBeforeThisWasNotedIsJudgedByTheFirstBackup() => With((b, jet) =>
    {
        string file = Path.Combine(b.Root, "user", "applied.json");
        string text = File.ReadAllText(file);
        Assert.Contains("\"mine\"", text);
        File.WriteAllText(file, System.Text.RegularExpressions.Regex.Replace(text, ",\\s*\"mine\": (true|false)", ""));
        b.Restart();
        Update(b);
        Assert.Equal([null, null, null, "Fin top"], Assert.Single(Find(b, jet)).Mine.Select(m => m?.Name));
    });

    [Fact]
    public void AMissingOrUnreadableAircraftIsNotLost() => With((b, jet) =>
    {
        File.WriteAllText(b.PathOf("Jet"), "airframe {\r\n}\r\n");
        Assert.Empty(Find(b, jet));
        File.Delete(b.PathOf("Jet"));
        Assert.Empty(Find(b, jet));
        Assert.Empty(Find(b));
    });

    [Fact]
    public void PuttingThemBackIsOneStepAndKeepsNewerChanges() => With((b, jet) =>
    {
        Update(b);
        IReadOnlyList<LostViews> lost = Find(b, jet);
        b.Restart();
        Assert.Equal("Your views are back on Jet. Apply writes them.", b.Session.PutBack(lost));
        OpenAircraft a = b.Session.Open(jet);
        Assert.Equal((Fin, "Fin top", 75), (a.Slots[3].View, a.Slots[3].Name, a.Slots[0].View.Fov));
        Assert.Equal([3], a.Slots.Where(s => s.IsChanged).Select(s => s.Index));
        b.Session.Undo();
        Assert.False(a.IsChanged);
        b.Session.SetSlot(a, 3, Fin with { X = 5 }, "Newer");
        b.Session.PutBack(lost);
        Assert.Equal(5, a.Slots[3].View.X);
    });

    [Fact]
    public void KeepingTheFilesIsRememberedAlsoAfterTheNextUpdate() => With((b, jet) =>
    {
        Update(b);
        AppliedCheck.KeepFile(Find(b, jet).Single(), b.Applied);
        Assert.Empty(Find(b, jet));
        Update(b, "80");
        Assert.Empty(Find(b, jet));
    });

    private static void Apply(Bench b)
    {
        var apply = new ApplyService(b.Session, new SafeWriter(b.Backups, () => false), b.Applied, true);
        Assert.All(apply.Apply(apply.Plan()), r => Assert.True(r.Written, r.Problem));
    }

    private static string Mine(Bench b, AircraftEntry jet) => string.Join(",", Find(b, jet).SingleOrDefault()?.Mine.Select(m => m?.Name ?? "-") ?? []);

    [Fact]
    public void AStockViewOfAnUpdateDoesNotBecomeMine() => With((b, jet) =>
    {
        Update(b, "75");
        b.Restart();
        b.Session.PutBack(Find(b, jet));
        Apply(b);
        Update(b, "80");
        Assert.Equal("-,-,-,Fin top", Mine(b, jet));
    });

    [Fact]
    public void WhatWasGivenUpStaysGivenUpAfterAnotherChange() => With((b, jet) =>
    {
        Update(b);
        AppliedCheck.KeepFile(Find(b, jet).Single(), b.Applied);
        b.Restart();
        b.Session.SetSlot(b.Session.Open(jet), 0, Fin with { X = 3 }, "Nose");
        Apply(b);
        Update(b, "80");
        Assert.Equal("Nose,-,-,-", Mine(b, jet));
    });

    [Fact]
    public void DeletedBackupsDoNotMakeItForget() => With((b, jet) =>
    {
        Directory.Delete(Path.Combine(b.Root, "user", "Backup"), true);
        b.Restart();
        b.Session.SetSlot(b.Session.Open(jet), 0, Fin with { X = 3 }, "Nose");
        Apply(b);
        Update(b);
        Assert.Equal("Nose,-,-,Fin top", Mine(b, jet));
    });

    [Fact]
    public void AnEmptiedSlotIsMineToo() => With((b, jet) =>
    {
        b.Session.ClearSlot(b.Session.Open(jet), 1);
        Apply(b);
        Update(b);
        Assert.Equal("-,Empty,-,Fin top", Mine(b, jet));
    });
}
