using Falcam.Core.Library;

namespace Falcam.Core.Setup;

/// <summary>
/// Remembers how each aircraft was last shown, in the user's folder. A file in use for a moment costs
/// nothing: what is new waits in memory for the next time.
/// </summary>
public sealed class SetupStore(string folder)
{
    private readonly string _path = Path.Combine(folder, "setups.json");
    private readonly Dictionary<string, AircraftSetup> _new = [];
    private Dictionary<string, AircraftSetup>? _read;

    /// <summary>What went wrong the last time, or null.</summary>
    public string? Problem { get; private set; }

    /// <summary>Reads the file and says what was wrong with it, or null.</summary>
    public string? Check()
    {
        Read();
        return Problem;
    }

    public AircraftSetup? Get(string theater, string aircraft)
    {
        string key = Key(theater, aircraft);
        return _new.GetValueOrDefault(key) ?? Read()?.GetValueOrDefault(key);
    }

    public void Put(string theater, string aircraft, AircraftSetup setup)
    {
        _new[Key(theater, aircraft)] = setup;
        if (Read() is not { } all) return;
        foreach ((string key, AircraftSetup s) in _new) all[key] = s;
        try
        {
            JsonFile.Write(_path, all);
            _new.Clear();
            Problem = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Problem = $"setups.json could not be saved: {e.Message}";
        }
    }

    /// <summary>What the file holds, or null when it cannot be read at the moment.</summary>
    private Dictionary<string, AircraftSetup>? Read()
    {
        if (_read is not null) return _read;
        var read = JsonFile.Read<Dictionary<string, AircraftSetup>>(_path, all => all.Values.All(s => s?.IsWhole == true), out string? problem);
        Problem = problem;
        return read is null && problem is not null && File.Exists(_path) ? null : _read = read ?? [];
    }

    private static string Key(string theater, string aircraft) => $"{theater}|{aircraft}".ToUpperInvariant();
}
