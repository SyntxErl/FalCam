using System.Globalization;
using System.Text.RegularExpressions;

namespace Falcam.Core.Files;

/// <summary>An aircraft file whose views cannot be read safely. The message is for the user.</summary>
public sealed class ViewFormatException(string reason) : Exception(reason);

/// <summary>
/// The TopGun views of one aircraft file, and the only code that changes them.
/// <para>
/// The file holds the whole flight model, so this reads just the layout BMS ships - one field on a
/// line - and refuses anything else rather than guess. Writing replaces single numbers in place.
/// </para>
/// </summary>
public sealed partial class AircraftViews
{
    private static readonly string[] Fields = ["x", "y", "z", "yaw", "pitch", "roll", "fov"];

    /// <summary>Where one number stands in the file.</summary>
    private readonly record struct Spot(int Line, int Start, int Length);

    private readonly byte[] _file;
    private readonly Spot[][] _spots;

    private AircraftViews(byte[] file, BmsView[] views, string?[] comments, Spot[][] spots)
    {
        _file = file;
        _spots = spots;
        Views = Array.AsReadOnly(views);
        Comments = Array.AsReadOnly(comments);
    }

    /// <summary>The four views, in the order BMS steps through them.</summary>
    public IReadOnlyList<BmsView> Views { get; }

    /// <summary>What the file says beside the start of each view, or null.</summary>
    public IReadOnlyList<string?> Comments { get; }

    /// <summary>Reads the views.</summary>
    /// <exception cref="ViewFormatException">The file is not laid out as BMS lays it out.</exception>
    public static AircraftViews Parse(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        IReadOnlyList<TextLine> lines = TextFileModel.Parse(file).Lines;

        int start = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            if (!SectionStart().IsMatch(Code(lines[i].Text))) continue;
            if (start >= 0) throw new ViewFormatException("This file has more than one camera_views section.");
            start = i;
        }
        if (start < 0) throw new ViewFormatException("This file has no camera_views section.");
        if (lines.Skip(start).Any(l => l.Text.Contains('\r')))
            throw new ViewFormatException("This file has damaged line endings, so FalCam only shows it.");

        var views = new List<BmsView>();
        var comments = new List<string?>();
        var spots = new List<Spot[]>();
        for (int i = start + 1; ; i++)
        {
            if (i >= lines.Count) throw new ViewFormatException("The camera_views section has no end.");
            string code = Code(lines[i].Text);
            if (string.IsNullOrWhiteSpace(code)) continue;
            if (code.Trim() == "}") break;
            if (!ViewStart().IsMatch(code)) throw Unexpected(lines[i].Text, i);

            comments.Add(Comment(lines[i].Text));
            (BmsView view, Spot[] where, i) = ReadView(lines, i + 1);
            views.Add(view);
            spots.Add(where);
        }

