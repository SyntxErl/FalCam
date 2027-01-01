using Falcam.Core.Library;
using Xunit;

namespace Falcam.Core.Tests.Library;

public class PictureSweepTests
{
    private static void InFolder(Action<string> body)
    {
        string folder = Directory.CreateTempSubdirectory("FalcamTests").FullName;
        try { body(folder); } finally { Directory.Delete(folder, true); }
    }

    private static string Put(string folder, string name, int daysOld = 3)
    {
        string file = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "x");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-daysOld));
        return file;
    }

    [Fact]
    public void PicturesOfDeletedViewsGo() => InFolder(folder =>
    {
        Guid here = Guid.NewGuid(), gone = Guid.NewGuid();
        string keep = Put(folder, $"thumbnails/{here:N}.png"), old = Put(folder, $"thumbnails/{gone:N}.png");
        string mine = Put(folder, "thumbnails/holiday.png"), other = Put(folder, $"thumbnails/{gone:N}.txt"), fresh = Put(folder, $"thumbnails/{Guid.NewGuid():N}.png", 0);
        PictureSweep.Run(folder, new HashSet<Guid> { here });
        Assert.False(File.Exists(old));
        Assert.All([keep, mine, other, fresh], f => Assert.True(File.Exists(f), f));
    });

    [Fact]
    public void LeftoverTemporaryFilesGo() => InFolder(folder =>
    {
        string old = Put(folder, $"library.json.{Guid.NewGuid():N}.tmp"), fresh = Put(folder, $"library.json.{Guid.NewGuid():N}.tmp", 0), mine = Put(folder, "notes.tmp"), library = Put(folder, "library.json");
        PictureSweep.Run(folder, new HashSet<Guid>());
        Assert.False(File.Exists(old));
        Assert.All([fresh, mine, library], f => Assert.True(File.Exists(f), f));
    });

    [Fact]
    public void TheErrorNoteStaysShort() => InFolder(folder =>
    {
        string file = Path.Combine(folder, "errors.txt");
        File.WriteAllText(file, new string('a', 300_000) + "\nnewest");
        PictureSweep.Run(folder, new HashSet<Guid>());
        Assert.InRange(new FileInfo(file).Length, 100_000, 200_100);
        Assert.EndsWith("newest", File.ReadAllText(file));
        PictureSweep.Run(Path.Combine(folder, "none"), new HashSet<Guid>());
    });

    [Fact]
    public void AFileInUseIsLeft() => InFolder(folder =>
    {
        string old = Put(folder, $"thumbnails/{Guid.NewGuid():N}.png");
        using (File.Open(old, FileMode.Open, FileAccess.Read, FileShare.None)) PictureSweep.Run(folder, new HashSet<Guid>());
        Assert.True(File.Exists(old));
    });
}
