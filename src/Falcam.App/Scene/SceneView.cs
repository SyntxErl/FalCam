using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Falcam.Core.Camera;
using Falcam.Core.Data;
using Falcam.Core.Editing;
using Falcam.Core.Setup;
using Falcam.Rendering;
using HelixToolkit.SharpDX;
using HelixToolkit.Wpf.SharpDX;
using PerspectiveCamera = HelixToolkit.Wpf.SharpDX.PerspectiveCamera;
using Vector3D = System.Windows.Media.Media3D.Vector3D;

namespace Falcam.App.Scene;

/// <summary>What the 3D view is for at the moment.</summary>
public enum Mode { FreeLook, CameraEdit }

/// <summary>
/// The aircraft in 3D. In Free look the user walks around it and sees its views as wireframes; in Camera
/// edit the user looks through one of them and the mouse aims it.
/// </summary>
public sealed class SceneView : Grid
{
    /// <summary>How wide small pictures are drawn, in pixels. The library shows them at most this wide.</summary>
    private const double PictureWidth = 320;

    private const double LookFov = 60, WireframePixels = 60, ClickPixels = 8;
    private const int KeyDownMessage = 0x100, KeyUpMessage = 0x101, SystemKeyDown = 0x104, SystemKeyUp = 0x105, SystemCommand = 0x112, KeyMenu = 0xF100;

    private static readonly Color Plain = Color.FromRgb(200, 200, 200), Chosen = Colors.White, Ghost = Color.FromArgb(120, 200, 200, 200);

    private readonly PerspectiveCamera _camera = new();
    private readonly GroupModel3D _aircraft = new(), _wireframes = new(), _smallAircraft = new(), _load = new(), _smallLoad = new();
    private readonly PerspectiveCamera _smallCamera = new();
    private readonly SceneViewport _small;
    private readonly WireframeModel[] _slotLines = [new(), new(), new(), new()];
    private readonly WireframeModel _ghostLines = new();
    private readonly Canvas _labels = new() { IsHitTestVisible = false, ClipToBounds = true };
    private readonly TextBlock[] _slotNames = [Label(), Label(), Label(), Label()];
    private readonly Grid _picture = new() { ClipToBounds = true };
    private readonly System.Windows.Shapes.Path _thirds = new() { Stroke = new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), StrokeThickness = 1, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly KeyState _keys = new();
    private readonly StationMarkers _stations;
    private bool _stationsWanted;
    private readonly MouseCapture _mouse;
    private readonly ShiftPromptGuard _shift;

    private IReadOnlyList<SlotState> _slots = [];
    private int? _selected;
    private CameraPose? _ghost;
    private CameraEdit? _edit;
    private CameraPose? _held;
    private (ModelLook Look, IReadOnlyList<PlacedModel> Stores)? _wish;
    private Task _dressing = Task.CompletedTask;
    private CameraPose _viewpoint = new(60, -45, 18, 143, -12, 0, LookFov);
    private CameraPose? _beforeCtrl;
    private Point? _lookFrom;
    private TimeSpan _lastFrame;
    private double _aspect = 16 / 9.0, _speed = 20, _radius = 30;
    private bool _wireframesVisible = true, _moved = true;

    /// <param name="shiftNote">Where the guard over the Shift shortcuts keeps its note.</param>
    public SceneView(string shiftNote)
    {
        Background = new SolidColorBrush(Color.FromRgb(24, 24, 24));
        Focusable = true;
        FocusVisualStyle = null;
        IEffectsManager effects = SceneViewport.NewEffects();
        Viewport = NewViewport(effects, _camera);
        Viewport.RenderExceptionOccurred += (_, e) => { e.Handled = true; Fail(e.Exception); };
        Viewport.Items.Add(_aircraft);
        Viewport.Items.Add(_load);

        // Small pictures are drawn in a viewport of their own that nobody sees, so the main one is left alone.
        _small = NewViewport(effects, _smallCamera);
        _small.RenderExceptionOccurred += (_, e) => { e.Handled = true; Fail(e.Exception); };
        (_small.Width, _small.Height) = (PictureWidth, PictureWidth / _aspect);
        _small.Items.Add(_smallAircraft);
        _small.Items.Add(_smallLoad);
        var unseen = new Canvas { Width = 0, Height = 0, ClipToBounds = true, IsHitTestVisible = false };
        unseen.Children.Add(_small);
        Children.Add(unseen);
        Pictures = new ThumbnailMaker(DrawSmall, async () => await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background));
        Viewport.Items.Add(_wireframes);
        foreach (WireframeModel m in _slotLines) _wireframes.Children.Add(m);
        _wireframes.Children.Add(_ghostLines);
        _stations = new StationMarkers(_labels);
        foreach (TextBlock name in _slotNames) _labels.Children.Add(name);
        _picture.Children.Add(Viewport);
        _picture.Children.Add(_labels);
        _picture.Children.Add(_thirds);
        Children.Add(_picture);

