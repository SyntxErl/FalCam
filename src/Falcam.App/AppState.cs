using System.IO;
using System.Text.RegularExpressions;
using System.Xml;
using Falcam.Core.Data;
using Falcam.Core.Editing;
using Falcam.Core.Install;
using Falcam.Core.Library;
using Falcam.Core.Setup;
using Falcam.Core.Text;
using Falcam.Core.Models;

namespace Falcam.App;

/// <summary>Aircraft of one kind, such as every F-16.</summary>
public sealed partial record AircraftGroup(string Family, IReadOnlyList<AircraftEntry> Aircraft)
{
    /// <summary>
    /// The kind an aircraft's name begins with: up to the end of its first number when that is part of
    /// the type, else its first word.
    /// </summary>
    public static string FamilyOf(string name) => Kind().Match(name) is { Success: true } m ? m.Value : name.Split(' ')[0];

    [GeneratedRegex(@"^[^0-9]*[0-9]+")]
    private static partial Regex Kind();
}

/// <summary>
/// What the window shows and what its commands do, without any window. Every panel reads this and listens
/// to <see cref="Changed"/>.
/// </summary>
/// <param name="folder">The user's folder for FalCam.</param>
/// <param name="bmsRunning">Whether BMS runs; the real check when left out.</param>
public sealed partial class AppState(string folder, Func<bool>? bmsRunning = null)
{
    private readonly Func<bool> _running = bmsRunning ?? BmsInstall.BmsIsRunning;
    private BmsTables? _tables;
    private CancellationTokenSource? _loading;
    private LibraryStore? _store;
    private readonly List<string?> _unsaid = [];
    private bool _settingsRead;
    private string? _settingsProblem;

    /// <summary>Draws an aircraft. Set by the window.</summary>
    public Func<AircraftModel, int, CancellationToken, Task>? ShowModel { get; set; }

    /// <summary>Empties the 3D view. Set by the window.</summary>
    public Action? ShowNothing { get; set; }

    /// <summary>
    /// Puts a view the user is still framing or naming aside, so that Undo brings it back, and tells what was
    /// put aside; null when there was none. Set by the window.
    /// </summary>
    public Func<string?>? SetAside { get; set; }

    /// <summary>Raised after anything here changed.</summary>
    public event Action? Changed;

    public Settings Settings { get; set; } = new();
    public string UserFolder { get; } = folder;
    public BmsInstall? Install { get; private set; }
    public Theater? Theater { get; private set; }

    /// <summary>Every aircraft of the theater.</summary>
    public IReadOnlyList<AircraftEntry> All { get; private set; } = [];

    /// <summary>What the user typed to find an aircraft.</summary>
    public string Search { get; set; } = "";

    /// <summary>The aircraft that fit the search, by kind.</summary>
    public IReadOnlyList<AircraftGroup> Aircraft => All.Where(a => SearchText.Matches(a.Name, Search))
        .GroupBy(a => AircraftGroup.FamilyOf(a.Name), StringComparer.OrdinalIgnoreCase)
        .Select(g => new AircraftGroup(g.Key, g.ToList())).ToList();

    public OpenAircraft? Current { get; private set; }

    /// <summary>Which of the vehicles that share the file is drawn.</summary>
    public AircraftModel? Model { get; private set; }
    public int Livery { get; private set; }
    public int LiveryCount { get; private set; } = 1;

    /// <summary>Why the aircraft is not drawn, or null.</summary>
    public string? ModelProblem { get; private set; }

    public int? SelectedSlot { get; private set; }

    /// <summary>What FalCam is doing that takes a while, or null.</summary>
    public string? Busy { get; private set; }

    public EditSession Session { get; private set; } = null!;
    public BackupStore Backups { get; private set; } = null!;
    public ApplyService Apply => new(Session, new SafeWriter(Backups, _running), Applied, Theater == Install?.BaseTheater);
    internal AppliedStore Applied { get; private set; } = null!;
    internal LibraryStore Library => _store!;

    /// <summary>The sentence in the bottom line, and whether Undo stands beside it.</summary>
    public string Status { get; private set; } = "";
    public bool StatusHasUndo { get; private set; }

    /// <summary>One more thing offered in the bottom line, or null.</summary>
    public (string Text, Action Do)? StatusOffer { get; private set; }

    public bool IsBmsRunning() => _running();

    /// <summary>
    /// Reads the settings, once: the window needs them before it is built. Gives what was wrong with them the
    /// first time it is asked, or null.
    /// </summary>
    internal string? LoadSettings()
    {
        if (!_settingsRead) (Settings, _settingsProblem) = Settings.Load(UserFolder);
        _settingsRead = true;
        return _settingsProblem;
    }

