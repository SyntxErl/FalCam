using System.IO;
using Falcam.Core.Editing;

namespace Falcam.App;

/// <summary>Noticing that a BMS update, or anything else, replaced the user's views.</summary>
public sealed partial class AppState
{
    /// <summary>The aircraft of this theater that no longer hold what was applied to them.</summary>
    public IReadOnlyList<LostViews> Lost { get; private set; } = [];

    /// <summary>Compares every file FalCam wrote with what it wrote there.</summary>
    public async Task LookForLostAsync()
    {
        IReadOnlyList<AppliedFile> files = AppliedCheck.ToCheck(All, Applied, Backups);
        IReadOnlyList<LostViews> lost = files.Count == 0 ? [] : await Task.Run(() => AppliedCheck.Find(files));
        // A slot that is being changed anyway is the user's concern already.
        Lost = lost.Where(l => Session.Open(l.Entry) is { Problem: null } a && l.Mine.Where((m, i) => m is not null && !a.Slots[i].IsChanged).Any()).ToList();
        Changed?.Invoke();
    }

    /// <summary>Looks again at the aircraft of the notice, after their files were written.</summary>
    private void RecheckLost()
    {
        if (Lost.Count > 0) Lost = AppliedCheck.Find(AppliedCheck.ToCheck(Lost.Select(l => l.Entry), Applied, Backups));
    }

    /// <summary>Puts the user's views back on the aircraft that lost them. Nothing is written yet.</summary>
    public void ReapplyMine()
    {
        RecheckLost();
        IReadOnlyList<LostViews> lost = Lost;
        Lost = [];
        // FalCam read these files before they were replaced, perhaps.
        foreach (LostViews l in lost) Session.ReloadAndKeepChanges(Session.Open(l.Entry));
        Do(Session.PutBack(lost));
    }

    /// <summary>Accepts the files as they are now.</summary>
    public void KeepTheFiles()
    {
        RecheckLost();
        IReadOnlyList<LostViews> lost = Lost;
        Lost = [];
        if (lost.Count == 0) { Say(""); return; }
        try
        {
            foreach (LostViews l in lost) AppliedCheck.KeepFile(l, Applied);
            Say(lost.Count == 1 ? $"{lost[0].Entry.Name} keeps the views in its file." : $"{lost.Count} aircraft keep the views in their files.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say($"This could not be remembered: {e.Message}"); }
    }

    /// <summary>After the user restored a file, what it holds is what they want there.</summary>
    private void RememberRestored(OpenAircraft a)
    {
        if (a.Problem is not null || Applied.Get(a.Entry.File.FullPath) is null) return;
        try { Applied.Record(a.Entry.File.FullPath, Session.InFile(a)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // At worst it is asked about at the next start.
    }
}
