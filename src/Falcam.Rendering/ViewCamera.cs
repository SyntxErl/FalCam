using System.Numerics;
using System.Windows.Media.Media3D;
using Falcam.Core.Camera;
using PerspectiveCamera = HelixToolkit.Wpf.SharpDX.PerspectiveCamera;

namespace Falcam.Rendering;

/// <summary>Points the renderer's camera where a TopGun camera points.</summary>
public static class ViewCamera
{
    /// <summary>Applies a view. The renderer measures its FOV vertically, so the picture's shape does not matter.</summary>
    public static void Apply(PerspectiveCamera camera, CameraPose pose)
    {
        ArgumentNullException.ThrowIfNull(camera);
        CameraFrame frame = CameraMath.Frame(pose);
        camera.CreateLeftHandSystem = false;
        camera.NearPlaneDistance = 0.1;
        camera.FarPlaneDistance = 5000;
        camera.Position = new Point3D(frame.Position.X, frame.Position.Y, -frame.Position.Z);
        camera.LookDirection = Flip(frame.Look);
        camera.UpDirection = Flip(frame.Up);
        camera.FieldOfView = CameraMath.VerticalFov(pose.Fov);
    }

    /// <summary>The renderer's z points backwards where a BMS model's points forwards.</summary>
    private static Vector3D Flip(Vector3 v) => new(v.X, v.Y, -v.Z);
}
