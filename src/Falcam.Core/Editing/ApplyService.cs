using Falcam.Core.Files;
using Falcam.Core.Install;

namespace Falcam.Core.Editing;

/// <summary>An aircraft that would be written.</summary>
/// <param name="Aircraft">The aircraft.</param>
/// <param name="Changed">The slots that differ from its file.</param>
/// <param name="AlsoUsedBy">Other vehicles that fly with the same file, and so change too.</param>
/// <param name="ChangesBaseBms">Whether an add-on theater borrows this file, so that base BMS changes too.</param>
public sealed record ApplyItem(OpenAircraft Aircraft, IReadOnlyList<SlotState> Changed, IReadOnlyList<string> AlsoUsedBy, bool ChangesBaseBms);

/// <summary>What became of one aircraft.</summary>
/// <param name="Aircraft">The aircraft.</param>
/// <param name="Written">Whether its file now holds the changes.</param>
/// <param name="Problem">Why it was not written, or what went wrong afterwards; null when all is well.</param>
/// <param name="Backup">The file as it was before.</param>
/// <param name="FileChanged">Whether the file on disk is no longer the one that was opened.</param>
public sealed record ApplyResult(OpenAircraft Aircraft, bool Written, string? Problem, BackupEntry? Backup, bool FileChanged);

/// <summary>Writes what the user changed into the BMS files.</summary>
public sealed class ApplyService(EditSession session, SafeWriter writer, AppliedStore applied, bool isBaseTheater)
{
    /// <summary>Everything there is to apply.</summary>
    public IReadOnlyList<ApplyItem> Plan() => session.ChangedAircraft.Select(a => new ApplyItem(
        a, a.Slots.Where(s => s.IsChanged).ToList(),
        a.Entry.Models.Select(m => m.Name).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(n => !n.Equals(a.Entry.Name, StringComparison.OrdinalIgnoreCase)).ToList(),
        !isBaseTheater && a.Entry.File.FromBase)).ToList();

    /// <summary>Writes each aircraft on its own: one that fails keeps its changes and does not stop the rest.</summary>
    public IReadOnlyList<ApplyResult> Apply(IReadOnlyList<ApplyItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items.Select(i => Apply(i.Aircraft)).ToList();
    }

    private ApplyResult Apply(OpenAircraft a)
    {
        byte[] content;
        try { content = AircraftViews.Parse(a.Opened).WithViews(a.Slots.Select(s => s.View).ToList()); }
        catch (Exception e) when (e is ViewFormatException or ArgumentException or InvalidOperationException)
        {
            return new ApplyResult(a, false, e.Message, null, false);
        }

        WriteResult r = writer.Write(a.Entry.File, content, a.Opened);
        if (!r.Written) return new ApplyResult(a, false, r.RefusedBecause, r.Backup, r.HasChanged);

        IReadOnlyList<AppliedSlot> now = session.ToRemember(a);
        session.WasWritten(a, content);
        string? problem = null;
        try { applied.Record(a.Entry.File.FullPath, now); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problem = $"The views are applied, but their names could not be saved: {e.Message}";
        }
        return new ApplyResult(a, true, problem, r.Backup, false);
    }
}
