using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Falcam.Core.Data;

namespace Falcam.App.Panels;

/// <summary>Every aircraft by kind, with a search that needs no exact spelling.</summary>
internal sealed class AircraftPanel : DockPanel
{
    private readonly AppState _state;
    private readonly TextBox _search = new() { Tag = "Find an aircraft", Margin = new Thickness(8, 8, 8, 6) };
    private readonly ListBox _list = new();
    private readonly TextBlock _none = Ui.Text("No aircraft fits.", dim: true);
    private readonly HashSet<string> _closed;
    private string _drawn = "";
    private IReadOnlyList<AircraftEntry>? _from;
    private bool _filling;

    internal AircraftPanel(AppState state)
    {
        _state = state;
        _closed = new HashSet<string>(state.Settings.ClosedGroups, StringComparer.OrdinalIgnoreCase);
        _none.Margin = new Thickness(12, 6, 8, 6);
        Children.Add(_search.Dock(Dock.Top));
        Children.Add(_none.Dock(Dock.Top));
        Children.Add(_list);
        AutomationProperties.SetName(_search, "Find an aircraft");
        AutomationProperties.SetName(_list, "Aircraft");

        _search.TextChanged += (_, _) => { _state.Search = _search.Text; Fill(); SelectFirst(); };
        _search.PreviewKeyDown += OnSearchKey;
        _list.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { Open(); e.Handled = true; } };
        _list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(_list, (DependencyObject)e.OriginalSource) is ListBoxItem item) Click(item);
        };
        state.Changed += Fill;
    }

    internal void FocusSearch()
    {
        _search.Focus();
        _search.SelectAll();
    }

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                // Found: the whole list is of more use now than what was typed.
                if (Open()) _search.Clear();
                break;
            case Key.Escape when _search.Text.Length > 0: _search.Clear(); break;
            case Key.Down or Key.Up: Step(e.Key == Key.Down ? 1 : -1); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Click(ListBoxItem item)
    {
        if (item.Tag is AircraftEntry) { Open(); return; }
        string family = (string)item.Tag;
        if (!_closed.Remove(family)) _closed.Add(family);
        _state.Settings = _state.Settings with { ClosedGroups = [.. _closed] };
        _drawn = "";
        Fill();
    }

    /// <summary>Raised when the user chose an aircraft, so that the keyboard can go to the 3D view.</summary>
    internal event Action? Opened;

    private bool Open()
    {
        if ((_list.SelectedItem as ListBoxItem)?.Tag is not AircraftEntry entry) return false;
        _ = _state.ChooseAircraftAsync(entry);
        Opened?.Invoke();
        return true;
    }

    private void SelectFirst()
    {
        if (_search.Text.Length > 0) Select(_list.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag is AircraftEntry));
    }

    private void Step(int by)
    {
        List<ListBoxItem> rows = _list.Items.OfType<ListBoxItem>().Where(i => i.Tag is AircraftEntry).ToList();
        if (rows.Count == 0) return;
        int at = _list.SelectedItem is ListBoxItem now ? rows.IndexOf(now) : -1;
        Select(rows[Math.Clamp(at + by, 0, rows.Count - 1)]);
    }

    private void Select(ListBoxItem? item)
    {
        _list.SelectedItem = item;
        if (item is not null) _list.ScrollIntoView(item);
    }

    private void Fill()
    {
        IReadOnlyList<AircraftGroup> groups = _state.Aircraft;
        bool searching = _state.Search.Length > 0;
        HashSet<string> changed = _state.Session is null ? [] : _state.Session.ChangedAircraft.Select(a => a.Entry.File.FullPath).ToHashSet();
        string current = _state.Current?.Entry.File.FullPath ?? "";

        // Filling a few hundred rows is only worth it when they differ.
        string now = $"{_state.Search}|{_state.Theater?.Name}|{current}|{string.Join(";", changed)}|{string.Join(";", _closed)}";
        if (_filling || (now == _drawn && ReferenceEquals(_from, _state.All))) return;
        (_drawn, _from, _filling) = (now, _state.All, true);

        double at = _list.Items.Count > 0 && Scroller(_list) is ScrollViewer s ? s.VerticalOffset : 0;
        _list.Items.Clear();
        ListBoxItem? shown = null;
        foreach (AircraftGroup g in groups)
        {
            bool open = searching || !_closed.Contains(g.Family);
            if (g.Aircraft.Count > 1) _list.Items.Add(new ListBoxItem { Tag = g.Family, Content = new TextBlock { Text = $"{(open ? "\u25BE" : "\u25B8")} {g.Family}  ({g.Aircraft.Count})", Foreground = Ui.Brush("Dim") } });
            if (!open && g.Aircraft.Count > 1) continue;
            foreach (AircraftEntry a in g.Aircraft)
            {
                var row = new ListBoxItem
                {
                    Tag = a, ToolTip = a.Problem,
                    Content = new TextBlock
                    {
                        Text = a.Name + (changed.Contains(a.File.FullPath) ? " *" : ""), Margin = new Thickness(g.Aircraft.Count > 1 ? 14 : 0, 0, 0, 0),
                        TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Ui.Brush(a.Problem is null ? "Ink" : "Dim"),
                    },
                };
                _list.Items.Add(row);
                if (a.File.FullPath == current) shown = row;
            }
        }
        _none.Show(groups.Count == 0 && _state.All.Count > 0);
        if (shown is not null) _list.SelectedItem = shown;
        _list.UpdateLayout();
        Scroller(_list)?.ScrollToVerticalOffset(at);
        if (shown is not null) _list.ScrollIntoView(shown);
        _filling = false;
    }

    private static ScrollViewer? Scroller(DependencyObject from)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(from); i++)
        {
            DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(from, i);
            if ((child as ScrollViewer ?? Scroller(child)) is ScrollViewer found) return found;
        }
        return null;
    }
}
