using System.Windows.Media;
using System.Windows.Media.Imaging;
using Falcam.Core.Camera;
using Falcam.Rendering;
using Xunit;

namespace Falcam.App.Tests;

public class ThumbnailMakerTests
{
    private static readonly BitmapSource Picture = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);

    private static CameraPose At(double forward) => new(forward, 0, 0, 0, 0, 0, 60);

    private sealed class Bench
    {
        private readonly Queue<TaskCompletionSource> _rests = new();
        internal List<double> Drawn { get; } = [];
        internal List<string> Done { get; } = [];
        internal double FailsAt { get; set; } = -1;
        internal ThumbnailMaker Maker { get; }

        internal Bench() => Maker = new ThumbnailMaker((pose, _) =>
        {
            Drawn.Add(pose.Forward);
            return pose.Forward == FailsAt ? throw new InvalidOperationException("no picture") : Picture;
        }, () => { var t = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); _rests.Enqueue(t); return t.Task; });

        internal void Ask(string place, double at) => Maker.Ask(place, At(at), 1, _ => Done.Add(place));

        internal async Task GoOn()
        {
            while (_rests.TryDequeue(out TaskCompletionSource? t))
            {
                t.SetResult();
                for (int i = 0; i < 20 && _rests.Count == 0; i++) await Task.Delay(1);
            }
        }
    }

    [Fact]
    public async Task TheNewestWishIsMadeFirst()
    {
        var b = new Bench();
        b.Ask("a", 1); b.Ask("b", 2); b.Ask("c", 3);
        await b.GoOn();
        Assert.Equal(["c", "b", "a"], b.Done);
        Assert.True(b.Maker.Finished.IsCompleted);
    }

    [Fact]
    public async Task AWishReplacedBeforeItsTurnIsDropped()
    {
        var b = new Bench();
        b.Ask("a", 1); b.Ask("a", 2); b.Ask("a", 3);
        await b.GoOn();
        Assert.Equal([3], b.Drawn);
        Assert.Equal(["a"], b.Done);
    }

    [Fact]
    public async Task AFailedPictureDoesNotStopTheNext()
    {
        var b = new Bench { FailsAt = 2 };
        b.Ask("a", 1); b.Ask("b", 2);
        await b.GoOn();
        Assert.Equal([2, 1], b.Drawn);
        Assert.Equal(["a"], b.Done);
    }

    [Fact]
    public async Task ForgottenWishesAreNotMade()
    {
        var b = new Bench();
        b.Ask("a", 1);
        b.Maker.Forget();
        await b.GoOn();
        Assert.Empty(b.Drawn);
        b.Ask("b", 2);
        await b.GoOn();
        Assert.Equal(["b"], b.Done);
    }
}
