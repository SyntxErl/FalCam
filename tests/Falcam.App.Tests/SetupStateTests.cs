using Falcam.Core.Data;
using Falcam.Core.Files;
using Falcam.Core.Library;
using Falcam.Core.Setup;
using Falcam.Rendering;
using Falcam.Core.Models;
using Xunit;
using static Falcam.Core.Setup.StateControl;

namespace Falcam.App.Tests;

public class SetupStateTests
{
    private static readonly BmsView Fin = new(-20, 0, -12, -10, 0, 0, 70);

    private static Task With(Func<Hangar, AppState, Task> body) => Hangar.With(async h =>
    {
        await h.State.StartAsync([h.Root]);
        await h.State.ChooseAircraftAsync(h.Entry("F-16CM-50"));
        await body(h, h.State);
    });

    internal static Weapon Weapon(AppState s, string name) => s.Dresser!.Stations.SelectMany(p => p.Station.Weapons).First(w => w.Name == name);

    [Fact]
    public Task ASetupIsRememberedPerAircraft() => With(async (h, s) =>
    {
        s.Hang(2, Weapon(s, "Mk-84"));
        Assert.Equal("Mk-84 on stations 2 and 3.", s.Status);
        s.SetState(Canopy, 0.5);
        await s.ChooseAircraftAsync(h.Entry("F-15C"));
        Assert.Equal(AircraftSetup.Plain, s.Setup);
        await s.ChooseAircraftAsync(h.Entry("F-16CM-50"));
        Assert.Equal([2, 3], s.Setup.Loads.Select(l => l.Station));
        Assert.Equal(0.5, s.Setup.States[Canopy]);
        AppState again = h.NewState();
        await again.StartAsync([h.Root]);
        await again.ChooseAircraftAsync(h.Entry("F-16CM-50", again));
        Assert.Equal(s.Setup, again.Setup);
    });

    [Fact]
    public Task ASetupNeverMarksAnAircraftAsChanged() => With((h, s) =>
    {
        s.Hang(2, Weapon(s, "Mk-84"));
        s.Park();
        Assert.Empty(s.Session.ChangedAircraft);
        Assert.False(s.Session.CanUndo);
        Assert.Equal(2, h.Dressed);
        return Task.CompletedTask;
    });

    [Fact]
    public Task ASavedViewKeepsTheSetupItWasFramedWith() => With((h, s) =>
    {
        s.Hang(1, Weapon(s, "AIM-120C"));
        s.SaveView("Tail", "", Fin, null, out SavedView? v);
        Assert.Equal(s.Setup, v!.Setup);
        return Task.CompletedTask;
    });

    [Fact]
    public Task AssigningAViewLeavesTheSetupAlone() => With((h, s) =>
    {
        s.Hang(1, Weapon(s, "AIM-120C"));
        s.SaveView("Tail", "", Fin, null, out SavedView? v);
        s.ClearWeapons();
        s.Assign(v!, 0);
        Assert.Empty(s.Setup.Loads);
        s.UseSetup(v!.Setup!, v.Name);
        Assert.Equal("The setup of \"Tail\" is shown.", s.Status);
        Assert.Single(s.Setup.Loads);
        return Task.CompletedTask;
    });

    [Fact]
    public Task ClearingWeaponsCanBeTakenBack() => With((h, s) =>
    {
        s.Hang(2, Weapon(s, "Mk-84"));
        s.ClearWeapons();
        Assert.Equal(("All weapons are off.", "Undo"), (s.Status, s.StatusOffer?.Text));
        s.StatusOffer!.Value.Do();
        Assert.Equal(2, s.Setup.Loads.Count);
        s.Park();
        Assert.Equal((1, 1, 1), (s.Setup.States[Gear], s.Setup.States[Canopy], s.Setup.States[Chocks]));
        s.StatusOffer!.Value.Do();
        Assert.Equal(AircraftStates.InFlight, s.Setup.States);
        Assert.Equal(2, s.Setup.Loads.Count);
        return Task.CompletedTask;
    });

