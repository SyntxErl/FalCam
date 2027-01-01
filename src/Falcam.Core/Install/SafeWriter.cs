using Falcam.Core.Files;

namespace Falcam.Core.Install;

/// <summary>
/// The outcome of one write.
/// </summary>
/// <param name="Written">
/// True when the target now holds the new bytes - or, from <see cref="BackupStore.Save"/>, when the
/// copy was taken.
/// </param>
/// <param name="RefusedBecause">Why nothing was written, in English, for the user; null on success.</param>
/// <param name="Backup">The copy of the previous version, or null when there was no previous version.</param>
public sealed record WriteResult(bool Written, string? RefusedBecause, BackupEntry? Backup)
{
    /// <summary>Whether it was refused because the file is no longer the one that was opened.</summary>
    public bool HasChanged { get; init; }
}

/// <summary>
/// The one place in this library that writes a BMS file. Every task that produces bytes renders
/// them and hands them here; nothing else touches the disk.
/// <para>
/// A write refuses while BMS is running, backs the original up first, and goes through a temporary
/// file in the target directory that is then moved into place, so a failure part-way through
/// cannot leave a half-written aircraft file.
/// </para>
/// </summary>
public sealed class SafeWriter
{
    /// <summary>
    /// The only files FalCam edits. The extension alone is not enough: an installation holds
    /// campaign <c>.txtpb</c> files as well. Aircraft data lives in an
    /// <see cref="AircraftDataDirectory"/>, so the target's directory decides.
    /// </summary>
    public const string WritableExtension = ".txtpb";

    /// <summary>The directory aircraft data lives in, matched case-insensitively.</summary>
    public const string AircraftDataDirectory = "Acdata";

    private const string ChangedSince = " has changed since it was opened.";

    private readonly BackupStore _backups;
    private readonly Func<bool> _isBmsRunning;

    /// <param name="backups">Where the previous version goes.</param>
    /// <param name="isBmsRunning">
    /// The running check. It is injectable so the refusal can be tested without a running game;
    /// the default is the real process check.
    /// </param>
    public SafeWriter(BackupStore backups, Func<bool>? isBmsRunning = null)
    {
        _backups = backups;
        _isBmsRunning = isBmsRunning ?? BmsInstall.BmsIsRunning;
    }

    /// <summary>
    /// Saves changed views. Refuses when anything but the views would change, and when the file is no
    /// longer the one that was opened: a BMS update or an edit by hand must not be undone unnoticed.
    /// </summary>
    /// <param name="p">The aircraft file.</param>
    /// <param name="content">The whole file with the changed views in it.</param>
    /// <param name="opened">The file's bytes as they were when it was opened.</param>
    public WriteResult Write(ResolvedPath p, byte[] content, byte[] opened)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(opened);

        return Replace(p, content, target =>
            !AircraftViews.DifferOnlyInViews(opened, content)
                ? $"This would change more than its TopGun views in {Path.GetFileName(target)}, so it was not saved."
            : !File.Exists(target) ? $"{target} is no longer there."
            : !File.ReadAllBytes(target).AsSpan().SequenceEqual(opened)
                ? Path.GetFileName(target) + ChangedSince
            : null);
    }

    /// <summary>
    /// Puts a whole earlier file back. This is what <see cref="BackupStore.Restore"/> is for, so it
    /// does not ask what is there now; that version is backed up first.
    /// </summary>
    internal WriteResult PutBack(ResolvedPath p, byte[] content) => Replace(p, content, _ => null);

    /// <param name="p">The file to replace.</param>
    /// <param name="content">Its new bytes.</param>
    /// <param name="objection">
    /// Why this file must not be replaced, or null. Asked before anything happens and again right
    /// before the new file takes the old one's place.
    /// </param>
    private WriteResult Replace(ResolvedPath p, byte[] content, Func<string, string?> objection)
    {
        string target = Path.GetFullPath(p.FullPath);
        string name = Path.GetFileName(target);

        if (!IsWritable(target, name))
            return new WriteResult(false, $"FalCam does not write \"{name}\".", null);

        if (_isBmsRunning())
            return new WriteResult(false, "Falcon BMS is running: close it before writing.", null);

        BackupEntry? backup = null;
        string temporary = Path.Combine(Path.GetDirectoryName(target)!, $"{name}.{Guid.NewGuid():N}.tmp");
        try
        {
            if (objection(target) is string before) return new WriteResult(false, before, null) { HasChanged = File.Exists(target) && before.EndsWith(ChangedSince, StringComparison.Ordinal) };

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (File.Exists(target))
            {
                // The store is gated on the same running check, so a refusal here means the sim
                // started between the check above and this moment: it is handed straight back
                // rather than writing without a recoverable previous version.
                WriteResult saved = _backups.Save(p);
                if (!saved.Written) return saved;
                backup = saved.Backup;
            }

            File.WriteAllBytes(temporary, content);
            if (objection(target) is string now)
            {
                Delete(temporary);
                return new WriteResult(false, now, backup) { HasChanged = File.Exists(target) && now.EndsWith(ChangedSince, StringComparison.Ordinal) };
            }
            File.Move(temporary, target, overwrite: true);
            return new WriteResult(true, null, backup);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The original is still in place: the new bytes only ever existed in the temporary
            // file, which is removed here.
            Delete(temporary);
            return new WriteResult(false, $"{target} could not be written: {ex.Message}", backup);
        }
    }

    /// <summary>An aircraft data file is identified by its extension <i>and</i> its directory.</summary>
    private static bool IsWritable(string target, string name)
    {
        if (!Path.GetExtension(name).Equals(WritableExtension, StringComparison.OrdinalIgnoreCase)) return false;

        string? parent = Path.GetFileName(Path.GetDirectoryName(target));
        return string.Equals(parent, AircraftDataDirectory, StringComparison.OrdinalIgnoreCase);
    }

    private static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
