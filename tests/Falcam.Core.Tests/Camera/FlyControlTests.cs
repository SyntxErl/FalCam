using System.Numerics;
using Falcam.Core.Camera;
using Xunit;

namespace Falcam.Core.Tests.Camera;

public class FlyControlTests
{
    private static readonly CameraPose Still = new(0, 0, 0, 0, 0, 0, 60);

    private static double Length(CameraPose p) => Math.Sqrt(p.Forward * p.Forward + p.Right * p.Right + p.Up * p.Up);

    private static CameraPose Fly(CameraPose p, FlyKeys keys) => FlyControl.Move(p, keys, 0.1, 100);

    [Fact]
    public void ForwardFollowsWhereTheCameraLooks()
    {
        CameraPose p = Fly(Still with { Heading = 90 }, FlyKeys.Forward);
        Assert.Equal(10, p.Right, 4);
        Assert.Equal(0, p.Forward, 4);
        Assert.Equal(10, Fly(Still with { Tilt = 90 }, FlyKeys.Forward).Up, 4);
    }

    [Theory]
    [InlineData(FlyKeys.Back, -10, 0, 0)]
    [InlineData(FlyKeys.Left, 0, -10, 0)]
    [InlineData(FlyKeys.Right, 0, 10, 0)]
    [InlineData(FlyKeys.Up, 0, 0, 10)]
    [InlineData(FlyKeys.Down, 0, 0, -10)]
    public void EachKeyMovesItsWay(FlyKeys key, double forward, double right, double up)
    {
        CameraPose p = Fly(Still, key);
        Assert.Equal(forward, p.Forward, 4); Assert.Equal(right, p.Right, 4); Assert.Equal(up, p.Up, 4);
    }

    [Fact]
    public void UpIsTheCamerasOwnUp() => Assert.Equal(10, Fly(Still with { Roll = 90 }, FlyKeys.Up).Right, 4);

    [Fact]
    public void DiagonalIsNotFaster() => Assert.Equal(10, Length(Fly(Still, FlyKeys.Forward | FlyKeys.Right | FlyKeys.Up)), 4);

    [Fact]
    public void OppositeKeysCancel() =>
        Assert.Equal(Still, Fly(Still, FlyKeys.Forward | FlyKeys.Back | FlyKeys.RollLeft | FlyKeys.RollRight));

    [Fact]
    public void ALongFrameDoesNotJump() => Assert.Equal(10, FlyControl.Move(Still, FlyKeys.Forward, 5, 100).Forward, 4);

    [Fact]
    public void RollingTurnsAtItsOwnRate()
    {
        Assert.Equal(4.5, Fly(Still, FlyKeys.RollRight).Roll, 6);
        Assert.Equal(-4.5, FlyControl.Move(Still, FlyKeys.RollLeft, 0.1, 1).Roll, 6);
        Assert.Equal(-178, Fly(Still with { Roll = 177.5 }, FlyKeys.RollRight).Roll, 6);
    }

    /// <summary>What the camera pointed at must move against the mouse, in the picture, at any roll and tilt.</summary>
    [Theory]
    [InlineData(0, 0)] [InlineData(90, 0)] [InlineData(180, 0)] [InlineData(-30, 0)] [InlineData(25, 60)] [InlineData(0, -70)]
    public void TheSceneMovesAgainstTheMouse(double roll, double tilt)
    {
        CameraPose p = Still with { Roll = roll, Tilt = tilt, Heading = 40 };
        Vector3 target = CameraMath.Frame(p).Look * 10;
        Vector2 right = CameraMath.Project(target, FlyControl.Aim(p, 10, 0, 1, false), 1)!.Value - new Vector2(0.5f);
        Vector2 down = CameraMath.Project(target, FlyControl.Aim(p, 0, 10, 1, false), 1)!.Value - new Vector2(0.5f);
        Assert.True(right.X < 0 && Math.Abs(right.Y) < 0.05 * -right.X, $"mouse right moved it {right}");
        Assert.True(down.Y < 0 && Math.Abs(down.X) < 0.05 * -down.Y, $"mouse down moved it {down}");
    }

