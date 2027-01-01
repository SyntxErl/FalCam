namespace Falcam.Core.Files;

/// <summary>
/// One TopGun view, with the numbers and names BMS uses in an aircraft file: feet forward, right and
/// down from the aircraft, and degrees. BMS calls the heading "pitch" and the tilt "yaw".
/// </summary>
public readonly record struct BmsView(double X, double Y, double Z, double Yaw, double Pitch, double Roll, double Fov)
{
    /// <summary>How many views every aircraft file holds.</summary>
    public const int Count = 4;

    private const double UnusedX = 999;

    /// <summary>The placeholder BMS ships in slots that hold no view.</summary>
    public static BmsView Unused { get; } = new(UnusedX, 0, 0, 0, 0, 0, 0);

    /// <summary>Whether BMS skips this slot. It looks at x alone.</summary>
    public bool IsUnused => X == UnusedX;

    /// <summary>Whether two views would be written as the same numbers.</summary>
    public bool IsSameAs(BmsView other) => Near(X, other.X) && Near(Y, other.Y) && Near(Z, other.Z) &&
        Near(Yaw, other.Yaw) && Near(Pitch, other.Pitch) && Near(Roll, other.Roll) && Near(Fov, other.Fov);

    private static bool Near(double a, double b) => Math.Abs(a - b) < 0.0001;
}