        if (views.Count != BmsView.Count)
            throw new ViewFormatException($"This file has {views.Count} TopGun views; BMS needs {BmsView.Count}.");
        return new AircraftViews(file, [.. views], [.. comments], [.. spots]);
    }

    /// <summary>
    /// The file with these views in it. Only numbers that differ are replaced; every other byte,
    /// comments and line endings included, stays as it was.
    /// </summary>
    public byte[] WithViews(IReadOnlyList<BmsView> views)
    {
        ArgumentNullException.ThrowIfNull(views);
        if (views.Count != BmsView.Count)
            throw new ArgumentException($"An aircraft has exactly {BmsView.Count} views.", nameof(views));
        if (views.SelectMany(Values).Any(v => !double.IsFinite(v)))
            throw new ArgumentException("A view holds a number that is not finite.", nameof(views));

        views = views.Select(KeepUsed).ToList();
        TextFileModel text = TextFileModel.Parse(_file);
        for (int v = 0; v < views.Count; v++)
        {
            double[] old = Values(Views[v]), now = Values(views[v]);
            for (int f = 0; f < Fields.Length; f++)
            {
                if (old[f] == now[f]) continue;
                Spot s = _spots[v][f];
                string line = text.Lines[s.Line].Text;
                text.Replace(s.Line, line[..s.Start] + Format(now[f]) + line[(s.Start + s.Length)..]);
            }
        }

        byte[] result = text.Render();
        Check(result, views);
        return result;
    }

    /// <summary>
    /// Whether two versions of an aircraft file are the same but for the numbers of their views. A file
    /// whose views cannot be read is never the same.
    /// </summary>
    public static bool DifferOnlyInViews(byte[] before, byte[] after)
    {
        try { return Parse(before).Rest().SequenceEqual(Parse(after).Rest()); }
        catch (ViewFormatException) { return false; }
    }

    /// <summary>Every line of the file, with the views' numbers taken out.</summary>
    private IEnumerable<(string Text, string Ending)> Rest()
    {
        Dictionary<int, Spot> numbers = _spots.SelectMany(s => s).ToDictionary(s => s.Line);
        TextFileModel file = TextFileModel.Parse(_file);
        yield return (file.HasBom ? "BOM" : "", "");
        for (int i = 0; i < file.Lines.Count; i++)
        {
            string text = file.Lines[i].Text;
            yield return (numbers.TryGetValue(i, out Spot s) ? text.Remove(s.Start, s.Length) : text, file.Lines[i].Ending);
        }
    }

    /// <summary>Reads the result back, so that a mistake here can never reach a BMS file.</summary>
    private void Check(byte[] result, IReadOnlyList<BmsView> wanted)
    {
        bool same = Parse(result).Views.SelectMany(Values).Zip(wanted.SelectMany(Values))
            .All(p => Math.Abs(p.First - p.Second) <= 0.0000501 + Math.Abs(p.Second) * 1e-12);
        if (!same || !DifferOnlyInViews(_file, result))
            throw new InvalidOperationException("The changed file did not read back correctly.");
    }

    private static (BmsView View, Spot[] Spots, int End) ReadView(IReadOnlyList<TextLine> lines, int from)
    {
        var values = new double?[Fields.Length];
        var spots = new Spot[Fields.Length];
        for (int i = from; i < lines.Count; i++)
        {
            string code = Code(lines[i].Text);
            if (string.IsNullOrWhiteSpace(code)) continue;
            if (code.Trim() == "}")
            {
                int missing = Array.FindIndex(values, v => v is null);
                if (missing >= 0) throw new ViewFormatException($"The TopGun view that ends on line {i + 1} has no {Fields[missing]}.");
                double[] n = values.Select(v => v!.Value).ToArray();
                return (new BmsView(n[0], n[1], n[2], n[3], n[4], n[5], n[6]), spots, i);
            }

            Match m = FieldLine().Match(code);
            int field = m.Success ? Array.IndexOf(Fields, m.Groups[1].Value) : -1;
            if (field < 0 || values[field] is not null ||
                !double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ||
                !double.IsFinite(value))
            {
                throw Unexpected(lines[i].Text, i);
            }
            values[field] = value;
            spots[field] = new Spot(i, m.Groups[2].Index, m.Groups[2].Length);
        }
        throw new ViewFormatException("The camera_views section has no end.");
    }

    private static ViewFormatException Unexpected(string text, int line) =>
        new($"Line {line + 1} of the camera_views section is not laid out as expected: \"{text.Trim()}\".");

    private static double[] Values(BmsView v) => [v.X, v.Y, v.Z, v.Yaw, v.Pitch, v.Roll, v.Fov];

    /// <summary>
    /// BMS takes an x of exactly 999 for an empty slot. An x that would only round to it is moved to the
    /// next number that can be written.
    /// </summary>
    private static BmsView KeepUsed(BmsView v)
    {
        double empty = BmsView.Unused.X;
        return v.IsUnused || Math.Round(v.X, 4) != empty ? v : v with { X = empty + (v.X < empty ? -0.0001 : 0.0001) };
    }

    private static string Format(double value)
    {
        string text = value.ToString("0.####", CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }

    /// <summary>The line without its comment. Nothing in this section is quoted text.</summary>
    private static string Code(string line) => line.IndexOf('#') is >= 0 and int at ? line[..at] : line;

    private static string? Comment(string line) =>
        line.IndexOf('#') is >= 0 and int at && line[(at + 1)..].Trim() is { Length: > 0 } text ? text : null;

    [GeneratedRegex(@"^\s*camera_views\s*:?\s*\{\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex SectionStart();

    [GeneratedRegex(@"^\s*top_gun_camera\s*:?\s*\{\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex ViewStart();

    [GeneratedRegex(@"^\s*([a-z]+)\s*:\s*([-+0-9.eE]+)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex FieldLine();
}
