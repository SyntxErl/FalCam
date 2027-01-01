using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Falcam.App.Dialogs;
using Falcam.App.Panels;
using Falcam.App.Scene;
using Falcam.Core.Camera;
using Falcam.Core.Editing;
using Falcam.Core.Files;
using Falcam.Core.Library;
using Microsoft.Win32;

namespace Falcam.App;

/// <summary>The library, and the ways views go between it and the slots.</summary>
public sealed partial class MainWindow
{
    private readonly NameViewBox _nameBox = new();
    private readonly Border _lookBar = new() { Visibility = Visibility.Collapsed, BorderThickness = new Thickness(1), Padding = new Thickness(14, 10, 8, 10), Margin = new Thickness(12), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly TextBlock _lookText = Ui.Text();
    private readonly Button _offer = new() { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    private ViewPictures _pictures = null!;
    private LibraryPanel _library = null!;
    private string _lastCategory = "";
    private (SavedView View, int Slot)? _looking;

    private const string PackFilter = "FalCam pack|*.falcam";

    /// <summary>The packs among files that are dragged here.</summary>
    internal static IReadOnlyList<string> PacksIn(IDataObject data) => data.GetData(DataFormats.FileDrop) is string[] files
        ? files.Where(f => f.EndsWith(".falcam", StringComparison.OrdinalIgnoreCase)).ToList() : [];

    /// <summary>Takes packs in. Whatever goes wrong with a stranger's file ends in a sentence.</summary>
    private async void Import(IReadOnlyList<string> files)
    {
        try { await _state.ImportAsync(files); }
        catch (Exception e) when (e is not OutOfMemoryException) { _state.Say($"The pack could not be read: {e.Message}"); }
    }

    private SetupPanel _setup = null!;
    private readonly RadioButton _libraryTab = new() { Content = "Library", GroupName = "Right" }, _setupTab = new() { Content = "Setup", GroupName = "Right" };

    internal LibraryPanel LibraryPanel => _library;
    internal SetupPanel SetupPanel => _setup;

    /// <summary>Shows the Setup tab or the Library.</summary>
    internal void ShowSetupTab(bool open)
    {
        (open ? _setupTab : _libraryTab).IsChecked = true;
        _library.Show(!open);
        _setup.Show(open);
        MarkStations(open);
        if (_state.Settings.SetupOpen != open) _state.Settings = _state.Settings with { SetupOpen = open };
    }

    internal NameViewBox NameBox => _nameBox;
    internal bool IsLooking => _looking is not null;

    private void AddLibrary(Settings s)
    {
        _columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
        _columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(s.LibraryWidth), MinWidth = 200 });
        _pictures = new ViewPictures(_state, () => _scene.Pictures, () => _scene.Shown is not null && _scene.Shown.Parts == _state.Dresser?.Parts);
        _library = new LibraryPanel(_state, _pictures);
        Add(Splitter(), 3);
        _setup = new SetupPanel(_state) { HasModel = n => _scene.Shown?.HasModel(n) != false };
        var right = new DockPanel { Background = Ui.Brush("Face") };
        var tabs = new UniformGrid { Rows = 1, Height = 32 };
        foreach ((RadioButton tab, bool setup) in new[] { (_libraryTab, false), (_setupTab, true) })
        {
            tab.SetResourceReference(StyleProperty, "Tab");
            tab.Checked += (_, _) => ShowSetupTab(setup);
            tabs.Children.Add(tab);
        }
        right.Children.Add(tabs.Dock(Dock.Top));
        var parts = new Grid();
        parts.Children.Add(_library);
        parts.Children.Add(_setup);
        right.Children.Add(parts);
        Add(right, 4);
        ShowSetupTab(s.SetupOpen);
        _library.AssignWanted += Assign;
        _library.EditWanted += EditInLibrary;
        _library.ImportWanted += () =>
        {
            var open = new OpenFileDialog { Filter = PackFilter, Multiselect = true };
            if (open.ShowDialog(this) == true) Import(open.FileNames);
        };
        _library.ExportWanted += (views, name) =>
        {
            var save = new SaveFileDialog { Filter = PackFilter, FileName = string.Concat(name.Split(System.IO.Path.GetInvalidFileNameChars())) };
            if (save.ShowDialog(this) == true) _state.Export(save.FileName, views);
        };
        AllowDrop = true;
        DragOver += (_, e) => { e.Effects = PacksIn(e.Data).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        Drop += (_, e) => { if (PacksIn(e.Data) is { Count: > 0 } packs) { ShowSetupTab(false); Import(packs); } };

        foreach ((Border frame, int slot) in _slots.Frames.Select((f, i) => (f, i)))
        {
            frame.AllowDrop = true;
            frame.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(LibrarySheet.DragFormat) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            frame.DragEnter += (_, _) => frame.Background = Ui.Brush("Selected");
            frame.DragLeave += (_, _) => frame.Background = Brushes.Transparent;
            frame.Drop += (_, e) =>
            {
                frame.Background = Brushes.Transparent;
                if (e.Data.GetData(LibrarySheet.DragFormat) is Guid id && _state.FindView(id) is SavedView view)
                    Dispatcher.InvokeAsync(() => Assign(view, slot), DispatcherPriority.Background);
            };
        }

        _offer.Click += (_, _) => _state.StatusOffer?.Do();
        _lookBar.Background = Ui.Brush("Face");
        _lookBar.BorderBrush = Ui.Brush("Line");
        _lookText.Margin = new Thickness(0, 0, 14, 0);
        _lookText.TextTrimming = TextTrimming.CharacterEllipsis;
        _lookText.MaxWidth = 420;
        _lookBar.Child = Ui.Row(_lookText, Ui.Button("Assign", UseAsIs, "Uses the view as it is", main: true), Ui.Button("Adjust", Adjust, "Changes a copy for this aircraft"), Ui.Button("Cancel", () => _scene.EndEdit(false), "Esc"));
    }

    partial void PlaceParts(Settings s) => _columns.ColumnDefinitions[4].Width = new GridLength(s.LibraryWidth);

    partial void RememberParts() => _state.Settings = _state.Settings with { LibraryWidth = _columns.ColumnDefinitions[4].ActualWidth };

    private void MarkStations(bool open) => _scene.SetStations(_state.Dresser?.Stations ?? [], _state.SelectedStation, open);

    partial void ShowParts(int changed)
    {
        MarkStations(_state.Settings.SetupOpen);
        SavedView? chosen = _library.Chosen;
        _scene.SetGhost(chosen is null || _state.ModelProblem is not null ? null : CameraMath.ToPose(chosen.View));
    }

    /// <summary>Asks for the name of a view just framed. Going back returns to it exactly as it was.</summary>
    private void NameNewView(CameraPose pose)
    {
        // Going back continues the same edit, so that it still knows where it started.
        Editing editing = _ending!;
        string name = _state.Session.Library.FreeName($"{editing.Jet.Entry.Name} view 1");
        AskName(name, CameraMath.ToBms(pose), withSlot: true, () => { Unnamed(null); Begin(editing, pose); });
        Unnamed((editing, pose));
    }

    /// <summary>Remembers the view that waits for its name, and keeps it in sight meanwhile.</summary>
    private void Unnamed((Editing Editing, CameraPose Pose)? view)
    {
        _unnamed = view;
        _scene.Hold(view?.Pose);
    }

    private void SaveSlotToLibrary(SlotState slot)
    {
        if (PutAside() is string aside) _state.Do(aside);
        AskName(_state.Session.Library.FreeName(OwnName(slot) ?? $"{_state.Current!.Entry.Name} view 1"), slot.View, withSlot: false, () => _scene.Focus());
    }

    private void AskName(string name, BmsView view, bool withSlot, Action back)
    {
        IReadOnlyList<string> slots = withSlot && _state.Current is { Problem: null } jet ? jet.Slots.Select(_state.NameOf).ToList() : [];
        _nameBox.Ask(name, _state.Session.Library.Categories, _lastCategory, slots, (typed, category, slot) =>
        {
            if (_state.SaveView(typed, category, view, slot, out SavedView? saved) is string problem) return problem;
            Unnamed(null);
            _lastCategory = saved!.Category;
            _pictures.Take(saved);
            // Only now is nothing open any more, so that Undo can stand beside the sentence.
            Refresh();
            // Ready for the next view at once: N works again without a click.
            Dispatcher.InvokeAsync(_scene.Focus, DispatcherPriority.Input);
            return null;
        }, back);
    }

    /// <summary>Puts an adjusted camera in its slot, and offers the library view it came from the same change.</summary>
    private void KeepSlot(OpenAircraft jet, SlotState slot, BmsView view)
    {
        SavedView? from = slot.View.IsUnused ? null : _state.Session.Library.Matching(slot.View);
        string said = _state.Session.SetSlot(jet, slot.Index, view, OwnName(slot));
        _state.Say(said, _state.Session.CanUndo, from is null || slot.View.IsSameAs(view) ? null : ("Update library", () => ChangeInLibrary(from, view)));
    }

    private void ChangeInLibrary(SavedView view, BmsView numbers)
    {
        if (_state.Session.Library.Views.FirstOrDefault(v => v.Id == view.Id) is not SavedView now)
        {
            // It was deleted meanwhile, but what was just framed is wanted.
            string added = _state.Session.AddToLibrary(_state.Session.Library.FreeName(view.Name), view.Category, numbers, view.Aircraft, out SavedView again, setup: _state.SetupToSave);
            _pictures.Take(again);
            _state.Do(added);
            return;
        }
        _pictures.Remember(now);
        // Slots keep their own numbers. Two that differ under one name would be hard to tell apart.
        IReadOnlyList<(OpenAircraft, int)> slots = now.View.IsSameAs(numbers) ? [] : _state.SlotsHolding(now);
        string said = _state.Session.ChangeInLibrary(view.Id, v => v with { View = numbers, Setup = _state.SetupToSave ?? v.Setup });
        SavedView changed = now with { View = numbers, Setup = _state.SetupToSave ?? now.Setup };
        _pictures.Take(changed);
        _state.Say(said, _state.Session.CanUndo, slots.Count == 0 ? null : ($"Update slots ({slots.Count})", () => _state.Do(_state.Session.UpdateSlots(slots, now.View, changed))));
    }

    private Editing LibraryEditing(SavedView view, OpenAircraft jet) => new($"\"{view.Name}\" in the library", CameraMath.ToPose(view.View),
        pose => ChangeInLibrary(view, CameraMath.ToBms(pose)), jet, _state.Theater!, LibraryView: view.Id);

    private void EditInLibrary(SavedView view)
    {
        if (_state.Current is null || _state.ModelProblem is not null) return;
        // It is open already: beginning again would throw away what was adjusted.
        if (_editing is Editing open && (open.LibraryView == view.Id || open.MadeFrom == view.Id)) { _scene.Focus(); return; }
        // One that comes with BMS or FalCam cannot be changed: what is made of it is a view of the user's.
        Begin(_state.IsFixed(view.Id) ? new Editing("the new view", CameraMath.ToPose(view.View), NameNewView, _state.Current, _state.Theater!, MadeFrom: view.Id) : LibraryEditing(view, _state.Current));
        // Opening a saved view is first of all looking at it: a click in the picture or Tab takes hold of it.
        _scene.Pause();
    }

    /// <summary>Puts a library view in a slot. One from another kind of aircraft is shown on this one first.</summary>
    internal void Assign(SavedView view, int slot)
    {
        if (IsUnfinished) { _state.Say("Keep or discard the open view first."); return; }
        if (_state.Current is not { Problem: null } jet) return;
        if (!_state.MustLookFirst(view) || _state.ModelProblem is not null) { _state.Assign(view, slot); return; }
        Begin(new Editing($"\"{view.Name}\" on this aircraft", CameraMath.ToPose(view.View), pose => KeepAdjusted(view, slot, pose), jet, _state.Theater!));
        _looking = (view, slot);
        _scene.Pause();
        _lookText.Text = $"\"{view.Name}\" was framed on {view.Aircraft}. In slot {slot + 1} it looks like this.";
        _lookBar.Show(true);
        ShowMode();
    }

    internal void UseAsIs()
    {
        if (_looking is not (SavedView view, int slot)) return;
        _scene.EndEdit(false);
        _state.Assign(view, slot);
    }

    internal void Adjust()
    {
        _lookBar.Show(false);
        _scene.Resume();
        ShowMode();
    }

    private void KeepAdjusted(SavedView view, int slot, CameraPose pose)
    {
        BmsView numbers = CameraMath.ToBms(pose);
        if (numbers.IsSameAs(view.View)) { _state.Assign(view, slot); return; }
        _state.AssignAdjusted(view, numbers, slot, out SavedView? saved);
        if (saved is not null) _pictures.Take(saved);
    }

    private void StopLooking()
    {
        _looking = null;
        _lookBar.Show(false);
    }

    /// <summary>Copies the four views to other aircraft.</summary>
    private void CopyToOthers()
    {
        if (_state.Current is not { Problem: null } jet) return;
        var window = new CopyViewsWindow(jet.Entry.Name, _state.CopyTargets) { Owner = this };
        if (window.ShowDialog() == true) _state.Do(_state.Session.CopyAll(jet, window.Chosen));
    }
}
