using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Falcam.Core.Data;
using Falcam.Core.Setup;
using Falcam.Core.Text;

namespace Falcam.App.Panels;

/// <summary>What hangs on the aircraft. A choice shows at once; there is nothing to confirm.</summary>
internal sealed class WeaponsPart : DockPanel
{
    private readonly AppState _state;
    private readonly WrapPanel _stations = new() { Margin = new Thickness(8, 0, 4, 2) };
    private readonly CheckBox _both;
    private readonly Button _clear;
    private readonly TextBlock _name = new() { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ComboBox _count = new() { MinWidth = 52, ToolTip = "How many hang on the rack. The most is what BMS allows here" };
    private readonly StackPanel _quantity;
    private readonly TextBox _search = new() { Tag = "Find a weapon", Margin = new Thickness(8, 4, 8, 6) };
    private readonly ListBox _list = new();
    private readonly StackPanel _head = new();
    private readonly DockPanel _chosen = new() { Margin = new Thickness(8, 4, 8, 0), MinHeight = 27 };
    private Dresser? _drawn;
    private (int? Station, string Search, bool Tried)? _listed;
    private bool _filling;

    /// <summary>Whether a 3D model can be drawn. Known only after it was tried. Set by the window.</summary>
    internal Func<int, bool> HasModel { get; set; } = _ => true;

    internal WeaponsPart(AppState state)
    {
        _state = state;
        AutomationProperties.SetName(_search, "Find a weapon");
        AutomationProperties.SetName(_list, "Weapons");
        AutomationProperties.SetName(_count, "Quantity");
        _both = Ui.Tick("Both sides", true, on => _state.BothSides = on);
        _clear = Ui.Button("Clear", state.ClearWeapons, "Takes all weapons off");
        var line = new DockPanel { Margin = new Thickness(8, 2, 2, 0), LastChildFill = false };
        line.Children.Add(_both.Dock(Dock.Left));
        line.Children.Add(_clear.Dock(Dock.Right));
        ToolTipService.SetShowOnDisabled(_count, true);
        _quantity = Ui.Row(Ui.Text("Quantity", dim: true), _count);
        _chosen.Children.Add(_quantity.Dock(Dock.Right));
        _chosen.Children.Add(_name);
        _head.Children.Add(new Border { Height = 1, Background = Ui.Brush("Line"), Margin = new Thickness(0, 0, 0, 6) });
        _head.Children.Add(_stations);
        _head.Children.Add(line);
        _head.Children.Add(_chosen);
        _head.Children.Add(_search);
        Children.Add(_head.Dock(Dock.Top));
        Children.Add(_list);

        _search.TextChanged += (_, _) => Refresh();
        _search.PreviewKeyDown += OnSearchKey;
        _list.SelectionChanged += (_, _) => { if (!_filling && _list.SelectedItem is ListBoxItem item) Choose(item.Tag as Weapon); };
        _count.SelectionChanged += (_, _) =>
        {
            if (!_filling && Hanging(_state.SelectedStation) is Load l && Station()?.Weapons.FirstOrDefault(w => w.Num == l.Weapon) is Weapon w) _state.Hang(l.Station, w, _count.SelectedIndex + 1);
        };
    }

    /// <summary>Ready to type a weapon for the station just chosen.</summary>
    internal void FocusSearch()
    {
        UpdateLayout();
        _search.Focus();
        _search.SelectAll();
    }

    private Station? Station() => _state.Dresser?.Stations.FirstOrDefault(s => s.Station.Number == _state.SelectedStation && s.Problem is null)?.Station;

    private Load? Hanging(int? station) => _state.Setup.Loads.FirstOrDefault(l => l.Station == station);

    private void Choose(Weapon? weapon)
    {
        if (Station() is not Station s) return;
        if (weapon is null) { _state.Hang(s.Number, null); return; }
        // A rack comes full. One the user left half empty stays so with another weapon.
        int most = _state.Dresser!.Capacity(s, weapon);
        bool partly = Hanging(s.Number) is Load now && s.Weapons.FirstOrDefault(w => w.Num == now.Weapon) is Weapon old && now.Count < _state.Dresser.Capacity(s, old);
        _state.Hang(s.Number, weapon, partly ? Math.Min(Hanging(s.Number)!.Count, most) : most);
    }

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        ListBoxItem? first = _list.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag is Weapon);
        if (e.Key == Key.Enter && _search.Text.Length > 0 && first is not null) Choose((Weapon)first.Tag);
        else if (e.Key == Key.Escape && _search.Text.Length > 0) _search.Clear();
        else if (e.Key == Key.Down && _list.Items.Count > 0) (_list.SelectedItem as ListBoxItem ?? (ListBoxItem)_list.Items[0]!).Focus();
        else return;
        e.Handled = true;
    }

    /// <summary>Left and Right go to the next station, Down into its weapons.</summary>
    private void OnStationKey(Button from, KeyEventArgs e)
    {
        if (e.Key == Key.Down) { _search.Focus(); e.Handled = true; return; }
        if (e.Key is not (Key.Left or Key.Right)) return;
        List<Button> all = _stations.Children.OfType<Button>().Where(b => b.IsEnabled).ToList();
        Button to = all[Math.Clamp(all.IndexOf(from) + (e.Key == Key.Right ? 1 : -1), 0, all.Count - 1)];
        to.Focus();
        _state.SelectStation(((PlacedStation)to.Tag).Station.Number);
        e.Handled = true;
    }

    internal void Refresh()
    {
        if (_state.Dresser is not Dresser on) return;
        _filling = true;
        if (_drawn != on) DrawStations(on);
        foreach (Button b in _stations.Children.OfType<Button>())
        {
            PlacedStation s = (PlacedStation)b.Tag;
            Load? load = Hanging(s.Station.Number);
            b.FontWeight = load is null ? FontWeights.Normal : FontWeights.SemiBold;
            b.Foreground = Ui.Brush(load is null ? "Dim" : "Ink");
            b.BorderBrush = s.Station.Number == _state.SelectedStation ? Brushes.White : Brushes.Transparent;
            b.ToolTip = s.Problem ?? (load is null ? $"Station {s.Station.Number}: empty" : $"Station {s.Station.Number}: {(load.Count > 1 ? $"{load.Count} x " : "")}{load.Name}");
            AutomationProperties.SetName(b, (string)b.ToolTip);
        }
        _both.IsChecked = _state.BothSides;
        _clear.IsEnabled = _state.Setup.Loads.Count > 0;
        ShowStation(on);
        _filling = false;
    }

    private void DrawStations(Dresser on)
    {
        (_drawn, _listed) = (on, null);
        _stations.Children.Clear();
        foreach (PlacedStation s in on.Stations)
        {
            int number = s.Station.Number;
            var b = new Button { Content = $"{number}", Tag = s, MinWidth = 28, Margin = new Thickness(0, 0, 2, 3), IsEnabled = s.Problem is null };
            b.SetResourceReference(StyleProperty, "Station");
            ToolTipService.SetShowOnDisabled(b, true);
            b.Click += (_, _) => { _state.SelectStation(number); FocusSearch(); };
            b.PreviewKeyDown += (_, e) => OnStationKey(b, e);
            _stations.Children.Add(b);
        }
    }

    private void ShowStation(Dresser on)
    {
        Station? s = Station();
        Load? load = Hanging(s?.Number);
        _name.Text = s is null ? on.Stations.All(p => p.Problem is not null) ? "The 3D model has no position for any station." : "Choose a station." : $"Station {s.Number}";
        _search.Show(s is not null);
        _list.Show(s is not null);
        int most = s?.Weapons.FirstOrDefault(w => w.Num == load?.Weapon) is Weapon hung ? on.Capacity(s, hung) : 1;
        // Always there, so that nobody has to know when it would come. Where there is no choice it is faint.
        _quantity.Show(s is not null);
        _count.Opacity = most > 1 ? 1 : 0.45;
        _count.IsEnabled = most > 1;
        if (_count.Items.Count != most)
        {
            _count.Items.Clear();
            for (int i = 1; i <= most; i++) _count.Items.Add(new ComboBoxItem { Content = $"{i}" });
        }
        _count.SelectedIndex = load is null ? -1 : Math.Min(load.Count, most) - 1;
        if (s is null) return;

        bool hadKeyboard = false;
        bool tried = load is not null && s.Weapons.First(w => w.Num == load.Weapon).ModelNumber is int m && !HasModel(m);
        if (_listed != (s.Number, _search.Text, tried))
        {
            _listed = (s.Number, _search.Text, tried);
            hadKeyboard = _list.IsKeyboardFocusWithin;
            _list.Items.Clear();
            if (_search.Text.Length == 0) _list.Items.Add(new ListBoxItem { Content = new TextBlock { Text = "Empty" } });
            foreach (Weapon w in s.Weapons.Where(w => SearchText.Matches(w.Name, _search.Text))) _list.Items.Add(Row(w));
        }
        ListBoxItem? now = _list.Items.OfType<ListBoxItem>().FirstOrDefault(i => load is null ? i.Tag is null : (i.Tag as Weapon)?.Num == load.Weapon);
        if (_list.SelectedItem != now)
        {
            _list.SelectedItem = now;
            if (now is not null) _list.ScrollIntoView(now);
        }
        // The row the keyboard was on was made anew.
        if (hadKeyboard) { _list.UpdateLayout(); now?.Focus(); }
    }

    private ListBoxItem Row(Weapon w)
    {
        var row = new DockPanel();
        if (w.ModelNumber is not int model || !HasModel(model)) row.Children.Add(Ui.Text("no model", dim: true).Dock(Dock.Right));
        row.Children.Add(new TextBlock { Text = w.Name, TextTrimming = TextTrimming.CharacterEllipsis });
        return new ListBoxItem { Tag = w, Content = row };
    }
}
