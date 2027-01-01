using System.Numerics;

namespace Falcam.Core.Camera;

/// <summary>The lines that show a camera standing in the scene, in a model's axes.</summary>
public static class WireframeShape
{
    /// <summary>Wider pictures than this are drawn as if they were this wide, so they do not fill the scene.</summary>
    private const double WidestDrawn = 100;

    /// <summary>
    /// A small body, a frame of the picture's shape in front of it, and a mark above the frame.
    /// </summary>
    /// <param name="p">The camera.</param>
    /// <param name="aspect">The picture's width over its height.</param>
    /// <param name="size">How far the frame stands from the camera, in feet.</param>
    public static IReadOnlyList<(Vector3 From, Vector3 To)> Of(CameraPose p, double aspect, double size)
    {
        CameraFrame f = CameraMath.Frame(p);
        Vector3 right = Vector3.Cross(f.Up, f.Look);
        float s = (float)size, h = (float)(CameraMath.HalfHeight(Math.Min(p.Fov, WidestDrawn)) * size), w = (float)(h * aspect);
        Vector3 At(float x, float y, float z) => f.Position + right * x + f.Up * y + f.Look * z;

        Vector3[] frame = [At(-w, h, s), At(w, h, s), At(w, -h, s), At(-w, -h, s)];
        var lines = new List<(Vector3, Vector3)>();
        for (int i = 0; i < 4; i++)
        {
            lines.Add((f.Position, frame[i]));
            lines.Add((frame[i], frame[(i + 1) % 4]));
        }

        float mark = 0.12f * s;
        lines.Add((At(-mark, h, s), At(0, h + 1.5f * mark, s)));
        lines.Add((At(mark, h, s), At(0, h + 1.5f * mark, s)));

        // The body stands behind the point the camera sees from, and never lower than the frame.
        float b = Math.Min(0.14f * s, Math.Max(h, 0.05f * s)), back = -0.45f * s;
        Vector3[] near = [At(-b, b, 0), At(b, b, 0), At(b, -b, 0), At(-b, -b, 0)];
        Vector3[] far = [At(-b, b, back), At(b, b, back), At(b, -b, back), At(-b, -b, back)];
        for (int i = 0; i < 4; i++)
        {
            lines.Add((near[i], near[(i + 1) % 4]));
            lines.Add((far[i], far[(i + 1) % 4]));
            lines.Add((near[i], far[i]));
        }
        return lines;
    }
}
