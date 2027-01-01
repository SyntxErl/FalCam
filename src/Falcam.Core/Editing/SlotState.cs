using Falcam.Core.Data;
using Falcam.Core.Files;

namespace Falcam.Core.Editing;

/// <summary>One of an aircraft's four places.</summary>
/// <param name="Index">0 to 3.</param>
/// <param name="View">What it holds now, applied or not.</param>
/// <param name="InFile">What the aircraft file holds.</param>
/// <param name="Name">What FalCam calls it.</param>
public sealed record SlotState(int Index, BmsView View, BmsView InFile, string Name)
{
    /// <summary>Whether applying would change the file.</summary>
    public bool IsChanged => !View.IsSameAs(InFile);
}

/// <summary>An aircraft that was opened since FalCam started, with what was changed on it.</summary>
public sealed class OpenAircraft
{
    internal OpenAircraft(AircraftEntry entry) => Entry = entry;

    public AircraftEntry Entry { get; }

    /// <summary>Why its views cannot be edited, or null.</summary>
    public string? Problem { get; internal set; }

    /// <summary>The file's bytes when it was last read or written. Empty when it could not be read.</summary>
    public byte[] Opened { get; internal set; } = [];

    /// <summary>The four slots; none when the file could not be read.</summary>
    public IReadOnlyList<SlotState> Slots { get; internal set; } = [];

    public bool IsChanged => Slots.Any(s => s.IsChanged);

    /// <summary>What the file says beside each view.</summary>
    internal IReadOnlyList<string?> Comments { get; set; } = [];

    /// <summary>The views before FalCam first changed the file.</summary>
    internal IReadOnlyList<BmsView> Original { get; set; } = [];

    /// <summary>Whether that comes from a backup, and is not only what the file holds now.</summary>
    internal bool KnowsStock { get; set; }

    /// <summary>Names given by the user since the file was read, by slot.</summary>
    internal string?[] Given { get; set; } = new string?[BmsView.Count];
}
