using System.Text;
using Falcam.Core.Files;
using Falcam.Core.Install;
using Xunit;

namespace Falcam.Core.Tests.Install;

public class RestoreViewsTests
{
    internal static byte[] Jet(string fov, string mass) => Encoding.Latin1.GetBytes(
        $"airframe {{\r\n  mass: {mass}\r\n}}\r\n  camera_views {{\r\n" + string.Concat(Enumerable.Range(0, 4).Select(i =>
            $"    top_gun_camera {{\r\n      x: {i}\r\n      y: 0\r\n      z: 0\r\n      yaw: 0\r\n      pitch: 0\r\n      roll: 0\r\n      fov: {fov}\r\n    }} \r\n")) + "  } \r\n");

    private static void With(Action<ResolvedPath, BackupStore> body, Func<bool>? running = null) => SyntheticInstall.With(root =>
    {
        string dir = SyntheticInstall.Dir(root, @"Data\Sim\Acdata"), file = Path.Combine(dir, "Jet.txtpb");
        File.WriteAllBytes(file, Jet("60", "1"));
        body(new ResolvedPath(file, dir, true), new BackupStore(Path.Combine(root, "app"), running ?? (() => false)));
    });

    [Fact]
    public void RestoringViewsKeepsANewerFlightModel() => With((jet, store) =>
    {
        BackupEntry old = store.Save(jet).Backup!;
        File.WriteAllBytes(jet.FullPath, Jet("47", "2"));
        WriteResult r = store.RestoreViews(old, jet);
        Assert.True(r.Written, r.RefusedBecause);
        Assert.Equal(Jet("60", "2"), File.ReadAllBytes(jet.FullPath));
        Assert.Equal(Jet("47", "2"), File.ReadAllBytes(r.Backup!.CopyPath));
    });

    [Fact]
    public void AFileThatCannotBeReadIsRefusedNotThrown() => With((jet, store) =>
    {
        BackupEntry old = store.Save(jet).Backup!;
        File.WriteAllText(jet.FullPath, "nothing here");
        WriteResult r = store.RestoreViews(old, jet);
        Assert.False(r.Written);
        Assert.Equal("This file has no camera_views section.", r.RefusedBecause);
        File.Delete(old.CopyPath);
        Assert.False(store.RestoreViews(old, jet).Written);
    });

    [Fact]
    public void ManyBackupsDoNotSlowDownFindingTheFirst() => With((jet, store) =>
    {
        for (int i = 0; i < 150; i++) store.Save(jet);
        store.First(jet.FullPath);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 200; i++) store.First(jet.FullPath);
        Assert.True(clock.ElapsedMilliseconds < 50, $"200 looks took {clock.ElapsedMilliseconds} ms");
    });

    [Fact]
    public void TheFirstBackupOfAFileIsTheOldest() => With((jet, store) =>
    {
        Assert.Null(store.First(jet.FullPath));
        BackupEntry first = store.Save(jet).Backup!;
        store.Save(jet);
        Assert.Equal(first.Folder, store.First(jet.FullPath.ToUpperInvariant())!.Folder);
        Assert.Null(store.First(Path.Combine(jet.ResolvedDir, "Other.txtpb")));
    });
}