    /// <summary>Finds BMS and opens what was open last time. Returns why that was not possible, or null.</summary>
    /// <param name="places">Where to look; everywhere when left out.</param>
    public async Task<string?> StartAsync(IEnumerable<string>? places = null)
    {
        // What was said while BMS was still being looked for is said again when there is a window to read it in.
        List<string?> problems = _unsaid;
        problems.Add(LoadSettings());
        _store = new LibraryStore(UserFolder);
        (ViewLibrary library, string? problem) = _store.Load();
        problems.Add(problem);
        Backups = new BackupStore(UserFolder, _running);
        Applied = new AppliedStore(UserFolder);
        _setups = new SetupStore(UserFolder);
        problems.Add(_setups.Check());
        Session = new EditSession(library, Applied, Backups);
        library.Changed += SaveLibrary;
        ReadDrafts();

        (BmsInstall? install, string? none) = await Task.Run(() => BmsFinder.Open(places ?? BmsFinder.Candidates(Settings.BmsRoot)));
        if (install is null) return none;
        Install = install;
        Settings = Settings with { BmsRoot = install.Root };
        Theater theater = install.Theaters.FirstOrDefault(t => t.Name == Settings.Theater) ?? install.BaseTheater;
        if (await LoadTheaterAsync(theater) is string why) return why;

        problems.Add(TakeKeptChanges());
        // From here on every change is the user's, and goes to disk soon.
        Session.Changed += () => _changesUnsaved = true;
        // At the very first start: one of the kind this BMS has most of, which is the one it is about.
        Dictionary<string, int> kinds = All.GroupBy(a => AircraftGroup.FamilyOf(a.Name)).ToDictionary(g => g.Key, g => g.Count());
        AircraftEntry? first = All.FirstOrDefault(a => a.Name == Settings.Aircraft)
            ?? All.OrderByDescending(a => kinds[AircraftGroup.FamilyOf(a.Name)]).FirstOrDefault(a => a.Problem is null && Session.Open(a) is { Problem: null, Slots: var s } && s.Any(x => !x.View.IsUnused));
        if (first is not null) await ChooseAircraftAsync(first);
        await LookForLostAsync();
        await ReadStockAsync();
        problems.Add(Applied.Problem);
        problems.Add(_missing);
        List<string> said = problems.OfType<string>().Distinct().ToList();
        problems.Clear();
        if (said.Count > 0) Say(string.Join(" ", said));
        return null;
    }

    /// <summary>Changes to another theater, and shows the same aircraft there when it has it.</summary>
    public async Task ChooseTheaterAsync(Theater theater)
    {
        string? name = Current?.Entry.Name;
        if (await LoadTheaterAsync(theater) is string why) { Say(why); return; }
        if ((All.FirstOrDefault(a => a.Name == name) ?? All.FirstOrDefault()) is AircraftEntry entry) await ChooseAircraftAsync(entry);
        await LookForLostAsync();
        await ReadStockAsync();
    }

    /// <summary>Opens an aircraft. Changes made to others stay.</summary>
    public Task ChooseAircraftAsync(AircraftEntry entry, AircraftModel? model = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        OpenAircraft next = Session.Open(entry);
        string? aside = ReferenceEquals(next, Current) ? null : SetAside?.Invoke();
        Current = next;
        SelectedSlot = null;
        (Dresser, Setup, SelectedStation) = (null, AircraftSetup.Plain, null);
        (Status, StatusHasUndo, StatusOffer) = (aside ?? "", aside is not null, null);
        Settings = Settings with { Aircraft = entry.Name };
        Model = model ?? entry.Models.FirstOrDefault(m => m.Name.Equals(entry.Name, StringComparison.OrdinalIgnoreCase)) ?? entry.Models.FirstOrDefault();
        Livery = 0;
        LiveryCount = Model is null ? 1 : CountLiveries(Model);
        return DrawAsync();
    }

    public Task ChooseLiveryAsync(int livery)
    {
        Livery = Math.Clamp(livery, 0, LiveryCount - 1);
        return DrawAsync();
    }

    public void SelectSlot(int? slot)
    {
        if (SelectedSlot == slot) return;
        SelectedSlot = slot;
        Changed?.Invoke();
    }

    /// <summary>Puts a sentence in the bottom line.</summary>
    /// <param name="sentence">What happened.</param>
    /// <param name="undo">Whether Undo stands beside it.</param>
    /// <param name="offer">One more thing the user may want now, and what it does.</param>
    public void Say(string sentence, bool undo = false, (string Text, Action Do)? offer = null)
    {
        (Status, StatusHasUndo, StatusOffer) = (sentence, undo, offer);
        Changed?.Invoke();
    }

