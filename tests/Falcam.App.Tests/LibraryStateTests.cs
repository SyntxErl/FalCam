using Falcam.Core.Files;
using Falcam.Core.Library;
using Xunit;

namespace Falcam.App.Tests;

public class LibraryStateTests
{
    private static readonly BmsView Fin = new(-20, 0, -12, -10, 0, 0, 70);

    private static Task With(Func<Hangar, AppState, Task> body) => Hangar.With(async h =>
    {
        await h.State.StartAsync([h.Root]);
        await h.State.ChooseAircraftAsync(h.Entry("F-16CM-50"));
        await body(h, h.State);
    });

    [Fact]
    public Task SavingWithASlotDoesBothInOneUndo() => With((hangar, s) =>
    {
        Assert.Null(s.SaveView("  Fin top ", " Tail ", Fin, 3, out SavedView? v));
        Assert.Equal(("Fin top", "Tail", "F-16CM-50"), (v!.Name, v.Category, v.Aircraft));
        Assert.Equal("Fin top", s.Current!.Slots[3].Name);
        Assert.Equal(v.Id, s.SelectedView);
        Assert.Equal(3, s.SelectedSlot);
        s.Undo();
        Assert.Empty(s.Session.Library.Views);
        Assert.False(s.Current.IsChanged);
        Assert.Null(s.SelectedView);
        return Task.CompletedTask;
    });

    [Fact]
    public Task AnEmptyOrLongNameIsHandled() => With((hangar, s) =>
    {
        Assert.Equal("Give the view a name.", s.SaveView("  ", "", Fin, null, out SavedView? none));
        Assert.Null(none);
        Assert.Empty(s.Session.Library.Views);
        string name = new('ş', 200);
        Assert.Null(s.SaveView(name, "", Fin, null, out SavedView? v));
        Assert.Equal(name, v!.Name);
        Assert.Null(s.SaveView("Two\r\nlines", "", Fin, null, out v));
        Assert.Equal("Two lines", v!.Name);
        return Task.CompletedTask;
    });

    [Fact]
    public Task AViewFromAnotherKindOfAircraftIsLookedAtFirst() => With(async (h, s) =>
    {
        s.SaveView("Fin top", "", Fin, null, out SavedView? v);
        Assert.False(s.MustLookFirst(v!));
        await s.ChooseAircraftAsync(h.Entry("F-16CM-52"));
        Assert.False(s.MustLookFirst(v!));
        await s.ChooseAircraftAsync(h.Entry("F-15C"));
        Assert.True(s.MustLookFirst(v!));
    });

    [Fact]
    public Task AdjustingLeavesTheOriginalAlone() => With(async (h, s) =>
    {
        s.SaveView("Fin top", "Tail", Fin, null, out SavedView? v);
        await s.ChooseAircraftAsync(h.Entry("F-15C"));
        s.AssignAdjusted(v!, Fin with { X = -30 }, 1, out SavedView? made);
        Assert.Equal(("Fin top (F-15C)", "Tail", "F-15C", -30), (made!.Name, made.Category, made.Aircraft, made.View.X));
        Assert.Equal(Fin, s.Session.Library.Views.Single(x => x.Id == v!.Id).View);
        Assert.Equal("Fin top (F-15C)", s.Current!.Slots[1].Name);
        s.Undo();
        Assert.Single(s.Session.Library.Views);
        Assert.False(s.Current.IsChanged);
    });

    [Fact]
    public Task AssigningSaysSoWithUndo() => With((hangar, s) =>
    {
        s.SaveView("Fin top", "", Fin, null, out SavedView? v);
        s.Assign(v!, 0);
        Assert.Equal(("Slot 1 of F-16CM-50 is now \"Fin top\".", true, 0), (s.Status, s.StatusHasUndo, s.SelectedSlot));
        return Task.CompletedTask;
    });

    [Fact]
    public Task SearchLooksInNameCategoryAndAircraft() => With((hangar, s) =>
    {
        s.SaveView("Fin top", "Tail", Fin, null, out _);
        s.SaveView("Left tip", "Wing", Fin with { X = 1 }, null, out _);
        string[] Found(string typed) { s.LibrarySearch = typed; return s.LibraryGroups.Where(g => !g.IsFixed).SelectMany(g => g.Views).Select(v => v.Name).ToArray(); }
        Assert.Equal(["Fin top"], Found("fin"));
        Assert.Equal(["Left tip"], Found("wing"));
        Assert.Equal(["Fin top", "Left tip"], Found("f16cm50"));
        Assert.Equal(["Left tip"], Found("tip f16"));
        Assert.Empty(Found("rudder"));
        return Task.CompletedTask;
    });

    [Fact]
    public Task EmptyCategoriesShowOnlyWithoutASearch() => With((hangar, s) =>
    {
        s.Do(s.Session.AddCategory("Empty"));
        s.SaveView("Fin top", "Tail", Fin, null, out _);
        Assert.Equal(["Empty", "Tail"], s.LibraryGroups.Where(g => !g.IsFixed).Select(g => g.Category));
        s.LibrarySearch = "fin";
        Assert.Equal(["Tail"], s.LibraryGroups.Where(g => !g.IsFixed).Select(g => g.Category));
        return Task.CompletedTask;
    });

    [Fact]
    public Task CopyListsTheSameKindFirstAndOnlyWhatCanBeEdited() => With((hangar, s) =>
    {
        Assert.Equal(["F-16CM-50 IAF", "F-16CM-52", "F-15C"], s.CopyTargets.Select(a => a.Entry.Name));
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("{ \"version\": 1, \"views\": [], \"categories\": [] }", false)] [InlineData(null, true)] [InlineData("{ \"version\": ", true)] [InlineData("{ \"version\": 2, \"views\": [], \"categories\": [] }", true)]
    public Task PicturesAreOnlyClearedAwayBesideAWholeLibrary(string? library, bool stays) => Hangar.With(async h =>
    {
        string picture = Path.Combine(h.UserFolder, "thumbnails", $"{Guid.NewGuid():N}.png");
        Directory.CreateDirectory(Path.GetDirectoryName(picture)!);
        File.WriteAllText(picture, "x");
        File.SetLastWriteTimeUtc(picture, DateTime.UtcNow.AddDays(-3));
        if (library is not null) File.WriteAllText(Path.Combine(h.UserFolder, "library.json"), library);
        await h.State.StartAsync([h.Root]);
        await h.State.SweepAsync();
        Assert.Equal(stays, File.Exists(picture));
        // A damaged library is set aside at one start; its pictures must also outlive the next.
        AppState next = h.NewState();
        await next.StartAsync([h.Root]);
        await next.SweepAsync();
        Assert.Equal(stays, File.Exists(picture));
    });
}
