using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Falcam.App.Scene;
using Falcam.Core.Camera;

namespace Falcam.App.Panels;

/// <summary>Speed, FOV and the numbers of the camera in hand: the one being edited, else the selected slot's.</summary>
internal sealed class CameraBar : StackPanel
{
    private static readonly (string Name, double Aspect)[] Shapes =
        [("16:9", 16 / 9.0), ("21:9", 64 / 27.0), ("16:10", 1.6), ("4:3", 4 / 3.0), ("32:9", 32 / 9.0)];

    private readonly SceneView _scene;
    private readonly Func<CameraPose?> _camera;
    private readonly Action<CameraPose, bool> _set;
    private readonly TextBlock _speed = Ui.Text();
    private readonly Slider _fov = new() { Minimum = 0, Maximum = 1, SmallChange = 0.005, LargeChange = 0.05, MinWidth = 110 };
    private readonly NumberBox _fovBox = new(1, CameraMath.MinFov, CameraMath.MaxFov) { Width = 52 };
    private readonly (NumberBox Box, Func<CameraPose, double> Get, Func<CameraPose, double, CameraPose> With)[] _numbers;
    private bool _showing;

    /// <param name="state">The window's state.</param>
    /// <param name="scene">The 3D view.</param>
    /// <param name="camera">The camera in hand, or null.</param>
    /// <param name="set">Changes it. The flag is false while a slider is still being dragged.</param>
    /// <param name="newView">Starts a new view.</param>
    internal CameraBar(AppState state, SceneView scene, Func<CameraPose?> camera, Action<CameraPose, bool> set, Action newView)
    {
        (_scene, _camera, _set) = (scene, camera, set);
        Margin = new Thickness(8, 6, 8, 4);

        _numbers =
        [
            (new NumberBox(), p => p.Forward, (p, v) => p with { Forward = v }), (new NumberBox(), p => p.Right, (p, v) => p with { Right = v }),
            (new NumberBox(), p => p.Up, (p, v) => p with { Up = v }),
            (new NumberBox(1, -180, 180), p => p.Heading, (p, v) => p with { Heading = v }), (new NumberBox(1, -89.9, 89.9), p => p.Tilt, (p, v) => p with { Tilt = v }),
            (new NumberBox(1, -180, 180), p => p.Roll, (p, v) => p with { Roll = v }),
        ];

        var shape = new ComboBox { Width = 66, Margin = new Thickness(0, 0, 10, 0), ToolTip = "The shape of the picture" };
        foreach ((string name, double aspect) in Shapes) shape.Items.Add(new ComboBoxItem { Content = name, Tag = aspect });
        shape.SelectedIndex = Math.Max(0, Array.FindIndex(Shapes, s => Math.Abs(s.Aspect - state.Settings.Aspect) < 0.01));
        shape.SelectionChanged += (_, _) =>
        {
            _scene.Aspect = (double)((ComboBoxItem)shape.SelectedItem).Tag;
            state.Settings = state.Settings with { Aspect = _scene.Aspect };
            state.Say("");
        };

        var first = new WrapPanel();
        first.Children.Add(Ui.Row(Ui.Button("New view", newView, "N", main: true), Gap()));
        first.Children.Add(Ui.Row(Ui.Text("FOV", dim: true), _fov, Gap(6), _fovBox, Gap()));
        first.Children.Add(Ui.Row(Ui.Text("Speed", dim: true), _speed, Gap()));
        first.Children.Add(Ui.Row(shape,
            Ui.Tick("Wireframes", scene.WireframesVisible, on => { scene.WireframesVisible = on; state.Settings = state.Settings with { HideWireframes = !on }; }),
            Ui.Tick("Thirds", scene.ThirdsVisible, on => { scene.ThirdsVisible = on; state.Settings = state.Settings with { Thirds = on }; })));
        Children.Add(first);

        string[] names = ["Forward", "Right", "Up", "Heading", "Tilt", "Roll"];
        var second = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        for (int i = 0; i < names.Length; i++)
        {
            var (box, _, with) = _numbers[i];
            box.Width = 56;
            AutomationProperties.SetName(box, names[i]);
            box.Entered += v => { if (_camera() is CameraPose p) _set(with(p, v), true); };
            box.Refused += why => state.Say(why);
            // The next Enter or Esc is meant for the camera again.
            box.Finished += () => scene.Focus();
            second.Children.Add(Ui.Row(Ui.Text(names[i], dim: true), box, Gap(i == 2 ? 24 : 12)));
        }
        Children.Add(second);

        AutomationProperties.SetName(_fov, "FOV");
        AutomationProperties.SetName(_fovBox, "FOV");
        _fovBox.Entered += v => { if (_camera() is CameraPose p) _set(p with { Fov = v }, true); };
        _fovBox.Refused += why => state.Say(why);
        _fovBox.Finished += () => scene.Focus();
        _fov.ValueChanged += (_, e) =>
        {
            if (!_showing && _camera() is CameraPose p) _set(p with { Fov = FovAt(e.NewValue) }, !IsDragging);
        };
        _fov.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => { if (_camera() is CameraPose p) _set(p with { Fov = FovAt(_fov.Value) }, true); }));
        scene.Changed += Show;
        state.Changed += Show;
        Show();
    }

    private bool IsDragging => ((Track?)_fov.Template?.FindName("PART_Track", _fov))?.Thumb?.IsDragging == true;

    /// <summary>The slider gives 1 to 10 as much room as 10 to 100, where a small step matters as much.</summary>
    internal static double FovAt(double slider) => Math.Round(Math.Pow(CameraMath.MaxFov, slider), slider < 0.45 ? 1 : 0);

    internal static double SliderAt(double fov) => Math.Log(Math.Clamp(fov, CameraMath.MinFov, CameraMath.MaxFov)) / Math.Log(CameraMath.MaxFov);

    private void Show()
    {
        _showing = true;
        CameraPose? camera = _camera();
        bool any = camera is not null;
        _speed.Text = $"{_scene.Speed:0.#} ft/s";
        _speed.MinWidth = 50;
        _fov.IsEnabled = _fovBox.IsEnabled = any;
        _fov.Opacity = any ? 1 : 0.45;
        if (!IsDragging) _fov.Value = SliderAt(camera?.Fov ?? 60);
        foreach (var (box, get, _) in _numbers)
        {
            box.IsEnabled = any;
            box.Value = Math.Round(any ? get(camera!.Value) : 0, 2);
        }
        _fovBox.Value = any && IsDragging ? FovAt(_fov.Value) : camera?.Fov ?? 60;
        _showing = false;
    }

    private static Border Gap(double width = 10) => new() { Width = width };
}