        _mouse = new MouseCapture(_picture, (x, y) => { _edit?.Aim(x, y, Sensitivity, InvertTilt); _moved = true; });
        _shift = new ShiftPromptGuard(new WindowsShiftPrompts(), shiftNote);
        _shift.RepairAfterCrash();

        SizeChanged += (_, _) => Arrange();
        PreviewMouseDown += OnMouseDown;
        PreviewMouseMove += OnMouseMove;
        PreviewMouseUp += (_, e) => { if (e.ChangedButton == MouseButton.Right) StopLooking(); };
        LostMouseCapture += (_, _) => _lookFrom = null;
        PreviewMouseWheel += OnWheel;
        PreviewKeyDown += OnKey;
        GotKeyboardFocus += (_, _) => _shift.Begin();
        LostKeyboardFocus += (_, _) => LetGo();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    internal SceneViewport Viewport { get; }

    /// <summary>Makes small pictures of views on the aircraft that is shown.</summary>
    internal ThumbnailMaker Pictures { get; }

    /// <summary>Raised when the mode, the camera, the speed or a pause changed.</summary>
    public event Action? Changed;
    public event Action<int>? SlotClicked;
    public event Action<int>? SlotDoubleClicked;
    public event Action<int>? StationClicked;

    /// <summary>Raised when a camera edit ends, with the view as it was then and whether to keep it.</summary>
    public event Action<CameraPose, bool>? EditEnded;

    /// <summary>Raised for N, and for Tab on a selected slot.</summary>
    public event Action? NewViewWanted;

    /// <summary>Raised for Enter (true) or Esc (false) while a framed view is only shown, waiting for its name.</summary>
    internal event Action<bool>? HeldAnswered;

    public event Action? EditSelectedWanted;

    /// <summary>Raised for Delete on a selected slot.</summary>
    public event Action<int>? ClearWanted;

    public Mode Mode => _edit is null ? Mode.FreeLook : Mode.CameraEdit;

    /// <summary>Whether nobody is flying, looking around or aiming, so that a short stop is not felt.</summary>
    internal bool IsStill => _keys.Held == FlyKeys.None && _lookFrom is null && _edit is not { IsPaused: false } && _dressing.IsCompleted && Pictures.Finished.IsCompleted;

    /// <summary>Whether the picture is what a camera sees, and not the user standing somewhere.</summary>
    private bool IsThroughCamera => _edit is not null || _held is not null;

    /// <summary>Whether a camera is being edited but the mouse is free.</summary>
    public bool IsPaused => _edit?.IsPaused == true;

    public double Sensitivity { get; set; } = 1;
    public bool InvertTilt { get; set; }

    /// <summary>The shape of the picture: its width over its height.</summary>
    public double Aspect { get => _aspect; set { _aspect = value; Arrange(); AspectChanged?.Invoke(); } }
    public event Action? AspectChanged;

    public double Speed { get => _speed; set { _speed = Math.Clamp(value, FlyControl.SlowestSpeed, FlyControl.FastestSpeed); Changed?.Invoke(); } }

    public bool WireframesVisible { get => _wireframesVisible; set { _wireframesVisible = value; _moved = true; } }

    public bool ThirdsVisible { get => _thirds.Visibility == Visibility.Visible; set => _thirds.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }

    /// <summary>Where the user stands in Free look.</summary>
    public CameraPose Viewpoint { get => _viewpoint; set { _viewpoint = value with { Roll = 0, Fov = LookFov }; _moved = true; } }

