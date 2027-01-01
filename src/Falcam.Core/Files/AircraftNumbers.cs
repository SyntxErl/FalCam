using System.Globalization;
using System.Text;

namespace Falcam.Core.Files;

/// <summary>
/// The numbers of an aircraft file, by where they stand: <c>auxaero.canopy.canopy_max_angle_deg</c>.
/// Only for looking things up. Lines it does not understand are passed over.
/// </summary>
public sealed class AircraftNumbers
{
    private readonly Dictionary<string, List<double>> _numbers = [];

    /// <summary>Reads a file laid out as BMS ships it, with one field on a line.</summary>
    public static AircraftNumbers Parse(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var all = new AircraftNumbers();
        var path = new List<string>();
        foreach (string line in Encoding.Latin1.GetString(file).Split('\n'))
        {
            string code = line.Split('#')[0].Trim();
            if (code == "}") { if (path.Count > 0) path.RemoveAt(path.Count - 1); }
            else if (code.EndsWith('{')) path.Add(code[..^1].Trim().TrimEnd(':'));
            else if (code.IndexOf(':') is > 0 and int colon)
            {
                string value = code[(colon + 1)..].Trim();
                List<double> numbers = value.Trim('[', ']').Split(',')
                    .Select(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : double.NaN).ToList();
                if (numbers.Any(n => !double.IsFinite(n))) continue;
                string key = string.Join('.', path.Append(code[..colon].Trim()));
                if (!all._numbers.TryGetValue(key, out List<double>? list)) all._numbers[key] = list = [];
                list.AddRange(numbers);
            }
        }
        return all;
    }

    /// <summary>The first number at a path, or null.</summary>
    public double? Get(string path) => _numbers.TryGetValue(path, out List<double>? n) ? n[0] : null;

    /// <summary>Every number at a path: of repeated blocks, and of a list in brackets.</summary>
    public IReadOnlyList<double> All(string path) => _numbers.GetValueOrDefault(path) ?? [];
}
