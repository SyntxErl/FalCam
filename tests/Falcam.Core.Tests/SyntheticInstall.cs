using Falcam.Core.Install;

namespace Falcam.Core.Tests;

/// <summary>
/// A throwaway BMS installation built in code. No test reads a real install: the fixtures
/// reproduce only the shapes measured in one - a base theater declaring base's own defaults, a
/// cockpit directory of pit folders, an <c>Acdata</c> of aircraft files and a <c>Models</c> tree
/// of numbered model folders.
/// </summary>
internal static class SyntheticInstall
{
    /// <summary>Runs <paramref name="body"/> with an empty throwaway install root, then deletes it.</summary>
    internal static void With(Action<string> body)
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

    internal static string Put(string root, string relative, string content)
    {
        string full = Path.Combine(root, relative.Replace('\\', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    internal static string Dir(string root, string relative)
    {
        string full = Path.Combine(root, relative.Replace('\\', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(full);
        return full;
    }

    /// <summary>
    /// The base theater, declaring base's own defaults, with every directory it names present. The
    /// <c>Models</c> folder is created too: a declared directory that is not on disk is dropped as
    /// a layer, so model resolution needs it there before anything can be found through it.
    /// </summary>
    internal static void PutBaseTdf(string root)
    {
        Put(root, @"Data\TerrData\TheaterDefinition\korea.tdf",
            "# base\r\nname Korea\r\nartdir Art\r\nsimdatadir Sim\r\n3ddatadir Terrdata\\objects\r\n");
        Dir(root, @"Data\Art\CkptArt");
        Dir(root, @"Data\Sim\Acdata");
        Dir(root, @"Data\Terrdata\objects\Models");
    }

    /// <summary>The directory base's models resolve from, created if needed.</summary>
    internal static string ModelDir(string root, int modelNumber) =>
        Dir(root, $@"Data\Terrdata\objects\Models\{modelNumber}");

    /// <summary>The cockpit folder <paramref name="pitName"/>, created if needed.</summary>
    internal static string CockpitDir(string root, string pitName) =>
        Dir(root, $@"Data\Art\CkptArt\{pitName}");

    /// <summary>
    /// An aircraft file in the shape BMS ships: the two fields FalCam reads nested in
    /// <c>auxaero { aircraft { ... } }</c>, not in the <c>airframe</c> block.
    /// </summary>
    internal static string PutAircraft(string root, string name, string cockpitName, int wingsParent = -1) =>
        Put(root, $@"Data\Sim\Acdata\{name}.txtpb", string.Join("\r\n",
            "# Generated from airframe data. Do not reformat.",
            "airframe {",
            $"    name: \"{name}\"",
            "}",
            "auxaero {",
            "  aircraft {",
            $"    cockpit_name: \"{cockpitName}\"",
            $"    cockpit_wings_parent: {wingsParent}",
            "  }",
            "}",
            ""));

    internal static BmsInstall Open(string root) => BmsInstall.Open(root);
}
