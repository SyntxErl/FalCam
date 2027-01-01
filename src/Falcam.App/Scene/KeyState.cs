using Falcam.Core.Camera;

namespace Falcam.App.Scene;

/// <summary>
/// Which flying keys are held. Keys are known by their place on the keyboard, so they are the same
/// fingers on every layout.
/// </summary>
internal sealed class KeyState
{
    /// <summary>Scan codes: the places of W, S, A, D, Q, E, both Shifts and Ctrl on a QWERTY keyboard.</summary>
    private static readonly Dictionary<int, FlyKeys> Places = new()
    {
        [0x11] = FlyKeys.Forward, [0x1F] = FlyKeys.Back, [0x1E] = FlyKeys.Left, [0x20] = FlyKeys.Right,
        [0x10] = FlyKeys.RollLeft, [0x12] = FlyKeys.RollRight, [0x2A] = FlyKeys.Up, [0x36] = FlyKeys.Up, [0x1D] = FlyKeys.Down,
    };

    private readonly HashSet<int> _down = [];

    internal FlyKeys Held => _down.Aggregate(FlyKeys.None, (all, code) => all | Places[code]);

    /// <summary>Notes a key going down. False when it is not a flying key.</summary>
    internal bool Press(int scanCode)
    {
        if (!Places.ContainsKey(scanCode)) return false;
        _down.Add(scanCode);
        return true;
    }

    internal bool Release(int scanCode) => _down.Remove(scanCode);

    /// <summary>Lets go of everything. Windows does not report keys released in another program.</summary>
    internal void Clear() => _down.Clear();
}
