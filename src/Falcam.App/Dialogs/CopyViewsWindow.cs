using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Falcam.Core.Editing;
using Falcam.Core.Text;

namespace Falcam.App.Dialogs;

/// <summary>Chooses the aircraft that get the current one's four views. Its own kind is first and ticked.</summary>
internal sealed class CopyViewsWindow : Window
{
    private readonly List<(OpenAircraft Aircraft, CheckBox Box)> _rows = [];
    private readonly Button _copy;

    internal CopyViewsWindow(string from, IReadOnlyList<OpenAircraft> targets)
    {
        Title = $"Copy the four views of {from} to";
        SetResourceReference(StyleProperty, "AppWindow");
        (Width, Height, MinWidth, MinHeight, FontSize) = (380, 560, 300, 320, 13);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        string kind = AircraftGroup.FamilyOf(from);
        var search = new TextBox { Tag = "Find an aircraft" };
        var list = new StackPanel { Margin = new Thickness(10, 0, 10, 0) };
        foreach (OpenAircraft a in targets)
        {
            var box = new CheckBox { Content = a.Entry.Name, IsChecked = AircraftGroup.FamilyOf(a.Entry.Name).Equals(kind, StringComparison.OrdinalIgnoreCase) };
            box.Click += (_, _) => Count();
            _rows.Add((a, box));
            list.Children.Add(box);
        }
        search.TextChanged += (_, _) => { foreach (var (a, box) in _rows) box.Show(SearchText.Matches(a.Entry.Name, search.Text)); };

        _copy = Ui.Button("Copy", () => DialogResult = true, main: true);
        _copy.IsDefault = true;
        var cancel = Ui.Button("Cancel", () => DialogResult = false);
        cancel.IsCancel = true;
        var buttons = Ui.Row(_copy, cancel);
        // It belongs to the list, and not beside what closes the window.
        Button clear = Ui.Button("Clear", () => { foreach (var (_, box) in _rows) box.IsChecked = false; Count(); }, "Unticks every aircraft");
        clear.Margin = new Thickness(6, 0, 0, 0);
        var find = new DockPanel { Margin = new Thickness(10, 10, 10, 6) };
        find.Children.Add(clear.Dock(Dock.Right));
        find.Children.Add(search);
        buttons.Margin = new Thickness(10);

        var all = new DockPanel();
        all.Children.Add(find.Dock(Dock.Top));
        all.Children.Add(buttons.Dock(Dock.Bottom));
        all.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = all;
        Count();
        Loaded += (_, _) => search.Focus();
    }

    /// <summary>What is ticked, whether the search shows it or not.</summary>
    internal IReadOnlyList<OpenAircraft> Chosen => _rows.Where(r => r.Box.IsChecked == true).Select(r => r.Aircraft).ToList();

    private void Count()
    {
        int n = Chosen.Count;
        _copy.Content = n == 0 ? "Copy" : $"Copy ({n})";
        _copy.IsEnabled = n > 0;
    }
}
