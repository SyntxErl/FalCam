using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Falcam.App.Dialogs;
using Falcam.App.Panels;
using Falcam.App.Scene;
using Falcam.Core.Camera;
using Falcam.Core.Data;
using Falcam.Core.Editing;
using Falcam.Core.Files;
using Falcam.Core.Install;
using Falcam.Core.Library;
using Falcam.Core.Setup;
using Falcam.Rendering;
using Microsoft.Win32;

namespace Falcam.App;

/// <summary>FalCam's window: the aircraft on the left, the 3D view with the slots in the middle, the library on the right.</summary>
public sealed partial class MainWindow : Window
{
    private readonly AppState _state;
    private readonly SceneView _scene;
    private readonly AircraftPanel _aircraft;
    private readonly CameraBar _bar;
    private readonly ComboBox _theater = new() { MinWidth = 150, ToolTip = "Theater" };
    private readonly ComboBox _model = new() { MinWidth = 140, Margin = new Thickness(0, 0, 8, 0), ToolTip = "Aircraft that share this file" };
    private readonly ComboBox _livery = new() { MinWidth = 90, ToolTip = "Livery, only for looking" };
    private readonly TextBlock _name = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 1) };
    private readonly TextBlock _shared = Ui.Text(dim: true);
    private readonly TextBlock _mode = new() { Foreground = Brushes.White, FontWeight = FontWeights.SemiBold };
    private readonly Border _frame = new() { BorderThickness = new Thickness(2) };
    private readonly TextBlock _instead = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 460, TextAlignment = TextAlignment.Center };
    private readonly TextBlock _keysText = Ui.Text(dim: true);
    private readonly DockPanel _keys = new() { Margin = new Thickness(8, 4, 8, 0) };
    private readonly TextBlock _status = Ui.Text();
    private readonly Button _undo;
    private readonly TextBlock _busy = Ui.Text(dim: true);
    private StackPanel _finish = null!;
    private readonly Button _copy = new() { Content = "Copy views", ToolTip = "Puts these four views on other aircraft" };
    private readonly Button _options = new() { Content = "Options", Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _columns = new();
    private readonly RowDefinition _slotsRow = new() { Height = new GridLength(128), MinHeight = 70 };
    private Panels.SlotsPanel _slots = null!;
    private bool _filling;
    private string? _framed;
    private string _dressed = "";
    private int _dressing;

    /// <summary>What was in use after memory was last tidied.</summary>
    private long _tidied;
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>What is being edited, and what to do with it when the edit ends.</summary>
    /// <param name="What">What it is, as said in a sentence.</param>
    /// <param name="Start">Where the camera was.</param>
    /// <param name="Keep">Takes the view.</param>
    /// <param name="Jet">The aircraft it is framed on.</param>
    /// <param name="Theater">That aircraft's theater.</param>
    /// <param name="Slot">The slot it changes, or null.</param>
    /// <param name="LibraryView">The library view it changes, or null.</param>
    /// <param name="MadeFrom">The stock view it started from, or null.</param>
    private sealed record Editing(string What, CameraPose Start, Action<CameraPose> Keep, OpenAircraft Jet, Theater Theater,
                                  int? Slot = null, Guid? LibraryView = null, Guid? MadeFrom = null);
    private Editing? _editing;

    /// <summary>A framed view whose name is being asked.</summary>
    private (Editing Editing, CameraPose Pose)? _unnamed;

    /// <summary>Whether a view is being framed or named. Nothing may replace it without putting it aside.</summary>
    private bool IsUnfinished => _editing is not null || _unnamed is not null;

    public MainWindow(AppState state)
    {
        _state = state;
        // The panels show the settings from the moment they are built.
        _state.LoadSettings();
        Title = "FalCam";
        SetResourceReference(StyleProperty, "AppWindow");
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/FalCam;component/Falcam.ico"));
        FontSize = 13;
        (MinWidth, MinHeight) = (800, 560);
        _scene = new SceneView(System.IO.Path.Combine(state.UserFolder, "shift-keys.txt"));
        (_scene.Aspect, _scene.WireframesVisible, _scene.ThirdsVisible) = (state.Settings.Aspect, !state.Settings.HideWireframes, state.Settings.Thirds);
        _undo = Ui.Button("Undo", () => { if (!IsUnfinished) _state.Undo(); }, "Ctrl+Z");
        _aircraft = new AircraftPanel(state);

        _state.ShowModel = async (model, livery, cancel) =>
        {
            OpenedAircraft opened = await AircraftScene.OpenAsync(_state.Install!, _state.Theater!, model.ModelNumber, livery, cancel);
            cancel.ThrowIfCancellationRequested();
            _state.TakeModel(opened.Parts, opened.Slots);
            (Dresser dresser, AircraftSetup setup) = (_state.Dresser!, _state.Setup);
            IReadOnlyList<PlacedModel> stores = await Task.Run(() => dresser.StoresOf(setup), cancel);
            await _scene.ShowAircraftAsync(opened, dresser.Controls.LookOf(setup.States), stores, cancel);
            _scene.SetSlots(Named(_state.Current!.Slots), _state.SelectedSlot);
            // A new aircraft is framed; another livery of the same one leaves the user where they stand.
            string shown = $"{_state.Current.Entry.File.FullPath}|{model.ModelNumber}";
            if (_framed != shown && (_framed is not null || _state.Settings.Viewpoint is null))
            {
                _scene.FrameAircraft();
                _scene.SuitSpeed();
            }
            _framed = shown;
            _dressed = $"{shown}|{livery}";
            _slots.Subject = $"{_dressed}|{setup.GetHashCode()}";
            // Something may have been changed while this was loading.
            if (!_state.Setup.Equals(setup)) await DressAsync(true);
        };
        _state.ShowSetup = DressAsync;
        _state.SetAside = PutAside;
        _state.ShowNothing = () => { _scene.ShowNothing(); _framed = ""; _slots.Subject = null; };

        _bar = new CameraBar(state, _scene, CameraInHand, SetCameraInHand, BeginNewView);
        Content = Build();

        _scene.SlotClicked += i => _state.SelectSlot(i);
        _scene.Broke += e => App.Note(_state.UserFolder, e);
        _scene.SlotDoubleClicked += i => BeginSlotEdit(i, aim: false);
        _scene.StationClicked += i => _setup.ChooseStation(i);
        _scene.EditSelectedWanted += () => { if (_state.SelectedSlot is int i) BeginSlotEdit(i, aim: true); };
        _scene.NewViewWanted += BeginNewView;
        _scene.ClearWanted += i => _slots.Clear(i);
        _aircraft.Opened += () => _scene.Focus();
        _scene.EditEnded += OnEditEnded;
        _scene.HeldAnswered += save => { if (save) _nameBox.Save(); else _nameBox.Back(); };
        _scene.Changed += ShowMode;
        _scene.AspectChanged += () => _slots.Refresh();
        _state.Changed += Refresh;
        PreviewKeyDown += OnKey;
        SourceInitialized += (_, _) => Place();
        Loaded += async (_, _) => await StartAsync();
        Closing += (_, e) => { if (!e.Cancel) Remember(); };
        _save.Tick += (_, _) => { SaveUnfinished(); TidyMemory(); };
        Closed += (_, _) => _save.Stop();
    }

    /// <summary>Shows the setup on the aircraft on screen. Only the newest of several quick changes counts.</summary>
    private async Task DressAsync(bool done)
    {
        int mine = ++_dressing;
        if (_state.Dresser is not Dresser dresser || _scene.Shown?.Parts != dresser.Parts) return;
        AircraftSetup setup = _state.Setup;
        IReadOnlyList<PlacedModel> stores = await Task.Run(() => dresser.StoresOf(setup));
        if (mine != _dressing || _state.Dresser != dresser) return;
        await _scene.ShowSetupAsync(dresser.Controls.LookOf(setup.States), stores);
        _setup.Refresh();
        if (!done || mine != _dressing || _state.Dresser != dresser) return;
        // The small pictures follow when the hand is off the slider.
        _slots.Subject = $"{_dressed}|{setup.GetHashCode()}";
        _slots.Refresh();
    }

    internal AppState State => _state;

    /// <summary>The setup on screen, as a mark that changes with it.</summary>
    internal string? Dressed => _slots.Subject;
    internal SceneView Scene => _scene;
    internal Button UndoButton => _undo;
    internal bool IsReady { get; private set; }

    /// <summary>Which aircraft and model is drawn; empty when none is.</summary>
    internal string? Drawn => _framed;

    /// <summary>Finds BMS, or asks for its folder when it is in none of the usual places.</summary>
    private async Task StartAsync()
    {
        string? problem = await _state.StartAsync();
        while (problem is not null)
        {
            _instead.Text = problem;
            MessageBoxResult answer = MessageBox.Show(this, $"{problem}\n\nChoose the folder Falcon BMS is installed in.", "FalCam", MessageBoxButton.OKCancel);
            var folder = new OpenFolderDialog { Title = "The folder Falcon BMS is installed in" };
            if (answer != MessageBoxResult.OK || folder.ShowDialog(this) != true) { Close(); return; }
            problem = await _state.StartAsync([folder.FolderName]);
        }
        Settings s = _state.Settings;
        (_scene.Sensitivity, _scene.InvertTilt) = (s.Sensitivity, s.InvertTilt);
        if (s.Viewpoint is CameraPose p) _scene.Viewpoint = p;
        if (s.Speed > 0) _scene.Speed = s.Speed;
        IsReady = true;
        _save.Start();
        Refresh();
        _ = _state.SweepAsync();
    }

    private UIElement Build()
    {
        var head = new DockPanel { Height = 44, LastChildFill = false, Background = Ui.Brush("Surround") };
        var left = Ui.Row(_theater);
        left.Margin = new Thickness(8, 0, 0, 0);
        left.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(left.Dock(Dock.Left));
        AddApply(head);
        head.Children.Add(_options.Dock(Dock.Right));
        _options.Click += (_, _) => ShowOptions();

        var bottom = new DockPanel { Height = 34, Background = Ui.Brush("Surround") };
        _undo.VerticalAlignment = VerticalAlignment.Center;
        _status.Margin = new Thickness(8, 0, 10, 0);
        _status.TextTrimming = TextTrimming.CharacterEllipsis;
        _busy.Margin = new Thickness(10, 0, 10, 0);
        bottom.Children.Add(_busy.Dock(Dock.Right));
        bottom.Children.Add(_status.Dock(Dock.Left));
        bottom.Children.Add(_undo.Dock(Dock.Left));
        bottom.Children.Add(_offer.Dock(Dock.Left));
        _undo.HorizontalAlignment = HorizontalAlignment.Left;

        Settings s = _state.Settings;
        _columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(s.ListWidth), MinWidth = 140 });
        _columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
        _columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 380 });
        Add(_aircraft, 0);
        Add(Splitter(), 1);
        Add(Middle(), 2);
        AddLibrary(s);

        var root = new DockPanel { Background = Ui.Brush("Face") };
        root.Children.Add(head.Dock(Dock.Top));
        root.Children.Add(_notice.Dock(Dock.Top));
        root.Children.Add(bottom.Dock(Dock.Bottom));
        root.Children.Add(_columns);

        _theater.SelectionChanged += (_, _) => { if (!_filling && _theater.SelectedItem is ComboBoxItem { Tag: Theater t }) _ = _state.ChooseTheaterAsync(t); };
        _model.SelectionChanged += (_, _) => { if (!_filling && _model.SelectedItem is ComboBoxItem { Tag: AircraftModel m }) _ = _state.ChooseAircraftAsync(_state.Current!.Entry, m); };
        _livery.SelectionChanged += (_, _) => { if (!_filling && _livery.SelectedIndex >= 0) _ = _state.ChooseLiveryAsync(_livery.SelectedIndex); };
        return root;
    }

    private void Add(UIElement element, int column)
    {
        Grid.SetColumn(element, column);
        _columns.Children.Add(element);
    }

    private static GridSplitter Splitter() => new() { Width = 5, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Ui.Brush("Surround"), Focusable = false };

    private DockPanel Middle()
    {
        var top = new DockPanel { Height = 40, Margin = new Thickness(8, 0, 8, 0), LastChildFill = false };
        top.Children.Add(_name.Dock(Dock.Left));
        _model.VerticalAlignment = _livery.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(_model.Dock(Dock.Left));
        top.Children.Add(_livery.Dock(Dock.Left));
        _shared.Margin = new Thickness(10, 0, 0, 0);
        top.Children.Add(_shared.Dock(Dock.Left));
        _copy.VerticalAlignment = VerticalAlignment.Center;
        _copy.Click += (_, _) => CopyToOthers();
        top.Children.Add(_copy.Dock(Dock.Right));
        _finish = Ui.Row(Ui.Button("Keep", () => Finish(true), "Enter", main: true), Ui.Button("Discard", () => Finish(false), "Esc"));
        _finish.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(_finish.Dock(Dock.Right));

        _frame.Child = _scene;
        var badge = new Border { Background = new SolidColorBrush(Color.FromArgb(170, 20, 20, 20)), Padding = new Thickness(8, 3, 8, 4), Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = _mode, IsHitTestVisible = false };
        var view = new Grid { MinHeight = 120 };
        view.Children.Add(_frame);
        view.Children.Add(badge);
        view.Children.Add(_instead);
        view.Children.Add(_nameBox);
        view.Children.Add(_lookBar);
        _instead.IsHitTestVisible = false;

        _keysText.TextTrimming = TextTrimming.CharacterEllipsis;
        _keys.Children.Add(Ui.Button("Hide", () => { _state.Settings = _state.Settings with { HideKeys = true }; Refresh(); }, "Hide this line. Options brings it back").Dock(Dock.Right));
        _keys.Children.Add(_keysText);

        // The slots stand right under the picture they are about, and the user decides how large they are.
        var rows = new Grid();
        rows.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 120 });
        rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rows.RowDefinitions.Add(_slotsRow);
        var between = new DockPanel();
        var grip = new GridSplitter { Height = 5, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Ui.Brush("Surround"), Focusable = false, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
        rows.Children.Add(view);
        Grid.SetRow(grip, 1);
        rows.Children.Add(grip);
        _slots = new Panels.SlotsPanel(_state, _scene, i => BeginSlotEdit(i, aim: false), SaveSlotToLibrary);
        Grid.SetRow(_slots, 2);
        rows.Children.Add(_slots);

        var middle = new DockPanel();
        middle.Children.Add(top.Dock(Dock.Top));
        middle.Children.Add(_bar.Dock(Dock.Bottom));
        middle.Children.Add(_keys.Dock(Dock.Bottom));
        middle.Children.Add(rows);
        return middle;
    }

    /// <summary>The camera the numbers belong to: the one being edited, else the selected slot's.</summary>
    private CameraPose? CameraInHand()
    {
        if (_scene.Mode == Mode.CameraEdit) return _scene.EditPose;
        // The numbers of a slot would stand under a picture they do not belong to.
        if (_unnamed is not null) return null;
        return Selected() is SlotState { View.IsUnused: false } slot ? CameraMath.ToPose(slot.View) : null;
    }

    /// <summary>Puts everything unfinished on disk.</summary>
    internal void SaveUnfinished()
    {
        if (IsReady) _state.SaveUnfinished(Unfinished());
    }

    /// <summary>
    /// Gives back what earlier aircraft left in memory. Each leaves up to a gigabyte, and .NET sees no hurry
    /// with it while there is room; but BMS may want that room. It takes about a tenth of a second, so it waits
    /// until nobody is flying.
    /// </summary>
    private void TidyMemory()
    {
        const long WorthIt = 512L << 20;
        if (_state.Busy is not null || !_scene.IsStill || GC.GetTotalMemory(false) - _tidied < WorthIt) return;
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        _tidied = GC.GetTotalMemory(false);
    }

    private SlotState? Selected() => _state.SelectedSlot is int i && _state.Current?.Slots is { } s && i < s.Count ? s[i] : null;

    private void SetCameraInHand(CameraPose pose, bool done)
    {
        if (_scene.Mode == Mode.CameraEdit) { _scene.EditPose = pose; return; }
        if (_unnamed is not null) return;
        if (Selected() is not SlotState slot) return;
        BmsView view = CameraMath.ToBms(pose);
        if (done) _state.Do(_state.Session.SetSlot(_state.Current!, slot.Index, view, OwnName(slot)));
        else _scene.SetSlots(Named(_state.Current!.Slots.Select(s => s.Index == slot.Index ? s with { View = view } : s)), slot.Index);
    }

    private List<SlotState> Named(IEnumerable<SlotState> slots) => slots.Select(s => s with { Name = _state.NameOf(s) }).ToList();

    /// <summary>
    /// The name a slot keeps when its camera is adjusted. "Slot 2" and "Empty" are not names, and a view that
    /// came with BMS or FalCam and is adjusted is no longer that one.
    /// </summary>
    private string? OwnName(SlotState slot) => slot.View.IsUnused || slot.Name == $"Slot {slot.Index + 1}"
        || _state.Stock.Any(s => s.View.Name == slot.Name && s.View.View.IsSameAs(slot.View))
        || IncludedViews.All.Any(v => v.Name == slot.Name && v.View.IsSameAs(slot.View)) ? null : slot.Name;

    /// <summary>Opens a slot's camera.</summary>
    /// <param name="index">The slot.</param>
    /// <param name="aim">Whether the mouse aims at once. After a click it stays free: opening is first of all looking.</param>
    private void BeginSlotEdit(int index, bool aim)
    {
        if (_state.Current is not { Problem: null } jet || _state.ModelProblem is not null) return;
        SlotState slot = jet.Slots[index];
        string what = $"slot {index + 1}";
        _state.SelectSlot(index);
        if (_editing?.What == what) { if (aim) _scene.Resume(); return; }
        Begin(SlotEditing(jet, slot));
        if (!aim) _scene.Pause();
    }

    private Editing SlotEditing(OpenAircraft jet, SlotState slot) => new($"slot {slot.Index + 1}", slot.View.IsUnused ? _scene.Viewpoint : CameraMath.ToPose(slot.View),
        pose => KeepSlot(jet, slot, CameraMath.ToBms(pose)), jet, _state.Theater!, Slot: slot.Index);

    /// <summary>What would be lost if FalCam were stopped now, or null.</summary>
    private Draft? Unfinished()
    {
        (Editing Editing, CameraPose Pose)? open = _unnamed ?? (_editing is Editing e && IsMoved(e, _scene.EditPose) ? (e, _scene.EditPose) : null);
        return open is not (Editing editing, CameraPose pose) ? null
            : new Draft(editing.What, CameraMath.ToBms(Rounded(pose)), editing.Theater.Name, editing.Jet.Entry.File.FullPath, editing.Slot, editing.LibraryView);
    }

    /// <summary>Opens a view that was open when FalCam was stopped, where it was and as what it was.</summary>
    internal async Task OpenOfferedAsync()
    {
        if (!IsReady || _state.TakeOffered() is not Draft d) return;
        if (_state.Theater?.Name != d.Theater && _state.Install!.Theaters.FirstOrDefault(t => t.Name == d.Theater) is Theater theater) await _state.ChooseTheaterAsync(theater);
        AircraftEntry? entry = _state.All.FirstOrDefault(a => a.File.FullPath.Equals(d.File, StringComparison.OrdinalIgnoreCase));
        if (entry is not null && _state.Current?.Entry.File.FullPath != entry.File.FullPath) await _state.ChooseAircraftAsync(entry);
        if (entry is not null && _state.Current?.Entry.File.FullPath != entry.File.FullPath)
        {
            // The user went elsewhere while it was loading.
            _state.OfferAgain(d);
            return;
        }
        if (entry is null || _state.Current is not OpenAircraft jet || _state.ModelProblem is not null)
        {
            // Its aircraft cannot be shown any more, but the view is worth keeping.
            _state.SaveView(_state.Session.Library.FreeName("Unfinished view"), "", d.View, null, out _, System.IO.Path.GetFileNameWithoutExtension(d.File));
            return;
        }
        SavedView? view = _state.Session.Library.Views.FirstOrDefault(v => v.Id == d.LibraryView);
        Editing editing = d.Slot is int slot && jet.Problem is null ? SlotEditing(jet, jet.Slots[slot]) : view is not null ? LibraryEditing(view, jet)
            : new Editing("the new view", _scene.Viewpoint, NameNewView, jet, _state.Theater!);
        Begin(editing, CameraMath.ToPose(d.View));
        _scene.Pause();
    }

    private void BeginNewView()
    {
        if (_state.Current is not OpenAircraft jet || _state.ModelProblem is not null) return;
        Begin(new Editing("the new view", _scene.Viewpoint, NameNewView, jet, _state.Theater!));
    }

    private void Begin(Editing editing, CameraPose? at = null)
    {
        // What the line said was about something else.
        if (PutAside() is string aside) _state.Do(aside); else if (_state.Status.Length > 0) _state.Say("");
        _editing = editing;
        _scene.BeginEdit(editing.Start);
        if (at is CameraPose pose) _scene.EditPose = pose;
        Refresh();
    }

    private void OnEditEnded(CameraPose pose, bool keep)
    {
        if (_editing is not Editing editing) return;
        _editing = null;
        StopLooking();
        pose = Rounded(pose);
        if (keep)
        {
            _ending = editing;
            editing.Keep(pose);
            _ending = null;
        }
        else if (Discard(editing, pose) is string said) _state.Do(said);
        Refresh();
    }

    /// <summary>The edit that is just being kept, for what its keeping starts.</summary>
    private Editing? _ending;

    private static bool IsMoved(Editing editing, CameraPose pose) => Rounded(pose) != Rounded(editing.Start);

    /// <summary>Remembers an edit that is given up, so that Undo opens it again. Null when nothing was moved.</summary>
    private string? Discard(Editing editing, CameraPose pose) => !IsMoved(editing, pose) ? null
        : _state.Session.NoteDiscardedEdit(editing.What, CameraMath.ToBms(Rounded(pose)), view => Reopen(editing, CameraMath.ToPose(view)));

    /// <summary>
    /// Ends what is being framed or named because something else begins, and remembers it for Undo. Tells what
    /// was put aside, or gives null when nothing would be lost.
    /// </summary>
    private string? PutAside()
    {
        _nameBox.Dismiss();
        if (_unnamed is (Editing named, CameraPose pose))
        {
            Unnamed(null);
            return Discard(named, pose);
        }
        if (_editing is not Editing editing) return null;
        CameraPose last = _scene.EditPose;
        _editing = null;
        StopLooking();
        _scene.EndEdit(false);
        return Discard(editing, last);
    }

    /// <summary>Opens an edit again, on the aircraft it belongs to.</summary>
    private async void Reopen(Editing editing, CameraPose at)
    {
        if (_state.Theater != editing.Theater) await _state.ChooseTheaterAsync(editing.Theater);
        if (_state.Current != editing.Jet)
        {
            string file = editing.Jet.Entry.File.FullPath;
            await _state.ChooseAircraftAsync(_state.All.FirstOrDefault(a => a.File.FullPath.Equals(file, StringComparison.OrdinalIgnoreCase)) ?? editing.Jet.Entry);
        }
        if (_state.Current == editing.Jet) Begin(editing, at);
        // The user went elsewhere while it was loading: it waits for the next Undo.
        else if (Discard(editing, at) is string said) _state.Do(said);
    }

    /// <summary>The view as an aircraft file can hold it, so that what is shown is what BMS gets.</summary>
    private static CameraPose Rounded(CameraPose p) => new(Math.Round(p.Forward, 4), Math.Round(p.Right, 4), Math.Round(p.Up, 4),
        Math.Round(p.Heading, 4), Math.Round(p.Tilt, 4), Math.Round(p.Roll, 4), Math.Round(p.Fov, 4));


    /// <summary>Shortcuts that work wherever the keyboard is, except while typing.</summary>
    private void OnKey(object sender, KeyEventArgs e)
    {
        bool typing = Keyboard.FocusedElement is TextBox;
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.Z or Key.Y)
        {
            if (typing && Keyboard.FocusedElement is TextBox { CanUndo: true }) return;
            if (_scene.IsKeyboardFocusWithin && _scene.Command(e.Key, ModifierKeys.Control)) { e.Handled = true; return; }
            if (IsUnfinished) return;
            if (e.Key == Key.Z) _state.Undo(); else _state.Redo();
            e.Handled = true;
        }
        else if (e.Key == Key.F3 || (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F && !_scene.IsKeyboardFocusWithin))
        {
            _aircraft.FocusSearch();
            e.Handled = true;
        }
    }

    private void Refresh()
    {
        _filling = true;
        if (_state.Install is not null)
        {
            if (_theater.Items.Count != _state.Install.Theaters.Count)
            {
                _theater.Items.Clear();
                foreach (Theater t in _state.Install.Theaters) _theater.Items.Add(new ComboBoxItem { Content = t.Name, Tag = t });
            }
            _theater.SelectedItem = _theater.Items.OfType<ComboBoxItem>().FirstOrDefault(i => ReferenceEquals(i.Tag, _state.Theater));
        }

        OpenAircraft? jet = _state.Current;
        _name.Text = jet?.Entry.Name ?? "";
        IReadOnlyList<AircraftModel> models = jet?.Entry.Models ?? [];
        _model.Items.Clear();
        foreach (AircraftModel m in models) _model.Items.Add(new ComboBoxItem { Content = m.Name, Tag = m });
        _model.SelectedIndex = models.ToList().FindIndex(m => m == _state.Model);
        _model.Show(models.Count > 1);
        _shared.Text = models.Count > 1 ? $"Also used by {string.Join(", ", models.Where(m => m != _state.Model).Select(m => m.Name))}" : "";
        _livery.Items.Clear();
        for (int i = 0; i < _state.LiveryCount; i++) _livery.Items.Add(new ComboBoxItem { Content = $"Livery {i + 1}" });
        _livery.SelectedIndex = _state.Livery;
        _livery.Show(_state.LiveryCount > 1);

        _instead.Text = _state.ModelProblem ?? "";
        _busy.Text = _state.Busy ?? "";
        _status.Text = _state.Status + (_state.LibraryProblem is string p ? $" {p}" : "");
        _undo.Show(!IsUnfinished && _state.StatusHasUndo && _state.Session?.CanUndo == true);
        _offer.Content = _state.StatusOffer?.Text;
        _offer.Show(_state.StatusOffer is not null);
        int changed = _state.Session?.ChangedAircraft.Count ?? 0;
        Title = jet is null ? "FalCam" : $"{jet.Entry.Name}{(changed > 0 ? " *" : "")} - FalCam";
        if (jet is not null) _scene.SetSlots(Named(jet.Slots), _state.SelectedSlot);
        ShowMode();
        ShowParts(changed);
        ShowApply(changed);
        _filling = false;
    }

    partial void ShowParts(int changed);

    /// <summary>Ends an edit with the mouse. The keyboard is back in the picture, unless a name is asked.</summary>
    private void Finish(bool keep)
    {
        _scene.Focus();
        _scene.EndEdit(keep);
    }

    private void ShowMode()
    {
        bool edit = _scene.Mode == Mode.CameraEdit, naming = _unnamed is not null;
        // The bar over a view from another aircraft has its own buttons.
        _finish.Show(edit && _lookBar.Visibility != Visibility.Visible);
        _copy.Show(!edit && !naming && _state.Current is { Problem: null });
        _mode.Text = naming ? "New view" : !edit ? "Free look" : _scene.IsPaused ? $"Camera edit: {_editing?.What}. The mouse is free." : $"Camera edit: {_editing?.What}";
        _frame.BorderBrush = edit || naming ? Brushes.White : Ui.Brush("Surround");
        _keysText.Text = naming ? "Enter save  \u00B7  Esc back" : !edit ? "N new view  \u00B7  Tab edit  \u00B7  WASD, Shift, Ctrl fly  \u00B7  Right-drag look  \u00B7  Wheel speed  \u00B7  F frame"
            : _scene.IsPaused ? "Click or Tab aim  \u00B7  Enter keep  \u00B7  Esc discard"
            : "Enter keep  \u00B7  Esc discard  \u00B7  Tab free mouse  \u00B7  WASD, Shift, Ctrl fly  \u00B7  Q, E roll  \u00B7  Wheel FOV  \u00B7  M mirror";
        _keysText.ToolTip = _keysText.Text;
        _keys.Show(!_state.Settings.HideKeys);
    }

    /// <summary>The few things that are a matter of taste.</summary>
    private void ShowOptions()
    {
        Settings s = _state.Settings;
        var speed = new Slider { Minimum = -1, Maximum = 1, Value = Math.Log10(s.Sensitivity), Width = 170, SmallChange = 0.05, LargeChange = 0.2 };
        System.Windows.Automation.AutomationProperties.SetName(speed, "Mouse sensitivity");
        speed.ValueChanged += (_, e) => _state.Settings = _state.Settings with { Sensitivity = _scene.Sensitivity = Math.Round(Math.Pow(10, e.NewValue), 2) };
        var all = new StackPanel { Margin = new Thickness(14, 10, 14, 10) };
        all.Children.Add(new TextBlock { Text = "Mouse sensitivity" });
        all.Children.Add(speed);
        all.Children.Add(Ui.Tick("Invert tilt", s.InvertTilt, on => _state.Settings = _state.Settings with { InvertTilt = _scene.InvertTilt = on }));
        all.Children.Add(Ui.Tick("Key hints", !s.HideKeys, on => { _state.Settings = _state.Settings with { HideKeys = !on }; ShowMode(); }));
        var popup = new System.Windows.Controls.Primitives.Popup();
        void Leaving(Action to) { popup.IsOpen = false; to(); }
        var links = Ui.Row(Ui.Button("Data folder", () => Leaving(() => { System.IO.Directory.CreateDirectory(_state.UserFolder); AboutWindow.Open(_state.UserFolder); }), "Your library, settings and backups"),
            Ui.Button("About", () => Leaving(() => new AboutWindow { Owner = this }.ShowDialog())));
        links.Margin = new Thickness(0, 10, 0, 0);
        all.Children.Add(links);
        (popup.PlacementTarget, popup.Placement, popup.StaysOpen) = (_options, System.Windows.Controls.Primitives.PlacementMode.Bottom, false);
        popup.Child = new Border { Background = Ui.Brush("Face"), BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(1), Child = all };
        popup.IsOpen = true;
    }

    private void Place()
    {
        Settings s = _state.Settings;
        double[] at = Settings.OnScreen(s.Window ?? [], [SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight]);
        (Left, Top, Width, Height) = (at[0], at[1], at[2], at[3]);
        if (s.Maximised) WindowState = WindowState.Maximized;
        _columns.ColumnDefinitions[0].Width = new GridLength(s.ListWidth);
        _slotsRow.Height = new GridLength(s.SlotsHeight);
        PlaceParts(s);
    }

    partial void PlaceParts(Settings s);
    partial void RememberParts();

    private void Remember()
    {
        if (!IsReady) return;
        _state.Settings = _state.Settings with
        {
            Window = [RestoreBounds.Left, RestoreBounds.Top, RestoreBounds.Width, RestoreBounds.Height], Maximised = WindowState == WindowState.Maximized,
            Viewpoint = _scene.Viewpoint, Speed = _scene.Speed, ListWidth = _columns.ColumnDefinitions[0].ActualWidth,
            SlotsHeight = _slotsRow.ActualHeight,
        };
        RememberParts();
        _state.Settings.Save(_state.UserFolder);
        _save.Stop();
        _state.ForgetDrafts();
    }
}
