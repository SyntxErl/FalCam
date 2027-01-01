using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Falcam.Core.Setup;

namespace Falcam.App.Panels;

/// <summary>What of the aircraft is lowered, open or switched on. It shows only what the model has.</summary>
internal sealed class StatesPart : StackPanel
{
    /// <summary>Every control in order, with its words. The first four are always in sight.</summary>
    private static readonly (StateControl Control, string Text)[] Words =
    [
        (StateControl.Gear, "Gear"), (StateControl.Canopy, "Canopy"), (StateControl.Chocks, "Chocks, equipment"), (StateControl.Covers, "Covers, ladders"),
        (StateControl.AirBrakes, "Air brakes"), (StateControl.Flaps, "Flaps"), (StateControl.Hook, "Hook"), (StateControl.DragChute, "Drag chute"),
        (StateControl.WingSweep, "Wing sweep"), (StateControl.WingFold, "Wing fold"), (StateControl.Bays, "Weapon bays"),
    ];
    private const int Usual = 4;

    private readonly AppState _state;
    private readonly Button _fly, _park;
    private readonly StackPanel _both;
    private readonly Expander _more = new() { Header = "More", Margin = new Thickness(0, 2, 0, 0) };
    private readonly Dictionary<StateControl, (FrameworkElement Row, Action<double> Set)> _rows = [];
    private bool _showing;

    internal StatesPart(AppState state)
    {
        _state = state;
        Margin = new Thickness(8, 8, 8, 6);
        (_fly, _park) = (Ui.Button("In flight", state.Fly), Ui.Button("Parked", state.Park));
        _both = Ui.Row(_fly, _park);
        _both.Margin = new Thickness(0, 0, 0, 6);
        Children.Add(_both);
        var rare = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
        for (int i = 0; i < Words.Length; i++)
        {
            (StateControl c, string text) = Words[i];
            _rows[c] = StateControls.IsGradual(c) ? Slider(c, text) : Tick(c, text);
            (i < Usual ? Children : rare.Children).Add(_rows[c].Row);
        }
        _more.Content = rare;
        Children.Add(_more);
    }

    private (FrameworkElement, Action<double>) Tick(StateControl c, string text)
    {
        CheckBox tick = Ui.Tick(text, false, on => _state.SetState(c, on ? 1 : 0));
        return (tick, v => tick.IsChecked = v > 0);
    }

    private (FrameworkElement, Action<double>) Slider(StateControl c, string text)
    {
        var slider = new Slider { Minimum = 0, Maximum = 1, SmallChange = 0.05, LargeChange = 0.25, MinWidth = 120 };
        AutomationProperties.SetName(slider, text);
        bool Dragging() => ((Track?)slider.Template?.FindName("PART_Track", slider))?.Thumb?.IsDragging == true;
        slider.ValueChanged += (_, e) => { if (!_showing) _state.SetState(c, e.NewValue, done: !Dragging()); };
        slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => _state.SetState(c, slider.Value)));
        TextBlock name = Ui.Text(text);
        name.Margin = new Thickness(0, 0, 10, 0);
        var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
        row.Children.Add(name.Dock(Dock.Left));
        row.Children.Add(slider);
        return (row, v => { if (!Dragging()) slider.Value = v; });
    }

    internal void Refresh()
    {
        if (_state.Dresser is not Dresser on) return;
        _showing = true;
        foreach ((StateControl c, var (row, set)) in _rows)
        {
            row.Show(on.Controls.Supported.Contains(c));
            set(_state.Setup.States[c]);
        }
        _more.Show(Words.Skip(Usual).Any(w => on.Controls.Supported.Contains(w.Control)));
        // Two buttons that would do the same are no choice.
        _both.Show(!on.Controls.Parked.Equals(AircraftStates.InFlight));
        _fly.FontWeight = Weight(_state.Setup.States.Equals(AircraftStates.InFlight));
        _park.FontWeight = Weight(_state.Setup.States.Equals(on.Controls.Parked));
        _showing = false;
    }

    private static FontWeight Weight(bool on) => on ? FontWeights.SemiBold : FontWeights.Normal;
}
