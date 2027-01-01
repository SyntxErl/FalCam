using Falcam.Core.Camera;

namespace Falcam.App.Scene;

/// <summary>A camera being edited: where it started, where it is, and whether the mouse aims it.</summary>
internal sealed class CameraEdit(CameraPose start)
{
    internal CameraPose Start { get; } = start;

    internal CameraPose Pose { get; set; } = start;

    /// <summary>Whether the mouse is free. Everything else about the edit stays as it is.</summary>
    internal bool IsPaused { get; private set; }

    internal void Pause() => IsPaused = true;

    internal void Resume() => IsPaused = false;

    internal void Aim(double dx, double dy, double sensitivity, bool invertTilt)
    {
        if (!IsPaused) Pose = FlyControl.Aim(Pose, dx, dy, sensitivity, invertTilt);
    }

    /// <summary>The view that counts when the edit ends.</summary>
    internal CameraPose End(bool keep) => keep ? Pose : Start;
}
