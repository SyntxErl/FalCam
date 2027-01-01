using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Falcam.App.Dialogs;

/// <summary>Asks for a new view's name, over the picture it belongs to. Enter saves, Esc goes back to aiming.</summary>
internal sealed class NameViewBox : Border
{
    private readonly TextBox _name = new() { Width = 190 };
    private readonly ComboBox _category = new() { Width = 120, IsEditable = false };
    private readonly TextBox _newCategory = new() { Width = 120, Tag = "New category", Visibility = Visibility.Collapsed };
    private readonly ComboBox _slot = new() { Width = 130 };
    private readonly TextBlock _problem = new() { Margin = new Thickness(0, 6, 0, 0) };
    private Func<string, string, int?, string?>? _save;
    private Action? _back;

    internal NameViewBox()
    {
        Background = Ui.Brush("Face");
        BorderBrush = Ui.Brush("Line");
        BorderThickness = new Thickness(1);
        Padding = new Thickness(14, 12, 14, 12);
        (HorizontalAlignment, VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Bottom);
        Margin = new Thickness(12);
        Visibility = Visibility.Collapsed;
        _problem.Foreground = Ui.Brush("Problem");
        AutomationProperties.SetName(_name, "Name");
        AutomationProperties.SetName(_category, "Category");
        AutomationProperties.SetName(_slot, "Slot");

        var fields = new WrapPanel();
        fields.Children.Add(Field("Name", _name));
        fields.Children.Add(Field("Category", _category, _newCategory));
        fields.Children.Add(Field("Slot", _slot));
        fields.Children.Add(Field(" ", Ui.Row(Ui.Button("Save", Save, "Enter", main: true), Ui.Button("Back", Back, "Esc"))));
        var all = new StackPanel();
        all.Children.Add(fields);
        all.Children.Add(_problem);
        Child = all;

        _category.SelectionChanged += (_, _) =>
        {
            bool other = _category.SelectedIndex == _category.Items.Count - 1 && _category.Items.Count > 0;
            _newCategory.Show(other);
            if (other) _newCategory.Focus();
        };
        PreviewKeyDown += (_, e) =>
        {
            // Enter on Back means Back.
            if (e.Key == Key.Enter && Keyboard.FocusedElement is Button) return;
            if (e.Key == Key.Enter && !_category.IsDropDownOpen && !_slot.IsDropDownOpen) Save();
            else if (e.Key == Key.Escape && !_category.IsDropDownOpen && !_slot.IsDropDownOpen) Back();
            else return;
            e.Handled = true;
        };
    }

    /// <summary>Opens the box.</summary>
    /// <param name="name">The name it suggests.</param>
    /// <param name="categories">The categories there are, the empty one for none.</param>
    /// <param name="category">The one chosen last time.</param>
    /// <param name="slots">What the four slots hold; empty when the aircraft cannot take views.</param>
    /// <param name="save">Saves. Returns what is wrong, or null.</param>
    /// <param name="back">Goes back to aiming.</param>
    internal void Ask(string name, IReadOnlyList<string> categories, string category, IReadOnlyList<string> slots, Func<string, string, int?, string?> save, Action back)
    {
        (_save, _back, _problem.Text) = (save, back, "");
        _problem.Show(false);
        _category.Items.Clear();
        _category.Items.Add(new ComboBoxItem { Content = "None", Tag = "" });
        foreach (string c in categories.Where(c => c.Length > 0)) _category.Items.Add(new ComboBoxItem { Content = c, Tag = c });
        _category.Items.Add(new ComboBoxItem { Content = "New" });
        _category.SelectedItem = _category.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string?)i.Tag == category) ?? _category.Items[0];
        _newCategory.Clear();
        _slot.Items.Clear();
        _slot.Items.Add(new ComboBoxItem { Content = "None" });
        for (int i = 0; i < slots.Count; i++) _slot.Items.Add(new ComboBoxItem { Content = $"{i + 1}  {slots[i]}".TrimEnd(), Tag = i });
        _slot.SelectedIndex = 0;
        _name.Text = name;
        this.Show(true);
        UpdateLayout();
        _name.Focus();
        _name.SelectAll();
    }

    /// <summary>What the fields hold, for walking through the window without a hand.</summary>
    internal void Fill(string name, int? slot)
    {
        _name.Text = name;
        _slot.SelectedIndex = slot is int s ? s + 1 : 0;
    }

    internal void Save()
    {
        string category = (_category.SelectedItem as ComboBoxItem)?.Tag as string ?? _newCategory.Text;
        if (_save?.Invoke(_name.Text, category, (_slot.SelectedItem as ComboBoxItem)?.Tag as int?) is string problem)
        {
            _problem.Text = problem;
            _problem.Show(true);
            _name.Focus();
            return;
        }
        this.Show(false);
    }

    /// <summary>Takes the box away without saving or going back.</summary>
    internal void Dismiss() => this.Show(false);

    internal void Back()
    {
        this.Show(false);
        _back?.Invoke();
    }

    private static StackPanel Field(string name, params UIElement[] inputs)
    {
        var field = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        field.Children.Add(new TextBlock { Text = name, Foreground = Ui.Brush("Dim"), Margin = new Thickness(0, 0, 0, 3) });
        foreach (UIElement input in inputs) field.Children.Add(input);
        return field;
    }
}