    [Fact]
    public Task OnlyWhatFitsIsCounted() => With((h, s) =>
    {
        s.Hang(2, Weapon(s, "Mk-84"), 3);
        Assert.Equal("Mk-84 on stations 2 and 3.", s.Status);
        return Task.CompletedTask;
    });

    [Fact]
    public Task OneSideOnly() => With((h, s) =>
    {
        s.BothSides = false;
        s.Hang(2, Weapon(s, "Mk-84"));
        Assert.Equal("Mk-84 on station 2.", s.Status);
        s.Hang(2, null);
        Assert.Equal(("Station 2 is empty.", 0), (s.Status, s.Setup.Loads.Count));
        return Task.CompletedTask;
    });

    [Fact]
    public Task ASliderOnTheWayIsShownButNotRemembered() => With(async (h, s) =>
    {
        s.SetState(Canopy, 0.3, done: false);
        Assert.Equal((0.3, 1), (s.Setup.States[Canopy], h.Dressed));
        await s.ChooseLiveryAsync(0);
        Assert.Equal(0, s.Setup.States[Canopy]);
    });

    [Fact]
    public Task AnotherLiveryKeepsTheSetup() => With(async (h, s) =>
    {
        s.Hang(1, Weapon(s, "AIM-120C"));
        await s.ChooseLiveryAsync(0);
        Assert.Single(s.Setup.Loads);
    });

    [Fact]
    public Task ChoosingAnotherModelOfTheFileReadsItsOwnStations() => With(async (h, s) =>
    {
        Assert.Equal(3, s.Dresser!.Stations.Count);
        await s.ChooseAircraftAsync(h.Entry("F-16CM-52"), h.Entry("F-16CM-52").Models[1]);
        Assert.Empty(s.Dresser!.Stations);
        Assert.Equal([Gear, Canopy, Chocks], s.Dresser.Controls.Supported);
    });

