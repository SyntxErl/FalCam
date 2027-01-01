using System.Numerics;

namespace Falcam.Core.Camera;

/// <summary>
/// A view as the user sees it: feet from the aircraft and degrees. Heading 0 looks forward and
/// grows to the right; tilt is positive upwards. The FOV is BMS's own number; <see cref="CameraMath.HalfHeight"/> says
/// what it shows.
/// </summary>
public readonly record struct CameraPose(
    double Forward, double Right, double Up, double Heading, double Tilt, double Roll, double Fov);

/// <summary>Where a camera is and how it is turned, in a BMS model's axes: x right, y up, z forward.</summary>
public readonly record struct CameraFrame(Vector3 Position, Vector3 Look, Vector3 Up);
