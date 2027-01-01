using System.IO.Compression;
using System.Text;
using Falcam.Core.Files;
using Falcam.Core.Library;
using Falcam.Core.Setup;
using Xunit;

namespace Falcam.Core.Tests.Library;

public class ViewPackTests
{
    private static readonly byte[] Png = Picture(320, 180);

    /// <summary>The start of a PNG file of this size.</summary>
    private static byte[] Picture(int width, int height) => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, .. "IHDR"u8,
        (byte)(width >> 24), (byte)(width >> 16), (byte)(width >> 8), (byte)width, (byte)(height >> 24), (byte)(height >> 16), (byte)(height >> 8), (byte)height, 8, 2, 0, 0, 0];
    private static readonly BmsView Fin = new(-20, 0.5, -12, -10, 135, 25, 70);

    private static SavedView View(string name, BmsView? view = null, string category = "") => new(Guid.NewGuid(), name, category, view ?? Fin, "F-16CM-50", DateTimeOffset.Now);

    private static void InFolder(Action<string> body)
    {
        string folder = Directory.CreateTempSubdirectory("FalcamTests").FullName;
        try { body(folder); } finally { Directory.Delete(folder, true); }
    }

    private static string Written(string folder, params SavedView[] views)
    {
        string file = Path.Combine(folder, "my.falcam"), picture = Path.Combine(folder, "picture.png");
        File.WriteAllBytes(picture, Png);
        ViewPack.Write(file, views, _ => picture);
        return file;
    }

    /// <summary>Changes entries of a pack; null content deletes one.</summary>
    private static string Change(string file, params (string Name, byte[]? Content)[] entries)
    {
        using ZipArchive zip = ZipFile.Open(file, ZipArchiveMode.Update);
        foreach ((string name, byte[]? content) in entries)
        {
            zip.GetEntry(name)?.Delete();
            if (content is null) continue;
            using Stream s = zip.CreateEntry(name).Open();
            s.Write(content);
        }
        return file;
    }

    private static string Json(string file)
    {
        using ZipArchive zip = ZipFile.OpenRead(file);
        using var reader = new StreamReader(zip.GetEntry("pack.json")!.Open());
        return reader.ReadToEnd();
    }

    private static string Rewrite(string file, Func<string, string> change) => Change(file, ("pack.json", Encoding.UTF8.GetBytes(change(Json(file)))));

    [Fact]
    public void APackGivesBackWhatWasPutIn() => InFolder(folder =>
    {
        SavedView one = View("Kuyruk ığüşöç İ 🛩", category: "꼬리") with { Setup = new AircraftSetup(AircraftStates.InFlight, [new Load(3, 40, "AIM-9M", 1)]) };
        (IReadOnlyList<PackedView>? views, string? problem) = ViewPack.Read(Written(folder, one, View("Two")));
        Assert.Null(problem);
        Assert.Equal(2, views!.Count);
        Assert.Equal((one.Name, one.Category, one.View, one.Aircraft, one.Setup), (views[0].View.Name, views[0].View.Category, views[0].View.View, views[0].View.Aircraft, views[0].View.Setup));
        Assert.Equal(Png, views[0].Picture);
    });

    [Fact]
    public void AViewWithoutAPictureStillPacks() => InFolder(folder =>
    {
        string file = Path.Combine(folder, "my.falcam");
        ViewPack.Write(file, [View("One")], _ => Path.Combine(folder, "none.png"));
        Assert.Null(Assert.Single(ViewPack.Read(file).Views!).Picture);
    });

    [Fact]
    public void SomethingElseIsNotAPack() => InFolder(folder =>
    {
        string file = Path.Combine(folder, "x.falcam");
        File.WriteAllText(file, "hello");
        Assert.Equal((null, "x.falcam is not a FalCam pack."), ViewPack.Read(file));
        File.WriteAllBytes(file, []);
        Assert.Equal("x.falcam is not a FalCam pack.", ViewPack.Read(file).Problem);
        File.Delete(file);
        using (ZipFile.Open(file, ZipArchiveMode.Create)) { }
        Assert.Equal("x.falcam is not a FalCam pack.", ViewPack.Read(file).Problem);
        Assert.Equal("x.falcam is not a FalCam pack.", ViewPack.Read(Change(file, ("pack.json", "{ \"version\": 1 }"u8.ToArray()))).Problem);
        Assert.StartsWith("none.falcam could not be read:", ViewPack.Read(Path.Combine(folder, "none.falcam")).Problem);
    });

    [Fact]
    public void ANewerPackSaysSo() => InFolder(folder =>
        Assert.Equal((null, "This pack was made by a newer FalCam."), ViewPack.Read(Change(Written(folder, View("One")), ("pack.json", "{ \"version\": 2, \"sights\": [] }"u8.ToArray())))));

    [Fact]
    public void ACutOffPackIsRefusedWhole() => InFolder(folder =>
    {
        string file = Written(folder, View("One"), View("Two"));
        byte[] all = File.ReadAllBytes(file);
        foreach (int keep in new[] { 10, all.Length / 2, all.Length - 5 })
        {
            File.WriteAllBytes(file, all[..keep]);
            Assert.Equal((null, "my.falcam is not a FalCam pack."), ViewPack.Read(file));
        }
    });

    [Fact]
    public void NamesInThePackNeverBecomePaths() => InFolder(folder =>
    {
        string file = Change(Written(folder, View("One")), ("../../evil.png", Png), ("C:\\evil.png", Png), ("pictures/../../evil.png", Png));
        Assert.Single(ViewPack.Read(file).Views!);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(folder)!, "evil.png"));
    });

    [Fact]
    public void ABombIsRefused() => InFolder(folder =>
    {
        const string TooLarge = "my.falcam is too large for a pack.";
        string file = Written(folder, View("One"));
        Assert.Equal(TooLarge, ViewPack.Read(Rewrite(file, j => j + new string(' ', 9 << 20))).Problem);
        string item = System.Text.RegularExpressions.Regex.Match(Json(Written(folder, View("One"))), @"\{\s*""id"".*\}(?=\s*\])", System.Text.RegularExpressions.RegexOptions.Singleline).Value;
        Assert.Equal(TooLarge, ViewPack.Read(Change(Written(folder, View("One")), ("pack.json", Encoding.UTF8.GetBytes($"{{ \"version\": 1, \"views\": [{string.Join(",", Enumerable.Repeat(item, 2001))}] }}")))).Problem);
        SavedView v = View("Big");
        file = Change(Written(folder, v), ($"pictures/{v.Id:N}.png", [.. Png, .. new byte[5 << 20]]));
        Assert.Null(Assert.Single(ViewPack.Read(file).Views!).Picture);
    });

    [Fact]
    public void OnlyPicturesAreTaken() => InFolder(folder =>
    {
        SavedView v = View("One");
        Assert.Null(Assert.Single(ViewPack.Read(Change(Written(folder, v), ($"pictures/{v.Id:N}.png", "MZ program"u8.ToArray()))).Views!).Picture);
        // A small file can hold a picture of gigabytes.
        Assert.Null(Assert.Single(ViewPack.Read(Change(Written(folder, v), ($"pictures/{v.Id:N}.png", Picture(30000, 30000)))).Views!).Picture);
        Assert.Null(Assert.Single(ViewPack.Read(Change(Written(folder, v), ($"pictures/{v.Id:N}.png", Png[..12]))).Views!).Picture);
    });

    [Theory]
    [InlineData("\"fov\": 70", "\"fov\": 0")] [InlineData("\"fov\": 70", "\"fov\": 900")] [InlineData("\"x\": -20", "\"x\": 1e300")]
    [InlineData("\"name\": \"One\"", "\"name\": \"\"")] [InlineData("\"name\": \"One\"", "\"name\": null")]
    public void AViewThatMakesNoSenseIsLeftOut(string from, string to) => InFolder(folder =>
    {
        string file = Written(folder, View("One"), View("Two", Fin with { Fov = 60, X = -19 }));
        Assert.Contains(from, Json(file));
        Assert.Equal("Two", Assert.Single(ViewPack.Read(Rewrite(file, j => j.Replace(from, to, StringComparison.Ordinal))).Views!).View.Name);
    });

    [Fact]
    public void LongAndBrokenNamesAreCutToOneLine() => InFolder(folder =>
    {
        SavedView v = Assert.Single(ViewPack.Read(Written(folder, View(new string('a', 10_000), category: "Two\nlines"))).Views!).View;
        Assert.Equal((200, "Two lines"), (v.Name.Length, v.Category));
    });

    [Fact]
    public void APackSaysNothingAboutItsSender() => InFolder(folder =>
    {
        string file = Written(folder, View("One"));
        using ZipArchive zip = ZipFile.OpenRead(file);
        Assert.All(zip.Entries, e => Assert.True(e.FullName == "pack.json" || (e.FullName.StartsWith("pictures/", StringComparison.Ordinal) && e.FullName.Length == 45), e.FullName));
        string all = Json(file) + zip.Comment + string.Concat(zip.Entries.Select(e => e.Comment));
        Assert.DoesNotContain(Environment.UserName, all, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(folder, all, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("changed", all);
    });

    [Fact]
    public void AFailedExportLeavesNoHalfFile() => InFolder(folder =>
    {
        string file = Written(folder, View("One"));
        byte[] before = File.ReadAllBytes(file);
        using (File.Open(Path.Combine(folder, "picture.png"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Throws<IOException>(() => ViewPack.Write(file, [View("Two")], _ => Path.Combine(folder, "picture.png")));
        Assert.Equal(before, File.ReadAllBytes(file));
        Assert.Equal(2, Directory.GetFiles(folder).Length);
    });

    [Theory]
    [InlineData("\"2\"")] [InlineData("null")] [InlineData("[]")] [InlineData("1e99")]
    public void AnOddVersionIsNoPack(string version) => InFolder(folder =>
        Assert.Equal((null, "my.falcam is not a FalCam pack."), ViewPack.Read(Change(Written(folder, View("One")), ("pack.json", Encoding.UTF8.GetBytes($"{{ \"version\": {version}, \"views\": [] }}"))))));

    [Fact]
    public void ManySmallPicturesCannotFillTheMemory() => InFolder(folder =>
    {
        SavedView one = View("One");
        byte[] large = [.. Png, .. new byte[1_000_000 - Png.Length]];
        // Views that share one entry.
        string file = Change(Written(folder, Enumerable.Range(0, 200).Select(i => one with { Name = $"{i}" }).ToArray()), ($"pictures/{one.Id:N}.png", large));
        Assert.InRange(ViewPack.Read(file).Views!.Sum(v => (long)(v.Picture?.Length ?? 0)), 0, 2_000_000);
        // Views with an entry each.
        SavedView[] many = Enumerable.Range(0, 200).Select(i => View($"{i}")).ToArray();
        file = Change(Written(folder, many), many.Select(v => ($"pictures/{v.Id:N}.png", (byte[]?)large)).ToArray());
        IReadOnlyList<PackedView> read = ViewPack.Read(file).Views!;
        Assert.Equal(200, read.Count);
        Assert.InRange(read.Sum(v => (long)(v.Picture?.Length ?? 0)), 1, 128L << 20);
    });

    [Fact]
    public void WhatCannotBeReadIsNotWritten() => InFolder(folder =>
    {
        string file = Path.Combine(folder, "many.falcam");
        Assert.Contains("2,000", Assert.Throws<IOException>(() => ViewPack.Write(file, Enumerable.Range(0, 2001).Select(i => View($"{i}")).ToList(), _ => "none")).Message);
        Assert.False(File.Exists(file));
    });
}
