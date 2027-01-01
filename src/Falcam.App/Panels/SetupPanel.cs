using System.Windows;
using System.Windows.Controls;

namespace Falcam.App.Panels;

/// <summary>How the aircraft is shown: its states above, its weapons below. Only for looking.</summary>
internal sealed class SetupPanel : DockPanel
{
    private readonly AppState _state;
    private readonly StatesPart _states;
    private readonly TextBlock _nothing = Ui.Text("Nothing to set up.", dim: true);
    private readonly ScrollViewer _above;
    private readonly WeaponsPart _weapons;

    /// <inheritdoc cref="WeaponsPart.HasModel"/>
    internal Func<int, bool> HasModel { set => _weapons.HasModel = value; }

    internal SetupPanel(AppState state)
    {
        _state = state;
        Background = Ui.Brush("Face");
        _states = new StatesPart(state);
        _nothing.Margin = new Thickness(8, 10, 8, 0);
        // The weapons keep at least half of the panel, however many states there are.
        _above = new ScrollViewer { Content = _states, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        SizeChanged += (_, e) => _above.MaxHeight = Math.Max(e.NewSize.Height / 2, 150);
        Children.Add(_nothing.Dock(Dock.Top));
        Children.Add(_above.Dock(Dock.Top));
        _weapons = new WeaponsPart(state);
        Children.Add(_weapons);
        state.Changed += Refresh;
        Refresh();
    }

    internal void ChooseStation(int number)
    {
        _state.SelectStation(number);
        _weapons.FocusSearch();
    }

    internal void Refresh()
    {
        bool states = _state.Dresser?.Controls.Supported.Count > 0, stations = _state.Dresser?.Stations.Count > 0;
        // While another aircraft loads there is nothing to say yet.
        _nothing.Show(!states && !stations && (_state.Dresser is not null || _state.ModelProblem is not null));
        _above.Show(states);
        _weapons.Show(stations);
        _states.Refresh();
        _weapons.Refresh();
    }
}
