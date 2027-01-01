using System.Numerics;
using Falcam.Core.Files;

namespace Falcam.Core.Camera;

/// <summary>
/// Places a TopGun camera the way BMS does. The angles, their order and the FOV rule were read from
/// the game program and checked against screenshots.
/// </summary>
public static class CameraMath
{
    /// <summary>The range of FOV numbers FalCam lets the user set.</summary>
    public const double MinFov = 1, MaxFov = 180;

    /// <summary>
    /// What BMS multiplies half the FOV by to get half the picture's height. It takes the angle in
    /// radians for its own tangent, so the number in the file is not a true angle: 60 is about 36
    /// degrees high, and about 60 degrees wide on a 16:9 screen.
    /// </summary>
    private const double HeightPerFov = 0.6178571581840515;

    /// <summary>The narrowest picture drawn. BMS takes 0, which shows nothing.</summary>
    private const double NarrowestDrawn = 0.0625;

    /// <summary>A view from an aircraft file in the user's terms.</summary>
    public static CameraPose ToPose(BmsView v) => new(v.X, v.Y, -v.Z, v.Pitch, v.Yaw, v.Roll, v.Fov);

    /// <summary>The user's numbers as an aircraft file holds them.</summary>
    public static BmsView ToBms(CameraPose p) => new(p.Forward, p.Right, -p.Up, p.Tilt, p.Heading, p.Roll, p.Fov);

    /// <summary>
    /// Where BMS really draws a view from: a little closer to the aircraft's origin than its file says, by a
    /// share that grows with the distance. Measured on screenshots, 17 to 61 ft away; its cause in the game
    /// is not known, so it does not grow any further beyond that.
    /// </summary>
    public static CameraPose AsDrawn(CameraPose p)
    {
        const double sharePerFoot = 0.00012, measuredTo = 65;
        double away = Math.Sqrt(p.Forward * p.Forward + p.Right * p.Right + p.Up * p.Up);
        double keep = 1 - sharePerFoot * Math.Min(away, measuredTo);
        return p with { Forward = p.Forward * keep, Right = p.Right * keep, Up = p.Up * keep };
    }

    /// <summary>The same view from the other side of the aircraft.</summary>
    public static CameraPose Mirror(CameraPose p) => p with { Right = 0 - p.Right, Heading = 0 - p.Heading, Roll = 0 - p.Roll };

    /// <summary>Position and directions in the model's axes: heading first, then tilt, then roll.</summary>
    public static CameraFrame Frame(CameraPose p)
    {
        (double sh, double ch) = SinCos(p.Heading);
        (double st, double ct) = SinCos(p.Tilt);
        (double sr, double cr) = SinCos(p.Roll);

        // In the aircraft's axes, x forward, y right, z down.
        double downX = cr * st * ch + sr * sh;
        double downY = cr * st * sh - sr * ch;
        double downZ = cr * ct;
        return new CameraFrame(
            ToModel(p.Forward, p.Right, -p.Up),
            ToModel(ct * ch, ct * sh, -st),
            ToModel(-downX, -downY, -downZ));
    }

    /// <summary>
    /// Half the height of what a camera sees one foot in front of it. The width follows from the screen's
    /// shape, so a wider screen shows more at the sides and the same height.
    /// </summary>
    public static double HalfHeight(double fov) => HeightPerFov * Radians(Math.Max(fov, NarrowestDrawn)) / 2;

    /// <summary>The true angle from the bottom to the top of the picture, in degrees.</summary>
    public static double VerticalFov(double fov) => 2 * Math.Atan(HalfHeight(fov)) * 180 / Math.PI;

    /// <summary>
    /// Where a point in the model's axes appears: 0..1 from the picture's top left, beyond that when
    /// outside it, and null when it is behind the camera.
    /// </summary>
    public static Vector2? Project(Vector3 point, CameraPose p, double aspect)
    {
        CameraFrame f = Frame(p);
        Vector3 to = point - f.Position;
        double depth = Vector3.Dot(to, f.Look);
        if (depth <= 1e-6) return null;

        double half = HalfHeight(p.Fov) * depth;
        double right = Vector3.Dot(to, Vector3.Cross(f.Up, f.Look)), up = Vector3.Dot(to, f.Up);
        return new Vector2((float)(0.5 + right / half / aspect / 2), (float)(0.5 - up / half / 2));
    }

    private static Vector3 ToModel(double x, double y, double z) => new((float)y, (float)-z, (float)x);

    private static (double Sin, double Cos) SinCos(double degrees) => Math.SinCos(Radians(degrees));

    private static double Radians(double degrees) => degrees * Math.PI / 180;
}
