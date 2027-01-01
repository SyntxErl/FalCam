using System.Numerics;
using Falcam.Core.Camera;
using Falcam.Core.Files;
using Xunit;

namespace Falcam.Core.Tests.Camera;

public class CameraMathTests
{
    private const double Wide = 16 / 9.0;
    private static readonly CameraPose Ahead = new(0, 0, 0, 0, 0, 0, 60);

    private static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-5f, $"expected {expected}, got {actual}");

    private static void Near(Vector2 expected, Vector2? actual) =>
        Assert.True(actual is Vector2 a && Vector2.Distance(expected, a) < 1e-4f, $"expected {expected}, got {actual}");

    [Fact]
    public void ALevelCameraLooksForward()
    {
        CameraFrame f = CameraMath.Frame(Ahead);
        Near(new(0, 0, 1), f.Look);
        Near(new(0, 1, 0), f.Up);
    }

    [Fact]
    public void Heading90LooksRight() => Near(new(1, 0, 0), CameraMath.Frame(Ahead with { Heading = 90 }).Look);

    [Fact]
    public void PositiveTiltLooksUp()
    {
        CameraFrame f = CameraMath.Frame(Ahead with { Tilt = 90 });
        Near(new(0, 1, 0), f.Look);
        Near(new(0, 0, -1), f.Up);
    }

    [Fact]
    public void RollLeansTheTopToTheRight() => Near(new(1, 0, 0), CameraMath.Frame(Ahead with { Roll = 90 }).Up);

    [Fact]
    public void HeadingIsAppliedBeforeTiltAndRoll()
    {
        CameraFrame f = CameraMath.Frame(Ahead with { Heading = 90, Tilt = 30, Roll = 90 });
        Near(new(MathF.Cos(MathF.PI / 6), 0.5f, 0), f.Look);
        Near(new(0, 0, -1), f.Up);
    }

    [Fact]
    public void PositionUsesBmsAxes() => Near(new(-15.63f, 4.4f, -4.72f),
        CameraMath.Frame(CameraMath.ToPose(new(-4.72, -15.63, -4.4, 0, 45, 0, 60))).Position);

    [Fact]
    public void ConversionIsExactBothWays()
    {
        var v = new BmsView(19.38, -8.16, -3.77, -5, 135, 4.78, 60);
        CameraPose p = CameraMath.ToPose(v);
        Assert.Equal(new CameraPose(19.38, -8.16, 3.77, 135, -5, 4.78, 60), p);
        Assert.Equal(v, CameraMath.ToBms(p));
    }

    /// <summary>
    /// Half the picture's height, one foot in front of the camera. Measured in BMS 4.38.2 screenshots of
    /// the F-16CM-50 on 2026-12-30: 0.323 at 60 and 0.242 at 45.
    /// </summary>
    [Theory]
    [InlineData(60, 0.3235)]
    [InlineData(45, 0.2426)]
    [InlineData(180, 0.9705)]
    public void TheFovNumberSetsTheHeightOfThePicture(double fov, double halfHeight)
    {
        Assert.Equal(halfHeight, Math.Tan(CameraMath.VerticalFov(fov) * Math.PI / 360), 4);
        Near(new Vector2(0.5f, 0), CameraMath.Project(new(0, (float)CameraMath.HalfHeight(fov), 1), Ahead with { Fov = fov }, Wide));
    }

    [Fact]
    public void AWiderScreenShowsMoreAtTheSidesAndTheSameHeight()
    {
        var point = new Vector3(0.2f, 0.1f, 1);
        Vector2 normal = CameraMath.Project(point, Ahead, Wide)!.Value, wide = CameraMath.Project(point, Ahead, 64 / 27.0)!.Value;
        Assert.Equal(normal.Y, wide.Y, 5);
        Assert.Equal((normal.X - 0.5) * 0.75, wide.X - 0.5, 5);
    }

    [Fact]
    public void ARolledCameraTurnsThePictureTheOtherWay() =>
        // The camera's top points right, so a point on the right is at the top.
        Near(new Vector2(0.5f, 0), CameraMath.Project(
            new((float)CameraMath.HalfHeight(60), 0, 1), Ahead with { Roll = 90 }, Wide));

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(180)]
    [InlineData(400)]
    public void AnExtremeFovStillDrawsAndKeepsItsNumber(double fov)
    {
        CameraPose p = CameraMath.ToPose(new BmsView(0, 0, 0, 0, 0, 0, fov));
        Near(new Vector2(0.5f, 0.5f), CameraMath.Project(new(0, 0, 10), p, 1.6));
        Assert.InRange(CameraMath.VerticalFov(fov), 0.001, 179);
        Assert.Equal(fov, CameraMath.ToBms(p).Fov);
    }

    [Fact]
    public void APointBehindTheCameraHasNoPlace() => Assert.Null(CameraMath.Project(new(0, 0, -1), Ahead, 1.6));

    /// <summary>Measured on screenshots of BMS 4.38.2.</summary>
    [Theory]
    [InlineData(17.9657, -0.4897, 2.7889, 0.039)] [InlineData(19.38, -8.16, 3.77, 0.055)] [InlineData(37, -26, 4.1, 0.25)]
    public void BmsDrawsFromALittleCloserToTheAircraft(double forward, double right, double up, double closer)
    {
        var pose = new CameraPose(forward, right, up, 135, -5, 12, 89);
        CameraPose drawn = CameraMath.AsDrawn(pose);
        double Away(CameraPose p) => Math.Sqrt(p.Forward * p.Forward + p.Right * p.Right + p.Up * p.Up);
        Assert.InRange(Away(pose) - Away(drawn), closer - 0.005, closer + 0.005);
        Assert.Equal(pose.Right / pose.Forward, drawn.Right / drawn.Forward, 9);
        Assert.Equal((pose.Heading, pose.Tilt, pose.Roll, pose.Fov), (drawn.Heading, drawn.Tilt, drawn.Roll, drawn.Fov));
    }

    [Fact]
    public void TheCorrectionDoesNotGrowBeyondWhatWasMeasured()
    {
        Assert.Equal(200 * (1 - 0.00012 * 65), CameraMath.AsDrawn(new CameraPose(200, 0, 0, 180, 0, 0, 60)).Forward, 6);
    }
}
