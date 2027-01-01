using System.Windows.Media.Imaging;
using Falcam.Core.Camera;

namespace Falcam.Rendering;

/// <summary>
/// Makes small pictures of views, one after another, the newest wish first. A wish for a place that is
/// wished for again before its turn is dropped.
/// </summary>
/// <param name="render">Draws one picture.</param>
/// <param name="rest">Waits between two pictures, so that the main view keeps moving.</param>
public sealed class ThumbnailMaker(Func<CameraPose, double, BitmapSource> render, Func<Task> rest)
{
    private sealed record Wish(string Place, CameraPose Pose, double Aspect, Action<BitmapSource> Done);

    private readonly List<Wish> _wishes = [];

    /// <summary>The work going on; finished when every wish is made or dropped.</summary>
    public Task Finished { get; private set; } = Task.CompletedTask;

    /// <summary>Asks for a picture of a view.</summary>
    /// <param name="place">What it is for, such as one slot. A newer wish for the same place replaces this one.</param>
    /// <param name="pose">The view.</param>
    /// <param name="aspect">The picture's shape.</param>
    /// <param name="done">Gets the picture.</param>
    public void Ask(string place, CameraPose pose, double aspect, Action<BitmapSource> done)
    {
        _wishes.RemoveAll(w => w.Place == place);
        _wishes.Add(new Wish(place, pose, aspect, done));
        if (Finished.IsCompleted) Finished = WorkAsync();
    }

    /// <summary>Drops every wish, when the aircraft they were for is gone.</summary>
    public void Forget() => _wishes.Clear();

    private async Task WorkAsync()
    {
        while (true)
        {
            await rest();
            if (_wishes.Count == 0) return;
            Wish next = _wishes[^1];
            _wishes.RemoveAt(_wishes.Count - 1);
            BitmapSource picture;
            try { picture = render(next.Pose, next.Aspect); }
            catch (Exception e) when (e is InvalidOperationException or NullReferenceException or SharpDX.SharpDXException)
            {
                continue;   // The view is closing or the graphics device was lost. The place keeps its old picture.
            }
            next.Done(picture);
        }
    }
}
