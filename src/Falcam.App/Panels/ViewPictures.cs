using System.IO;
using System.Windows.Media.Imaging;
using Falcam.Core.Camera;
using Falcam.Core.Files;
using Falcam.Core.Library;
using Falcam.Core.Setup;
using Falcam.Rendering;

namespace Falcam.App.Panels;

/// <summary>The library's pictures: read from disk when they are needed, and written when a view is saved.</summary>
/// <param name="state">The window's state.</param>
/// <param name="maker">Draws pictures on the aircraft on screen.</param>
/// <param name="isReady">Whether the aircraft on screen is the one that is chosen, and not still the one before.</param>
internal sealed class ViewPictures(AppState state, Func<ThumbnailMaker> maker, Func<bool> isReady)
{
    private readonly Dictionary<Guid, BitmapSource> _stock = [];
    private readonly HashSet<Guid> _asked = [];
    private Dresser? _askedOn;

    private readonly Dictionary<Guid, BitmapSource?> _read = [];

    /// <summary>The pictures of views whose numbers were changed, so that Undo and Redo bring back the right one.</summary>
    private readonly Dictionary<(Guid Id, BmsView View, AircraftSetup? Setup), BitmapSource> _made = [];

    /// <summary>The numbers a changed view's picture shows now.</summary>
    private readonly Dictionary<Guid, (BmsView View, AircraftSetup? Setup)> _shows = [];

    /// <summary>Raised with the view whose picture is new.</summary>
    internal event Action<Guid>? Arrived;

    internal BitmapSource? Of(Guid id)
    {
        if (_read.TryGetValue(id, out BitmapSource? known)) return known;
        return _read[id] = AppState.IsIncluded(id) ? Included(state.FindView(id)!.Name) : Read(state.Library.ThumbnailPath(id));
    }

    /// <summary>The picture of a view of the user's or of BMS, or null when there is none yet.</summary>
    internal BitmapSource? Of(SavedView view)
    {
        if (!state.IsStock(view.Id)) return Of(view.Id);
        AskForStock(view);
        return _stock.GetValueOrDefault(view.Id);
    }

    /// <summary>
    /// Draws a stock view on the aircraft on screen, when it is of its kind, and keeps the picture until
    /// FalCam closes. Pictures of all of them would mean loading every aircraft.
    /// </summary>
    internal void AskForStock(SavedView view)
    {
        if (_stock.ContainsKey(view.Id) || !isReady() || state.MustLookFirst(view)) return;
        if (_askedOn != state.Dresser) (_askedOn, _) = (state.Dresser, _asked.RemoveWhere(_ => true));
        if (!_asked.Add(view.Id)) return;
        maker().Ask($"stock {view.Id}", CameraMath.ToPose(view.View), 16 / 9.0, picture =>
        {
            _stock[view.Id] = picture;
            Arrived?.Invoke(view.Id);
        });
    }

    /// <summary>Why a view has no picture, when the user can do something about it.</summary>
    internal string? WhyNone(SavedView view) => state.IsStock(view.Id) && state.MustLookFirst(view) ? $"Pictured when {view.Aircraft} is open" : null;

    /// <summary>What a view's tooltip says.</summary>
    internal string About(SavedView view) => state.Stock.FirstOrDefault(s => s.View.Id == view.Id) is not StockView s ? $"{view.Name}\n{view.Aircraft}"
        : $"{view.Name}\n{(s.OnAircraft == 1 ? $"On the {view.Aircraft}" : $"On {s.OnAircraft} aircraft")}{(s.Comment is null ? "" : $"\n{s.Comment}")}";

    /// <summary>Takes a picture of a view on the aircraft that is shown, and keeps it.</summary>
    internal void Take(SavedView view) => maker().Ask($"view {view.Id}", CameraMath.ToPose(view.View), 16 / 9.0, picture =>
    {
        if (_shows.ContainsKey(view.Id)) _made[(view.Id, view.View, view.Setup)] = picture;
        // It may have been undone while the picture was made.
        if (state.Session.Library.Views.FirstOrDefault(v => v.Id == view.Id) is SavedView now && (now.View != view.View || !Equals(now.Setup, view.Setup))) return;
        Show(view, picture);
    });

    /// <summary>Keeps the picture of a view whose numbers are about to change.</summary>
    internal void Remember(SavedView view)
    {
        if (Of(view.Id) is not BitmapSource picture) return;
        _shows[view.Id] = (view.View, view.Setup);
        _made[(view.Id, view.View, view.Setup)] = picture;
    }

    /// <summary>Shows the picture that belongs to a view's numbers, after they were undone or done again.</summary>
    internal void Follow()
    {
        if (_shows.Count == 0) return;
        foreach (SavedView view in state.Session.Library.Views.Where(v => _shows.TryGetValue(v.Id, out var shown) && (shown.View != v.View || !Equals(shown.Setup, v.Setup))).ToList())
        {
            if (_made.TryGetValue((view.Id, view.View, view.Setup), out BitmapSource? picture)) Show(view, picture);
        }
    }

    private void Show(SavedView view, BitmapSource picture)
    {
        if (_shows.ContainsKey(view.Id)) _shows[view.Id] = (view.View, view.Setup);
        _read[view.Id] = picture;
        Write(state.Library.ThumbnailPath(view.Id), picture);
        Arrived?.Invoke(view.Id);
    }

    /// <summary>Gives a new view the picture of the one it was made from, when the two look the same.</summary>
    internal void Copy(Guid from, Guid to)
    {
        if (Of(from) is not BitmapSource picture) return;
        _read[to] = picture;
        Write(state.Library.ThumbnailPath(to), picture);
    }

    /// <summary>The picture that comes with a view of FalCam.</summary>
    internal static BitmapSource? Included(string name)
    {
        using Stream? jpg = typeof(ViewPictures).Assembly.GetManifestResourceStream($"Included/{name}");
        if (jpg is null) return null;
        BitmapFrame picture = BitmapFrame.Create(jpg, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        picture.Freeze();
        return picture;
    }

    private static BitmapSource? Read(string file)
    {
        if (!File.Exists(file)) return null;
        try
        {
            var picture = new BitmapImage();
            using FileStream stream = File.OpenRead(file);
            picture.BeginInit();
            (picture.CacheOption, picture.StreamSource) = (BitmapCacheOption.OnLoad, stream);
            picture.EndInit();
            picture.Freeze();
            return picture;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException)
        {
            return null;    // The view is still there and can still be used.
        }
    }

    private static void Write(string file, BitmapSource picture)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(picture));
            using FileStream stream = File.Create(file);
            encoder.Save(stream);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