    /// <summary>The camera being edited; the viewpoint when none is.</summary>
    public CameraPose EditPose
    {
        get => _edit?.Pose ?? _viewpoint;
        set
        {
            if (_edit is null) return;
            _edit.Pose = value;
            _moved = true;
        }
    }

    /// <summary>The aircraft that is shown, or null.</summary>
    internal OpenedAircraft? Shown { get; private set; }

    /// <summary>How many weapons, pylons and racks hang on it.</summary>
    internal int Hanging { get; private set; }

    /// <summary>Shows an opened aircraft when it is posed and loaded. Until then the old one stays.</summary>
    internal async Task ShowAircraftAsync(OpenedAircraft opened, ModelLook look, IReadOnlyList<PlacedModel> stores, CancellationToken cancel)
    {
        await opened.PoseAsync(look, cancel);
        DrawnGroup load = await opened.LoadAsync(stores, cancel);
        cancel.ThrowIfCancellationRequested();
        Hanging = stores.Count;
        (Shown, _wish, _radius) = (opened, null, opened.Radius);
        Pictures.Forget();
        Put(_aircraft, opened.Body.Main);
        Put(_smallAircraft, opened.Body.Small);
        PutLoad(load);
    }

    /// <summary>
    /// Changes the pose and the weapons of the aircraft that is shown. While one change is being made only the
    /// newest one after it is kept. Finished when the newest is on screen.
    /// </summary>
    internal Task ShowSetupAsync(ModelLook look, IReadOnlyList<PlacedModel> stores)
    {
        _wish = (look, stores);
        return _dressing.IsCompleted ? _dressing = DressAsync() : _dressing;
    }

    private async Task DressAsync()
    {
        while (_wish is (ModelLook look, IReadOnlyList<PlacedModel> stores) && Shown is OpenedAircraft on)
        {
            _wish = null;
            DrawnGroup load = await on.LoadAsync(stores);
            await on.PoseAsync(look);
            // Another aircraft came meanwhile. What was made belongs to the one that went.
            if (on != Shown) continue;
            Hanging = stores.Count;
            PutLoad(load);
        }
    }

    private void PutLoad(DrawnGroup load)
    {
        Put(_load, load.Main);
        Put(_smallLoad, load.Small);
        AircraftScene.ForgetOtherTextures(Shown);
        Viewport.InvalidateRender();
        _moved = true;
    }

    private static void Put(GroupModel3D place, GroupModel3D what)
    {
        place.Children.Clear();
        place.Children.Add(what);
    }

    /// <summary>Takes the aircraft away, for one that cannot be shown.</summary>
    public void ShowNothing()
    {
        (Shown, _wish, Hanging) = (null, null, 0);
        foreach (GroupModel3D g in new[] { _aircraft, _smallAircraft, _load, _smallLoad }) g.Children.Clear();
        Pictures.Forget();
        AircraftScene.ForgetOtherTextures(null);
        _moved = true;
    }

    /// <summary>Stands back so that the whole aircraft is in sight.</summary>
    public void FrameAircraft()
    {
        // Far enough back for its cameras too, unless one stands much further out than the aircraft reaches.
        double cameras = _slots.Where(s => !s.View.IsUnused).Select(s => (double)CameraMath.Frame(CameraMath.ToPose(s.View)).Position.Length()).DefaultIfEmpty(0).Max();
        double away = Math.Max(_radius, Math.Min(cameras, _radius * 2)) * 2.1;
        Viewpoint = Facing(away * 0.75, -away * 0.6, away * 0.28);
    }

    /// <summary>Picks a speed that suits the size of the aircraft.</summary>
    internal void SuitSpeed() => Speed = FlyControl.StartSpeed(_radius);

    /// <summary>Shows the slots' wireframes.</summary>
    public void SetSlots(IReadOnlyList<SlotState> slots, int? selected)
    {
        (_slots, _selected, _moved) = (slots, selected, true);
    }

    /// <summary>Marks the stations on the aircraft in Free look.</summary>
    internal void SetStations(IReadOnlyList<PlacedStation> stations, int? selected, bool visible)
    {
        _stations.Set(stations, selected);
        (_stationsWanted, _moved) = (visible, true);
    }

    internal bool StationsVisible => _stationsWanted && !IsThroughCamera;
    internal Point? StationPlace(int number) => _stations.PlaceOf(number);
    internal int? StationAt(Point at) => StationsVisible ? _stations.At(at) : null;

