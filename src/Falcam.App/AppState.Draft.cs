using System.IO;
using Falcam.Core.Files;
using Falcam.Core.Library;

namespace Falcam.App;

/// <summary>A view that is still being framed or named, as it is kept for the case that FalCam is stopped.</summary>
/// <param name="What">What it is, as said in a sentence.</param>
/// <param name="View">Its numbers.</param>
/// <param name="Theater">The theater it is framed in.</param>
/// <param name="File">The aircraft's file.</param>
/// <param name="Slot">The slot that is being changed, or null.</param>
/// <param name="LibraryView">The library view that is being changed, or null.</param>
public sealed record Draft(string What, BmsView View, string Theater, string File, int? Slot, Guid? LibraryView);

/// <summary>Keeping unfinished work on disk while FalCam runs.</summary>
public sealed partial class AppState
{
    private readonly List<Draft> _offered = [];
    private Draft? _drafted;
    private bool _changesUnsaved, _saidUnsaved, _draftsUnread;

    private string DraftFile => Path.Combine(UserFolder, "draft.json");

    /// <summary>A view that was open when FalCam was stopped, or null.</summary>
    public Draft? Offered => _offered.Count > 0 ? _offered[0] : null;

    /// <summary>
    /// Writes what has changed since the last call: changes that are not applied, and the view being framed.
    /// Called once a second.
    /// </summary>
    /// <param name="open">The view being framed or named, or null.</param>
    public void SaveUnfinished(Draft? open)
    {
        if (Session is null) return;
        string? problem = null;
        if (_changesUnsaved)
        {
            problem = KeepForLater(leaving: false);
            // What could not be written is tried again in a second.
            _changesUnsaved = problem is not null;
        }
        if (open != _drafted)
        {
            Draft? before = _drafted;
            _drafted = open;
            if (WriteDrafts() is string why) (problem, _drafted) = (why, before);
        }
        if (problem is null || _saidUnsaved) return;
        _saidUnsaved = true;
        Say($"Unfinished work cannot be saved: {problem}");
    }

    /// <summary>Takes the view offered after a crash; from then on it is the user's again to keep or to drop.</summary>
    public Draft? TakeOffered()
    {
        Draft? first = Offered;
        if (first is null) return null;
        _offered.RemoveAt(0);
        WriteDrafts();
        return first;
    }

    /// <summary>Puts a view back that was taken but could not be opened.</summary>
    internal void OfferAgain(Draft d)
    {
        _offered.Insert(0, d);
        WriteDrafts();
        Changed?.Invoke();
    }

    /// <summary>FalCam closes as it should: nothing is unfinished. An offer nobody answered stays.</summary>
    public void ForgetDrafts()
    {
        _drafted = null;
        WriteDrafts();
    }

    private void ReadDrafts()
    {
        List<Draft>? kept = JsonFile.Read<List<Draft>>(DraftFile, all => all.All(d => d is { What: not null, Theater: not null, File: not null, Slot: null or (>= 0 and < BmsView.Count) }), out _);
        if (kept is not null)
        {
            _offered.Clear();
            _offered.AddRange(kept);
        }
        _draftsUnread = kept is null && File.Exists(DraftFile);
    }

    private string? WriteDrafts()
    {
        try
        {
            // It was in use at the start. What it holds is not to be written over.
            if (_draftsUnread) ReadDrafts();
            if (_draftsUnread) return "draft.json is in use.";
            List<Draft> all = _drafted is null ? _offered : [.. _offered, _drafted];
            if (all.Count > 0) JsonFile.Write(DraftFile, all);
            else File.Delete(DraftFile);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return e.Message; }
    }
}
