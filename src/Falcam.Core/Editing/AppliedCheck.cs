using Falcam.Core.Data;
using Falcam.Core.Files;
using Falcam.Core.Install;

namespace Falcam.Core.Editing;

/// <summary>An aircraft whose file no longer holds what the user applied.</summary>
/// <param name="Entry">The aircraft.</param>
/// <param name="Mine">The user's view for each slot that lost it, null for the others.</param>
public sealed record LostViews(AircraftEntry Entry, IReadOnlyList<AppliedSlot?> Mine);

/// <summary>What to compare for one aircraft.</summary>
public sealed record AppliedFile(AircraftEntry Entry, AppliedSet Applied, string? FirstCopy);

/// <summary>Finds views that something else replaced after FalCam applied them, usually a BMS update.</summary>
public static class AppliedCheck
{
    /// <summary>The aircraft that were applied to. Quick, for the thread that owns the stores.</summary>
    public static IReadOnlyList<AppliedFile> ToCheck(IEnumerable<AircraftEntry> aircraft, AppliedStore applied, BackupStore backups)
    {
        ArgumentNullException.ThrowIfNull(aircraft);
        ArgumentNullException.ThrowIfNull(applied);
        ArgumentNullException.ThrowIfNull(backups);
        return aircraft.Where(a => a.Problem is null).Select(a => (Entry: a, Set: applied.Get(a.File.FullPath))).Where(a => a.Set is not null)
            .Select(a => new AppliedFile(a.Entry, a.Set!, backups.First(a.Entry.File.FullPath)?.CopyPath)).ToList();
    }

    /// <summary>Reads the files and gives those that lost a view of the user's. Any thread.</summary>
    public static IReadOnlyList<LostViews> Find(IReadOnlyList<AppliedFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var lost = new List<LostViews>();
        foreach (AppliedFile f in files)
        {
            if (Views(f.Entry.File.FullPath) is not { } now) continue;
            IReadOnlyList<BmsView>? first = f.Applied.Slots.Any(s => s.Mine is null) && f.FirstCopy is not null ? Views(f.FirstCopy) : null;
            List<AppliedSlot?> mine = f.Applied.Slots.Select((s, i) => (s.Mine ?? (first is null || !first[i].IsSameAs(s.View))) && !now[i].IsSameAs(s.View) ? s : null).ToList();
            if (mine.Any(m => m is not null)) lost.Add(new LostViews(f.Entry, mine));
        }
        return lost;
    }

    /// <summary>Accepts what the file holds now, so that it is not asked about again.</summary>
    /// <exception cref="IOException">It could not be remembered.</exception>
    /// <exception cref="UnauthorizedAccessException">It could not be remembered.</exception>
    public static void KeepFile(LostViews lost, AppliedStore applied)
    {
        ArgumentNullException.ThrowIfNull(lost);
        ArgumentNullException.ThrowIfNull(applied);
        string file = lost.Entry.File.FullPath;
        if (applied.Get(file) is not AppliedSet set || Views(file) is not { } now) return;
        applied.Record(file, set.Slots.Select((s, i) => lost.Mine[i] is null ? s : new AppliedSlot(now[i], $"Slot {i + 1}", false)).ToList());
    }

    private static IReadOnlyList<BmsView>? Views(string file)
    {
        try { return AircraftViews.Parse(File.ReadAllBytes(file)).Views; }
        catch (Exception e) when (e is ViewFormatException or IOException or UnauthorizedAccessException) { return null; }
    }
}