    /// <summary>A click on the picture: on a wireframe, else on a station.</summary>
    internal void ClickAt(Point at, int clicks)
    {
        if (SlotAt(at) is int slot) (clicks == 2 ? SlotDoubleClicked : SlotClicked)?.Invoke(slot);
        else if (StationAt(at) is int station) StationClicked?.Invoke(station);
    }

    /// <summary>Shows a view from the library faintly, or none.</summary>
    public void SetGhost(CameraPose? libraryView) => (_ghost, _moved) = (libraryView, true);

    /// <summary>Looks through a camera and lets the mouse aim it.</summary>
    public void BeginEdit(CameraPose start)
    {
        _edit = new CameraEdit(start);
        _held = null;
        _beforeCtrl = null;
        StopLooking();
        Arrange();
        Focus();
        _mouse.Begin();
        if (!_mouse.IsOn) _edit.Pause();
        Changed?.Invoke();
    }

    internal CameraPose? Held => _held;

    /// <summary>Keeps showing a view that was just framed, while its name is asked. Null goes back to Free look.</summary>
    internal void Hold(CameraPose? pose)
    {
        if (_held == pose) return;
        _held = pose;
        _keys.Clear();
        Arrange();
        Changed?.Invoke();
    }

    /// <summary>Goes back to Free look, to where the user stood before.</summary>
    public void EndEdit(bool keep)
    {
        if (_edit is null) return;
        CameraPose last = _edit.Pose;
        _edit = null;
        _mouse.End();
        _keys.Clear();
        Arrange();
        Changed?.Invoke();
        EditEnded?.Invoke(last, keep);
    }

    /// <summary>Frees the mouse without ending the edit.</summary>
    public void Pause()
    {
        _mouse.End();
        if (_edit is null || _edit.IsPaused) return;
        _edit.Pause();
        Changed?.Invoke();
    }

    /// <summary>Lets the mouse aim again.</summary>
    public void Resume()
    {
        if (_edit is null) return;
        Focus();
        _mouse.Begin();
        if (_mouse.IsOn) _edit.Resume();
        Changed?.Invoke();
    }

    /// <summary>One step of flying. The window calls it for every frame; tests call it directly.</summary>
    internal void Step(double seconds)
    {
        FlyKeys held = _keys.Held;
        if (held != FlyKeys.None && _held is null)
        {
            if (_edit is not null) _edit.Pose = FlyControl.Move(_edit.Pose, held, seconds, _speed);
            else _viewpoint = FlyControl.Move(_viewpoint, held & ~(FlyKeys.RollLeft | FlyKeys.RollRight), seconds, _speed);
            _moved = true;
        }
        if (!_moved) return;
        _moved = false;
        Draw();
        Changed?.Invoke();
    }

    /// <summary>Raised when the 3D view broke down, with the reason.</summary>
    internal event Action<Exception>? Broke;

    /// <summary>Says so in a sentence. The 3D library would fill the picture with its own code.</summary>
    private void Fail(Exception e)
    {
        Viewport.MessageText = $"{App.WhyNot3D(e)}\n\nThe details are in errors.txt in the data folder (Options).";
        Broke?.Invoke(e);
    }

    private static SceneViewport NewViewport(IEffectsManager effects, PerspectiveCamera camera)
    {
        var v = new SceneViewport
        {
            EffectsManager = effects, Camera = camera, BackgroundColor = Color.FromRgb(112, 118, 124),
            MSAA = MSAALevel.Four, FXAALevel = FXAALevel.None, IsShadowMappingEnabled = false, Focusable = false,
            ShowCoordinateSystem = false, ShowViewCube = false, ShowFrameRate = false,
            IsRotationEnabled = false, IsPanEnabled = false, IsZoomEnabled = false, IsMoveEnabled = false,
            IsChangeFieldOfViewEnabled = false, IsInertiaEnabled = false, ZoomExtentsWhenLoaded = false,
        };
        // The ambient light is in the materials. Any other colour here is added twice.
        v.Items.Add(new AmbientLight3D { Color = Colors.Black });
        v.Items.Add(new DirectionalLight3D { Color = Color.FromRgb(225, 220, 210), Direction = new Vector3D(-0.3, -1, 0.45) });
        v.Items.Add(new DirectionalLight3D { Color = Color.FromRgb(105, 112, 128), Direction = new Vector3D(0.35, -0.35, -0.9) });
        return v;
    }