    [Fact]
    public void AimingTurnsByTheMouseCount()
    {
        Assert.Equal(5, FlyControl.Aim(Still, 100, 0, 1, false).Heading, 6);
        Assert.Equal(-5, FlyControl.Aim(Still, 0, 100, 1, false).Tilt, 6);
        Assert.Equal(5, FlyControl.Aim(Still, 0, 100, 1, true).Tilt, 6);
        Assert.Equal(10, FlyControl.Aim(Still, 100, 0, 2, false).Heading, 6);
    }

    [Fact]
    public void AimingIsFinerWhenZoomedIn() =>
        Assert.Equal(0.5, FlyControl.Aim(Still with { Fov = 6 }, 100, 0, 1, false).Heading, 2);

    [Fact]
    public void TiltStopsBeforeStraightUpAndHeadingStaysInRange()
    {
        Assert.Equal(89.9, FlyControl.Aim(Still, 0, -100000, 1, false).Tilt);
        Assert.Equal(-89.9, FlyControl.Aim(Still, 0, 100000, 1, false).Tilt);
        Assert.Equal(-175, FlyControl.Aim(Still with { Heading = 180 }, 100, 0, 1, false).Heading, 6);
    }

    [Theory]
    [InlineData(60, 1, 59)] [InlineData(60, -1, 61)] [InlineData(5, 1, 4.9)] [InlineData(1, 1, 1)] [InlineData(180, -1, 180)]
    [InlineData(10, 1, 9.9)] [InlineData(9.9, -1, 10)] [InlineData(10.5, 1, 10)] [InlineData(12, 3, 9.9)] [InlineData(47.25, 1, 46.25)]
    public void Wheel(double fov, int notches, double expected) => Assert.Equal(expected, FlyControl.WheelFov(fov, notches), 6);

    [Fact]
    public void SpeedStaysInRange()
    {
        Assert.Equal(12.5, FlyControl.WheelSpeed(10, 1), 6);
        Assert.Equal(8, FlyControl.WheelSpeed(10, -1), 6);
        Assert.Equal(500, FlyControl.WheelSpeed(480, 5));
        Assert.Equal(0.5, FlyControl.WheelSpeed(0.6, -5));
        Assert.True(FlyControl.StartSpeed(120) > FlyControl.StartSpeed(30));
        Assert.InRange(FlyControl.StartSpeed(0), 0.5, 500);
        Assert.InRange(FlyControl.StartSpeed(1e6), 0.5, 500);
    }

    [Fact]
    public void AWireframesFrameMatchesThePictureEdges()
    {
        var p = new CameraPose(19.38, -8.16, 3.77, 135, -5, 25, 60);
        var lines = WireframeShape.Of(p, 16 / 9.0, 3);
        Vector3 eye = CameraMath.Frame(p).Position;
        List<Vector2> corners = lines.Where(l => Vector3.Distance(l.From, eye) < 1e-4).Select(l => CameraMath.Project(l.To, p, 16 / 9.0)!.Value).ToList();
        Assert.Equal(4, corners.Count);
        foreach (var c in new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) })
            Assert.Contains(corners, x => Vector2.Distance(x, c) < 1e-3);
    }

    [Fact]
    public void AWireframeKeepsItsSizeAtAnyFov() => Assert.All(new double[] { 1, 60, 180 }, fov =>
    {
        var lines = WireframeShape.Of(Still with { Fov = fov }, 64 / 27.0, 1);
        Assert.InRange(lines.SelectMany(l => new[] { l.From, l.To }).Max(v => v.Length()), 0.9, 2.2);
    });

    [Fact]
    public void AMarkShowsWhichSideIsUp()
    {
        var lines = WireframeShape.Of(Still, 1, 1);
        float top = (float)CameraMath.HalfHeight(60);
        Assert.Contains(lines, l => l.To.Y > top + 0.05f);
        Assert.DoesNotContain(lines, l => l.To.Y < -top - 0.05f || l.From.Y < -top - 0.05f);
    }
}
