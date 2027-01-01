using Falcam.Core.Install;
using Xunit;

namespace Falcam.Core.Tests.Install;

public class BackupStoreTests
{
    private static void WithTempDir(Action<string> body)
    {
        string root = Path.Combine(Path.GetTempPath(), "FalcamTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            body(root);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static string Put(string root, string relative, string content)
    {
        string full = Path.Combine(root, relative.Replace('\\', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    [Fact]
    public void BackupRecordsTheResolvedDirectoryAndRestorePutsItBackThere()
    {
        // save a theater-resolved file, overwrite it, restore -> theater copy restored, base copy
        // untouched, entry's ResolvedDir is the theater's
        WithTempDir(root =>
        {
            string theaterDir = Path.Combine(root, "Data", "Add-On X", "Sim", "Acdata");
            string theaterFile = Put(root, @"Data\Add-On X\Sim\Acdata\F-16CM-50.txtpb", "theater original");
            string baseFile = Put(root, @"Data\Sim\Acdata\F-16CM-50.txtpb", "base original");

            var store = new BackupStore(Path.Combine(root, "app"), isBmsRunning: () => false);
            var saved = store.Save(new ResolvedPath(theaterFile, theaterDir, FromBase: false));

            Assert.True(saved.Written);
            Assert.Null(saved.RefusedBecause);
            BackupEntry entry = Assert.IsType<BackupEntry>(saved.Backup);

            Assert.Equal(theaterFile, entry.OriginalPath);
            Assert.Equal(theaterDir, entry.ResolvedDir);
            Assert.True(File.Exists(entry.CopyPath));
            Assert.Equal("theater original", File.ReadAllText(entry.CopyPath));
            Assert.Equal(Path.Combine(root, "app", "Backup"), Path.GetDirectoryName(entry.Folder));
            Assert.InRange(entry.When, DateTime.Now.AddMinutes(-5), DateTime.Now.AddMinutes(5));

            // The listing reads the entry back from disk, including the resolved directory.
            var listed = Assert.Single(store.List());
            Assert.Equal(entry.Folder, listed.Folder);
            Assert.Equal(theaterFile, listed.OriginalPath);
            Assert.Equal(theaterDir, listed.ResolvedDir);
            Assert.Equal(entry.CopyPath, listed.CopyPath);

            File.WriteAllText(theaterFile, "theater changed");
            WriteResult restored = store.Restore(listed);

            Assert.True(restored.Written);
            Assert.Null(restored.RefusedBecause);
            // The restore is itself a write, so it names the backup it took of what it replaced.
            Assert.NotNull(restored.Backup);
            Assert.Equal("theater changed", File.ReadAllText(restored.Backup!.CopyPath));

            Assert.Equal("theater original", File.ReadAllText(theaterFile));
            Assert.Equal("base original", File.ReadAllText(baseFile));

            // Restore backs up the version it replaces, so the changed bytes are recoverable too.
            Assert.Equal(2, store.List().Count);
            Assert.Contains(store.List(), e => File.ReadAllText(e.CopyPath) == "theater changed");

            // The restore went through the write gate, which writes a temporary file in the target
            // directory and moves it into place, so nothing is left beside the cockpit file.
            Assert.Equal(new[] { "F-16CM-50.txtpb" }, Directory.GetFiles(theaterDir).Select(Path.GetFileName));
        });
    }

    [Fact]
    public void RestoreRefusesWhileBmsIsRunningAndChangesNothing()
    {
        // A restore is a write to a BMS file, so it obeys the same rule as every other write -
        // and reports the refusal the same way: a WriteResult, not an exception. "Falcon BMS is
        // running" is a normal state the user can act on, while InvalidOperationException is
        // what this branch reserves for a bug in this program, so a consumer must not have to
        // catch one to say "close BMS first".
        WithTempDir(root =>
        {
            string theaterDir = Path.Combine(root, "Data", "Add-On X", "Sim", "Acdata");
            string theaterFile = Put(root, @"Data\Add-On X\Sim\Acdata\F-16CM-50.txtpb", "theater original");

            bool running = false;
            var store = new BackupStore(Path.Combine(root, "app"), isBmsRunning: () => running);
            BackupEntry entry = store.Save(new ResolvedPath(theaterFile, theaterDir, FromBase: false)).Backup!;

            File.WriteAllText(theaterFile, "theater changed");
            running = true;

            WriteResult refused = store.Restore(entry);

            Assert.False(refused.Written);
            Assert.NotNull(refused.RefusedBecause);
            Assert.Contains("Falcon BMS is running", refused.RefusedBecause!, StringComparison.Ordinal);
            Assert.Equal("theater changed", File.ReadAllText(theaterFile));
            Assert.Single(store.List());

            // With the sim closed the same restore goes through.
            running = false;
            Assert.True(store.Restore(entry).Written);
            Assert.Equal("theater original", File.ReadAllText(theaterFile));
        });
    }

    [Fact]
    public void SaveRefusesWhileBmsIsRunningAndRecordsNothing()
    {
        // Save is gated like Restore, and for the same reason: a backup taken while the sim is
        // running is one the gate would never let anybody restore, so recording it would only
        // leave a copy nobody can use.
        WithTempDir(root =>
        {
            string theaterDir = Path.Combine(root, "Data", "Add-On X", "Sim", "Acdata");
            string theaterFile = Put(root, @"Data\Add-On X\Sim\Acdata\F-16CM-50.txtpb", "theater original");

            var store = new BackupStore(Path.Combine(root, "app"), isBmsRunning: () => true);
            WriteResult refused = store.Save(new ResolvedPath(theaterFile, theaterDir, FromBase: false));

            Assert.False(refused.Written);
            Assert.Null(refused.Backup);
            Assert.NotNull(refused.RefusedBecause);
            Assert.Contains("Falcon BMS is running", refused.RefusedBecause!, StringComparison.Ordinal);
            Assert.Empty(store.List());
            Assert.False(Directory.Exists(store.Root));
        });
    }

    [Fact]
    public void SaveStillRefusesAFileThatIsNotThere()
    {
        // The gate is about the sim, not about the file: a caller asking to back up a file that
        // does not exist has made a mistake of its own, and that stays an exception.
        WithTempDir(root =>
        {
            string missing = Path.Combine(root, "Data", "Sim", "Acdata", "F-16CM-50.txtpb");
            var store = new BackupStore(Path.Combine(root, "app"), isBmsRunning: () => false);

            Assert.Throws<FileNotFoundException>(
                () => store.Save(new ResolvedPath(missing, Path.GetDirectoryName(missing)!, FromBase: true)));
        });
    }
}