    private System.Windows.Media.Imaging.BitmapSource DrawSmall(CameraPose pose, double aspect)
    {
        double height = Math.Round(PictureWidth / aspect);
        if (_small.Height != height)
        {
            _small.Height = height;
            _small.UpdateLayout();
        }
        ViewCamera.Apply(_smallCamera, CameraMath.AsDrawn(pose));
        _small.InvalidateRender();
        var picture = _small.Picture() ?? throw new InvalidOperationException("The renderer gave no picture.");
        picture.Freeze();
        return picture;
    }

    private void Draw()
    {
        ViewCamera.Apply(_camera, (_edit?.Pose ?? _held) is CameraPose seen ? CameraMath.AsDrawn(seen) : _viewpoint);
        // The renderer notices by itself when its camera moves or turns, but not when only the FOV changes.
        Viewport.InvalidateRender();
        bool show = !IsThroughCamera && _wireframesVisible;
        for (int i = 0; i < _slotLines.Length; i++)
        {
            bool used = show && i < _slots.Count && !_slots[i].View.IsUnused;
            _slotLines[i].IsRendering = used;
            _slotNames[i].Visibility = used ? Visibility.Visible : Visibility.Collapsed;
            if (!used) continue;
            CameraPose pose = CameraMath.ToPose(_slots[i].View);
            _slotLines[i].Set(LinesOf(pose), i == _selected ? Chosen : Plain, i == _selected);
            Place(_slotNames[i], $"{i + 1}  {_slots[i].Name}".TrimEnd(), pose, i == _selected);
            // Beside the numbers of the stations, only the chosen camera keeps its name.
            if (StationsVisible && i != _selected) _slotNames[i].Visibility = Visibility.Collapsed;
        }
        _ghostLines.IsRendering = !IsThroughCamera && _ghost is not null;
        if (!IsThroughCamera && _ghost is CameraPose ghost) _ghostLines.Set(LinesOf(ghost), Ghost, false);
        _stations.Arrange(StationsVisible ? OnPicture : null);
    }

    /// <summary>A wireframe that looks the same size wherever it stands.</summary>
    private IReadOnlyList<(Vector3 From, Vector3 To)> LinesOf(CameraPose pose)
    {
        double away = Math.Max((CameraMath.Frame(pose).Position - CameraMath.Frame(_viewpoint).Position).Length(), 2);
        double height = Math.Max(_picture.ActualHeight, 1);
        return WireframeShape.Of(pose, _aspect, WireframePixels * 2 * CameraMath.HalfHeight(LookFov) * away / height);
    }

    private double PictureAspect => _picture.ActualHeight < 1 ? 1 : _picture.ActualWidth / _picture.ActualHeight;

    private Point? OnPicture(Vector3 point) => CameraMath.Project(point, _viewpoint, PictureAspect) is Vector2 p
        ? new Point(p.X * _picture.ActualWidth, p.Y * _picture.ActualHeight) : null;

    private void Place(TextBlock label, string text, CameraPose pose, bool selected)
    {
        if (OnPicture(CameraMath.Frame(pose).Position) is not Point at) { label.Visibility = Visibility.Collapsed; return; }
        label.Text = text;
        label.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        Canvas.SetLeft(label, Math.Round(at.X + 12));
        Canvas.SetTop(label, Math.Round(at.Y + 8));
    }

    /// <summary>A point on a slot's wireframe, for walking through the window without a hand.</summary>
    internal Point WireframePlace(int slot) => LinesOf(CameraMath.ToPose(_slots[slot].View)).Select(l => OnPicture(l.From)).OfType<Point>().First();

    /// <summary>The slot whose wireframe is under the pointer, or null.</summary>
    internal int? SlotAt(Point at)
    {
        if (IsThroughCamera || !_wireframesVisible) return null;
        return _slots.Where(s => !s.View.IsUnused)
            .Select(s => (s.Index, Off: LinesOf(CameraMath.ToPose(s.View)).Min(l => Off(at, OnPicture(l.From), OnPicture(l.To)))))
            .Where(s => s.Off <= ClickPixels).OrderBy(s => s.Off).Select(s => (int?)s.Index).FirstOrDefault();
    }

