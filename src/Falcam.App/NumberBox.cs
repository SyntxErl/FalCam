using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Falcam.Core.Text;

namespace Falcam.App;

/// <summary>
/// A box for one number. Enter or leaving it takes the number, Esc puts the old one back, and Up and Down
/// change it. Point and comma mean the same.
/// </summary>
internal sealed class NumberBox : TextBox
{
    private double _value;

    /// <param name="step">What Up and Down add; a tenth of it with Shift.</param>
    /// <param name="least">The smallest number.</param>
    /// <param name="most">The largest number.</param>
    internal NumberBox(double step = 0.1, double least = -100000, double most = 100000)
    {
        (Step, Least, Most) = (step, least, most);
        Width = 74;
        TextAlignment = TextAlignment.Right;
        SetResourceReference(StyleProperty, typeof(TextBox));
        GotKeyboardFocus += (_, _) => SelectAll();
        LostKeyboardFocus += (_, _) => { if (IsEnabled && !Take()) Text = NumberText.Show(_value); };
        PreviewKeyDown += OnKey;
        IsEnabledChanged += (_, _) => { Opacity = IsEnabled ? 1 : 0.45; Text = IsEnabled ? NumberText.Show(_value) : ""; };
    }

    internal double Step { get; }
    internal double Least { get; }
    internal double Most { get; }

    /// <summary>Raised when the user gave another number.</summary>
    internal event Action<double>? Entered;

    /// <summary>Raised after Enter or Esc, when the user is done with this box.</summary>
    internal event Action? Finished;

    /// <summary>Raised with a sentence when what was typed is not a number.</summary>
    internal event Action<string>? Refused;

    /// <summary>The number. What the user is typing stays while it changes elsewhere.</summary>
    internal double Value
    {
        get => _value;
        set
        {
            bool untouched = Text == NumberText.Show(_value) || Text.Length == 0;
            _value = value;
            if (IsEnabled && (!IsKeyboardFocused || untouched)) Text = NumberText.Show(value);
        }
    }

    /// <summary>Takes what is typed. False when it is not a number.</summary>
    internal bool Take()
    {
        if (Text == NumberText.Show(_value)) return true;
        if (!NumberText.TryRead(Text, _value, out double typed))
        {
            Refused?.Invoke($"\"{Text}\" is not a number.");
            return false;
        }
        Give(typed);
        return true;
    }

    private void Give(double value)
    {
        value = Math.Clamp(Math.Round(value, 4), Least, Most);
        bool other = value != _value;
        _value = value;
        Text = NumberText.Show(value);
        if (other) Entered?.Invoke(value);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter: if (Take()) { SelectAll(); Finished?.Invoke(); } break;
            case Key.Escape: Text = NumberText.Show(_value); SelectAll(); Finished?.Invoke(); break;
            case Key.Up or Key.Down:
                if (!Take()) break;
                Give(_value + (e.Key == Key.Up ? 1 : -1) * Step * (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 0.1 : 1));
                SelectAll();
                break;
            default: return;
        }
        e.Handled = true;
    }
}
