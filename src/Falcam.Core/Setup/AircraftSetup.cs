namespace Falcam.Core.Setup;

/// <summary>What hangs on a station.</summary>
/// <param name="Station">The station's number.</param>
/// <param name="Weapon">The weapon's number in the database it was chosen from.</param>
/// <param name="Name">Its name, which outlives its number.</param>
/// <param name="Count">How many.</param>
public sealed record Load(int Station, int Weapon, string Name, int Count);

/// <summary>How an aircraft is shown: its states and what hangs on it. BMS never sees it.</summary>
public sealed record AircraftSetup(AircraftStates States, IReadOnlyList<Load> Loads)
{
    /// <summary>In flight and with nothing on it.</summary>
    public static AircraftSetup Plain { get; } = new(AircraftStates.InFlight, []);

    /// <summary>Whether nothing is missing after it was read from a file.</summary>
    internal bool IsWhole => States?.Values is not null && Loads is not null && Loads.All(l => l?.Name is not null);

    public bool Equals(AircraftSetup? other) => other is not null && States.Equals(other.States) && Loads.SequenceEqual(other.Loads);

    public override int GetHashCode() => Loads.Aggregate(States.GetHashCode(), HashCode.Combine);
}
