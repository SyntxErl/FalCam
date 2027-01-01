using Falcam.Core.Data;
using Falcam.Core.Editing;
using Falcam.Core.Files;
using Falcam.Core.Install;
using Falcam.Core.Tests;
using Xunit;

namespace Falcam.App.Tests;

public class ApplyStateTests
{
    private static readonly BmsView Fin = new(-20, 0, -12, -10, 0, 0, 70);

    private static Task With(Func<Hangar, AppState, Task> body) => Hangar.With(async h =>
    {
        await h.State.StartAsync([h.Root]);
        await h.State.ChooseAircraftAsync(h.Entry("F-16CM-50"));
        h.State.Do(h.State.Session.SetSlot(h.State.Current!, 0, Fin, "Fin top"));
        await body(h, h.State);
    });

    private static string Jet(Hangar h, string name = "F-16CM-50") => Path.Combine(h.Root, "Data", "Sim", "Acdata", name + ".txtpb");

    [Fact]
    public Task ApplyingSaysWhereItShowsAndCanBeUndone() => With((h, s) =>
    {
        ApplyResult r = Assert.Single(s.ApplyAll());
        Assert.True(r.Written);
        Assert.Equal("Applied to F-16CM-50. BMS shows it after its next start.", s.Status);
        Assert.True(s.StatusHasUndo);
        Assert.Contains("fov: 70", File.ReadAllText(Jet(h)));
        return Task.CompletedTask;
    });

    [Fact]
    public Task TheSentenceNamesTheAircraftOrTheirNumber() => With(async (h, s) =>
    {
        await s.ChooseAircraftAsync(h.Entry("F-16CM-52"));
        s.Do(s.Session.SetSlot(s.Current!, 0, Fin, null));
        s.ApplyAll();
        Assert.Equal("Applied to 2 aircraft. BMS shows them after its next start.", s.Status);
    });

    [Fact]
    public Task AFailureIsNamedWithItsReason() => With(async (h, s) =>
    {
        await s.ChooseAircraftAsync(h.Entry("F-16CM-52"));
        s.Do(s.Session.SetSlot(s.Current!, 0, Fin, null));
        File.AppendAllText(Jet(h, "F-16CM-52"), "# by hand\r\n");
        s.ApplyAll();
        Assert.Equal("Applied to F-16CM-50. BMS shows it after its next start. Not applied: F-16CM-52.txtpb has changed since it was opened.", s.Status);
        Assert.Equal(["F-16CM-52"], s.Session.ChangedAircraft.Select(a => a.Entry.Name));
        Assert.Equal("Reload", s.StatusOffer?.Text);
        s.StatusOffer!.Value.Do();
        s.ApplyAll();
        Assert.Empty(s.Session.ChangedAircraft);
        Assert.EndsWith("# by hand\r\n", File.ReadAllText(Jet(h, "F-16CM-52")));
    });

    [Fact]
    public Task ApplyIsRefusedWhileBmsRunsAndNothingIsLost() => With((h, s) =>
    {
        h.Running = true;
        Assert.False(Assert.Single(s.ApplyAll()).Written);
        Assert.Contains("Falcon BMS is running", s.Status);
        Assert.Single(s.Session.ChangedAircraft);
        Assert.Contains("fov: 60", File.ReadAllText(Jet(h)));
        return Task.CompletedTask;
    });

    [Fact]
    public Task KeptChangesAreThereAtTheNextStart() => With(async (h, s) =>
    {
        Assert.Null(s.KeepForLater());
        AppState again = h.NewState();
        await again.StartAsync([h.Root]);
        OpenAircraft jet = Assert.Single(again.Session.ChangedAircraft);
        Assert.Equal(("F-16CM-50", Fin, "Fin top"), (jet.Entry.Name, jet.Slots[0].View, jet.Slots[0].Name));
        Assert.Equal("Changes to 1 aircraft are waiting to be applied.", again.Status);
        again.ApplyAll();
        Assert.Null(again.KeepForLater());
        AppState third = h.NewState();
        await third.StartAsync([h.Root]);
        Assert.Empty(third.Session.ChangedAircraft);
    });

