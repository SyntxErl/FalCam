using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Falcam.Core.Files;

namespace Falcam.Core.Library;

/// <summary>The views that come with FalCam. They are part of the program and not of the user's library.</summary>
public static partial class IncludedViews
{
    /// <summary>What their group is called.</summary>
    public const string Title = "Syntax' Views";

    /// <summary>The aircraft they were framed on.</summary>
    private const string Aircraft = "F-16CM-50";

    private static readonly Lazy<IReadOnlyList<SavedView>> Read = new(() =>
    {
        using Stream text = typeof(IncludedViews).Assembly.GetManifestResourceStream("SyntaxViews.txt")!;
        using var reader = new StreamReader(text);
        // By name, so that a view keeps its identity when its numbers are corrected.
        return Parse(reader.ReadToEnd()).Select(v => new SavedView(new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{Title}|{v.Name}"))[..16]),
            v.Name, "", v.View, Aircraft, DateTimeOffset.UnixEpoch)).ToList();
    });

    /// <summary>All of them, in the order of their author.</summary>
    public static IReadOnlyList<SavedView> All => Read.Value;

    /// <summary>Reads views written as in an aircraft file, each below a comment with its name.</summary>
    /// <exception cref="FormatException">A view has no name or lacks a number.</exception>
    public static IReadOnlyList<(string Name, BmsView View)> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var views = new List<(string, BmsView)>();
        foreach (Match m in Block().Matches(text))
        {
            string name = m.Groups["name"].Value.Trim();
            if (name.Length == 0) throw new FormatException($"View {views.Count + 1} has no name.");
            double Number(string field) => double.TryParse(Regex.Match(m.Groups["fields"].Value, $@"(?m)^\s*{field}:\s*(\S+)").Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double n)
                ? n : throw new FormatException($"\"{name}\" has no {field}.");
            views.Add((name, new BmsView(Number("x"), Number("y"), Number("z"), Number("yaw"), Number("pitch"), Number("roll"), Number("fov"))));
        }
        return views;
    }

    [GeneratedRegex(@"(?:\#(?<name>[^\r\n]*)\s*)?top_gun_camera\s*\{(?<fields>[^}]*)\}")]
    private static partial Regex Block();
}
