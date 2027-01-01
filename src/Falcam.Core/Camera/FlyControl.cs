using System.Numerics;

namespace Falcam.Core.Camera;

/// <summary>The keys held down while flying.</summary>
[Flags]
public enum FlyKeys { None = 0, Forward = 1, Back = 2, Left = 4, Right = 8, Up = 16, Down = 32, RollLeft = 64, RollRight = 128 }

/// <summary>How keys, mouse and wheel move a camera.</summary>
public static class FlyControl
{
    public const double SlowestSpeed = 0.5, FastestSpeed = 500;

    private const double LongestFrame = 0.1, RollPerSecond = 45, SteepestTilt = 89.9;

    /// <summary>How far one mouse count turns at FOV 60, in degrees.</summary>
    private const double TurnPerCount = 0.05;

    private const double FineBelow = 10;

    /// <summary>
    /// Moves along the camera's own axes. A frame that took long counts as a short one, so a pause never
    /// throws the camera away.
    /// </summary>
    public static CameraPose Move(CameraPose p, FlyKeys keys, double seconds, double feetPerSecond)
    {
        double Along(FlyKeys plus, FlyKeys minus) => (keys.HasFlag(plus) ? 1 : 0) - (keys.HasFlag(minus) ? 1 : 0);

        seconds = Math.Clamp(seconds, 0, LongestFrame);
        double forward = Along(FlyKeys.Forward, FlyKeys.Back), right = Along(FlyKeys.Right, FlyKeys.Left), up = Along(FlyKeys.Up, FlyKeys.Down);
        double roll = Along(FlyKeys.RollRight, FlyKeys.RollLeft) * RollPerSecond * seconds;
        if (roll != 0) p = p with { Roll = HalfTurn(p.Roll + roll) };

        double length = Math.Sqrt(forward * forward + right * right + up * up);
        if (length == 0) return p;
        double step = feetPerSecond * seconds / length;
        CameraFrame f = CameraMath.Frame(p);
        Vector3 side = Vector3.Cross(f.Up, f.Look);
        double Sum(float look, float across, float high) => (forward * look + right * across + up * high) * step;
        return p with
        {
            Forward = p.Forward + Sum(f.Look.Z, side.Z, f.Up.Z),
            Right = p.Right + Sum(f.Look.X, side.X, f.Up.X),
            Up = p.Up + Sum(f.Look.Y, side.Y, f.Up.Y),
        };
    }

    /// <summary>
    /// Turns by a mouse movement. The picture follows the mouse whatever the roll, and turning is as much
    /// finer as the picture is narrower.
    /// </summary>
    public static CameraPose Aim(CameraPose p, double dx, double dy, double sensitivity, bool invertTilt)
    {
        double turn = TurnPerCount * sensitivity * CameraMath.HalfHeight(p.Fov) / CameraMath.HalfHeight(60);
        double right = dx * turn, up = (invertTilt ? dy : -dy) * turn;
        (double s, double c) = Math.SinCos(p.Roll * Math.PI / 180);

        // Looking steeply up or down, the same turn takes more heading.
        double level = Math.Max(Math.Cos(p.Tilt * Math.PI / 180), 0.05);
        return p with
        {
            Heading = HalfTurn(p.Heading + (right * c + up * s) / level),
            Tilt = Math.Clamp(p.Tilt + up * c - right * s, -SteepestTilt, SteepestTilt),
        };
    }

    /// <summary>One notch away from the user narrows the picture: by 1, or by 0.1 below 10.</summary>
    public static double WheelFov(double fov, int notches)
    {
        for (int i = 0; i < Math.Abs(notches); i++)
        {
            if (notches > 0) fov = fov <= FineBelow ? fov - 0.1 : Math.Max(fov - 1, FineBelow);
            else fov = fov < FineBelow ? Math.Min(fov + 0.1, FineBelow) : fov + 1;
            fov = Math.Clamp(Math.Round(fov, 4), CameraMath.MinFov, CameraMath.MaxFov);
        }
        return fov;
    }

    public static double WheelSpeed(double speed, int notches) =>
        Math.Clamp(speed * Math.Pow(1.25, notches), SlowestSpeed, FastestSpeed);

    /// <summary>A speed, in feet per second, that crosses an aircraft of this size in about four seconds.</summary>
    public static double StartSpeed(double modelRadius) => Math.Clamp(modelRadius / 2, 5, 200);

    private static double HalfTurn(double degrees)
    {
        degrees %= 360;
        return degrees > 180 ? degrees - 360 : degrees < -180 ? degrees + 360 : degrees;
    }
}
