using System.IO;
using Falcam.Core.Data;
using Falcam.Core.Editing;
using Falcam.Core.Files;
using Falcam.Core.Install;
using Falcam.Core.Library;

namespace Falcam.App;

/// <summary>Writing to BMS, going back, and keeping work that is not applied.</summary>
public sealed partial class AppState
{
    private sealed record PendingSlot(int Index, BmsView View, string? Name);

    private sealed record PendingAircraft(string Name, string File, string Folder, bool FromBase, List<PendingSlot> Slots);

    /// <summary>Kept changes whose aircraft could not be read this time. They are kept on.</summary>
    private readonly List<PendingAircraft> _waiting = [];

    /// <summary>Whether the file of kept changes is there but could not be read, so that it must not be replaced.</summary>
    private bool _pendingUnread;

    /// <summary>Whether the start came as far as looking for kept changes.</summary>
    private bool _keptTaken;

    private string PendingFile => Path.Combine(UserFolder, "pending.json");

    /// <summary>Writes every change to BMS and says how it went.</summary>
    public IReadOnlyList<ApplyResult> ApplyAll() => ApplyThese(Apply.Plan());

    /// <summary>Writes these aircraft and says how it went.</summary>
    public IReadOnlyList<ApplyResult> ApplyThese(IReadOnlyList<ApplyItem> items)
    {
        IReadOnlyList<ApplyResult> results = Apply.Apply(items);
        RecheckLost();
        List<OpenAircraft> changedOnDisk = results.Where(r => r.FileChanged).Select(r => r.Aircraft).ToList();
        Say(Sentence(results), results.Any(r => r.Written) && Session.CanUndo, changedOnDisk.Count == 0 ? null
            : ("Reload", () => Say(string.Join(" ", changedOnDisk.Select(Session.ReloadAndKeepChanges)))));
        return results;
    }

    /// <summary>What applying did, in one line.</summary>
    internal static string Sentence(IReadOnlyList<ApplyResult> results)
    {
        var said = new List<string>();
        List<ApplyResult> written = results.Where(r => r.Written).ToList(), failed = results.Where(r => !r.Written).ToList();
        if (written.Count == 1) said.Add($"Applied to {written[0].Aircraft.Entry.Name}. BMS shows it after its next start.");
        else if (written.Count > 1) said.Add($"Applied to {written.Count} aircraft. BMS shows them after its next start.");
        said.AddRange(written.Select(r => r.Problem).OfType<string>().Distinct());

        // The same reason for every aircraft, such as BMS running, is said once.
        List<string> why = failed.Select(r => r.Problem ?? "").Distinct().ToList();
        if (why.Count > 0) said.Add($"Not applied: {string.Join(" ", why)}");
        return string.Join(" ", said);
    }

    /// <summary>
    /// Keeps the changes that are not applied for the next start. Without any, forgets those kept before.
    /// Returns why that was not possible, or null.
    /// </summary>
    /// <param name="leaving">False while FalCam runs on, and can try again in a second.</param>
    public string? KeepForLater(bool leaving = true)
    {
        // Before the kept changes were taken there is nothing newer than them.
        if (!_keptTaken) return null;
        try
        {
            if (_pendingUnread) ReadLate();
            List<PendingAircraft> kept = Session.ChangedAircraft.Select(a => new PendingAircraft(a.Entry.Name, a.Entry.File.FullPath, a.Entry.File.ResolvedDir, a.Entry.File.FromBase,
                a.Slots.Where(s => s.IsChanged).Select(s => new PendingSlot(s.Index, s.View, s.View.IsUnused || s.Name == $"Slot {s.Index + 1}" ? null : s.Name)).ToList())).ToList();
            foreach (PendingAircraft w in _waiting)
            {
                int at = kept.FindIndex(k => k.File.Equals(w.File, StringComparison.OrdinalIgnoreCase));
                if (at < 0) kept.Add(w);
                else kept[at] = kept[at] with { Slots = [.. kept[at].Slots, .. w.Slots.Where(o => !kept[at].Slots.Any(n => n.Index == o.Index))] };
            }
            string file = PendingFile;
            if (_pendingUnread)
            {
                if (kept.Count == 0) return null;
                if (!leaving) return "pending.json is in use.";
                // What could not be read stays as it is, beside the new one.
                File.Move(file, $"{file}.unread-{DateTime.Now:yyyyMMdd-HHmmss}");
                _pendingUnread = false;
            }
            if (kept.Count > 0) JsonFile.Write(file, kept);
            else File.Delete(file);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"The changes could not be kept: {e.Message}";
        }
    }

