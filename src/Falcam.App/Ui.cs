using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Falcam.App;

/// <summary>Small pieces every panel is made of, so that they look the same everywhere.</summary>
internal static class Ui
{
    internal static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);

    internal static Button Button(string text, Action click, string? tip = null, bool main = false)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 0), ToolTip = tip };
        if (main) b.SetResourceReference(FrameworkElement.StyleProperty, "Default");
        b.Click += (_, _) => click();
        return b;
    }

    internal static TextBlock Text(string text = "", bool dim = false) => new()
    {
        Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0),
        Foreground = Brush(dim ? "Dim" : "Ink"),
    };

    internal static CheckBox Tick(string text, bool on, Action<bool> set)
    {
        var c = new CheckBox { Content = text, IsChecked = on, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        c.Click += (_, _) => set(c.IsChecked == true);
        return c;
    }

    internal static StackPanel Row(params UIElement[] parts)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (UIElement part in parts) row.Children.Add(part);
        return row;
    }

    internal static T Dock<T>(this T element, Dock side) where T : UIElement
    {
        DockPanel.SetDock(element, side);
        return element;
    }

    internal static void Show(this UIElement element, bool visible) =>
        element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    internal static MenuItem Item(string text, Action click, bool enabled = true)
    {
        var item = new MenuItem { Header = text, IsEnabled = enabled };
        item.Click += (_, _) => click();
        return item;
    }
}
