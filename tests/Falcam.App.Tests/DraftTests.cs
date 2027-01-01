using Falcam.Core.Files;
using Xunit;

namespace Falcam.App.Tests;

public class DraftTests
{
    private static readonly BmsView Fin = new(-20, 0, -12, -10, 0, 0, 70);

    private static Task With(Func<Hangar, AppState, Task> body) => Hangar.With(async h =>
    {
        await h.State.StartAsync([h.Root]);
        await h.State.ChooseAircraftAsync(h.Entry("F-16CM-50"));
        await body(h, h.State);
    });

    private static string Pending(Hangar h) => Path.Combine(h.UserFolder, "pending.json");
    private static string Drafts(Hangar h) => Path.Combine(h.UserFolder, "draft.json");
    private static Draft View(BmsView v, int? slot = null) => new("the new view", v, "Korea", @"C:\Jet.txtpb", slot, null);

    [Fact]
    public Task ChangesAreOnDiskBeforeFalcamCloses() => With(async (h, s) =>
    {
        s.SaveUnfinished(null);
        Assert.False(File.Exists(Pending(h)));
        s.Do(s.Session.SetSlot(s.Current!, 0, Fin, "Fin top"));
        s.SaveUnfinished(null);
        AppState after = h.NewState();
        await after.StartAsync([h.Root]);
        Assert.Equal("Fin top", Assert.Single(after.Session.ChangedAircraft).Slots[0].Name);
        s.Undo();
        s.SaveUnfinished(null);
        Assert.False(File.Exists(Pending(h)));
        s.Redo();
        s.SaveUnfinished(null);
        Assert.True(File.Exists(Pending(h)));
        s.ApplyAll();
        s.SaveUnfinished(null);
        Assert.False(File.Exists(Pending(h)));
    });

    [Fact]
    public Task NothingIsWrittenWhileNothingHappens() => With((h, s) =>
    {
        s.Do(s.Session.SetSlot(s.Current!, 0, Fin, "Fin top"));
        Draft open = View(Fin);
        s.SaveUnfinished(open);
        File.Delete(Pending(h));
        File.Delete(Drafts(h));
        s.SaveUnfinished(open with { });
        Assert.False(File.Exists(Pending(h)) || File.Exists(Drafts(h)));
        return Task.CompletedTask;
    });

    [Fact]
    public Task AnOpenViewIsOfferedAfterACrash() => With(async (h, s) =>
    {
        s.SaveUnfinished(View(Fin));
        s.SaveUnfinished(View(Fin with { Fov = 33 }, slot: 2));
        AppState after = h.NewState();
        await after.StartAsync([h.Root]);
        Assert.Equal((33, 2), (after.Offered!.View.Fov, after.Offered.Slot));
        // Another crash before it was opened, with another view open by then: neither is lost.
        after.SaveUnfinished(View(Fin with { Fov = 44 }));
        AppState third = h.NewState();
        await third.StartAsync([h.Root]);
        Assert.Equal(33, third.TakeOffered()!.View.Fov);
        Assert.Equal(44, third.TakeOffered()!.View.Fov);
        Assert.Null(third.TakeOffered());
        AppState fourth = h.NewState();
        await fourth.StartAsync([h.Root]);
        Assert.Null(fourth.Offered);
    });

    [Fact]
    public Task WhatWasFinishedDoesNotComeBack() => With(async (h, s) =>
    {
        s.SaveUnfinished(View(Fin));
        s.SaveUnfinished(null);
        Assert.False(File.Exists(Drafts(h)));
        s.SaveUnfinished(View(Fin));
        s.ForgetDrafts();
        AppState after = h.NewState();
        await after.StartAsync([h.Root]);
        Assert.Null(after.Offered);
    });

    [Fact]
    public Task ADamagedDraftIsIgnored() => With(async (h, s) =>
    {
        Directory.CreateDirectory(h.UserFolder);
        File.WriteAllText(Drafts(h), "[ { \"what\": ");
        AppState after = h.NewState();
        Assert.Null(await after.StartAsync([h.Root]));
        Assert.Null(after.Offered);
    });

    [Fact]
    public Task AFullDiskIsSaidOnce() => With((h, s) =>
    {
        Directory.CreateDirectory(Drafts(h));
        s.SaveUnfinished(View(Fin));
        Assert.StartsWith("Unfinished work cannot be saved:", s.Status);
        s.Say("");
        s.SaveUnfinished(View(Fin with { X = 1 }));
        Assert.Equal("", s.Status);
        return Task.CompletedTask;
    });

    [Fact]
    public Task AnOfferNobodyAnsweredIsMadeAgain() => With(async (h, s) =>
    {
        s.SaveUnfinished(View(Fin));
        AppState after = h.NewState();
        await after.StartAsync([h.Root]);
        after.ForgetDrafts();
        AppState third = h.NewState();
        await third.StartAsync([h.Root]);
        Assert.NotNull(third.Offered);
    });

    [Fact]
    public Task AFailedSaveIsTriedAgain() => With((h, s) =>
    {
        s.Do(s.Session.SetSlot(s.Current!, 0, Fin, "Fin top"));
        Directory.CreateDirectory(Pending(h));
        Directory.CreateDirectory(Drafts(h));
        s.SaveUnfinished(View(Fin));
        Directory.Delete(Pending(h));
        Directory.Delete(Drafts(h));
        s.SaveUnfinished(View(Fin));
        Assert.True(File.Exists(Pending(h)) && File.Exists(Drafts(h)));
        return Task.CompletedTask;
    });

    [Fact]
    public Task ADraftInUseAtTheStartIsNotLost() => With(async (h, s) =>
    {
        s.SaveUnfinished(View(Fin));
        AppState after = h.NewState();
        using (File.Open(Drafts(h), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await after.StartAsync([h.Root]);
            Assert.Null(after.Offered);
            after.ForgetDrafts();
        }
        after.SaveUnfinished(View(Fin with { Fov = 44 }));
        AppState third = h.NewState();
        await third.StartAsync([h.Root]);
        Assert.Equal(70, third.TakeOffered()!.View.Fov);
        Assert.Equal(44, third.TakeOffered()!.View.Fov);
    });

    [Fact]
    public Task LookingForBmsTwiceOffersOnceAndForgetsNoSentence() => With(async (h, s) =>
    {
        s.SaveUnfinished(View(Fin));
        File.WriteAllText(Path.Combine(h.UserFolder, "library.json"), "{ damaged");
        AppState after = h.NewState();
        Assert.NotNull(await after.StartAsync([Path.Combine(h.Root, "nowhere")]));
        Assert.Null(await after.StartAsync([h.Root]));
        Assert.Contains("library.json was damaged", after.Status);
        Assert.NotNull(after.TakeOffered());
        Assert.Null(after.TakeOffered());
    });

    [Fact]
    public Task AViewWhoseAircraftIsGoneKeepsItsName() => With((h, s) =>
    {
        s.SaveView("Unfinished view", "", Fin, null, out var saved, aircraft: "Su-99");
        Assert.Equal(("Su-99", null), (saved!.Aircraft, saved.Setup));
        Assert.True(s.MustLookFirst(saved));
        return Task.CompletedTask;
    });
}
