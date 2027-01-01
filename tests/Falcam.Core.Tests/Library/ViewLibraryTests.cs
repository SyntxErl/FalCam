using System.Diagnostics;
using Falcam.Core.Files;
using Falcam.Core.Library;
using Xunit;

namespace Falcam.Core.Tests.Library;

public class ViewLibraryTests
{
    private static readonly BmsView Tip = new(-4.72, -15.63, -4.4, 0, 45, 0, 60);

    private static void InFolder(Action<string, LibraryStore> body) =>
        SyntheticInstall.With(root => body(root, new LibraryStore(root)));

    [Fact]
    public void ViewsAreInOrderOfCategoryAndName()
    {
        var l = new ViewLibrary();
        l.Add("View 10", "Wing", Tip, "A"); l.Add("View 9", "Wing", Tip, "A"); l.Add("Loose", "", Tip, "A"); l.Add("Fin", "Tail", Tip, "A");
        Assert.Equal(["Fin", "View 9", "View 10", "Loose"], l.Views.Select(v => v.Name));
        Assert.Equal(["Tail", "Wing", ""], l.Categories);
    }

    [Fact]
    public void ASecondViewWithTheSameNameIsNumbered()
    {
        var l = new ViewLibrary();
        Assert.Equal("Left tip", l.FreeName("Left tip"));
        l.Add("Left tip", "", Tip, "A");
        Assert.Equal("left TIP 2", l.FreeName("left TIP"));
        l.Add("Left tip 2", "", Tip, "A");
        Assert.Equal("Left tip 3", l.FreeName("Left tip"));
        Assert.Equal("Left tip 3", l.FreeName("Left tip 2"));
    }

    [Fact]
    public void RemovingACategoryKeepsItsViews()
    {
        var l = new ViewLibrary();
        SavedView v = l.Add("Tip", "Wing", Tip, "A");
        l.RemoveCategory("Wing");
        Assert.Equal("", l.Views.Single().Category);
        Assert.Equal(v.Id, l.Views.Single().Id);
        Assert.Equal([""], l.Categories);
    }

    [Fact]
    public void RenamingACategoryMovesItsViewsAndMayJoinAnother()
    {
        var l = new ViewLibrary();
        l.Add("A", "Wing", Tip, "A"); l.Add("B", "Tail", Tip, "A");
        l.RenameCategory("Wing", "tail");
        Assert.Equal(["Tail", ""], l.Categories);
        Assert.All(l.Views, v => Assert.Equal("Tail", v.Category));
    }

    [Fact]
    public void ARemovedViewCanBePutBack()
    {
        var l = new ViewLibrary();
        SavedView v = l.Add("Tip", "Wing", Tip, "A");
        l.RemoveCategory("Wing");
        Assert.True(l.Remove(v.Id));
        Assert.False(l.Remove(v.Id));
        l.Put(v);
        Assert.Equal(v, l.Views.Single());
        Assert.Contains("Wing", l.Categories);
    }

    [Fact]
    public void AViewIsMatchedByItsNumbers()
    {
        var l = new ViewLibrary();
        SavedView v = l.Add("Tip", "", Tip, "A");
        Assert.Equal(v, l.Matching(Tip with { X = Tip.X + 0.00001 }));
        Assert.Null(l.Matching(Tip with { X = Tip.X + 0.001 }));
    }

    [Fact]
    public void EveryChangeIsAnnounced()
    {
        var l = new ViewLibrary();
        int n = 0;
        l.Changed += () => n++;
        SavedView v = l.Add("Tip", "", Tip, "A"); l.Put(v with { Name = "New" }); l.AddCategory("Wing"); l.Remove(v.Id);
        Assert.Equal(4, n);
    }

    [Fact]
    public void ASavedLibraryReadsBackEqual() => InFolder((_, store) =>
    {
        var l = new ViewLibrary();
        l.Add("\"Kanat\" ışığı", "İniş", Tip, "F-16CM-50"); l.Add("왼쪽 날개 \U0001F6E9", "", Tip with { X = 0.1 + 0.2 }, "F-15C"); l.AddCategory("Empty");
        store.Save(l);
        (ViewLibrary read, string? problem) = store.Load();
        Assert.Null(problem);
        Assert.Equal(l.Views, read.Views);
        Assert.Equal(["Empty", "İniş", ""], read.Categories);
    });

    [Fact]
    public void WithoutAFileTheLibraryIsEmpty() => InFolder((_, store) =>
    {
        (ViewLibrary l, string? problem) = store.Load();
        Assert.Empty(l.Views);
        Assert.Null(problem);
    });

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{\"version\":1,\"views\":[{\"name\":null}]}")]
    public void ADamagedLibraryIsSetAsideNotOverwritten(string text) => InFolder((root, store) =>
    {
        File.WriteAllText(Path.Combine(root, "library.json"), text);
        (ViewLibrary l, string? problem) = store.Load();
        Assert.Empty(l.Views);
        string aside = Assert.Single(Directory.GetFiles(root, "library.json.damaged-*"));
        Assert.Equal(text, File.ReadAllText(aside));
        Assert.Contains(Path.GetFileName(aside), problem);
        store.Save(l);
        Assert.True(File.Exists(aside));
    });

    [Fact]
    public void ALibraryFromANewerFalcamIsOnlyRead() => InFolder((root, store) =>
    {
        string file = Path.Combine(root, "library.json");
        File.WriteAllText(file, "{\"version\":2,\"views\":[],\"categories\":[],\"more\":1}");
        (ViewLibrary l, string? problem) = store.Load();
        Assert.Equal("This library was made by a newer FalCam.", problem);
        Assert.Throws<IOException>(() => store.Save(l));
        Assert.Contains("\"more\":1", File.ReadAllText(file));
    });

    [Fact]
    public void AFailedSaveKeepsTheOldFile() => InFolder((root, store) =>
    {
        var l = new ViewLibrary();
        l.Add("Tip", "", Tip, "A");
        store.Save(l);
        string file = Path.Combine(root, "library.json");
        byte[] before = File.ReadAllBytes(file);
        File.SetAttributes(file, FileAttributes.ReadOnly);
        try
        {
            l.Add("Fin", "", Tip, "A");
            Assert.ThrowsAny<Exception>(() => store.Save(l));
            Assert.Equal(before, File.ReadAllBytes(file));
            Assert.Equal(["library.json"], Directory.GetFiles(root).Select(Path.GetFileName));
        }
        finally { File.SetAttributes(file, FileAttributes.Normal); }
    });

    [Fact]
    public void FiveHundredViewsLoadQuickly() => InFolder((_, store) =>
    {
        var l = new ViewLibrary();
        for (int i = 0; i < 500; i++) l.Add($"View {i}", $"Group {i % 12}", Tip with { X = i }, "F-16CM-50");
        store.Save(l);
        store.Load();
        var clock = Stopwatch.StartNew();
        Assert.Equal(500, store.Load().Library.Views.Count);
        Assert.True(clock.ElapsedMilliseconds < 100, $"took {clock.ElapsedMilliseconds} ms");
    });
}
