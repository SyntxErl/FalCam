using Falcam.Core.Data;
using Falcam.Core.Editing;
using Falcam.Core.Files;
using Falcam.Core.Install;
using Falcam.Core.Library;
using Falcam.Core.Tests.Editing;
using Xunit;
using static Falcam.Core.Tests.Editing.Bench;

namespace Falcam.Core.Tests.Library;

public class StockViewsTests
{
    private static string Kind(string aircraft) => aircraft[..4];

    private static IReadOnlyList<StockView> Read(Bench b, params AircraftEntry[] entries) => StockViews.Read(StockViews.ToRead(entries, b.Applied, b.Backups), Kind);

    [Fact]
    public void AViewThatSeveralShareIsListedOncePerKind() => Bench.With(b =>
    {
        // Slot 1 differs on one of three; slot 4 is not used by any.
        IReadOnlyList<StockView> stock = Read(b, b.Entry("F-16A"), b.Entry("F-16C"), b.Entry("F-16D", File1("44")), b.Entry("F-15C"));
        Assert.Equal(["F-15 view 1", "F-15 view 2", "F-15 view 3", "F-16 view 1", "F-16 view 2", "F-16 view 3", "F-16D view 1"], stock.Select(s => s.View.Name));
        StockView two = stock.Single(s => s.View.Name == "F-16 view 2");
        Assert.Equal((3, "F-16A"), (two.OnAircraft, two.View.Aircraft));
        Assert.Equal("Left wing", stock.Single(s => s.View.Name == "F-16 view 1").Comment);
        Assert.Equal(44, stock.Single(s => s.View.Name == "F-16D view 1").View.View.Fov);
        Assert.All(stock, s => Assert.Equal("", s.View.Category));
    });

    [Fact]
    public void TheyKeepTheirIdentity() => Bench.With(b =>
    {
        AircraftEntry[] jets = [b.Entry("F-16A"), b.Entry("F-15C")];
        List<Guid> ids = Read(b, jets).Select(s => s.View.Id).ToList();
        Assert.Equal(ids, Read(b, jets).Select(s => s.View.Id));
        Assert.Equal(ids.Count, ids.Distinct().Count());
    });

    [Fact]
    public void WhatTheUserAppliedIsNotStock() => Bench.With(b =>
    {
        OpenAircraft jet = b.Open("F-16A");
        b.Session.SetSlot(jet, 0, Fin, "Fin top");
        b.Session.SetSlot(jet, 3, Fin with { X = 4 }, "Mine too");
        var apply = new ApplyService(b.Session, new SafeWriter(b.Backups, () => false), b.Applied, true);
        Assert.All(apply.Apply(apply.Plan()), r => Assert.True(r.Written));
        // The original of slot 1 comes from the backup; slot 4 had none.
        Assert.Equal([60, 60, 60], Read(b, jet.Entry).Select(s => s.View.View.Fov));
        Assert.DoesNotContain(Read(b, jet.Entry), s => s.View.View.IsSameAs(Fin));
        Directory.Delete(Path.Combine(b.Root, "user", "Backup"), true);
        b.Restart();
        Assert.Equal([1, 2], Read(b, jet.Entry).Select(s => (int)s.View.View.X));
    });

    [Fact]
    public void FilesThatCannotBeReadAreLeftOut() => Bench.With(b =>
        Assert.Equal(3, Read(b, b.Entry("F-16A"), b.Entry("F-16B", "nothing"u8.ToArray())).Count));

    [BmsFact]
    public void TheF16sShareTheirStockViews()
    {
        BmsInstall install = BmsInstall.Open(BmsFactAttribute.Root!);
        IReadOnlyList<AircraftEntry> all = AircraftCatalog.Load(install, install.BaseTheater, BmsTables.Load(install, install.BaseTheater));
        string empty = Directory.CreateTempSubdirectory("FalcamTests").FullName;
        try
        {
            IReadOnlyList<StockView> stock = StockViews.Read(StockViews.ToRead(all, new AppliedStore(empty), new BackupStore(empty, () => false)), n => n.StartsWith("F-16", StringComparison.Ordinal) ? "F-16" : n);
            Assert.InRange(stock.Count(s => s.View.Name.StartsWith("F-16 view", StringComparison.Ordinal)), 4, 6);
        }
        finally { Directory.Delete(empty, true); }
    }
}