    [Fact]
    public Task ASetupWithSomethingMissingSaysSoOnce() => With(async (h, s) =>
    {
        s.Hang(1, Weapon(s, "AIM-120C"));
        string file = Path.Combine(h.UserFolder, "setups.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("AIM-120C", "AIM-9X", StringComparison.Ordinal));
        AppState again = h.NewState();
        await again.StartAsync([h.Root]);
        Assert.Equal("F-16CM-50", again.Current!.Entry.Name);
        Assert.Empty(again.Setup.Loads);
        Assert.Equal("This aircraft does not take: AIM-9X on station 1.", again.Status);
        await again.ChooseAircraftAsync(h.Entry("F-15C", again));
        await again.ChooseAircraftAsync(h.Entry("F-16CM-50", again));
        Assert.Equal("", again.Status);
    });

    [Fact]
    public Task AnAircraftWithoutAModelHasNothingToSetUp() => With(async (h, s) =>
    {
        await s.ChooseAircraftAsync(h.Entry("F-15C"));
        s.ShowModel = (_, _, _) => throw new FileNotFoundException("no model");
        await s.ChooseAircraftAsync(h.Entry("F-16CM-50"));
        Assert.Null(s.Dresser);
        s.Park(); s.Fly(); s.ClearWeapons(); s.Hang(1, null); s.SetState(Gear, 1);
        Assert.Null(s.SetupToSave);
    });

    private static void Rename(Hangar h) 
    {
        string file = Path.Combine(h.UserFolder, "setups.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("AIM-120C", "AIM-9X", StringComparison.Ordinal));
    }

    [Fact]
    public Task AMissingWeaponIsNamedBesideWhateverElseIsSaid() => With(async (h, s) =>
    {
        s.Hang(1, Weapon(s, "AIM-120C"));
        s.Do(s.Session.SetSlot(s.Current!, 0, Fin, null));
        s.KeepForLater();
        Rename(h);
        AppState again = h.NewState();
        await again.StartAsync([h.Root]);
        Assert.Contains("waiting to be applied", again.Status);
        Assert.Contains("AIM-9X on station 1", again.Status);
    });

    [Fact]
    public Task ReloadingNamesWhatAnUpdateTookAway() => With(async (h, s) =>
    {
        s.Hang(1, Weapon(s, "AIM-120C"));
        string weapons = Path.Combine(h.Root, @"Data\Terrdata\objects\Falcon4_WCD.xml");
        File.WriteAllText(weapons, File.ReadAllText(weapons).Replace("AIM-120C", "AIM-120D", StringComparison.Ordinal));
        await s.ReloadAsync();
        Assert.Contains("loaded again", s.Status);
        Assert.Contains("AIM-120C on station 1", s.Status);
    });

    [Fact]
    public Task WhatWasNeverShownIsNotForgotten() => With(async (h, s) =>
    {
        s.Hang(1, Weapon(s, "AIM-120C"));
        Rename(h);
        AppState again = h.NewState();
        again.ShowModel = (_, _, _) => { again.TakeModel(h.Parts, h.Slots); throw new OperationCanceledException(); };
        await again.StartAsync([h.Root]);
        Assert.Contains("AIM-9X", File.ReadAllText(Path.Combine(h.UserFolder, "setups.json")));
    });

    [Fact]
    public Task ADamagedSetupFileIsMentioned() => With(async (h, s) =>
    {
        Directory.CreateDirectory(h.UserFolder);
        File.WriteAllText(Path.Combine(h.UserFolder, "setups.json"), "{ \"x\": ");
        AppState again = h.NewState();
        await again.StartAsync([h.Root]);
        Assert.Contains("setups.json was damaged", again.Status);
    });

    [Fact]
    public Task UndoStillWorksWithAnotherLivery() => With(async (h, s) =>
    {
        s.Hang(1, Weapon(s, "AIM-120C"));
        s.ClearWeapons();
        var undo = s.StatusOffer!.Value;
        await s.ChooseLiveryAsync(0);
        undo.Do();
        Assert.Single(s.Setup.Loads);
        s.ClearWeapons();
        undo = s.StatusOffer!.Value;
        await s.ChooseAircraftAsync(h.Entry("F-15C"));
        undo.Do();
        Assert.Empty(s.Setup.Loads);
    });

    [Fact]
    public Task ASetupThatCannotBeDrawnSaysSo() => With(async (h, s) =>
    {
        // As on the window's thread, drawing goes on only when hanging is done.
        var hung = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        s.ShowSetup = async _ => { await hung.Task; throw new InvalidOperationException("no memory"); };
        s.Hang(1, Weapon(s, "AIM-120C"));
        hung.SetResult();
        for (int i = 0; i < 100 && !s.Status.Contains("could not", StringComparison.Ordinal); i++) await Task.Delay(10);
        Assert.Equal("The setup could not be drawn: no memory", s.Status);
    });

    [Fact]
    public void AMeshWithBrokenNumbersIsABadModel()
    {
        var mesh = new ModelMesh { Positions = [0, 0, 0, 1, float.NaN, 0, 0, 1, 0], Normals = new float[9], Uvs = new float[6], Indices = [0, 1, 2] };
        Assert.True(ModelSlots.IsBadModel(Assert.ThrowsAny<Exception>(() => SceneGeometry.Build(mesh))));
    }

    [Fact]
    public void MeshesThatShareANameAreAllDrawn()
    {
        ModelMesh Same(float x) => new() { Material = "Skin", Positions = [x, 0, 0, 1, 1, 0, 0, 1, 0], Indices = [0, 1, 2] };
        Assert.Equal(3, OpenedAircraft.Named([Same(1), Same(2), Same(3)]).Select(n => n.Name).Distinct().Count());
    }

    [Fact]
    public Task ASlowSetupSaysWhatItIsDoing() => With(async (h, s) =>
    {
        var drawing = new TaskCompletionSource();
        s.ShowSetup = _ => drawing.Task;
        s.Park();
        Assert.Null(s.Busy);
        await Task.Delay(500);
        Assert.Equal("Drawing the setup...", s.Busy);
        drawing.SetResult();
        for (int i = 0; i < 50 && s.Busy is not null; i++) await Task.Delay(10);
        Assert.Null(s.Busy);
        Assert.Equal("Parked.", s.Status);
    });
}
