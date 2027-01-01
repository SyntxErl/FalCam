using System.Text.RegularExpressions;

namespace Falcam.Core.Library;

/// <summary>
/// Removes what FalCam left behind in the user's folder: pictures of views that are deleted, and
/// temporary files of a run that was stopped. Only files with a name FalCam gives, and none from today.
/// </summary>
public static partial class PictureSweep
{
    private const int LongestNote = 200_000;

    /// <param name="folder">The user's folder for FalCam.</param>
    /// <param name="views">Every view there is. Never call this with a library that could not be read.</param>
    public static void Run(string folder, IReadOnlySet<Guid> views)
    {
        ArgumentNullException.ThrowIfNull(views);
        try
        {
            string pictures = Path.Combine(folder, "thumbnails");
            if (Directory.Exists(pictures))
            {
                foreach (string f in Directory.EnumerateFiles(pictures, "*.png").Where(f => Guid.TryParseExact(Path.GetFileNameWithoutExtension(f), "N", out Guid id) && !views.Contains(id)).ToList()) Remove(f);
            }
            if (!Directory.Exists(folder)) return;
            foreach (string f in Directory.EnumerateFiles(folder, "*.tmp").Where(f => Temporary().IsMatch(f)).ToList()) Remove(f);

            string note = Path.Combine(folder, "errors.txt");
            if (File.Exists(note) && new FileInfo(note).Length > LongestNote) File.WriteAllText(note, File.ReadAllText(note) is { Length: > LongestNote } all ? all[^LongestNote..] : File.ReadAllText(note));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // It can wait for the next start.
    }

    private static void Remove(string file)
    {
        try { if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-1)) File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    [GeneratedRegex(@"\.json\.[0-9a-f]{32}\.tmp$", RegexOptions.IgnoreCase)]
    private static partial Regex Temporary();
}
