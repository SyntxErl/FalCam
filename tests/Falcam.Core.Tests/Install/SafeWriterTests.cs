using System.Text;
using Falcam.Core.Install;
using Xunit;

namespace Falcam.Core.Tests.Install;

public class SafeWriterTests
{
    /// <summary>An aircraft file with a flight model value and one FOV to vary.</summary>
    private static byte[] Jet(string fov = "60", string mass = "1") => Encoding.Latin1.GetBytes(
        $"airframe {{\r\n  mass: {mass}\r\n}}\r\n  camera_views {{\r\n" + string.Concat(Enumerable.Range(0, 4).Select(i =>
            $"    top_gun_camera {{\r\n      x: {i}\r\n      y: 0\r\n      z: 0\r\n      yaw: 0\r\n      pitch: 0\r\n      roll: 0\r\n      fov: {(i == 0 ? fov : "60")}\r\n    }} \r\n")) + "  } \r\n");

    private sealed record Setup(string Root, ResolvedPath Target, SafeWriter Writer, BackupStore Backups)
    {
        internal byte[] OnDisk => File.ReadAllBytes(Target.FullPath);
        internal string[] Files => Directory.GetFiles(Target.ResolvedDir).Select(f => Path.GetFileName(f)!).ToArray();
    }

    private static void With(Action<Setup> body, Func<bool>? running = null) => SyntheticInstall.With(root =>
    {
        string dir = SyntheticInstall.Dir(root, @"Data\Add-On X\Sim\Acdata");
        string file = Path.Combine(dir, "F-16CM-50.txtpb");
        File.WriteAllBytes(file, Jet());
        running ??= () => false;
        var backups = new BackupStore(Path.Combine(root, "app"), running);
        try { body(new Setup(root, new ResolvedPath(file, dir, FromBase: false), new SafeWriter(backups, running), backups)); }
        finally { File.SetAttributes(file, FileAttributes.Normal); }
    });

    private static void Refused(Setup s, WriteResult r, string because)
    {
        Assert.False(r.Written);
        Assert.Contains(because, r.RefusedBecause!, StringComparison.Ordinal);
    }

    [Fact]
    public void BacksUpBeforeReplacing() => With(s =>
    {
        WriteResult r = s.Writer.Write(s.Target, Jet("47"), Jet());
        Assert.True(r.Written, r.RefusedBecause);
        Assert.Equal(Jet("47"), s.OnDisk);
        Assert.Equal(Jet(), File.ReadAllBytes(r.Backup!.CopyPath));
        Assert.Equal(s.Target.ResolvedDir, r.Backup.ResolvedDir);
        Assert.Single(s.Backups.List());
        Assert.Equal(["F-16CM-50.txtpb"], s.Files);
    });

    [Fact]
    public void WritesNothingWhileBmsRuns() => With(s =>
    {
        Refused(s, s.Writer.Write(s.Target, Jet("47"), Jet()), "Falcon BMS is running");
        Assert.Equal(Jet(), s.OnDisk);
        Assert.Empty(s.Backups.List());
    }, () => true);

    [Fact]
    public void AFileChangedSinceItWasOpenedIsLeftAlone() => With(s =>
    {
        File.WriteAllBytes(s.Target.FullPath, Jet(mass: "2"));
        Refused(s, s.Writer.Write(s.Target, Jet("47"), Jet()), "changed since it was opened");
        Assert.Equal(Jet(mass: "2"), s.OnDisk);
        Assert.Empty(s.Backups.List());
    });

    [Fact]
    public void AFileChangedDuringTheWriteIsLeftAlone()
    {
        // The backup asks whether BMS runs just before it copies, which is after the first look at
        // the file. Changing the file at that moment stands in for another program.
        Setup? setup = null;
        int asked = 0;
        With(s =>
        {
            setup = s;
            Refused(s, s.Writer.Write(s.Target, Jet("47"), Jet()), "changed since it was opened");
            Assert.Equal(Jet(mass: "2"), s.OnDisk);
            Assert.Equal(["F-16CM-50.txtpb"], s.Files);
        }, () =>
        {
            if (setup is not null && ++asked == 2) File.WriteAllBytes(setup.Target.FullPath, Jet(mass: "2"));
            return false;
        });
    }

    [Fact]
    public void AFileThatIsGoneIsNotCreated() => With(s =>
    {
        var gone = s.Target with { FullPath = Path.Combine(s.Target.ResolvedDir, "F-15C.txtpb") };
        Refused(s, s.Writer.Write(gone, Jet("47"), Jet()), "no longer there");
        Assert.Equal(["F-16CM-50.txtpb"], s.Files);
    });

    [Fact]
    public void OnlyChangesToTheViewsAreWritten() => With(s =>
    {
        Refused(s, s.Writer.Write(s.Target, Jet("47", mass: "2"), Jet()), "more than its TopGun views");
        Refused(s, s.Writer.Write(s.Target, [], Jet()), "more than its TopGun views");
        Refused(s, s.Writer.Write(s.Target, [.. Jet("47"), (byte)' '], Jet()), "more than its TopGun views");
        Assert.Equal(Jet(), s.OnDisk);
        Assert.Empty(s.Backups.List());
    });

    [Theory]
    [InlineData(@"Data\Add-On X\Sim\Acdata\3dButtons.dat")]
    [InlineData(@"Data\Add-On X\Sim\Acdata\Parent.dat")]
    [InlineData(@"Data\Campaign\KoreaTheater.txtpb")]
    public void OnlyAircraftFilesCanBeWritten(string relative) => With(s =>
    {
        string dir = Path.GetDirectoryName(Path.Combine(s.Root, relative))!, name = Path.GetFileName(relative);
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name), Jet());
        WriteResult r = s.Writer.Write(new ResolvedPath(Path.Combine(dir, name), dir, true), Jet("47"), Jet());
        Assert.Equal($"FalCam does not write \"{name}\".", r.RefusedBecause);
        Assert.Equal(Jet(), File.ReadAllBytes(Path.Combine(dir, name)));
        Assert.Empty(s.Backups.List());
    });

    [Fact]
    public void TheFoldersSpellingDoesNotMatter() => With(s =>
    {
        string dir = SyntheticInstall.Dir(s.Root, @"Data\Add-On Y\Sim\ACDATA"), file = Path.Combine(dir, "F-15C.txtpb");
        File.WriteAllBytes(file, Jet());
        Assert.True(s.Writer.Write(new ResolvedPath(file, dir, false), Jet("47"), Jet()).Written);
    });

    [Fact]
    public void AFailedWriteLeavesTheOriginalInPlace() => With(s =>
    {
        File.SetAttributes(s.Target.FullPath, FileAttributes.ReadOnly);
        Refused(s, s.Writer.Write(s.Target, Jet("47"), Jet()), "could not be written");
        Assert.Equal(Jet(), s.OnDisk);
        Assert.Equal(["F-16CM-50.txtpb"], s.Files);
    });
}