    private List<PendingAircraft>? ReadPending(out string? problem) => JsonFile.Read<List<PendingAircraft>>(PendingFile,
        all => all.All(a => a is { File: not null, Folder: not null, Name: not null, Slots: not null } && a.Slots.All(s => s is { Index: >= 0 and < BmsView.Count })), out problem);

    /// <summary>Reads kept changes that were in use at the start. They wait for the next one.</summary>
    private void ReadLate()
    {
        List<PendingAircraft>? kept = ReadPending(out _);
        if (kept is not null) _waiting.AddRange(kept);
        _pendingUnread = kept is null && File.Exists(PendingFile);
    }

    /// <summary>Puts kept changes back on the aircraft they belong to. Returns what to tell the user, or null.</summary>
    private string? TakeKeptChanges()
    {
        _keptTaken = true;
        List<PendingAircraft>? kept = ReadPending(out string? problem);
        if (kept is null)
        {
            _pendingUnread = File.Exists(PendingFile);
            return problem;
        }
        foreach (PendingAircraft p in kept)
        {
            AircraftEntry entry = All.FirstOrDefault(a => a.File.FullPath.Equals(p.File, StringComparison.OrdinalIgnoreCase))
                ?? new AircraftEntry(p.Name, new ResolvedPath(p.File, p.Folder, p.FromBase), [], null);
            OpenAircraft aircraft = Session.Open(entry);
            if (aircraft.Problem is null) Session.Resume(aircraft, p.Slots.Select(s => (s.Index, s.View, s.Name)));
            else _waiting.Add(p);
        }
        int n = Session.ChangedAircraft.Count;
        var said = new List<string>();
        if (n > 0) said.Add($"Changes to {n} aircraft are waiting to be applied.");
        if (_waiting.Count > 0) said.Add($"Changes to {string.Join(", ", _waiting.Select(w => w.Name))} are kept on, because the file could not be read.");
        return said.Count == 0 ? null : string.Join(" ", said);
    }

    /// <summary>Puts back the four views of a backup, and leaves the rest of the file as it is.</summary>
    public string RestoreViews(BackupEntry backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        WriteResult r = Backups.RestoreViews(backup, new ResolvedPath(backup.OriginalPath, backup.ResolvedDir, FromBase: false));
        string name = Path.GetFileNameWithoutExtension(backup.OriginalPath);
        return AfterRestore(backup, r, $"The views of {name} are as they were in the backup. BMS shows them after its next start.");
    }

    /// <summary>Puts a whole backup back, flight model included.</summary>
    public string RestoreWhole(BackupEntry backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        WriteResult r;
        try { r = Backups.Restore(backup); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { r = new WriteResult(false, e.Message, null); }
        string name = Path.GetFileNameWithoutExtension(backup.OriginalPath);
        return AfterRestore(backup, r, $"{name} is as it was in the backup. BMS shows it after its next start.");
    }

    private string AfterRestore(BackupEntry backup, WriteResult result, string done)
    {
        if (result.Written)
        {
            foreach (OpenAircraft a in Session.OpenedAircraft.Where(a => a.Entry.File.FullPath.Equals(backup.OriginalPath, StringComparison.OrdinalIgnoreCase)))
                Session.ReloadAndKeepChanges(a);
            // Also one that was not looked at yet, so that it is not taken for an update.
            // It may belong to another theater.
            RememberRestored(Session.Open(All.FirstOrDefault(a => a.File.FullPath.Equals(backup.OriginalPath, StringComparison.OrdinalIgnoreCase))
                ?? new AircraftEntry(Path.GetFileNameWithoutExtension(backup.OriginalPath), new ResolvedPath(backup.OriginalPath, backup.ResolvedDir, FromBase: false), [], null)));
            RecheckLost();
        }
        string said = result.Written ? done : $"Not restored: {result.RefusedBecause}";
        Say(said);
        return said;
    }
}
