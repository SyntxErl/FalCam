using Falcam.App.Panels;
using Falcam.Core.Library;
using Xunit;

namespace Falcam.App.Tests;

public class IncludedStateTests
{
    private static Task With(Func<Hangar, AppState, Task> body) => Hangar.With(async h =>
    {
        await h.State.StartAsync([h.Root]);
        await h.State.ChooseAircraftAsync(h.Entry("F-16CM-50"));
        await body(h, h.State);
    });

    [Fact]
    public Task SyntaxViewsAreOfferedForTheF16() => With(async (h, s) =>
    {
        ViewGroup last = s.LibraryGroups[^1];
        Assert.Equal(("Syntax' Views", 55, true, false), (last.Category, last.Views.Count, last.IsFixed, last.IsStock));
        Assert.Empty(s.Session.Library.Views);
        s.LibrarySearch = "syntax";
        Assert.Equal(55, Assert.Single(s.LibraryGroups).Views.Count);
        s.LibrarySearch = "tgp";
        Assert.Equal(["TGP, Wide", "TGP, Narrow"], Assert.Single(s.LibraryGroups).Views.Select(v => v.Name));
        s.LibrarySearch = "";
        await s.ChooseAircraftAsync(h.Entry("F-15C"));
        Assert.DoesNotContain(s.LibraryGroups, g => g.IsIncluded);
        s.OnlyThisKind = false;
        Assert.Contains(s.LibraryGroups, g => g.IsIncluded);
    });

    [Fact]
    public Task OneCanBeAssignedAndCopiedButNotChanged() => With((h, s) =>
    {
        SavedView tgp = IncludedViews.All.Single(v => v.Name == "TGP, Wide");
        s.SelectView(tgp.Id);
        Assert.Equal((tgp.Id, true, false), (s.SelectedView, s.IsFixed(tgp.Id), s.IsStock(tgp.Id)));
        s.Assign(tgp, 1);
        Assert.Equal(("TGP, Wide", tgp.View), (s.Current!.Slots[1].Name, s.Current.Slots[1].View));
        s.CopyFixed(tgp, "");
        SavedView own = Assert.Single(s.Session.Library.Views);
        Assert.Equal((tgp.Name, "", tgp.View, false), (own.Name, own.Category, own.View, s.IsFixed(own.Id)));
        return Task.CompletedTask;
    });

    [Fact]
    public Task ACategoryOfTheSameNameIsStillTheUsers() => With((h, s) =>
    {
        s.SaveView("Mine", IncludedViews.Title, IncludedViews.All[0].View, null, out _);
        Assert.Equal([1, 55], s.LibraryGroups.Where(g => g.Category == IncludedViews.Title).Select(g => g.Views.Count));
        return Task.CompletedTask;
    });

    [Fact]
    public void EachHasItsPicture() => Assert.All(IncludedViews.All, v =>
    {
        var picture = ViewPictures.Included(v.Name);
        Assert.NotNull(picture);
        Assert.InRange(picture.PixelWidth / (double)picture.PixelHeight, 1.74, 1.81);
    });
}