    /// <summary>Tells what a change did, with Undo beside it.</summary>
    public string Do(string sentence)
    {
        Say(sentence, Session.CanUndo);
        return sentence;
    }

    public void Undo() => Say(Session.Undo() ?? "There is nothing to undo.");

    public void Redo() => Say(Session.Redo() ?? "There is nothing to redo.", Session.CanUndo);

    /// <summary>Reads the theater's files again and keeps every change that is not applied.</summary>
    public async Task ReloadAsync()
    {
        if (Theater is null) return;
        string? name = Current?.Entry.Name;
        List<string> failed = Session.OpenedAircraft.Where(a => a.Problem is null)
            .Select(a => (Aircraft: a, Said: Session.ReloadAndKeepChanges(a))).Where(r => !r.Said.StartsWith(r.Aircraft.Entry.Name + " is loaded", StringComparison.Ordinal)).Select(r => r.Said).ToList();
        await ChooseTheaterAsync(Theater);
        string said = failed.Count > 0 ? $"Not everything could be loaded again. Your changes are kept. {string.Join(" ", failed)}"
            : name is null ? "The BMS files are loaded again." : "The BMS files are loaded again. Your changes are kept.";
        Say(_missing is null ? said : $"{said} {_missing}");
    }

    private async Task<string?> LoadTheaterAsync(Theater theater)
    {
        BmsInstall install = Install!;
        await WhileBusy($"Loading {theater.Name}...", async () => (_tables, All) = await Task.Run(() =>
        {
            BmsTables tables = BmsTables.Load(install, theater);
            return (tables, AircraftCatalog.Load(install, theater, tables));
        }), out Func<string?> problem);
        if (problem() is string why) return $"The BMS database could not be read: {why}";
        Theater = theater;
        _resolver = null;
        Settings = Settings with { Theater = theater.Name };
        Changed?.Invoke();
        return null;
    }

    private async Task DrawAsync()
    {
        _loading?.Cancel();
        var mine = _loading = new CancellationTokenSource();
        ModelProblem = Model is null ? Current!.Entry.Problem : null;
        _missing = null;
        if (Model is null || ShowModel is null)
        {
            Busy = null;
            ShowNothing?.Invoke();
            Changed?.Invoke();
            return;
        }

        Changed?.Invoke();
        try
        {
            Task drawing = ShowModel(Model, Livery, mine.Token);
            // Only something that takes long enough to wonder about is worth a word.
            if (await Task.WhenAny(drawing, Task.Delay(300, CancellationToken.None)) != drawing && mine == _loading)
            {
                Busy = $"Loading {Model.Name}...";
                Changed?.Invoke();
            }
            await drawing;
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (ModelSlots.IsBadModel(e))
        {
            if (mine != _loading) return;
            ModelProblem = $"Its 3D model ({Model.ModelNumber}) could not be read: {e.Message}";
            ShowNothing?.Invoke();
        }
        if (mine != _loading) return;
        Busy = null;
        Changed?.Invoke();
        // Said once: from now on the aircraft is remembered without what it cannot show.
        if (_missing is not null) _setups.Put(Theater!.Name, Model.Name, Setup);
    }

    private Task WhileBusy(string what, Func<Task> work, out Func<string?> problem)
    {
        string? why = null;
        problem = () => why;
        return Run();

        async Task Run()
        {
            Busy = what;
            Changed?.Invoke();
            try { await work(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException) { why = e.Message; }
            Busy = null;
        }
    }

    private int CountLiveries(AircraftModel model)
    {
        if (Install!.ResolveModelFile(Theater!, model.ModelNumber, "Parent.dat") is not ResolvedPath file) return 1;
        try { return ModelParent.Read(Path.GetDirectoryName(file.FullPath)!)?.TextureSets ?? 1; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 1; }
    }

    /// <summary>
    /// Clears away pictures of views that are gone. Not after a library was damaged, locked or from a newer
    /// FalCam: its pictures may be needed again.
    /// </summary>
    public Task SweepAsync()
    {
        if (_store is not { IsOnlyOne: true }) return Task.CompletedTask;
        HashSet<Guid> views = Session.Library.Views.Select(v => v.Id).ToHashSet();
        return Task.Run(() => PictureSweep.Run(UserFolder, views));
    }

    /// <summary>Tries once more to save a library that could not be saved. False when it still cannot.</summary>
    public bool SaveLibraryAgain()
    {
        if (LibraryProblem is not null) SaveLibrary();
        return LibraryProblem is null;
    }

    private void SaveLibrary()
    {
        try
        {
            _store!.Save(Session.Library);
            LibraryProblem = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LibraryProblem = $"The library could not be saved: {e.Message}";
        }
    }

    /// <summary>Why the library on disk is behind, or null.</summary>
    public string? LibraryProblem { get; private set; }
}
