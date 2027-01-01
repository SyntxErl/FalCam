using Falcam.Core.Files;
using Falcam.Core.Library;
using Xunit;

namespace Falcam.App.Tests;

public class StockStateTests
{
    private static readonly BmsView Fin = new(-20, 0, -12, -10, 0, 0, 70);

    private static Task With(Func<Hangar, AppState, Task> body) => Hangar.With(async h =>
    {
        await h.State.StartAsync([h.Root]);
        await h.State.ChooseAircraftAsync(h.Entry("F-16CM-50"));
        await body(h, h.State);
    });

    private static List<string> Stock(AppState s) => s.LibraryGroups.SingleOrDefault(g => g.IsStock)?.Views.Select(v => v.Name).ToList() ?? [];
    private static List<string> Own(AppState s) => s.LibraryGroups.Where(g => !g.IsFixed).SelectMany(g => g.Views).Select(v => v.Name).ToList();

    [Fact]
    public Task StockViewsOfThisKindAreThereFromTheStart() => With(async (h, s) =>
    {
        Assert.Equal(["F-16 view 1", "F-16 view 2", "F-16 view 3", "F-16 view 4"], Stock(s));
        Assert.True(s.LibraryGroups[^2].IsStock);
        await s.ChooseAircraftAsync(h.Entry("F-15C"));
        Assert.Equal("F-15 view 1", Stock(s)[0]);
        Assert.Equal(4, Stock(s).Count);
        Assert.Empty(s.Session.Library.Views);
        Assert.False(File.Exists(Path.Combine(h.UserFolder, "library.json")));
    });

    [Fact]
    public Task TheFilterIsOnAtFirstAndIsRemembered() => With(async (h, s) =>
    {
        s.SaveView("Viper", "", Fin, null, out _);
        await s.ChooseAircraftAsync(h.Entry("F-15C"));
        s.SaveView("Eagle", "", Fin with { X = 1 }, null, out _);
        Assert.Equal((true, "F-15", 1), (s.OnlyThisKind, s.Kind, s.HiddenViews));
        Assert.Equal(["Eagle"], Own(s));
        s.OnlyThisKind = false;
        Assert.Equal(["Eagle", "Viper"], Own(s));
        Assert.Equal((8, 0), (Stock(s).Count, s.HiddenViews));
        s.Settings.Save(h.UserFolder);
        AppState again = h.NewState();
        await again.StartAsync([h.Root]);
        Assert.False(again.OnlyThisKind);
    });

    [Fact]
    public Task AHiddenViewIsNotTheChosenOne() => With(async (h, s) =>
    {
        s.SaveView("Viper", "", Fin, null, out SavedView? viper);
        Assert.Equal(viper!.Id, s.SelectedView);
        await s.ChooseAircraftAsync(h.Entry("F-15C"));
        Assert.Null(s.SelectedView);
        await s.ChooseAircraftAsync(h.Entry("F-16CM-52"));
        Assert.Equal(viper.Id, s.SelectedView);
    });

    [Fact]
    public Task ACategoryIsHiddenOnlyWithWhatIsInIt() => With(async (h, s) =>
    {
        s.SaveView("Viper", "Tails", Fin, null, out _);
        s.Do(s.Session.AddCategory("Empty one"));
        await s.ChooseAircraftAsync(h.Entry("F-15C"));
        Assert.Equal(["Empty one"], s.LibraryGroups.Where(g => !g.IsFixed).Select(g => g.Category));
    });

    [Fact]
    public Task AStockViewCanBeChosenAssignedAndCopied() => With((h, s) =>
    {
        SavedView two = s.LibraryGroups.Single(g => g.IsStock).Views[1];
        s.SelectView(two.Id);
        Assert.Equal((two.Id, true), (s.SelectedView, s.IsStock(two.Id)));
        Assert.Same(two, s.FindView(two.Id));
        s.Assign(two, 0);
        Assert.Equal("F-16 view 2", s.Current!.Slots[0].Name);
        s.CopyFixed(two, "Tails");
        Assert.Equal("\"F-16 view 2\" is in the library.", s.Status);
        SavedView own = Assert.Single(s.Session.Library.Views);
        Assert.Equal(("F-16 view 2", "Tails", two.View, false), (own.Name, own.Category, own.View, s.IsStock(own.Id)));
        Assert.NotEqual(two.Id, own.Id);
        return Task.CompletedTask;
    });

    [Fact]
    public Task SearchFindsStockViewsToo() => With((h, s) =>
    {
        s.LibrarySearch = "view 3";
        Assert.Equal(["F-16 view 3"], Stock(s));
        s.LibrarySearch = "stock";
        Assert.Equal(4, Stock(s).Count);
        s.LibrarySearch = "nothing";
        Assert.Empty(s.LibraryGroups);
        return Task.CompletedTask;
    });

    [Fact]
    public Task StockStaysStockAfterApplying() => With(async (h, s) =>
    {
        s.Do(s.Session.SetSlot(s.Current!, 0, Fin, "Fin top"));
        s.ApplyAll();
        AppState again = h.NewState();
        await again.StartAsync([h.Root]);
        await again.ChooseAircraftAsync(h.Entry("F-16CM-50", again));
        Assert.Equal(4, Stock(again).Count);
        Assert.DoesNotContain(again.Stock, v => v.View.View.IsSameAs(Fin));
    });

    [Fact]
    public Task AnImportSaysWhatTheFilterHides() => With(async (h, s) =>
    {
        s.SaveView("Viper", "", Fin, null, out _);
        await s.ChooseAircraftAsync(h.Entry("F-15C"));
        s.SaveView("Eagle", "", Fin with { X = 1 }, null, out _);
        string file = Path.Combine(h.Root, "both.falcam");
        s.Export(file, s.Session.Library.Views);
        foreach (SavedView v in s.Session.Library.Views) s.Session.RemoveFromLibrary(v);
        await s.ImportAsync([file]);
        Assert.Equal("2 views added. 1 is for another type of aircraft and hidden by \"Only F-15\".", s.Status);
    });
}
