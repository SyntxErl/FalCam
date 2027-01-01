using Falcam.Core.Install;
using Xunit;

namespace Falcam.Core.Tests.Install;

/// <summary>
/// Where a version 1 model's numbered textures are looked up.
/// <para>
/// A version 1 model names its textures by numeric id, not by path, and the id is resolved as
/// <c>&lt;id&gt;.dds</c> in the directories beside <c>Models</c> under <c>3ddatadir</c>. Those
/// directories have to be found the way every other path in FalCam is found - through the
/// chosen theater, with per-file fallback to base - and not hardcoded to the base install, which
/// is what these tests pin.
/// </para>
/// <para>
/// Synthetic installs built in code, as everywhere else: no BMS data is in this repository.
/// </para>
/// </summary>
public class ModelTextureDirectoryTests
{
    /// <summary>The add-on theater the fixtures declare.</summary>
    private static Theater Addon(BmsInstall install) => install.Theaters.Single(t => t.Name == "X");

    /// <summary>Declares an add-on theater with its own <c>3ddatadir</c>.</summary>
    /// <param name="root">The install root.</param>
    /// <param name="declared">What the theater declares, relative to <c>Data</c>.</param>
    private static void PutAddon(string root, string declared) =>
        SyntheticInstall.Put(
            root,
            @"Data\Add-On X\TerrData\TheaterDefinition\x.tdf",
            "name X\r\n3ddatadir " + declared + "\r\n");

    [Fact]
    public void TheyResolveThroughTheTheaterNearestLayerFirst()
    {
        SyntheticInstall.With(root =>
        {
            SyntheticInstall.PutBaseTdf(root);
            PutAddon(root, @"Add-On X\Terrdata\objects");
            SyntheticInstall.Dir(root, @"Data\Add-On X\Terrdata\objects\Models");
            string theaterHiRes = SyntheticInstall.Dir(root, @"Data\Add-On X\Terrdata\objects\KoreaObj_HiRes");
            string baseHiRes = SyntheticInstall.Dir(root, @"Data\Terrdata\objects\KoreaObj_HiRes");
            string baseLowRes = SyntheticInstall.Dir(root, @"Data\Terrdata\objects\KoreaObj");

            BmsInstall install = SyntheticInstall.Open(root);

            // The theater's own first, then base's; within a layer, high resolution first. The
            // theater ships no KoreaObj, so base's is still listed - fallback is per directory
            // here for the same reason it is per file everywhere else.
            Assert.Equal(
                new[] { theaterHiRes, baseHiRes, baseLowRes },
                install.ListModelTextureDirectories(Addon(install)));

            // The base theater sees base's two and nothing of the add-on's.
            Assert.Equal(
                new[] { baseHiRes, baseLowRes },
                install.ListModelTextureDirectories(install.BaseTheater));
        });
    }

    [Fact]
    public void AnInstallWithNeitherDirectoryListsNone()
    {
        // Not a throw, and not a path that is not there. A model then loads with no texture on
        // its meshes, which is what this task's first capture showed and what an install whose
        // art has been trimmed looks like.
        SyntheticInstall.With(root =>
        {
            SyntheticInstall.PutBaseTdf(root);

            BmsInstall install = SyntheticInstall.Open(root);

            Assert.Empty(install.ListModelTextureDirectories(install.BaseTheater));
        });
    }

    [Fact]
    public void ATheaterDeclaringBasesOwnObjectsFolderListsEachDirectoryOnce()
    {
        // Measured shape: one installed theater declares base's own 3ddatadir character for
        // character. The theater layer is then the same directory as base's, and a texture
        // directory must not be listed twice because two declarations named it.
        SyntheticInstall.With(root =>
        {
            SyntheticInstall.PutBaseTdf(root);
            PutAddon(root, @"Terrdata\objects");
            string hiRes = SyntheticInstall.Dir(root, @"Data\Terrdata\objects\KoreaObj_HiRes");

            BmsInstall install = SyntheticInstall.Open(root);

            Assert.Equal(new[] { hiRes }, install.ListModelTextureDirectories(Addon(install)));
        });
    }

    [Fact]
    public void ADirectoryIsFoundWhateverItsCasingOnDisk()
    {
        // The two names are written in this library, not read from a file, so the match must not
        // depend on the disk agreeing with how they are spelled here.
        SyntheticInstall.With(root =>
        {
            SyntheticInstall.PutBaseTdf(root);
            string odd = SyntheticInstall.Dir(root, @"Data\Terrdata\objects\koreaobj_hires");

            BmsInstall install = SyntheticInstall.Open(root);

            // Found - but the path comes back spelled as this library spells the name, not as the
            // disk does, because a Windows directory lookup matches without regard to case and
            // answers with the name it was asked for. Both name the same directory.
            string found = Assert.Single(install.ListModelTextureDirectories(install.BaseTheater));
            Assert.Equal(odd, found, ignoreCase: true);
            Assert.True(Directory.Exists(found));
        });
    }

    [Fact]
    public void ANullTheaterIsRefused()
    {
        SyntheticInstall.With(root =>
        {
            SyntheticInstall.PutBaseTdf(root);
            BmsInstall install = SyntheticInstall.Open(root);

            Assert.Throws<ArgumentNullException>(() => install.ListModelTextureDirectories(null!));
        });
    }
}
