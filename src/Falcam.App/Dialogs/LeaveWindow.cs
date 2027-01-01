using System.Windows;
using System.Windows.Controls;

namespace Falcam.App.Dialogs;

/// <summary>What to do with changes that are not applied when FalCam is closed.</summary>
internal enum Leave { Cancel, Apply, Keep }

/// <summary>Asks what to do with changes that are not applied.</summary>
internal sealed class LeaveWindow : Window
{
    internal LeaveWindow(int aircraft)
    {
        Title = "FalCam";
        SetResourceReference(StyleProperty, "AppWindow");
        (SizeToContent, ResizeMode, FontSize, ShowInTaskbar) = (SizeToContent.WidthAndHeight, ResizeMode.NoResize, 13, false);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var buttons = Ui.Row(Choice("Apply", Leave.Apply, main: true), Choice("Keep", Leave.Keep), Choice("Cancel", Leave.Cancel));
        ((Button)buttons.Children[0]).IsDefault = true;
        ((Button)buttons.Children[2]).IsCancel = true;
        buttons.Margin = new Thickness(0, 16, 0, 0);
        var all = new StackPanel { Margin = new Thickness(18, 16, 14, 14) };
        all.Children.Add(new TextBlock { Text = $"Changes to {aircraft} aircraft are not applied to BMS." });
        all.Children.Add(buttons);
        Content = all;
    }

    internal Leave Answer { get; private set; }

    private Button Choice(string text, Leave answer, bool main = false) => Ui.Button(text, () => { Answer = answer; Close(); }, main: main);
}
