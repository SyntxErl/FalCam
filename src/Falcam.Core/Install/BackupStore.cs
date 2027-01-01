using Falcam.Core.Files;
using System.Globalization;
using System.Text;

namespace Falcam.Core.Install;

/// <summary>
/// One backed-up file.
/// </summary>
/// <param name="Folder">The timestamped folder holding the copy.</param>
/// <param name="When">When the copy was taken, from the folder's name.</param>
/// <param name="OriginalPath">The full path the file was copied from, and where Restore puts it back.</param>
/// <param name="ResolvedDir">The layer directory the file was resolved in, so a restore cannot land in the wrong layer.</param>
/// <param name="CopyPath">The copy itself.</param>
public sealed record BackupEntry(string Folder, DateTime When, string OriginalPath, string ResolvedDir, string CopyPath);

/// <summary>
/// Copies of BMS files taken before they are changed, and restores of them, in the suite's shape:
/// <c>Backup\&lt;yyyyMMdd_HHmmss_fff&gt;\&lt;file&gt;</c> plus an <c>original.txt</c> saying where the
/// file came from. Unlike the suite's version this also records the <i>resolved directory</i>: a
/// file exists in as many layers as there are theaters that supply it, so a restore that
/// only knew the file name could put bytes back in the wrong layer.
/// </summary>
public sealed class BackupStore
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private const string Stamp = "yyyyMMdd_HHmmss_fff";
    private const string Marker = "original.txt";

    private readonly Func<bool> _isBmsRunning;
    private Dictionary<string, BackupEntry>? _first;

    /// <param name="appRoot">The application's own folder; backups go in <c>Backup</c> under it.</param>
    /// <param name="isBmsRunning">
    /// The running check a restore obeys. Injectable so the refusal can be tested without a
    /// running game; the default is the real process check.
    /// </param>
    public BackupStore(string appRoot, Func<bool>? isBmsRunning = null)
    {
        Root = Path.Combine(Path.GetFullPath(appRoot), "Backup");
        _isBmsRunning = isBmsRunning ?? BmsInstall.BmsIsRunning;
    }

    /// <summary>The folder holding every backup.</summary>
    public string Root { get; }

    /// <summary>
    /// Copies the file into a new timestamped folder and records where it came from.
    /// <para>
    /// Gated on the running check, like <see cref="Restore"/> and like every write: a copy taken
    /// while BMS is running is one the gate would never let anybody put back, so it is refused
    /// rather than recorded. The refusal is a <see cref="WriteResult"/>, exactly as
    /// <see cref="SafeWriter.Write"/>'s is, because "Falcon BMS is running" is a normal state the
    /// user can act on and not a bug in this program.
    /// </para>
    /// </summary>
    /// <returns>
    /// The copy on <see cref="WriteResult.Backup"/> when one was taken, or a refusal saying why
    /// none was.
    /// </returns>
    /// <exception cref="FileNotFoundException">
    /// The file does not exist. There is nothing to back up then, and callers that may be creating
    /// a file - <see cref="SafeWriter"/> is one - check before asking. This is the caller's own
    /// mistake rather than a state of the installation, so it is not a refusal.
    /// </exception>
    public WriteResult Save(ResolvedPath p)
    {
        string original = Path.GetFullPath(p.FullPath);
        if (!File.Exists(original)) throw new FileNotFoundException("Nothing to back up.", original);

        if (_isBmsRunning())
        {
            return new WriteResult(false, "Falcon BMS is running: close it before writing.", null);
        }

        DateTime when = DateTime.Now;
        string folder = UniqueFolder(when);
        Directory.CreateDirectory(folder);

        string copy = Path.Combine(folder, Path.GetFileName(original));
        File.Copy(original, copy, overwrite: true);
        // Line 1 is the original path, as the suite writes it; line 2 is the resolved directory.
        File.WriteAllText(Path.Combine(folder, Marker), original + Environment.NewLine + p.ResolvedDir + Environment.NewLine, Utf8NoBom);

        var entry = new BackupEntry(folder, when, original, p.ResolvedDir, copy);
        _first?.TryAdd(original, entry);
        return new WriteResult(true, null, entry);
    }

    /// <summary>Every backup on disk, newest first. Folders without a readable marker are skipped.</summary>
    public IReadOnlyList<BackupEntry> List()
    {
        var entries = new List<BackupEntry>();
        if (!Directory.Exists(Root)) return entries;

        foreach (string folder in Directory.EnumerateDirectories(Root))
        {
            string marker = Path.Combine(folder, Marker);
            if (!File.Exists(marker)) continue;

            string[] lines;
            try { lines = File.ReadAllLines(marker); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }

            string original = lines.Length > 0 ? lines[0].Trim() : "";
            if (original.Length == 0) continue;
            string resolvedDir = lines.Length > 1 && lines[1].Trim().Length > 0
                ? lines[1].Trim()
                : Path.GetDirectoryName(original) ?? "";

            string copy = Path.Combine(folder, Path.GetFileName(original));
            if (!File.Exists(copy)) continue;

            entries.Add(new BackupEntry(folder, WhenOf(folder), original, resolvedDir, copy));
        }
        return entries.OrderByDescending(e => e.Folder, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Puts the copy back where it came from. A restore is a write to a BMS file, so it goes
    /// through <see cref="SafeWriter"/> like every other write: refused while BMS is running,
    /// backing up the version it replaces first (so a restore is itself undoable), and moving a
    /// temporary file into place so a failure part-way through cannot leave a half-written file.
    /// </summary>
    /// <returns>
    /// The <see cref="WriteResult"/> of that write, unchanged: a refusal - BMS is running, the file
    /// is not one FalCam writes, or the target could not be written, a read-only file among the
    /// reasons - says so in <see cref="WriteResult.RefusedBecause"/>, and the target keeps its
    /// current bytes. None of those is a bug in this program, so none of them throws: a consumer
    /// that had to catch an exception to tell the user to close BMS would be catching the type this
    /// code base reserves for its own defects.
    /// </returns>
    /// <exception cref="FileNotFoundException">
    /// The copy itself is gone - the backup folder was deleted after <see cref="List"/> read it.
    /// </exception>
    /// <exception cref="IOException">The copy could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">
    /// The copy is a file this process may not read. <c>File.ReadAllBytes</c> raises this instead
    /// of an <see cref="IOException"/>, so a caller catching only that one would still crash - the
    /// same omission E4 swept at the three other read sites, and this block was written in the
    /// same wave without it.
    /// </exception>
    public WriteResult Restore(BackupEntry e)
    {
        byte[] content = File.ReadAllBytes(e.CopyPath);
        var writer = new SafeWriter(this, _isBmsRunning);
        return writer.PutBack(new ResolvedPath(e.OriginalPath, e.ResolvedDir, FromBase: false), content);
    }

    /// <summary>
    /// Puts back only the four views of a backup, and leaves the rest of the file as it is now. After a BMS
    /// update this keeps the new flight model.
    /// </summary>
    public WriteResult RestoreViews(BackupEntry e, ResolvedPath target)
    {
        try
        {
            byte[] now = File.ReadAllBytes(target.FullPath);
            IReadOnlyList<BmsView> views = AircraftViews.Parse(File.ReadAllBytes(e.CopyPath)).Views;
            return new SafeWriter(this, _isBmsRunning).Write(target, AircraftViews.Parse(now).WithViews(views), now);
        }
        catch (Exception ex) when (ex is ViewFormatException or IOException or UnauthorizedAccessException)
        {
            return new WriteResult(false, ex.Message, null);
        }
    }

    /// <summary>The oldest backup of a file: how it was before FalCam first changed it. Null when there is none.</summary>
    public BackupEntry? First(string originalPath)
    {
        // There can be hundreds of backups, and this is asked for every aircraft, so they are read once.
        if (_first is null)
        {
            var first = new Dictionary<string, BackupEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (BackupEntry e in List().Reverse()) first.TryAdd(e.OriginalPath, e);
            _first = first;
        }
        return _first.GetValueOrDefault(Path.GetFullPath(originalPath));
    }

    /// <summary>
    /// A folder per backup, named for the moment it was taken. Two backups inside the same
    /// millisecond - a restore takes one right before putting a copy back - get a suffix rather
    /// than overwriting each other.
    /// </summary>
    private string UniqueFolder(DateTime when)
    {
        string stem = Path.Combine(Root, when.ToString(Stamp, CultureInfo.InvariantCulture));
        if (!Directory.Exists(stem)) return stem;
        for (int n = 2; ; n++)
        {
            string candidate = $"{stem}_{n.ToString(CultureInfo.InvariantCulture)}";
            if (!Directory.Exists(candidate)) return candidate;
        }
    }

    /// <summary>The time in the folder's name, or the folder's own write time when it cannot be read.</summary>
    private static DateTime WhenOf(string folder)
    {
        string name = Path.GetFileName(folder);
        string head = name.Length >= Stamp.Length ? name[..Stamp.Length] : name;
        return DateTime.TryParseExact(head, Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsed)
            ? parsed
            : Directory.GetLastWriteTime(folder);
    }
}