    /// <summary>How far a point is from a line on the picture.</summary>
    private static double Off(Point p, Point? from, Point? to)
    {
        if (from is not Point a || to is not Point b) return double.PositiveInfinity;
        System.Windows.Vector ab = b - a;
        double along = ab.LengthSquared < 1e-9 ? 0 : Math.Clamp((p - a) * ab / ab.LengthSquared, 0, 1);
        return (p - (a + ab * along)).Length;
    }

    /// <summary>Camera edit shows the picture in its real shape, between dark margins. Free look uses all the room.</summary>
    private void Arrange()
    {
        (double w, double h) = (ActualWidth, ActualHeight);
        if (w < 1 || h < 1) return;
        if (!IsThroughCamera) (_picture.Width, _picture.Height) = (w, h);
        else (_picture.Width, _picture.Height) = w / h > _aspect ? (h * _aspect, h) : (w, w / _aspect);
        (w, h) = (_picture.Width, _picture.Height);
        _thirds.Data = Geometry.Parse(FormattableString.Invariant(
            $"M{w / 3},0 V{h} M{w * 2 / 3},0 V{h} M0,{h / 3} H{w} M0,{h * 2 / 3} H{w}"));
        _picture.UpdateLayout();
        _mouse.Confine();
        _moved = true;
    }

    /// <summary>A viewpoint at this place that looks at the aircraft's origin.</summary>
    private static CameraPose Facing(double forward, double right, double up) => new(forward, right, up,
        Math.Atan2(-right, -forward) * 180 / Math.PI, Math.Atan2(-up, Math.Sqrt(forward * forward + right * right)) * 180 / Math.PI, 0, LookFov);

