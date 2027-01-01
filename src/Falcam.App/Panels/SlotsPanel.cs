using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Falcam.App.Scene;
using Falcam.Core.Camera;
using Falcam.Core.Editing;
using Falcam.Core.Files;

namespace Falcam.App.Panels;

/// <summary>The aircraft's four slots, each with the picture BMS will show.</summary>
internal sealed class SlotsPanel : Grid
{
    private readonly AppState _state;
    private readonly SceneView _scene;
    private readonly UniformGrid _row = new() { Rows = 1, Margin = new Thickness(5, 4, 5, 2), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _instead = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20) };
    private readonly Slot[] _slots;
    private readonly Dictionary<(string File, BmsView View), System.Windows.Media.Imaging.BitmapSource> _made = [];

    private sealed class Slot
    {
        internal Border Frame { get; } = new() { BorderThickness = new Thickness(2), Margin = new Thickness(3, 0, 3, 0), Background = Brushes.Transparent, Focusable = true, FocusVisualStyle = null };
        internal Image Picture { get; } = new() { Stretch = Stretch.Uniform };
        internal TextBlock Empty { get; } = new() { Text = "Empty", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        internal TextBlock Name { get; } = new() { Margin = new Thickness(3, 2, 4, 3), TextTrimming = TextTrimming.CharacterEllipsis };
        internal string Drawn { get; set; } = "";
    }

    internal SlotsPanel(AppState state, SceneView scene, Action<int> edit, Action<SlotState> save)
    {
        (_state, _scene) = (state, scene);
        _slots = [new(), new(), new(), new()];
        for (int i = 0; i < _slots.Length; i++)
        {
            int index = i;
            Slot s = _slots[i];
            s.Empty.Foreground = Ui.Brush("Dim");
            var picture = new Grid();
            picture.Children.Add(s.Empty);
            picture.Children.Add(s.Picture);
            var inside = new DockPanel();
            inside.Children.Add(s.Name.Dock(Dock.Bottom));
            inside.Children.Add(picture);
            s.Frame.Child = inside;
            s.Frame.MouseLeftButtonDown += (_, e) =>
            {
                // The next key flies, edits or clears: all of them belong to the 3D view. The keyboard goes there
                // before the slot is chosen, because a number still being typed belongs to the slot before.
                _scene.Focus();
                _state.SelectSlot(index);
                if (e.ClickCount == 2) edit(index);
                e.Handled = true;
            };
            s.Frame.GotKeyboardFocus += (_, _) => _state.SelectSlot(index);
            s.Frame.PreviewKeyDown += (_, e) =>
            {
                if (e.Key is Key.Enter) edit(index);
                else if (e.Key == Key.Delete) Clear(index);
                else return;
                e.Handled = true;
            };
            s.Frame.ContextMenuOpening += (_, _) => { _scene.Focus(); _state.SelectSlot(index); s.Frame.ContextMenu = Menu(index, edit, save); };
            s.Frame.ContextMenu = new ContextMenu();
            _row.Children.Add(s.Frame);
        }
        Children.Add(_row);
        Children.Add(_instead);
        state.Changed += Refresh;
        SizeChanged += (_, _) => Fit();
    }

    /// <summary>Keeps the slots as wide as their pictures, so that the frame around one is no wider than what it is about.</summary>
    private void Fit() => _row.MaxWidth = 4 * (Math.Max(ActualHeight - 38, 40) * _scene.Aspect + 14);

    /// <summary>The last picture made of a view on an aircraft, or null.</summary>
    internal System.Windows.Media.Imaging.BitmapSource? PictureOf(OpenAircraft aircraft, BmsView view) => _made.GetValueOrDefault((aircraft.Entry.File.FullPath, view));

    /// <summary>The frames, for dropping views on them.</summary>
    internal IReadOnlyList<Border> Frames => _slots.Select(s => s.Frame).ToList();

    internal bool HasPictures => _state.Current is { Slots: { Count: > 0 } slots } && slots.All(s => s.View.IsUnused || _slots[s.Index].Picture.Source is not null);

    private ContextMenu Menu(int index, Action<int> edit, Action<SlotState> save)
    {
        SlotState slot = _state.Current!.Slots[index];
        bool used = !slot.View.IsUnused;
        var menu = new ContextMenu();
        menu.Items.Add(Ui.Item("Edit", () => edit(index)));
        menu.Items.Add(Ui.Item("Save to library", () => save(slot), used));
        menu.Items.Add(Ui.Item("Mirror", () => _state.Do(_state.Session.SetSlot(_state.Current, index, CameraMath.ToBms(CameraMath.Mirror(CameraMath.ToPose(slot.View))), null)), used));
        menu.Items.Add(Ui.Item("Clear", () => Clear(index), used));
        return menu;
    }

    internal void Clear(int index)
    {
        if (_state.Current is { Problem: null } jet && !jet.Slots[index].View.IsUnused) _state.Do(_state.Session.ClearSlot(jet, index));
    }

    internal void Refresh()
    {
        Fit();
        OpenAircraft? jet = _state.Current;
        _instead.Text = jet?.Problem ?? "";
        _instead.Show(jet?.Problem is not null);
        _row.Show(jet is { Problem: null });
        if (jet is null || jet.Problem is not null) return;

        foreach (SlotState state in jet.Slots)
        {
            Slot s = _slots[state.Index];
            bool used = !state.View.IsUnused;
            string name = _state.NameOf(state);
            s.Name.Text = $"{state.Index + 1}  {name}".TrimEnd() + (state.IsChanged ? " *" : "");
            s.Name.ToolTip = name.Length > 0 ? name : null;
            AutomationProperties.SetName(s.Frame, $"Slot {state.Index + 1}: {name}");
            s.Frame.BorderBrush = state.Index == _state.SelectedSlot ? Brushes.White : Brushes.Transparent;
            s.Empty.Show(!used);
            s.Picture.Show(used && _state.ModelProblem is null);

            string wanted = used && Subject is { Length: > 0 } loaded ? $"{loaded}|{state.View}|{_scene.Aspect}" : "";
            if (wanted == s.Drawn) continue;
            s.Drawn = wanted;
            if (wanted.Length == 0) { s.Picture.Source = null; continue; }
            _scene.Pictures.Ask($"slot {state.Index}", CameraMath.ToPose(state.View), _scene.Aspect, p =>
            {
                _made[(jet.Entry.File.FullPath, state.View)] = p;
                if (s.Drawn == wanted) s.Picture.Source = p;
            });
        }
    }

    /// <summary>What the 3D view shows now; a new aircraft or livery needs new pictures.</summary>
    internal string? Subject { get; set; }
}
