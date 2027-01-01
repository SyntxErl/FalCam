using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Falcam.Core.Camera;
using Falcam.Core.Library;

namespace Falcam.App.Panels;

/// <summary>The user's saved views, and what can be done with the chosen one.</summary>
internal sealed class LibraryPanel : DockPanel
{
    private readonly AppState _state;
    private readonly ViewPictures _pictures;
    private readonly TextBox _search = new() { Tag = "Find a view" };
    private readonly LibrarySheet _sheet;
    private readonly TextBlock _empty = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 10, 8, 12) };
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 6) };
    private readonly DockPanel _rename = new() { Margin = new Thickness(8, 6, 8, 6), Visibility = Visibility.Collapsed };
    private readonly TextBox _renameText = new();
    private readonly CheckBox _only;
    private readonly TextBlock _hidden = Ui.Text(dim: true);
    private Action<string>? _renamed;
    private object? _shown;

    /// <summary>Views without a picture, such as ones whose file was lost, that were asked for on their own aircraft.</summary>
    private readonly HashSet<Guid> _asked = [];

    internal event Action<SavedView, int>? AssignWanted;
    internal event Action<SavedView>? EditWanted;
    internal event Action? ImportWanted;

    /// <summary>Raised with the views to export and a name for the pack.</summary>
    internal event Action<IReadOnlyList<SavedView>, string>? ExportWanted;

    internal LibraryPanel(AppState state, ViewPictures pictures)
    {
        (_state, _pictures, _sheet) = (state, pictures, new LibrarySheet(pictures));
        Background = Ui.Brush("Face");
        _empty.Foreground = Ui.Brush("Dim");
        AutomationProperties.SetName(_search, "Find a view");

        var size = new Slider { Minimum = 96, Maximum = 320, Value = state.Settings.PictureWidth, Width = 90, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Picture size" };
        AutomationProperties.SetName(size, "Picture size");
        size.ValueChanged += (_, e) => { _sheet.PictureWidth = Math.Round(e.NewValue); _state.Settings = _state.Settings with { PictureWidth = _sheet.PictureWidth }; };
        var head = new DockPanel { Margin = new Thickness(8, 8, 8, 6) };
        head.Children.Add(size.Dock(Dock.Right));
        head.Children.Add(_search);

        _actions.Children.Add(Ui.Button("Assign", () => OpenMenu(SlotMenu())));
        _actions.Children.Add(Ui.Button("Edit", () => { if (Chosen is SavedView v) EditWanted?.Invoke(v); }));
        _actions.Children.Add(Ui.Button("More", () => { if (Chosen is SavedView v) OpenMenu(ViewMenu(v)); }));

        _rename.Children.Add(Ui.Button("Cancel", EndRename).Dock(Dock.Right));
        _rename.Children.Add(Ui.Button("OK", TakeRename, main: true).Dock(Dock.Right));
        _renameText.Margin = new Thickness(0, 0, 6, 0);
        _rename.Children.Add(_renameText);
        _renameText.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) TakeRename(); else if (e.Key == Key.Escape) EndRename(); else return;
            e.Handled = true;
        };

        _only = Ui.Tick("", true, on => _state.OnlyThisKind = on);
        _only.ToolTip = "Hide views for other types of aircraft";
        var filter = new DockPanel { Margin = new Thickness(8, 0, 8, 6), LastChildFill = false };
        filter.Children.Add(_only.Dock(Dock.Left));
        filter.Children.Add(_hidden.Dock(Dock.Right));
        Children.Add(head.Dock(Dock.Top));
        Children.Add(filter.Dock(Dock.Top));
        Children.Add(_rename.Dock(Dock.Bottom));
        Button packs = Ui.Button("Packs", () => OpenMenu(PackMenu()), "Share views, or take someone else's");
        packs.Margin = new Thickness(0, 6, 8, 6);
        var under = new DockPanel { Height = 39 };
        under.Children.Add(packs.Dock(Dock.Right));
        under.Children.Add(_actions);
        Children.Add(under.Dock(Dock.Bottom));
        Children.Add(_empty.Dock(Dock.Top));
        Children.Add(_sheet);

        _sheet.PictureWidth = state.Settings.PictureWidth;
        _search.TextChanged += (_, _) => { _state.LibrarySearch = _search.Text; Refresh(); };
        _search.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && _search.Text.Length > 0) { _search.Clear(); e.Handled = true; } };
        _sheet.Chosen += v => _state.SelectView(v.Id);
        _sheet.Opened += v => EditWanted?.Invoke(v);
        _sheet.MenuWanted += v => OpenMenu(ViewMenu(v));
        _sheet.CategoryMenuWanted += c => OpenMenu(CategoryMenu(c));
        _sheet.Moved += Move;
        PreviewKeyDown += OnKey;
        state.Changed += Refresh;
    }

    internal LibrarySheet Sheet => _sheet;

    internal SavedView? Chosen => _state.SelectedView is Guid id ? _state.FindView(id) : null;

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox || _sheet.IsOnHeading || Chosen is not SavedView v) return;
        if (e.Key is Key.F2 or Key.Delete && _state.IsFixed(v.Id)) _state.Say("Views that come with BMS or FalCam stay as they are. Save one to your library to change it.");
        else if (e.Key == Key.F2) Rename(v);
        else if (e.Key == Key.Delete) _state.Do(_state.Session.RemoveFromLibrary(v));
        else if (e.Key == Key.Enter && Keyboard.FocusedElement is not System.Windows.Controls.Primitives.ButtonBase) EditWanted?.Invoke(v);
        else return;
        e.Handled = true;
    }

    private void OpenMenu(ContextMenu menu)
    {
        if (menu.Items.Count == 0) return;
        menu.PlacementTarget = this;
        menu.IsOpen = true;
    }

    private ContextMenu SlotMenu()
    {
        var menu = new ContextMenu();
        if (Chosen is not SavedView view || _state.Current is not { Problem: null } jet) return menu;
        foreach (var slot in jet.Slots)
            menu.Items.Add(Ui.Item($"{slot.Index + 1}  {_state.NameOf(slot)}".TrimEnd(), () => AssignWanted?.Invoke(view, slot.Index)));
        return menu;
    }

    internal ContextMenu ViewMenu(SavedView v)
    {
        var menu = new ContextMenu();
        if (_state.IsFixed(v.Id))
        {
            menu.Items.Add(Ui.Item("Save to library", () => CopyFixed(v, "")));
            menu.Items.Add(Ui.Item("Mirror", () => Again(v, $"{v.Name} (mirrored)", CameraMath.ToBms(CameraMath.Mirror(CameraMath.ToPose(v.View))), same: false)));
            return menu;
        }
        menu.Items.Add(Ui.Item("Rename", () => Rename(v)));
        menu.Items.Add(Ui.Item("Category", () => OpenMenu(MoveMenu(v))));
        menu.Items.Add(Ui.Item("Load setup", () => _state.UseSetup(v.Setup!, v.Name), v.Setup is not null && _state.Dresser is not null && !v.Setup.Equals(_state.Setup)));
        menu.Items.Add(Ui.Item("Duplicate", () => Again(v, v.Name, v.View, same: true)));
        menu.Items.Add(Ui.Item("Mirror", () => Again(v, $"{v.Name} (mirrored)", CameraMath.ToBms(CameraMath.Mirror(CameraMath.ToPose(v.View))), same: false)));
        menu.Items.Add(Ui.Item("Export", () => ExportWanted?.Invoke([v], v.Name)));
        menu.Items.Add(Ui.Item("Delete", () => _state.Do(_state.Session.RemoveFromLibrary(v))));
        return menu;
    }

    /// <summary>What is in sight is what goes out, so the search chooses it.</summary>
    internal ContextMenu PackMenu()
    {
        // Everyone has the others already.
        List<SavedView> seen = _state.LibraryGroups.Where(g => !g.IsFixed).SelectMany(g => g.Views).ToList();
        var menu = new ContextMenu();
        menu.Items.Add(Ui.Item("Import", () => ImportWanted?.Invoke()));
        menu.Items.Add(Ui.Item($"Export ({seen.Count})", () => ExportWanted?.Invoke(seen, _search.Text.Length > 0 ? _search.Text : "My views"), seen.Count > 0));
        return menu;
    }

    private ContextMenu MoveMenu(SavedView v)
    {
        var menu = new ContextMenu();
        foreach (string c in _state.Session.Library.Categories)
            menu.Items.Add(Ui.Item(c.Length > 0 ? c : "No category", () => Move(v.Id, c), c != v.Category));
        menu.Items.Add(Ui.Item("New category", () => Ask("", "Name of the category", name => Move(v.Id, name))));
        return menu;
    }

    /// <summary>The views of a category that the search and the filter leave in sight.</summary>
    internal IReadOnlyList<SavedView> InSight(string category) => _state.LibraryGroups.FirstOrDefault(g => !g.IsFixed && g.Category == category)?.Views ?? [];

    internal ContextMenu CategoryMenu(string category)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Ui.Item("Rename", () => Ask(category, "Name of the category", name => _state.Do(_state.Session.RenameCategory(category, name)))));
        IReadOnlyList<SavedView> inIt = InSight(category);
        menu.Items.Add(Ui.Item($"Export ({inIt.Count})", () => ExportWanted?.Invoke(inIt, category), inIt.Count > 0));
        menu.Items.Add(Ui.Item("Delete", () => _state.Do(_state.Session.RemoveCategory(category))));
        return menu;
    }

    /// <summary>Makes another view of one. The aircraft on screen lends it setup and picture only when it is of its kind.</summary>
    private void Again(SavedView from, string name, Falcam.Core.Files.BmsView view, bool same)
    {
        string said = _state.Session.AddToLibrary(_state.Session.Library.FreeName(name), from.Category, view, from.Aircraft, out SavedView added, setup: same || _state.MustLookFirst(from) ? from.Setup : _state.SetupToSave);
        if (same) _pictures.Copy(from.Id, added.Id); else if (!_state.MustLookFirst(from)) _pictures.Take(added);
        _state.SelectView(added.Id);
        _state.Do(said);
    }

    /// <summary>The copy gets the picture that came with the view, or one of its own when this aircraft is of its kind.</summary>
    private void CopyFixed(SavedView view, string category)
    {
        _state.CopyFixed(view, category);
        if (Chosen is not SavedView own) return;
        if (AppState.IsIncluded(view.Id)) _pictures.Copy(view.Id, own.Id); else if (!_state.MustLookFirst(own)) _pictures.Take(own);
    }

    private void Move(Guid id, string category)
    {
        if (_state.IsFixed(id)) { CopyFixed(_state.FindView(id)!, category); return; }
        if (_state.Session.Library.Views.FirstOrDefault(v => v.Id == id) is SavedView v && v.Category != category)
            _state.Do(_state.Session.ChangeInLibrary(id, now => now with { Category = category }));
    }

    private void Rename(SavedView v) => Ask(v.Name, "Name of the view", name => _state.Do(_state.Session.ChangeInLibrary(v.Id, now => now with { Name = name })));

    /// <summary>Asks for a name where the buttons are, without a window of its own.</summary>
    private void Ask(string text, string hint, Action<string> then)
    {
        (_renameText.Text, _renameText.Tag, _renamed) = (text, hint, then);
        _rename.Show(true);
        _actions.Show(false);
        _renameText.Focus();
        _renameText.SelectAll();
    }

    private void TakeRename()
    {
        string name = _renameText.Text.Trim();
        if (name.Length == 0) { _state.Say("Give it a name."); return; }
        Action<string>? then = _renamed;
        EndRename();
        then?.Invoke(name);
    }

    private void EndRename()
    {
        _renamed = null;
        _rename.Show(false);
        _sheet.Focus();
        Refresh();
    }

    private void Refresh()
    {
        if (_state.Session is null) return;
        _pictures.Follow();
        IReadOnlyList<ViewGroup> groups = _state.LibraryGroups;
        bool searching = _state.LibrarySearch.Length > 0;
        _only.Show(_state.Kind is not null);
        _only.Content = $"Only {_state.Kind}";
        _only.IsChecked = _state.OnlyThisKind;
        _hidden.Text = _state.HiddenViews == 0 ? "" : $"{_state.HiddenViews} hidden";
        bool none = _state.Session.Library.Views.Count == 0;
        bool nothingFound = searching && groups.Sum(g => g.Views.Count) == 0;
        _empty.Text = nothingFound ? "No view fits." : none ? "Press N to make your first view." : $"No {_state.Kind} views yet. Press N to make one.";
        _empty.Show(nothingFound || (!searching && !groups.Any(g => !g.IsFixed)));
        _actions.Show(!_rename.IsVisible && Chosen is not null);

        // Laying out the sheet is only worth it when it differs.
        var now = (string.Join("\n", groups.Select(g => $"{g.Category}|{g.IsStock}|{string.Join(";", g.Views.Select(v => $"{v.Id}{v.Name}{v.Changed.Ticks}"))}")), _state.SelectedView, searching);
        if (_state.Busy is null && _state.ModelProblem is null)
        {
            foreach (SavedView v in groups.Where(g => !g.IsFixed).SelectMany(g => g.Views).Where(v => v.Aircraft == _state.Current?.Entry.Name && (v.Setup is null || v.Setup.Equals(_state.Setup)) && _pictures.Of(v.Id) is null && _asked.Add(v.Id))) _pictures.Take(v);
        }
        // Stock views in sight get their picture as soon as an aircraft of their kind is on screen.
        foreach (Guid id in _sheet.Tiles.ToList()) if (_state.IsStock(id)) _pictures.AskForStock(_state.FindView(id)!);
        if (Equals(now, _shown)) return;
        _shown = now;
        _sheet.Set(groups, _state.SelectedView, searching);
    }
}