    /// <summary>Stands a little behind and above a camera, looking the way it looks.</summary>
    private void FrameSlot(SlotState slot)
    {
        CameraPose p = CameraMath.ToPose(slot.View) with { Roll = 0 };
        Vector3 back = CameraMath.Frame(p).Look * (float)-(_radius * 0.35);
        Viewpoint = p with { Forward = p.Forward + back.Z, Right = p.Right + back.X, Up = p.Up + back.Y + _radius * 0.08 };
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        // The name is being typed: a click on the picture must not take the keyboard away.
        if (_held is not null) { e.Handled = true; return; }
        bool hadFocus = IsKeyboardFocusWithin;
        Focus();
        if (_edit is not null)
        {
            if (_edit.IsPaused && _picture.IsMouseOver) Resume();
            e.Handled = true;
            return;
        }
        if (e.ChangedButton == MouseButton.Right)
        {
            _lookFrom = e.GetPosition(this);
            CaptureMouse();
        }
        else if (e.ChangedButton == MouseButton.Left) ClickAt(e.GetPosition(_picture), e.ClickCount);
        e.Handled = !hadFocus || e.ChangedButton != MouseButton.Left;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_lookFrom is not Point from) return;
        if (e.RightButton == MouseButtonState.Released) { StopLooking(); return; }
        Point at = e.GetPosition(this);
        _lookFrom = at;
        // Dragging takes hold of the scene less firmly than aiming a camera, so it turns faster.
        _viewpoint = FlyControl.Aim(_viewpoint, (at.X - from.X) * 3, (at.Y - from.Y) * 3, Sensitivity, InvertTilt);
        _moved = true;
    }

    private void StopLooking()
    {
        if (_lookFrom is null) return;
        _lookFrom = null;
        ReleaseMouseCapture();
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        int notches = Math.Sign(e.Delta) * Math.Max(1, Math.Abs(e.Delta) / Mouse.MouseWheelDeltaForOneLine);
        if (_edit is null || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) Speed = FlyControl.WheelSpeed(_speed, notches);
        else EditPose = _edit.Pose with { Fov = FlyControl.WheelFov(_edit.Pose.Fov, notches) };
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        e.Handled = Command(key, Keyboard.Modifiers) || key is Key.LeftAlt or Key.RightAlt;
    }

    /// <summary>Does what a key asks for. False when it means nothing here.</summary>
    internal bool Command(Key key, ModifierKeys with)
    {
        if (with.HasFlag(ModifierKeys.Control))
        {
            // Ctrl flies down. In a shortcut it was not meant to, so that movement is taken back.
            if (key is Key.Z or Key.Y && _beforeCtrl is CameraPose before)
            {
                if (_edit is null) _viewpoint = before; else _edit.Pose = before;
                _keys.Clear();
                _moved = true;
            }
            return _edit is not null && key is Key.Z or Key.Y;
        }
        if (_held is not null)
        {
            // The view on screen waits for its name. Any other key would act on something that is not in sight.
            if (key is Key.Enter or Key.Escape) HeldAnswered?.Invoke(key == Key.Enter);
            return key is Key.Enter or Key.Escape or Key.N or Key.F or Key.Delete;
        }
        switch (key)
        {
            case Key.Enter when _edit is not null: EndEdit(true); return true;
            case Key.Escape when _edit is not null: EndEdit(false); return true;
            case Key.Tab when _edit is not null: if (_edit.IsPaused) Resume(); else Pause(); return true;
            case Key.Tab: EditSelectedWanted?.Invoke(); return true;
            case Key.M when _edit is not null: EditPose = CameraMath.Mirror(_edit.Pose); return true;
            case Key.N when _edit is null: NewViewWanted?.Invoke(); return true;
            case Key.Delete when _edit is null && _selected is int slot: ClearWanted?.Invoke(slot); return true;
            case Key.F when _edit is null:
                if (_selected is int i && i < _slots.Count && !_slots[i].View.IsUnused) FrameSlot(_slots[i]); else FrameAircraft();
                return true;
            default: return false;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        CompositionTarget.Rendering += OnFrame;
        ComponentDispatcher.ThreadPreprocessMessage += OnKeyMessage;
        if (Window.GetWindow(this) is Window w)
        {
            w.Deactivated += OnDeactivated;
            w.LocationChanged += OnWindowMoved;
            (PresentationSource.FromVisual(w) as HwndSource)?.AddHook(OnWindowMessage);
        }
        Arrange();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        CompositionTarget.Rendering -= OnFrame;
        ComponentDispatcher.ThreadPreprocessMessage -= OnKeyMessage;
        LetGo();
    }

    private void OnDeactivated(object? sender, EventArgs e) => LetGo();

    private void OnWindowMoved(object? sender, EventArgs e) => _mouse.Confine();

    /// <summary>Gives everything back when the keyboard goes elsewhere: mouse, held keys and Windows' own shortcuts.</summary>
    internal void LetGo()
    {
        _keys.Clear();
        _beforeCtrl = null;
        StopLooking();
        Pause();
        _shift.End();
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        TimeSpan now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame) return;
        double seconds = (now - _lastFrame).TotalSeconds;
        _lastFrame = now;
        Step(seconds);
    }

    /// <summary>Flying keys are read by their place on the keyboard, before anything turns them into letters.</summary>
    private void OnKeyMessage(ref MSG m, ref bool handled)
    {
        if (m.message is not (KeyDownMessage or KeyUpMessage or SystemKeyDown or SystemKeyUp) || !IsKeyboardFocused) return;
        KeyMessage((int)(m.lParam.ToInt64() >> 16) & 0xFF, m.message is KeyDownMessage or SystemKeyDown);
    }

    internal void KeyMessage(int scanCode, bool down)
    {
        if (!down) { _keys.Release(scanCode); return; }
        if (!_keys.Held.HasFlag(FlyKeys.Down) && _keys.Press(scanCode) && _keys.Held.HasFlag(FlyKeys.Down)) _beforeCtrl = EditPose;
        else _keys.Press(scanCode);
    }

    private IntPtr OnWindowMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Alt is held to change the speed. It must not move the focus to the window's menu.
        if (message == SystemCommand && (wParam.ToInt64() & 0xFFF0) == KeyMenu && IsKeyboardFocusWithin) handled = true;
        return IntPtr.Zero;
    }

    private static TextBlock Label() => new()
    {
        Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(150, 20, 20, 20)), Padding = new Thickness(5, 1, 5, 2),
        FontSize = 12, MaxWidth = 200, TextTrimming = TextTrimming.CharacterEllipsis, Visibility = Visibility.Collapsed,
    };
}
