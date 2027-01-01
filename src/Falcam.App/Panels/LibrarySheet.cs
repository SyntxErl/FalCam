using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Falcam.Core.Library;

namespace Falcam.App.Panels;

/// <summary>
/// The library as a contact sheet. Only what is in sight exists as controls, so hundreds of views scroll as
/// easily as ten.
/// </summary>
internal sealed class LibrarySheet : ScrollViewer
{
    internal const string DragFormat = "Falcam.View";
    private const double Gap = 8, HeadHeight = 28, NameHeight = 22, Edge = 2;

    private sealed record Place(Rect Where, string? Category, int Count, SavedView? View);

    private readonly Canvas _sheet = new() { Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Top };
    private readonly Dictionary<object, FrameworkElement> _shown = [];
    private readonly ViewPictures _pictures;
    /// <summary>Folded groups by their key. The views of BMS are folded at every start: they are there when wanted.</summary>
    private readonly HashSet<string> _closed = new(StringComparer.OrdinalIgnoreCase) { StockKey };

    /// <summary>Starts the key of a group that is not the user's, so that no category can be called the same. Compared by language, \0 would not count.</summary>
    private const char Fixed = '\0';
    private static readonly string StockKey = Fixed + AppState.StockName;
    private bool _searching;
    private IReadOnlyList<ViewGroup> _groups = [];
    private List<Place> _places = [];
    private double _pictureWidth = 150;
    private Guid? _selected;
    private (Point At, Guid View)? _pressed;

    internal LibrarySheet(ViewPictures pictures)
    {
        _pictures = pictures;
        Content = _sheet;
        Focusable = true;
        FocusVisualStyle = null;
        VerticalScrollBarVisibility = ScrollBarVisibility.Visible;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Background = Ui.Brush("Well");
        AutomationProperties.SetName(this, "Library");
        ScrollChanged += (_, _) => Realise();
        SizeChanged += (_, e) => { if (e.WidthChanged) Arrange(); };
        PreviewKeyDown += OnKey;
        pictures.Arrived += id => { _shown.Remove(id, out FrameworkElement? old); _sheet.Children.Remove(old); Realise(); };
    }

    internal event Action<SavedView>? Chosen;
    internal event Action<SavedView>? Opened;
    internal event Action<SavedView>? MenuWanted;
    internal event Action<string>? CategoryMenuWanted;

    /// <summary>Raised when a view is dropped on a category.</summary>
    internal event Action<Guid, string>? Moved;

    /// <summary>The views that exist as tiles now.</summary>
    internal IEnumerable<Guid> Tiles => _shown.Keys.OfType<Guid>();

    /// <summary>How many tiles exist as controls now.</summary>
    internal int Realised => _shown.Count;

    internal double PictureWidth { get => _pictureWidth; set { _pictureWidth = value; Arrange(); } }

    /// <param name="groups">What to show.</param>
    /// <param name="selected">The chosen view, or null.</param>
    /// <param name="searching">Whether everything is unfolded, because it was searched for.</param>
    internal void Set(IReadOnlyList<ViewGroup> groups, Guid? selected, bool searching)
    {
        _searching = searching;
        bool moved = selected != _selected;
        (_groups, _selected) = (groups, selected);
        Arrange();
        if (moved && _places.Find(p => p.View?.Id == selected) is Place at) BringIn(at.Where);
    }

    private double TileWidth => _pictureWidth + 2 * Edge;
    private double TileHeight => Math.Round(_pictureWidth * 9 / 16) + 2 * Edge + NameHeight;

