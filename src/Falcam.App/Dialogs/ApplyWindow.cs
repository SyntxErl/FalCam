using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Falcam.Core.Camera;
using Falcam.Core.Editing;
using Falcam.Core.Files;
using Falcam.Core.Text;

namespace Falcam.App.Dialogs;

/// <summary>Shows what would change in BMS, before and after, and asks once.</summary>
internal sealed class ApplyWindow : Window
{
    private const double PictureWidth = 176;

    /// <param name="items">What there is to apply.</param>
    /// <param name="picture">A picture of a view on an aircraft, or null when none was made.</param>
    internal ApplyWindow(IReadOnlyList<ApplyItem> items, Func<OpenAircraft, BmsView, BitmapSource?> picture)
    {
        Title = "Apply to BMS";
        SetResourceReference(StyleProperty, "AppWindow");
        (Width, Height, MinWidth, MinHeight, FontSize) = (620, Math.Min(680, SystemParameters.WorkArea.Height), 460, 320, 13);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var list = new StackPanel { Margin = new Thickness(16, 4, 16, 12) };
        foreach (ApplyItem item in items)
        {
            list.Children.Add(new TextBlock { Text = item.Aircraft.Entry.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 2) });
            if (item.AlsoUsedBy.Count > 0) list.Children.Add(Note($"Also changes {string.Join(", ", item.AlsoUsedBy)}."));
            if (item.ChangesBaseBms) list.Children.Add(Note("This file belongs to base BMS, so other theaters change too."));
            foreach (SlotState slot in item.Changed) list.Children.Add(Slot(item.Aircraft, slot, picture));
        }

        var apply = Ui.Button("Apply", () => DialogResult = true, main: true);
        apply.IsDefault = true;
        var cancel = Ui.Button("Cancel", () => DialogResult = false);
        cancel.IsCancel = true;
        var buttons = Ui.Row(apply, cancel);
        buttons.Margin = new Thickness(16, 10, 16, 12);
        var all = new DockPanel();
        all.Children.Add(buttons.Dock(Dock.Bottom));
        all.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = Ui.Brush("Well") });
        Content = all;
        Loaded += (_, _) => apply.Focus();
    }

    private static TextBlock Note(string text) => new() { Text = text, Foreground = Ui.Brush("Dim"), TextWrapping = TextWrapping.Wrap };

    private static StackPanel Slot(OpenAircraft aircraft, SlotState slot, Func<OpenAircraft, BmsView, BitmapSource?> picture)
    {
        var row = Ui.Row(View("Now", slot.InFile, picture(aircraft, slot.InFile)), new TextBlock { Text = "\u2192", FontSize = 18, Margin = new Thickness(10, 40, 10, 0) }, View("After", slot.View, picture(aircraft, slot.View)));
        var all = new StackPanel { Margin = new Thickness(0, 8, 0, 4) };
        all.Children.Add(new TextBlock { Text = slot.Name == $"Slot {slot.Index + 1}" ? slot.Name : $"Slot {slot.Index + 1}: {slot.Name}", Margin = new Thickness(0, 0, 0, 4), TextTrimming = TextTrimming.CharacterEllipsis });
        all.Children.Add(row);
        if (Differences(slot) is { Length: > 0 } text) all.Children.Add(Note(text));
        return all;
    }

    private static StackPanel View(string when, BmsView view, BitmapSource? picture)
    {
        var box = new Border { Width = PictureWidth, Height = PictureWidth * 9 / 16, Background = Ui.Brush("Control") };
        box.Child = view.IsUnused ? Middle("Empty") : picture is null ? Middle("No picture") : new Image { Source = picture, Stretch = Stretch.Uniform };
        var all = new StackPanel();
        all.Children.Add(box);
        all.Children.Add(new TextBlock { Text = when, Foreground = Ui.Brush("Dim"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) });
        return all;
    }

    private static TextBlock Middle(string text) => new() { Text = text, Foreground = Ui.Brush("Dim"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>The numbers that differ, in the user's words.</summary>
    internal static string Differences(SlotState slot)
    {
        if (slot.View.IsUnused || slot.InFile.IsUnused) return "";
        CameraPose a = CameraMath.ToPose(slot.InFile), b = CameraMath.ToPose(slot.View);
        (string Name, double Old, double New)[] all =
        [
            ("Forward", a.Forward, b.Forward), ("Right", a.Right, b.Right), ("Up", a.Up, b.Up),
            ("Heading", a.Heading, b.Heading), ("Tilt", a.Tilt, b.Tilt), ("Roll", a.Roll, b.Roll), ("FOV", a.Fov, b.Fov),
        ];
        return string.Join("   ", all.Where(n => Math.Abs(n.Old - n.New) >= 0.0001).Select(n =>
        {
            // Two decimals are read more easily; the file gets all four.
            int digits = Math.Abs(n.Old - n.New) < 0.01 ? 4 : 2;
            return $"{n.Name} {NumberText.Show(Math.Round(n.Old, digits))} \u2192 {NumberText.Show(Math.Round(n.New, digits))}";
        }));
    }
}
