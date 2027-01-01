using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace Falcam.App.Dialogs;

/// <summary>Version, licence, and whose work is in it.</summary>
internal sealed class AboutWindow : Window
{
    private const string Source = "https://github.com/SyntxErl/FalCam";

    internal AboutWindow()
    {
        Title = "About FalCam";
        SetResourceReference(StyleProperty, "AppWindow");
        (Width, Height, FontSize, ShowInTaskbar) = (620, 460, 13, false);
        (MinWidth, MinHeight) = (420, 300);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var head = new DockPanel { Margin = new Thickness(16, 12, 14, 10), LastChildFill = false };
        head.Children.Add(new TextBlock { Text = $"FalCam {App.Version}", FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }.Dock(Dock.Left));
        head.Children.Add(Ui.Button("Source", () => Open(Source), Source).Dock(Dock.Right));
        var close = Ui.Button("Close", Close, "Esc");
        (close.IsCancel, close.HorizontalAlignment, close.Margin) = (true, HorizontalAlignment.Right, new Thickness(0, 10, 14, 12));
        var all = new DockPanel { Background = Ui.Brush("Face") };
        all.Children.Add(head.Dock(Dock.Top));
        all.Children.Add(close.Dock(Dock.Bottom));
        all.Children.Add(new TextBox
        {
            Text = App.Notices(), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(14, 10, 14, 10),
        });
        Content = all;
    }

    /// <summary>Opens a folder or a page with whatever Windows uses for it.</summary>
    internal static void Open(string what)
    {
        try { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }
}
