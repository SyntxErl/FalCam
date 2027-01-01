using Falcam.Core.Files;
using Xunit;

namespace Falcam.App.Tests;

public class WorkflowStateTests
{
    private static readonly BmsView Fin = new(-20, 0, -12, -10, 0, 0, 70);

    [Fact]
    public Task TheFirstStartOpensTheKindBmsHasMostOf() => Hangar.With(async h =>
    {
        // With a model the F-15 could be shown too, and comes first by name.
        Falcam.Core.Tests.Data.TestDatabase.PutModel(h.Root, 99);
        await h.State.StartAsync([h.Root]);
        Assert.Equal("F-16", h.State.Kind);
    });

    [Fact]
    public Task ASlotSaysWhetherItsViewIsStockOrNamed() => Hangar.With(async h =>
    {
        AppState s = h.State;
        await s.StartAsync([h.Root]);
        await s.ChooseAircraftAsync(h.Entry("F-16CM-50"));
        string[] Names() => s.Current!.Slots.Select(s.NameOf).ToArray();
        Assert.Equal(["Stock", "Stock", "Stock", "Stock"], Names());
        s.Do(s.Session.SetSlot(s.Current!, 0, Fin, null));
        s.Do(s.Session.SetSlot(s.Current!, 1, Fin with { X = 3 }, "Fin top"));
        s.Do(s.Session.ClearSlot(s.Current!, 2));
        Assert.Equal(["Unnamed", "Fin top", s.Current!.Slots[2].Name, "Stock"], Names());
        s.Undo();
        Assert.Equal("Stock", Names()[2]);
    });

    [Fact]
    public Task ChangingAWeaponCanBeUndone() => Hangar.With(async h =>
    {
        AppState s = h.State;
        await s.StartAsync([h.Root]);
        await s.ChooseAircraftAsync(h.Entry("F-16CM-50"));
        s.Hang(2, SetupStateTests.Weapon(s, "Mk-84"));
        Assert.NotEmpty(s.Setup.Loads);
        Assert.Equal("Undo", s.StatusOffer?.Text);
        s.StatusOffer!.Value.Do();
        Assert.Empty(s.Setup.Loads);
    });
}
