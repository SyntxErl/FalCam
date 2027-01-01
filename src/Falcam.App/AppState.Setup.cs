using System.Collections.Concurrent;
using System.IO;
using Falcam.Core.Data;
using Falcam.Core.Editing;
using Falcam.Core.Files;
using Falcam.Core.Install;
using Falcam.Core.Setup;

namespace Falcam.App;

/// <summary>How the aircraft is shown. Nothing of it reaches BMS, and nothing of it can be undone but whole changes.</summary>
public sealed partial class AppState
{
    private SetupStore _setups = null!;
    private StoreResolver? _resolver;

    /// <summary>What of the remembered setup the aircraft just drawn cannot show, as a sentence, or null.</summary>
    private string? _missing;

    /// <summary>Draws the setup. The flag is false while a slider is still being moved. Set by the window.</summary>
    public Func<bool, Task>? ShowSetup { get; set; }

    /// <summary>What the shown aircraft can wear; null until its model is there.</summary>
    public Dresser? Dresser { get; private set; }

    public AircraftSetup Setup { get; private set; } = AircraftSetup.Plain;

    /// <summary>The setup a view saved now was framed with, or null when no aircraft is shown.</summary>
    public AircraftSetup? SetupToSave => Dresser is null ? null : Setup;

    public int? SelectedStation { get; private set; }

    /// <summary>Whether a weapon goes on both sides.</summary>
    public bool BothSides { get => !Settings.OneSide; set => Settings = Settings with { OneSide = !value }; }

    /// <summary>
    /// Takes what the window read of the model, and with it the setup this aircraft had the last time. Called
    /// before the aircraft is drawn.
    /// </summary>
    public void TakeModel(ModelParts parts, IReadOnlyDictionary<int, double[]> slots)
    {
        if (Current is null || Model is null) return;
        byte[] file = File.Exists(Current.Entry.File.FullPath) ? Current.Opened : [];
        Dresser = new Dresser(parts, StateControls.Of(parts, AircraftNumbers.Parse(file)),
            StationLayout.Of(file.Length == 0 ? [] : StationCatalog.Load(_tables!, Current.Entry, Model), slots), slots, _resolver ??= NewResolver());
        AircraftSetup last = _setups.Get(Theater!.Name, Model.Name) ?? AircraftSetup.Plain;
        (Setup, _missing) = SetupResolver.Resolve(last, Dresser.Stations, Dresser.Controls, Dresser.Capacity);
        if (_missing is not null) Status = $"{Status} {_missing}".Trim();
    }

    public void SelectStation(int? station)
    {
        if (SelectedStation == station) return;
        SelectedStation = station;
        Changed?.Invoke();
    }

    /// <summary>Moves one part of the aircraft.</summary>
    /// <param name="c">What.</param>
    /// <param name="value">From 0 to 1.</param>
    /// <param name="done">False while a slider is still being moved.</param>
    public void SetState(StateControl c, double value, bool done = true)
    {
        if (Dresser is not null) Wear(Setup with { States = Dresser.Controls.With(Setup.States, c, value) }, "", done: done);
    }

    public void Park() => Whole(Dresser?.Controls.Parked, "Parked.");

    public void Fly() => Whole(AircraftStates.InFlight, "In flight.");

    private void Whole(AircraftStates? states, string said)
    {
        if (states is not null) Wear(Setup with { States = states }, said, canGoBack: true);
    }

    /// <summary>Hangs a weapon on a station, or empties it.</summary>
    public void Hang(int station, Weapon? weapon, int count = 1)
    {
        if (Dresser is null) return;
        (AircraftSetup setup, string? but) = SetupResolver.Hang(Setup, station, weapon, count, BothSides, Dresser.Stations, Dresser.Capacity);
        string on = string.Join(" and ", setup.Loads.Where(l => l.Weapon == weapon?.Num && (l.Station == station || l.Station == Dresser.Stations.First(s => s.Station.Number == station).Opposite)).Select(l => l.Station));
        int hung = setup.Loads.FirstOrDefault(l => l.Station == station)?.Count ?? 0;
        string said = weapon is null ? $"Station {station} is empty." : $"{(hung > 1 ? $"{hung} x " : "")}{weapon.Name} on station{(on.Contains(' ', StringComparison.Ordinal) ? "s" : "")} {on}.";
        SelectedStation = station;
        Wear(setup, but is null ? said : $"{said} {but}", canGoBack: true);
    }

    public void ClearWeapons()
    {
        if (Setup.Loads.Count > 0) Wear(Setup with { Loads = [] }, "All weapons are off.", canGoBack: true);
    }

    /// <summary>Shows the aircraft as it was when a view was framed, as far as this one can.</summary>
    public void UseSetup(AircraftSetup wanted, string from)
    {
        if (Dresser is null) return;
        (AircraftSetup setup, string? missing) = SetupResolver.Resolve(wanted, Dresser.Stations, Dresser.Controls, Dresser.Capacity);
        Wear(setup, $"The setup of \"{from}\" is shown.{(missing is null ? "" : $" {missing}")}", canGoBack: true);
    }

    private void Wear(AircraftSetup setup, string said, bool canGoBack = false, bool done = true)
    {
        AircraftSetup before = Setup;
        (OpenAircraft? aircraft, AircraftModel? model) = (Current, Model);
        bool same = setup.Equals(before);
        if (same && !done) return;
        Setup = setup;
        // While a slider moves, only the picture follows.
        if (done) _setups.Put(Theater!.Name, Model!.Name, setup);
        if (!same || done) _ = DrawSetupAsync(done);
        if (!done) return;
        Say(_setups.Problem ?? said, offer: canGoBack && !same ? ("Undo", () => { if (Dresser is not null && (Current, Model) == (aircraft, model)) Wear(before, "Undone."); }) : null);
    }

    private async Task DrawSetupAsync(bool done)
    {
        if (ShowSetup is null) return;
        const string Drawing = "Drawing the setup...";
        try
        {
            Task drawing = ShowSetup(done);
            if (await Task.WhenAny(drawing, Task.Delay(300)) != drawing && Busy is null)
            {
                Busy = Drawing;
                Changed?.Invoke();
            }
            await drawing;
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Say($"The setup could not be drawn: {e.GetBaseException().Message}"); }
        if (Busy != Drawing) return;
        Busy = null;
        Changed?.Invoke();
    }

    private StoreResolver NewResolver()
    {
        (BmsInstall install, Theater theater) = (Install!, Theater!);
        string racks = "";
        try { racks = install.ResolveObjectFile(theater, "BmsRack.dat") is ResolvedPath file ? File.ReadAllText(file.FullPath) : ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // Weapons then hang without a rack.
        var known = new ConcurrentDictionary<int, IReadOnlyDictionary<int, double[]>>();
        return new StoreResolver(RackFile.Parse(racks), _tables!, n => known.GetOrAdd(n, m => ModelSlots.Read(install, theater, m)));
    }
}
