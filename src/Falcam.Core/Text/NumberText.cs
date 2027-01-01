using System.Globalization;
using System.Text.RegularExpressions;

namespace Falcam.Core.Text;

/// <summary>Numbers as people type them, read the same way on every Windows language.</summary>
public static partial class NumberText
{
    /// <summary>
    /// Reads a number with a point or a comma. "+=2" and "-=2" change the current one. Text that could
    /// mean two things, such as "1.000,5", is refused, and leaves the current number.
    /// </summary>
    public static bool TryRead(string text, double current, out double value)
    {
        ArgumentNullException.ThrowIfNull(text);
        value = current;
        Match m = Typed().Match(text);
        if (!m.Success || !double.TryParse(m.Groups["n"].Value.Replace(',', '.'),
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n) ||
            !double.IsFinite(n))
        {
            return false;
        }
        value = m.Groups["by"].Value switch { "+=" => current + n, "-=" => current - n, _ => n };
        return true;
    }

    /// <summary>A number with at most four decimals, as an aircraft file holds it.</summary>
    public static string Show(double value)
    {
        string text = value.ToString("0.####", CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }

    [GeneratedRegex(@"^\s*(?<by>[+-]=)?\s*(?<n>[+-]?([0-9]+[.,]?[0-9]*|[.,][0-9]+))\s*$")]
    private static partial Regex Typed();
}
