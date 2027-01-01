using Falcam.Core.Data;
using Falcam.Core.Files;
using Falcam.Core.Install;
using Falcam.Core.Library;
using Falcam.Core.Setup;

namespace Falcam.Core.Editing;

/// <summary>
/// Everything changed since FalCam started, on every aircraft and in the library, with one history over
/// all of it. Nothing here touches a BMS file. Each change returns the sentence that tells the user what
/// happened.
/// </summary>
public sealed class EditSession(ViewLibrary library, AppliedStore applied, BackupStore backups)
{
    /// <summary>What a slot held at one moment.</summary>
    private readonly record struct Held(OpenAircraft Aircraft, int Index, BmsView View, string? Given);

    private readonly Dictionary<string, OpenAircraft> _open = new(StringComparer.OrdinalIgnoreCase);
    private readonly UndoStack _history = new();

    /// <summary>The user's views. Change them through this session, so that they can be undone.</summary>
    public ViewLibrary Library { get; } = library;

    /// <summary>Raised once after every change, undo and redo.</summary>
    public event Action? Changed;

    public bool CanUndo => _history.CanUndo;
    public bool CanRedo => _history.CanRedo;

    /// <summary>The aircraft with something to apply, by name.</summary>
    public IReadOnlyList<OpenAircraft> ChangedAircraft => _open.Values.Where(a => a.IsChanged)
        .OrderBy(a => a.Entry.Name, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Every aircraft opened since FalCam started.</summary>
    public IReadOnlyList<OpenAircraft> OpenedAircraft => [.. _open.Values];

    /// <summary>Opens an aircraft, or gives back the one already open with its changes.</summary>
    public OpenAircraft Open(AircraftEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        string key = Path.GetFullPath(entry.File.FullPath);
        if (_open.TryGetValue(key, out OpenAircraft? known) && known.Problem is null) return known;
        var opened = new OpenAircraft(entry);
        Read(opened);
        return _open[key] = opened;
    }

    /// <summary>Puts a view in a slot. The name is the user's, or null to let the library name it.</summary>
    public string SetSlot(OpenAircraft a, int index, BmsView view, string? name)
    {
        ArgumentNullException.ThrowIfNull(a);
        if (a.Problem is not null) return a.Problem;
        if (a.Slots[index].View.IsSameAs(view) && (name is null || name == a.Slots[index].Name))
            return $"Slot {index + 1} of {a.Entry.Name} already holds this view.";
        List<Held> before = [Now(a, index)], after = [new Held(a, index, view, name)];
        return Do(() => $"Slot {index + 1} of {a.Entry.Name} is " + (view.IsUnused ? "now empty."
                : a.Slots[index].Name == Unnamed(index) ? "changed." : $"now \"{a.Slots[index].Name}\"."),
            () => Put(before), () => Put(after));
    }

    /// <summary>The slots of the open aircraft that hold a library view, by its name and its numbers.</summary>
    public IReadOnlyList<(OpenAircraft Aircraft, int Index)> Holding(SavedView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return _open.Values.Where(a => a.Problem is null)
            .SelectMany(a => a.Slots.Where(s => s.Name == view.Name && s.View.IsSameAs(view.View)).Select(s => (a, s.Index))).ToList();
    }

    /// <summary>Gives slots that held a library view the numbers it has now, in one step. Slots changed meanwhile stay.</summary>
    public string UpdateSlots(IReadOnlyList<(OpenAircraft Aircraft, int Index)> slots, BmsView old, SavedView now)
    {
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(now);
        List<Held> before = slots.Where(s => s.Aircraft.Problem is null && s.Aircraft.Slots[s.Index].View.IsSameAs(old)).Select(s => Now(s.Aircraft, s.Index)).ToList();
        if (before.Count == 0) return $"No slot holds the old \"{now.Name}\" any more.";
        List<Held> after = before.Select(h => h with { View = now.View, Given = now.Name }).ToList();
        List<OpenAircraft> on = before.Select(h => h.Aircraft).Distinct().ToList();
        string where = on.Count == 1 ? $"of {on[0].Entry.Name}" : $"on {on.Count} aircraft";
        return Do(() => $"\"{now.Name}\" is changed in {(before.Count == 1 ? "1 slot" : $"{before.Count} slots")} {where}.", () => Put(before), () => Put(after));
    }

    /// <summary>Empties a slot. BMS then skips it.</summary>
    public string ClearSlot(OpenAircraft a, int index) => SetSlot(a, index, BmsView.Unused, null);

    /// <summary>Puts all four views of one aircraft on others.</summary>
    public string CopyAll(OpenAircraft from, IReadOnlyList<OpenAircraft> to)
    {
        ArgumentNullException.ThrowIfNull(from);
        List<OpenAircraft> targets = to.Where(t => t != from && t.Problem is null).Distinct().ToList();
        if (targets.Count == 0) return "There is no aircraft to copy to.";
        List<Held> before = targets.SelectMany(t => t.Slots.Select(s => Now(t, s.Index))).ToList();
        List<Held> after = targets.SelectMany(t => from.Slots.Select(s => new Held(t, s.Index, s.View, s.View.IsUnused ? null : s.Name))).ToList();
        string where = targets.Count == 1 ? targets[0].Entry.Name : $"{targets.Count} aircraft";
        return Do(() => $"The four views of {from.Entry.Name} are now on {where}.", () => Put(before), () => Put(after));
    }

    /// <summary>Saves a view, and puts it in a slot in the same step when one is named.</summary>
    public string AddToLibrary(string name, string category, BmsView view, string aircraft, out SavedView added,
                               OpenAircraft? slotOn = null, int slot = 0, AircraftSetup? setup = null)
    {
        if (slotOn?.Problem is not null) slotOn = null;
        SavedView? made = null;
        List<Held> before = slotOn is null ? [] : [Now(slotOn, slot)];
        List<Held> after = slotOn is null ? [] : [new Held(slotOn, slot, view, name)];
        string where = slotOn is null ? "" : $" and in slot {slot + 1} of {slotOn.Entry.Name}";
        string said = DoInLibrary(() => $"\"{name}\" is in the library{where}.",
            () => made = Library.Add(name, category, view, aircraft, setup), () => Put(before), () => Put(after));
        added = made!;
        return said;
    }

    /// <summary>Adds views from a pack in one step, and says how many were new.</summary>
    public string ImportToLibrary(IReadOnlyList<SavedView> views, out IReadOnlySet<Guid> added)
    {
        ArgumentNullException.ThrowIfNull(views);
        var before = Library.Snapshot();
        IReadOnlySet<Guid> ids = added = Library.AddNew(views);
        int here = views.Count - ids.Count;
        if (ids.Count == 0) return views.Count == 1 ? "This view was here already." : $"All {views.Count} views were here already.";
        var after = Library.Snapshot();
        string said = $"{(ids.Count == 1 ? "1 view" : $"{ids.Count} views")} added.{(here == 0 ? "" : here == 1 ? " 1 was here already." : $" {here} were here already.")}";
        return Do(() => said, () => Library.Restore(before), () => Library.Restore(after));
    }

    /// <summary>Changes a saved view: its name, category or numbers.</summary>
    public string ChangeInLibrary(Guid id, Func<SavedView, SavedView> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        // The view as it is now: it may have changed, or gone, since the user began.
        if (Library.Views.FirstOrDefault(v => v.Id == id) is not SavedView old) return "This view is no longer in the library.";
        SavedView changed = change(old);
        string said = old.Name != changed.Name ? $"\"{old.Name}\" is now \"{changed.Name}\"."
            : old.Category != changed.Category
                ? changed.Category.Length == 0 ? $"\"{changed.Name}\" has no category now." : $"\"{changed.Name}\" is now in \"{changed.Category}\"."
            : $"\"{changed.Name}\" is changed in the library.";
        return DoInLibrary(() => said, () => Library.Put(changed with { Changed = DateTimeOffset.Now }));
    }

    public string RemoveFromLibrary(SavedView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return DoInLibrary(() => $"\"{view.Name}\" is deleted.", () => Library.Remove(view.Id));
    }

    public string AddCategory(string name) =>
        DoInLibrary(() => $"Category \"{name}\" is added.", () => Library.AddCategory(name));

    public string RenameCategory(string from, string to) =>
        DoInLibrary(() => $"Category \"{from}\" is now \"{to}\".", () => Library.RenameCategory(from, to));

    public string RemoveCategory(string name) =>
        DoInLibrary(() => $"Category \"{name}\" is deleted. Its views have no category now.", () => Library.RemoveCategory(name));

    /// <summary>
    /// Remembers a camera edit that was left with Esc, so that Undo opens it again as it was. There is
    /// nothing to redo after that: the edit is open.
    /// </summary>
    public string NoteDiscardedEdit(string what, BmsView view, Action<BmsView> reopen)
    {
        string said = $"The changes to {what} are discarded.";
        _history.Add(new Step(said, () => reopen(view), () => { }) { Once = true });
        Announce();
        return said;
    }

    /// <summary>Takes back the last step and says which, or null when there is none.</summary>
    public string? Undo()
    {
        Step? step = _history.Undo();
        if (step is null) return null;
        Announce();
        return $"Undone: {step.Sentence}";
    }

    /// <summary>Does the last undone step again and says which, or null when there is none.</summary>
    public string? Redo()
    {
        Step? step = _history.Redo();
        if (step is null) return null;
        Announce();
        return step.Sentence;
    }

    /// <summary>
    /// Reads an aircraft's file again and puts the user's unapplied changes back on top. Slots the user
    /// did not change take what the file holds now. A file that cannot be read changes nothing, and the
    /// sentence says why.
    /// </summary>
    public string ReloadAndKeepChanges(OpenAircraft a)
    {
        ArgumentNullException.ThrowIfNull(a);
        // Read aside first: a file that an update is just writing must not cost the user's changes.
        var now = new OpenAircraft(a.Entry);
        Read(now);
        if (now.Problem is not null) return now.Problem;

        List<Held> kept = a.Slots.Where(s => s.IsChanged).Select(s => Now(a, s.Index)).ToList();
        (a.Problem, a.Opened, a.Comments, a.Original, a.KnowsStock, a.Slots) = (null, now.Opened, now.Comments, now.Original, now.KnowsStock, now.Slots);
        a.Given = new string?[BmsView.Count];
        Put(kept);
        Announce();
        return $"{a.Entry.Name} is loaded again.{(kept.Count > 0 ? " Your changes are kept." : "")}";
    }

    /// <summary>Puts back changes kept from an earlier start. They are not steps of this one.</summary>
    public void Resume(OpenAircraft a, IEnumerable<(int Index, BmsView View, string? Name)> kept)
    {
        ArgumentNullException.ThrowIfNull(a);
        Put(kept.Select(k => new Held(a, k.Index, k.View, k.Name)));
        Announce();
    }

    /// <summary>
    /// Puts back views that something else replaced, as changes to be applied. Slots changed since stay as
    /// they are.
    /// </summary>
    public string PutBack(IReadOnlyList<LostViews> lost)
    {
        ArgumentNullException.ThrowIfNull(lost);
        List<Held> after = lost.Select(l => (Aircraft: Open(l.Entry), l.Mine)).Where(l => l.Aircraft.Problem is null)
            .SelectMany(l => l.Mine.Select((m, i) => m is null || l.Aircraft.Slots[i].IsChanged ? (Held?)null : new Held(l.Aircraft, i, m.View, m.View.IsUnused ? null : m.Name))).OfType<Held>().ToList();
        if (after.Count == 0) return "There is nothing to put back.";
        List<Held> before = after.Select(h => Now(h.Aircraft, h.Index)).ToList();
        List<OpenAircraft> on = after.Select(h => h.Aircraft).Distinct().ToList();
        return Do(() => $"Your views are back on {(on.Count == 1 ? on[0].Entry.Name : $"{on.Count} aircraft")}. Apply writes them.", () => Put(before), () => Put(after));
    }

    /// <summary>What a file will hold once the slots are written, and which of it the user put there.</summary>
    internal IReadOnlyList<AppliedSlot> ToRemember(OpenAircraft a)
    {
        AppliedSet? before = applied.Get(a.Entry.File.FullPath);
        return a.Slots.Select(s => new AppliedSlot(s.View, s.Name, s.IsChanged || WasMine(a, before, s.Index, s.View))).ToList();
    }

    /// <summary>What a file holds now, after the user put a backup back.</summary>
    internal IReadOnlyList<AppliedSlot> InFile(OpenAircraft a)
    {
        AppliedSet? before = applied.Get(a.Entry.File.FullPath);
        return a.Slots.Select(s => new AppliedSlot(s.InFile, s.IsChanged ? Unnamed(s.Index) : s.Name,
            before?.Slots[s.Index].View.IsSameAs(s.InFile) == true ? WasMine(a, before, s.Index, s.InFile) : a.KnowsStock && !a.Original[s.Index].IsSameAs(s.InFile))).ToList();
    }

    /// <summary>
    /// Whether a view the user did not touch this time is theirs from an earlier time. What the file holds
    /// otherwise came with BMS, also when it is not what BMS once had there.
    /// </summary>
    private static bool WasMine(OpenAircraft a, AppliedSet? before, int slot, BmsView view) =>
        before?.Slots[slot] is AppliedSlot was && was.View.IsSameAs(view) && (was.Mine ?? (!a.KnowsStock || !a.Original[slot].IsSameAs(view)));

    /// <summary>The aircraft's file now holds what its slots hold.</summary>
    internal void WasWritten(OpenAircraft a, byte[] content)
    {
        IReadOnlyList<BmsView> views = AircraftViews.Parse(content).Views;
        a.Opened = content;
        a.Slots = a.Slots.Select(s => s with { InFile = views[s.Index] }).ToList();
        Announce();
    }

    /// <summary>Reads an aircraft's file. What cannot be read becomes its problem.</summary>
    private void Read(OpenAircraft a)
    {
        string file = a.Entry.File.FullPath;
        try
        {
            byte[] bytes = File.ReadAllBytes(file);
            AircraftViews views = AircraftViews.Parse(bytes);
            (a.Opened, a.Comments, a.Problem) = (bytes, views.Comments, null);
            IReadOnlyList<BmsView>? stock = FirstViews(file);
            (a.Original, a.KnowsStock) = (stock ?? views.Views, stock is not null);
            a.Slots = views.Views.Select((v, i) => new SlotState(i, v, v, "")).ToList();
            Rename(a);
        }
        catch (ViewFormatException e) { a.Problem = e.Message; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            a.Problem = $"{Path.GetFileName(file)} could not be read: {e.Message}";
        }
    }

    /// <summary>The views in the oldest backup, or null when there is none that can be read.</summary>
    private IReadOnlyList<BmsView>? FirstViews(string file)
    {
        try { return backups.First(file) is BackupEntry first ? AircraftViews.Parse(File.ReadAllBytes(first.CopyPath)).Views : null; }
        catch (Exception e) when (e is ViewFormatException or IOException or UnauthorizedAccessException) { return null; }
    }

    private string DoInLibrary(Func<string> sentence, Action change, Action? alsoUndo = null, Action? alsoRedo = null)
    {
        var before = Library.Snapshot();
        change();
        var after = Library.Snapshot();
        return Do(sentence, () => { Library.Restore(before); alsoUndo?.Invoke(); }, () => { Library.Restore(after); alsoRedo?.Invoke(); });
    }

    private string Do(Func<string> sentence, Action undo, Action redo)
    {
        redo();
        foreach (OpenAircraft a in _open.Values) Rename(a);
        string said = sentence();
        _history.Add(new Step(said, undo, redo));
        Announce();
        return said;
    }

    private static Held Now(OpenAircraft a, int index) => new(a, index, a.Slots[index].View, a.Given[index]);

    private static void Put(IEnumerable<Held> held)
    {
        foreach (Held h in held)
        {
            h.Aircraft.Given[h.Index] = h.Given;
            h.Aircraft.Slots = h.Aircraft.Slots.Select(s => s.Index == h.Index ? s with { View = h.View } : s).ToList();
        }
    }

    private void Announce()
    {
        foreach (OpenAircraft a in _open.Values) Rename(a);
        Changed?.Invoke();
    }

    private void Rename(OpenAircraft a) => a.Slots = a.Slots.Select(s => s with { Name = NameOf(a, s) }).ToList();

    /// <summary>The best name there is for what a slot holds.</summary>
    private string NameOf(OpenAircraft a, SlotState slot)
    {
        if (slot.View.IsUnused) return "Empty";
        string? given = a.Given[slot.Index];

        // The library comes first, so that renaming a view renames it here too. Of several views with
        // the same numbers, the one the user chose counts.
        List<SavedView> saved = Library.Views.Where(v => v.View.IsSameAs(slot.View)).ToList();
        if (saved.Count > 0) return (saved.Find(v => v.Name == given) ?? saved[0]).Name;
        if (given is not null) return given;

        if (applied.Get(a.Entry.File.FullPath)?.Slots[slot.Index] is AppliedSlot was && was.View.IsSameAs(slot.View)) return was.Name;

        // A comment stays in the file when its numbers are replaced, so it only names the original ones.
        if (a.Comments[slot.Index] is string comment && a.Original[slot.Index].IsSameAs(slot.View)) return comment;
        return Unnamed(slot.Index);
    }

    private static string Unnamed(int index) => $"Slot {index + 1}";
}