    private void Arrange()
    {
        double width = Math.Max(ViewportWidth > 0 ? ViewportWidth : ActualWidth - 14, TileWidth + 2 * Gap);
        int columns = Math.Max(1, (int)((width - Gap) / (TileWidth + Gap)));
        var places = new List<Place>();
        double y = 0;
        foreach (ViewGroup g in _groups)
        {
            string key = g.IsFixed ? Fixed + g.Category : g.Category;
            // One lone group of the user's without a category needs no heading.
            if (g.Category.Length > 0 || _groups.Count(o => !o.IsFixed) > 1)
            {
                places.Add(new Place(new Rect(0, y, width, HeadHeight), key, g.Views.Count, null));
                y += HeadHeight;
            }
            else y += Gap;
            if (!IsOpen(key)) continue;
            for (int i = 0; i < g.Views.Count; i++)
                places.Add(new Place(new Rect(Gap + i % columns * (TileWidth + Gap), y + i / columns * (TileHeight + Gap), TileWidth, TileHeight), null, 0, g.Views[i]));
            y += (g.Views.Count + columns - 1) / columns * (TileHeight + Gap);
        }
        _places = places;
        _sheet.Height = y;
        _shown.Clear();
        _sheet.Children.Clear();
        Realise();
    }

    /// <summary>Makes the controls that came into sight and drops those that left it.</summary>
    private void Realise()
    {
        double top = VerticalOffset - TileHeight, bottom = VerticalOffset + Math.Max(ViewportHeight, ActualHeight) + TileHeight;
        var wanted = new HashSet<object>();
        foreach (Place p in _places)
        {
            if (p.Where.Bottom < top || p.Where.Top > bottom) continue;
            object key = p.View is SavedView v ? v.Id : p.Category!;
            wanted.Add(key);
            if (_shown.ContainsKey(key)) continue;
            FrameworkElement made = p.View is SavedView view ? Tile(view) : Head(p.Category!, p.Count);
            (made.Width, made.Height) = (p.Where.Width, p.Where.Height);
            Canvas.SetLeft(made, p.Where.X);
            Canvas.SetTop(made, p.Where.Y);
            _shown[key] = made;
            _sheet.Children.Add(made);
        }
        foreach (object gone in _shown.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            _shown.Remove(gone, out FrameworkElement? old);
            _sheet.Children.Remove(old);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressed is not (Point from, Guid view)) return;
        Vector moved = e.GetPosition(this) - from;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        bool held = e.LeftButton == MouseButtonState.Pressed;
        ReleaseMouseCapture();
        if (held) DragDrop.DoDragDrop(this, new DataObject(DragFormat, view), DragDropEffects.Copy | DragDropEffects.Move);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_pressed is not null) ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _pressed = null;
    }

    /// <summary>The heading of a category, or of the stock views for null. Null when it is not in sight.</summary>
    internal Border? Heading(string? category) => _shown.GetValueOrDefault(category ?? StockKey) as Border;

    /// <summary>The heading of the views that come with FalCam, or null when it is not in sight.</summary>
    internal Border? IncludedHeading => _shown.GetValueOrDefault(Fixed + IncludedViews.Title) as Border;

    /// <summary>Whether the keyboard is on a heading.</summary>
    internal bool IsOnHeading => Keyboard.FocusedElement is Border b && _shown.Any(s => s.Key is string && s.Value == b);

    private void Toggle(string key)
    {
        bool hadKeyboard = IsOnHeading;
        if (!_closed.Remove(key)) _closed.Add(key);
        Arrange();
        // The heading was made anew.
        if (hadKeyboard && _shown.GetValueOrDefault(key) is Border head) head.Focus();
    }

    private bool IsOpen(string key) => _searching || !_closed.Contains(key);

    private Border Head(string category, int count)
    {
        bool open = IsOpen(category), own = !category.StartsWith(Fixed);
        string title = own ? category.Length > 0 ? category : "No category" : category[1..];
        var head = new Border
        {
            Background = Ui.Brush("Well"), Padding = new Thickness(Gap, 0, Gap, 0), AllowDrop = own, Focusable = true, FocusVisualStyle = (Style)FindResource("FocusFrame"), ToolTip = own ? null : $"{(category == StockKey ? "The views BMS ships." : "Views that come with FalCam.")} Save one to your library to change it.",
            Child = new TextBlock { Text = $"{(open ? "\u25BE" : "\u25B8")} {title}  ({count})", Foreground = Ui.Brush("Dim"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis },
        };
        AutomationProperties.SetName(head, title);
        head.MouseLeftButtonUp += (_, _) => Toggle(category);
        head.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { Toggle(category); e.Handled = true; } };
        head.MouseRightButtonUp += (_, e) => { if (category.Length > 0 && own) CategoryMenuWanted?.Invoke(category); e.Handled = true; };
        head.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DragFormat) ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; };
        head.DragEnter += (_, _) => head.Background = Ui.Brush("Control");
        head.DragLeave += (_, _) => head.Background = Ui.Brush("Well");
        head.Drop += (_, e) => { if (e.Data.GetData(DragFormat) is Guid id) Moved?.Invoke(id, category); };
        return head;
    }

    private Border Tile(SavedView view)
    {
        var picture = new Border { Background = Ui.Brush("Control"), Height = Math.Round(_pictureWidth * 9 / 16) };
        if (_pictures.Of(view) is { } bitmap) picture.Child = new Image { Source = bitmap, Stretch = Stretch.UniformToFill };
        else if (_pictures.WhyNone(view) is string why)
            picture.Child = new TextBlock { Text = why, Foreground = Ui.Brush("Dim"), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
        var inside = new StackPanel();
        inside.Children.Add(picture);
        inside.Children.Add(new TextBlock { Text = view.Name, Margin = new Thickness(3, 2, 3, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        var tile = new Border
        {
            BorderThickness = new Thickness(Edge), BorderBrush = view.Id == _selected ? Brushes.White : Brushes.Transparent, Background = Brushes.Transparent, Child = inside,
            ToolTip = _pictures.About(view),
        };
        AutomationProperties.SetName(tile, view.Name);
        tile.MouseLeftButtonDown += (_, e) =>
        {
            Focus();
            Chosen?.Invoke(view);
            if (e.ClickCount == 2) Opened?.Invoke(view);
            // The mouse is held, so that a quick pull that has left the picture already is still a drag.
            else if (CaptureMouse()) _pressed = (e.GetPosition(this), view.Id);
            e.Handled = true;
        };
        tile.MouseRightButtonUp += (_, e) => { Chosen?.Invoke(view); MenuWanted?.Invoke(view); e.Handled = true; };
        return tile;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        List<Place> tiles = _places.Where(p => p.View is not null).ToList();
        int at = tiles.FindIndex(p => p.View!.Id == _selected);
        if (tiles.Count == 0) return;
        Place? to = e.Key switch
        {
            Key.Left => tiles[Math.Max(at - 1, 0)],
            Key.Right => tiles[Math.Min(at + 1, tiles.Count - 1)],
            Key.Home => tiles[0],
            Key.End => tiles[^1],
            Key.Up when at >= 0 => tiles.Take(at).LastOrDefault(p => p.Where.Y < tiles[at].Where.Y && Math.Abs(p.Where.X - tiles[at].Where.X) < 1) ?? tiles[0],
            Key.Down when at >= 0 => tiles.Skip(at).FirstOrDefault(p => p.Where.Y > tiles[at].Where.Y && Math.Abs(p.Where.X - tiles[at].Where.X) < 1) ?? tiles[^1],
            Key.Up or Key.Down => tiles[0],
            _ => null,
        };
        if (to is null) return;
        // A heading is made anew when another view is chosen, and would drop the keyboard.
        if (IsOnHeading) Focus();
        Chosen?.Invoke(to.View!);
        BringIn(to.Where);
        e.Handled = true;
    }

    private void BringIn(Rect r)
    {
        if (r.Top < VerticalOffset) ScrollToVerticalOffset(r.Top - Gap);
        else if (r.Bottom > VerticalOffset + ViewportHeight) ScrollToVerticalOffset(r.Bottom - ViewportHeight + Gap);
    }
}
