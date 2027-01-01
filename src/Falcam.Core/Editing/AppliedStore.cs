using Falcam.Core.Files;
using Falcam.Core.Library;

namespace Falcam.Core.Editing;

/// <summary>A slot as FalCam last wrote it.</summary>
/// <param name="View">Its view.</param>
/// <param name="Name">Its name.</param>
/// <param name="Mine">Whether the user put it there, and not BMS; null in files from before this was noted.</param>
public sealed record AppliedSlot(BmsView View, string Name, bool? Mine = null);

/// <summary>The four slots of an aircraft file as FalCam last wrote them.</summary>
public sealed record AppliedSet(DateTimeOffset When, IReadOnlyList<AppliedSlot> Slots);

/// <summary>
/// Remembers what was applied, because BMS files hold no names. Kept in the user's folder.
/// </summary>
public sealed class AppliedStore(string folder)
{
    private readonly string _path = Path.Combine(folder, "applied.json");
    private Dictionary<string, AppliedSet>? _sets;

    /// <summary>What was wrong with the file when it was read, or null.</summary>
    public string? Problem { get; private set; }

    /// <summary>What was last applied to a file, or null.</summary>
    public AppliedSet? Get(string aircraftFile) => Sets().GetValueOrDefault(Key(aircraftFile));

    /// <summary>Remembers what has just been applied.</summary>
    /// <exception cref="IOException">It could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">It could not be written.</exception>
    public void Record(string aircraftFile, IReadOnlyList<SlotState> slots) =>
        Record(aircraftFile, slots.Select(s => new AppliedSlot(s.View, s.Name)).ToList());

    /// <summary>Remembers what a file holds.</summary>
    /// <exception cref="IOException">It could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">It could not be written.</exception>
    public void Record(string aircraftFile, IReadOnlyList<AppliedSlot> slots)
    {
        ArgumentNullException.ThrowIfNull(slots);
        Dictionary<string, AppliedSet> sets = Sets();
        // Writing now would replace every name in a file that is only locked for a moment.
        if (_sets is null) throw new IOException(Problem);
        sets[Key(aircraftFile)] = new AppliedSet(DateTimeOffset.Now, slots);
        JsonFile.Write(_path, sets);
    }

    private Dictionary<string, AppliedSet> Sets()
    {
        if (_sets is not null) return _sets;
        Dictionary<string, AppliedSet>? read = JsonFile.Read<Dictionary<string, AppliedSet>>(_path, all => all.Values.All(IsWhole), out string? problem);
        Problem = problem ?? Problem;
        // A file that is there but cannot be read now is tried again the next time.
        if (read is null && problem is not null && File.Exists(_path)) return [];
        return _sets = read ?? [];
    }

    private static bool IsWhole(AppliedSet? set) =>
        set?.Slots is { Count: BmsView.Count } slots && slots.All(s => s?.Name is not null);

    private static string Key(string file) => Path.GetFullPath(file).ToUpperInvariant();
}