    [Fact]
    public Task KeptChangesForAFileThatChangedMeanwhileStayOnTop() => With(async (h, s) =>
    {
        s.KeepForLater();
        File.WriteAllText(Jet(h), Hangar.Jet("33"));
        AppState again = h.NewState();
        await again.StartAsync([h.Root]);
        OpenAircraft jet = again.Session.ChangedAircraft.Single();
        Assert.Equal((70, 33), (jet.Slots[0].View.Fov, jet.Slots[1].View.Fov));
    });

    [Fact]
    public Task KeptChangesOfAnotherTheaterAreNotLost() => With(async (h, s) =>
    {
        await s.ChooseTheaterAsync(s.Install!.Theaters.Single(t => t.Name == "X"));
        s.Do(s.Session.SetSlot(s.Current!, 1, Fin, "In X"));
        s.KeepForLater();
        s.Settings.Save(h.UserFolder);
        AppState again = h.NewState();
        await again.StartAsync([h.Root]);
        Assert.Equal(2, again.Session.ChangedAircraft.Count);
        Assert.Equal(["Fin top", "In X"], again.Session.ChangedAircraft.SelectMany(a => a.Slots).Where(x => x.IsChanged).Select(x => x.Name).Order());
    });

    [Fact]
    public Task KeptChangesSurviveAStartThatCannotReadTheirFile() => With(async (h, s) =>
    {
        s.KeepForLater();
        AppState second = h.NewState();
        using (File.Open(Jet(h), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await second.StartAsync([h.Root]);
            Assert.Contains("F-16CM-50", second.Status);
            Assert.Null(second.KeepForLater());
        }
        AppState third = h.NewState();
        await third.StartAsync([h.Root]);
        Assert.Equal("Fin top", Assert.Single(third.Session.ChangedAircraft).Slots[0].Name);
    });

    [Fact]
    public Task KeptChangesSurviveWhenTheyCannotBeReadThemselves() => With(async (h, s) =>
    {
        s.KeepForLater();
        string pending = Path.Combine(h.UserFolder, "pending.json");
        AppState second = h.NewState();
        using (File.Open(pending, FileMode.Open, FileAccess.Read, FileShare.None)) await second.StartAsync([h.Root]);
        Assert.Contains("pending.json could not be read", second.Status);
        // It was only in use for a moment: a change made now joins it.
        await second.ChooseAircraftAsync(h.Entry("F-16CM-52", second));
        second.Do(second.Session.SetSlot(second.Current!, 1, Fin, "Other"));
        second.SaveUnfinished(null);
        AppState third = h.NewState();
        await third.StartAsync([h.Root]);
        Assert.Equal(["F-16CM-50", "F-16CM-52"], third.Session.ChangedAircraft.Select(a => a.Entry.Name));
    });

    [Fact]
    public Task ReloadingAFileThatIsInUseSaysSoAndKeepsTheChanges() => With(async (h, s) =>
    {
        using (File.Open(Jet(h), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await s.ReloadAsync();
            Assert.Contains("could not be read", s.Status);
        }
        Assert.Equal(Fin, s.Current!.Slots[0].View);
    });

    [Fact]
    public Task ALibraryThatCouldNotBeSavedIsSavedLater() => With((h, s) =>
    {
        s.SaveView("One", "", Fin, null, out _);
        using (File.Open(Path.Combine(h.UserFolder, "library.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            s.SaveView("Two", "", Fin with { X = 1 }, null, out _);
            Assert.NotNull(s.LibraryProblem);
            Assert.False(s.SaveLibraryAgain());
        }
        Assert.True(s.SaveLibraryAgain());
        Assert.Null(s.LibraryProblem);
        Assert.Contains("Two", File.ReadAllText(Path.Combine(h.UserFolder, "library.json")));
        return Task.CompletedTask;
    });

    [Fact]
    public void OnlyOneFalcamRunsAtATime()
    {
        string name = $"FalcamTest{Guid.NewGuid():N}";
        using var shown = new ManualResetEventSlim();
        using (var first = new OneInstance(name, shown.Set))
        {
            Assert.True(first.IsFirst);
            using var second = new OneInstance(name, () => { });
            Assert.False(second.IsFirst);
            Assert.True(shown.Wait(3000), "the first one is brought forward");
        }
        using var third = new OneInstance(name, () => { });
        Assert.True(third.IsFirst);
    }

    [Fact]
    public void AClosedFalcamIsGoneAtOnce()
    {
        string name = $"FalcamTest{Guid.NewGuid():N}";
        // Busy, as while everything else is tested.
        Parallel.For(0, 300, i =>
        {
            for (int again = 0; again < 3; again++)
            {
                using var called = new ManualResetEventSlim();
                using var one = new OneInstance($"{name}{i}", called.Set);
                Assert.True(one.IsFirst, $"{i}, start {again + 1}");
                // Another one was started, and has just called it.
                using (new OneInstance($"{name}{i}", () => { })) { }
                Assert.True(called.Wait(5000), $"{i}, call {again + 1}");
            }
        });
    }

    [Fact]
    public Task RestoringViewsKeepsTheRestAndRestoringWholeDoesNot() => With((h, s) =>
    {
        s.ApplyAll();
        BackupEntry first = s.Backups.List()[^1];
        File.AppendAllText(Jet(h), "# newer\r\n");
        Assert.Equal("The views of F-16CM-50 are as they were in the backup. BMS shows them after its next start.", s.RestoreViews(first));
        Assert.Equal(Hangar.Jet() + "# newer\r\n", File.ReadAllText(Jet(h)));
        Assert.False(s.Current!.IsChanged);
        Assert.Equal(60, s.Current.Slots[0].View.Fov);
        Assert.Equal("F-16CM-50 is as it was in the backup. BMS shows it after its next start.", s.RestoreWhole(first));
        Assert.Equal(Hangar.Jet(), File.ReadAllText(Jet(h)));
        h.Running = true;
        Assert.Contains("Falcon BMS is running", s.RestoreViews(first));
        return Task.CompletedTask;
    });

    [Fact]
    public Task ReloadingKeepsChangesNotApplied() => With(async (h, s) =>
    {
        File.WriteAllText(Jet(h), Hangar.Jet("33"));
        await s.ReloadAsync();
        Assert.Equal((70, 33), (s.Current!.Slots[0].View.Fov, s.Current.Slots[1].View.Fov));
        Assert.Equal("Fin top", s.Current.Slots[0].Name);
    });

    private static void Update(Hangar h, string fov = "75") => File.WriteAllText(Jet(h), Hangar.Jet(fov));

    [Fact]
    public Task AnUpdateIsNoticedAtTheNextStart() => With(async (h, s) =>
    {
        s.ApplyAll();
        Update(h);
        AppState again = h.NewState();
        await again.StartAsync([h.Root]);
        Assert.Equal("F-16CM-50", Assert.Single(again.Lost).Entry.Name);
        again.ReapplyMine();
        Assert.Equal(("Your views are back on F-16CM-50. Apply writes them.", true), (again.Status, again.StatusHasUndo));
        Assert.Empty(again.Lost);
        Assert.Contains("fov: 75", File.ReadAllText(Jet(h)));
        Assert.DoesNotContain("fov: 70", File.ReadAllText(Jet(h)));
        Assert.All(again.ApplyAll(), r => Assert.True(r.Written));
        string now = File.ReadAllText(Jet(h));
        Assert.Equal((1, 3), (now.Split("fov: 70").Length - 1, now.Split("fov: 75").Length - 1));
        AppState third = h.NewState();
        await third.StartAsync([h.Root]);
        Assert.Empty(third.Lost);
    });

    [Fact]
    public Task AnUpdateWhileFalcamRunsIsNoticedByReload() => With(async (h, s) =>
    {
        s.ApplyAll();
        Update(h);
        await s.ReloadAsync();
        Assert.Single(s.Lost);
        s.ReapplyMine();
        Assert.Equal((70, 75), (s.Current!.Slots[0].View.Fov, s.Current.Slots[1].View.Fov));
    });

    [Fact]
    public Task KeepingTheFilesAsksOnlyOnce() => With(async (h, s) =>
    {
        s.ApplyAll();
        Update(h);
        await s.ReloadAsync();
        s.KeepTheFiles();
        Assert.Equal("F-16CM-50 keeps the views in its file.", s.Status);
        AppState again = h.NewState();
        await again.StartAsync([h.Root]);
        Assert.Empty(again.Lost);
    });

    [Fact]
    public Task RestoringABackupIsNotAnUpdate() => With(async (h, s) =>
    {
        s.ApplyAll();
        BackupEntry first = s.Backups.List()[^1];
        AppState again = h.NewState();
        await again.StartAsync([h.Root]);
        await again.ChooseAircraftAsync(h.Entry("F-15C", again));
        again.RestoreViews(first);
        AppState third = h.NewState();
        await third.StartAsync([h.Root]);
        Assert.Empty(third.Lost);
    });

    [Fact]
    public Task ChangesWaitingToBeAppliedAreNotOverwritten() => With(async (h, s) =>
    {
        s.ApplyAll();
        s.Do(s.Session.SetSlot(s.Current!, 0, Fin with { X = 5 }, "Newer"));
        Update(h);
        await s.ReloadAsync();
        Assert.Empty(s.Lost);
        Assert.Equal(5, s.Current!.Slots[0].View.X);
    });

    [Fact]
    public Task ApplyingSomethingNewerSettlesTheNotice() => With(async (h, s) =>
    {
        s.ApplyAll();
        Update(h);
        await s.ReloadAsync();
        Assert.Single(s.Lost);
        s.Do(s.Session.SetSlot(s.Current!, 0, Fin with { X = 5 }, "Newer"));
        s.ApplyAll();
        Assert.Empty(s.Lost);
        s.ReapplyMine();
        Assert.False(s.Current!.IsChanged);
        s.KeepTheFiles();
        Update(h, "80");
        await s.ReloadAsync();
        Assert.Equal("Newer", Assert.Single(s.Lost).Mine[0]!.Name);
    });

    [Fact]
    public Task RestoringSettlesTheNotice() => With(async (h, s) =>
    {
        s.ApplyAll();
        BackupEntry first = s.Backups.List()[^1];
        Update(h);
        await s.ReloadAsync();
        Assert.Single(s.Lost);
        s.RestoreViews(first);
        Assert.Empty(s.Lost);
    });

    [Fact]
    public Task RestoringAFileOfAnotherTheaterIsNoUpdateEither() => With(async (h, s) =>
    {
        await s.ChooseTheaterAsync(s.Install!.Theaters.Single(t => t.Name == "X"));
        s.Do(s.Session.SetSlot(s.Current!, 1, Fin, "In X"));
        s.ApplyAll();
        BackupEntry first = s.Backups.List().Last(b => b.OriginalPath.Contains("Add-On X", StringComparison.Ordinal));
        await s.ChooseTheaterAsync(s.Install.BaseTheater);
        s.RestoreViews(first);
        await s.ChooseTheaterAsync(s.Install.Theaters.Single(t => t.Name == "X"));
        Assert.Empty(s.Lost);
    });

    [Fact]
    public Task AnErrorDuringStartLeavesKeptChangesAlone() => With(async (h, s) =>
    {
        s.KeepForLater();
        AppState again = h.NewState();
        again.ShowModel = (_, _, _) => Task.CompletedTask;
        string drafts = Path.Combine(h.UserFolder, "draft.json");
        File.WriteAllText(drafts, "{ damaged");
        using (File.Open(drafts, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            // Damaged and in use: it cannot be set aside. That is no reason not to start.
            Assert.Null(await again.StartAsync([h.Root]));
            Assert.Single(again.Session.ChangedAircraft);
        }
        AppState third = h.NewState();
        Assert.NotNull(await third.StartAsync([Path.Combine(h.Root, "nowhere")]));
        Assert.Equal("Your changes are kept for the next start.", App.AfterError(null, third, h.UserFolder, new InvalidOperationException("x")));
        Assert.True(File.Exists(Path.Combine(h.UserFolder, "pending.json")));
    });
}
