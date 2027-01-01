using System.Diagnostics;
using System.Globalization;

namespace Falcam.Core.Install;

/// <summary>
/// A file found through a theater, and the directory it was found in.
/// </summary>
/// <param name="FullPath">The file's full path on disk.</param>
/// <param name="ResolvedDir">The layer directory the file was found in, which a backup records.</param>
/// <param name="FromBase">True when the file came from base BMS rather than from the theater.</param>
public sealed record ResolvedPath(string FullPath, string ResolvedDir, bool FromBase);

/// <summary>
/// One directory a theater declares that is not on disk. The parts are kept apart so that a
/// consumer can group, filter or lay them out in columns without parsing a sentence this library
/// wrote.
/// <para>
/// This is an entry in a list, not a finding: a theater may name directories belonging to another
/// theater that is not installed on this machine, which is an ordinary removed-dependency state.
/// See <see cref="BmsInstall.DeclaredDirectoriesNotPresent"/>.
/// </para>
/// </summary>
/// <param name="Theater">The theater whose <c>.tdf</c> declares it.</param>
/// <param name="Key">The <c>.tdf</c> key, for example <c>cockpitdir</c>.</param>
/// <param name="Declared">The value exactly as the <c>.tdf</c> spells it.</param>
/// <param name="PathLookedFor">The path under <c>Data</c> that value named.</param>
public sealed record MissingDeclaredDirectory(string Theater, string Key, string Declared, string PathLookedFor)
{
    /// <summary>
    /// The entry as one sentence, for a consumer that wants a line of text rather than columns.
    /// It states what was declared and what happens instead, and calls nothing wrong.
    /// </summary>
    public string Message =>
        $"Theater \"{Theater}\": {Key} \"{Declared}\" is not present " +
        $"({PathLookedFor}). Files resolve from base BMS instead.";
}

/// <summary>
/// One BMS installation: the theaters it has, and layered resolution of the files FalCam
/// reads.
/// <para>
/// A theater declares, per key, which directories it supplies; everything else comes from base
/// BMS. Mixing is normal, so there is no blanket "theater first, then base" layer: each input
/// resolves through its own key, and fallback to base is <b>per file</b>, because add-ons ship
/// partial trees (one installed add-on supplies 4 models against base's 4414).
/// </para>
/// </summary>
public sealed class BmsInstall
{
    /// <summary>Aircraft data: <c>simdatadir</c> + <c>Acdata</c>, base default <c>Data\Sim\Acdata</c>.</summary>
    private const string SimDataKey = "simdatadir";
    private const string SimDataDefault = "Sim";
    private const string AcdataSub = "Acdata";

    /// <summary>Pit models: <c>3ddatadir</c> + <c>Models</c>, base default <c>Data\Terrdata\objects\Models</c>.</summary>
    private const string ModelKey = "3ddatadir";
    private const string ModelDefault = @"Terrdata\objects";
    private const string ModelsSub = "Models";

    /// <summary>
    /// The numbered-texture directories, beside <c>Models</c> under <c>3ddatadir</c>, highest
    /// resolution first. A version 1 model names its textures by numeric id, looked up as
    /// <c>&lt;id&gt;.dds</c> in these; a version 2 model names paths relative to its own folder
    /// instead and never reads them.
    /// </summary>
    private static readonly string[] TextureSubs = ["KoreaObj_HiRes", "KoreaObj"];

    /// <summary>Aircraft data files, as BMS 4.38 ships them.</summary>
    private const string AircraftDataPattern = "*.txtpb";

    /// <summary>Database and rack files: <c>objectdir</c>, whose base default is <c>Data\Terrdata\objects</c>.</summary>
    private const string ObjectKey = "objectdir";
    private const string ObjectDefault = @"Terrdata\objects";

    /// <summary>Every folder the user can read. One that denies access is passed over.</summary>
    private static readonly EnumerationOptions EveryReadableFolder = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
    };

    private readonly List<Theater> _theaters;
    private readonly IReadOnlyList<Theater> _readOnlyTheaters;
    private readonly List<MissingDeclaredDirectory> _declaredNotPresent = [];
    private readonly IReadOnlyList<MissingDeclaredDirectory> _readOnlyDeclaredNotPresent;

    private BmsInstall(string root, string dataDir, List<Theater> theaters, Theater baseTheater)
    {
        Root = root;
        DataDir = dataDir;
        _theaters = theaters;
        _readOnlyTheaters = theaters.AsReadOnly();
        _readOnlyDeclaredNotPresent = _declaredNotPresent.AsReadOnly();
        BaseTheater = baseTheater;
    }

    /// <summary>The installation root, the folder that holds <c>Data</c>.</summary>
    public string Root { get; }

    /// <summary>The <c>Data</c> directory every declared path is relative to.</summary>
    public string DataDir { get; }

    /// <summary>Every theater found, ordered by the path of its <c>.tdf</c>.</summary>
    public IReadOnlyList<Theater> Theaters => _readOnlyTheaters;

    /// <summary>The base theater: the one whose <c>.tdf</c> is not inside an <c>Add-On</c> folder.</summary>
    public Theater BaseTheater { get; }

    /// <summary>
    /// One entry per declared directory that is not present on disk, naming the theater, the key,
    /// the declared value and the path looked for.
    /// <para>
    /// <b>Nothing here is a fault, and the count is not a score.</b> A theater may declare
    /// directories belonging to another theater that is not installed on this machine, which is an
    /// ordinary removed-dependency state: on the reference install Hellas WCP declares 11
    /// directories and 9 of them are not there, because the add-on theater they belong to was
    /// deleted. Files resolve from base BMS instead, which is why the name says what the list holds
    /// rather than calling a theater malformed (spec §13.2). It is reported per key, never as a
    /// per-theater flag.
    /// </para>
    /// </summary>
    public IReadOnlyList<MissingDeclaredDirectory> DeclaredDirectoriesNotPresent => _readOnlyDeclaredNotPresent;

    /// <summary>
    /// Opens an installation. <paramref name="root"/> is the folder that holds <c>Data</c>; the
    /// <c>Data</c> directory itself is also accepted.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">The directory does not exist.</exception>
    /// <exception cref="InvalidOperationException">No <c>.tdf</c> was found under it.</exception>
    public static BmsInstall Open(string root)
    {
        string full = Path.GetFullPath(root);
        if (!Directory.Exists(full)) throw new DirectoryNotFoundException($"No such directory: {full}");

        string dataDir = Directory.Exists(Path.Combine(full, "Data")) ? Path.Combine(full, "Data") : full;

        var theaters = new List<Theater>();
        foreach (string tdf in Directory.EnumerateFiles(dataDir, "*.tdf", EveryReadableFolder)
                     .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            TheaterDefinition def;
            try { def = TheaterDefinition.Parse(tdf, File.ReadAllBytes(tdf)); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            theaters.Add(new Theater(def.Name, tdf, def));
        }
        if (theaters.Count == 0)
            throw new InvalidOperationException($"No theater definition (*.tdf) found under {dataDir}");

        Theater baseTheater = PickBase(dataDir, theaters);
        var install = new BmsInstall(full, dataDir, theaters, baseTheater);
        install.CollectDeclaredDirectoriesNotPresent();
        return install;
    }

    /// <summary>
    /// Base is the theater whose <c>.tdf</c> sits in the engine's own default theater-definition
    /// directory, <c>&lt;Data&gt;\TerrData\TheaterDefinition</c>, which BMS builds from the Data
    /// directory. The match is exact: add-ons mirror that path inside their own folder, so a
    /// <c>TerrData\TheaterDefinition</c> somewhere deeper proves nothing.
    /// <para>
    /// Only if nothing is there does the folder-name rule apply - the first theater not under an
    /// <c>Add-On</c> folder - and failing that the first theater found, so an installation laid
    /// out in some way not seen here still opens.
    /// </para>
    /// </summary>
    private static Theater PickBase(string dataDir, List<Theater> theaters)
    {
        string engineDefault = Path.Combine(dataDir, "TerrData", "TheaterDefinition");
        return theaters.FirstOrDefault(t => SamePath(engineDefault, Path.GetDirectoryName(t.TdfPath)))
               ?? theaters.FirstOrDefault(t => !IsUnderAddOn(dataDir, t.TdfPath))
               ?? theaters[0];
    }

    /// <summary>
    /// A theater is an add-on when its <c>.tdf</c> sits under a folder whose name starts with
    /// "Add-On" (either casing). This is a fallback for installations whose base definition is not
    /// in the engine's default directory; a folder name is not authority on its own, since a
    /// third-party theater need not be named that way.
    /// </summary>
    private static bool IsUnderAddOn(string dataDir, string tdfPath) =>
        Path.GetRelativePath(dataDir, tdfPath)
            .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(segment => segment.StartsWith("Add-On", StringComparison.OrdinalIgnoreCase));

    private void CollectDeclaredDirectoriesNotPresent()
    {
        foreach (Theater t in _theaters)
        {
            foreach ((string key, string value) in t.Def.AllKeys
                         .Where(kv => kv.Key.EndsWith("dir", StringComparison.OrdinalIgnoreCase) && kv.Value.Length > 0)
                         .Select(kv => (kv.Key, kv.Value))
                         .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (ResolveDeclaredDir(value) is not null) continue;
                _declaredNotPresent.Add(
                    new MissingDeclaredDirectory(t.Name, key, value, Path.Combine(DataDir, Normalise(value))));
            }
        }
    }

    /// <summary>True when Falcon BMS is running, in which case nothing may be written.</summary>
    public bool IsBmsRunning() => BmsIsRunning();

    /// <summary>
    /// The process check behind <see cref="IsBmsRunning"/>, and <see cref="SafeWriter"/>'s default.
    /// The executable is named "Falcon BMS", with suffixes across builds.
    /// </summary>
    public static bool BmsIsRunning()
    {
        bool found = false;
        // Every Process handed out here owns a handle, and this runs before every write, so each
        // one is disposed whether or not the answer was found early.
        foreach (Process p in Process.GetProcesses())
        {
            using (p)
            {
                if (found) continue;
                try { found = p.ProcessName.StartsWith("Falcon BMS", StringComparison.OrdinalIgnoreCase); }
                catch (InvalidOperationException) { }
            }
        }
        return found;
    }

    /// <summary>
    /// <c>&lt;objectdir&gt;\&lt;file&gt;</c>, falling back to base per file: the <c>Falcon4_*.xml</c> database
    /// and <c>BmsRack.dat</c>.
    /// </summary>
    public ResolvedPath? ResolveObjectFile(Theater t, string fileName) =>
        Resolve(Layers(t, ObjectKey, ObjectDefault, null), [fileName]);

    /// <summary><c>&lt;simdatadir&gt;\Acdata\&lt;file&gt;</c>, falling back to base per file.</summary>
    public ResolvedPath? ResolveAircraftData(Theater t, string fileName) =>
        Resolve(AircraftLayers(t), [fileName]);

    /// <summary>
    /// <c>&lt;3ddatadir&gt;\Models\&lt;n&gt;\&lt;file&gt;</c>, falling back to base per file. Models come from
    /// <c>3ddatadir</c>, never from <c>objectdir</c>: one installed theater's <c>objectdir</c> has
    /// no <c>Models</c> folder at all, while its <c>3ddatadir</c> points at base's 4414 models.
    /// </summary>
    public ResolvedPath? ResolveModelFile(Theater t, int modelNumber, string fileName) =>
        Resolve(ModelLayers(t), [modelNumber.ToString(CultureInfo.InvariantCulture), fileName]);

    /// <summary>
    /// The directories a version 1 model's numbered textures are looked up in, nearest layer
    /// first and, within a layer, <c>KoreaObj_HiRes</c> before <c>KoreaObj</c>.
    /// <para>
    /// They sit beside <c>Models</c> under <c>3ddatadir</c>, so they are resolved through the same
    /// layers model files are: the theater's own, then base's declared, then the engine's default,
    /// with a directory that is not on disk dropped and a directory named twice listed once. A
    /// theater that supplies its own objects folder therefore supplies its own textures and falls
    /// back to base's for the ids it does not carry, which is the per-file fallback the rest of
    /// this class gives every other kind of file.
    /// </para>
    /// <para>
    /// The two names are not read from anywhere: nothing in a theater definition names these
    /// folders. They are the names BMS ships and the names the suite's own model code looks for.
    /// </para>
    /// <para>
    /// Reading only. Nothing in FalCam writes a texture.
    /// </para>
    /// </summary>
    /// <param name="t">The theater whose layers decide which copy of each directory is used.</param>
    /// <returns>
    /// The directories that exist, in lookup order. Empty when neither name is on disk, which
    /// leaves a version 1 model's meshes with no texture rather than failing to load.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="t"/> is null.</exception>
    public IReadOnlyList<string> ListModelTextureDirectories(Theater t)
    {
        ArgumentNullException.ThrowIfNull(t);

        var dirs = new List<string>();
        foreach ((string objects, bool _) in Layers(t, ModelKey, ModelDefault, null))
        {
            foreach (string name in TextureSubs)
            {
                if (FindDirectory(objects, name) is string dir && !dirs.Any(d => SamePath(dir, d)))
                {
                    dirs.Add(dir);
                }
            }
        }

        return dirs;
    }

    /// <summary>
    /// Every aircraft data file visible through <paramref name="t"/>: the union of the theater's
    /// <c>Acdata</c> and base's, the theater winning per name. A theater-only listing would hide
    /// aircraft, since one installed add-on ships 199 of base's 200 files.
    /// </summary>
    public IReadOnlyList<ResolvedPath> ListAircraftData(Theater t)
    {
        var byName = new Dictionary<string, ResolvedPath>(StringComparer.OrdinalIgnoreCase);
        foreach ((string dir, bool fromBase) in AircraftLayers(t))
        {
            foreach (string file in Directory.EnumerateFiles(dir, AircraftDataPattern))
                byName.TryAdd(Path.GetFileName(file), new ResolvedPath(file, dir, fromBase));
        }
        return byName.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => kv.Value).ToList();
    }

    /// <summary>
    /// The layers to ask, nearest first, each with whether it is base's: the theater's directory,
    /// then the base theater's declared one, then the engine's hardcoded default. The theater
    /// layer is dropped when the key is absent or the directory it names is not on disk - a
    /// theater that declares nothing simply reads base - and so is a theater directory that is one
    /// of the base layers: a theater may declare, character for character, the directory base
    /// declares (one installed theater declares base's own <c>simdatadir</c> and <c>3ddatadir</c>
    /// while supplying its own <c>objectdir</c>), and those files are shared base content.
    /// <c>FromBase</c> is a property of the directory the bytes came from, not of which
    /// declaration named that directory, so the base layers are built first and the theater layer
    /// is added only when it is somewhere else.
    /// <para>
    /// The default is a further layer rather than a substitute for a missing declaration, so that
    /// fallback is per file everywhere: a declared directory that exists but lacks one file must
    /// not stop the search.
    /// </para>
    /// </summary>
    private List<(string Dir, bool FromBase)> Layers(Theater t, string key, string baseDefault, string? sub)
    {
        var layers = new List<(string Dir, bool FromBase)>();

        void Add(string? dir, bool fromBase, int at)
        {
            if (dir is null || layers.Any(l => SamePath(dir, l.Dir))) return;
            layers.Insert(at, (dir, fromBase));
        }

        Add(ResolveDeclaredDir(Join(BaseTheater.Def.Dir(key), sub)), true, layers.Count);
        Add(ResolveDeclaredDir(Join(baseDefault, sub)), true, layers.Count);
        if (!ReferenceEquals(t, BaseTheater))
            Add(ResolveDeclaredDir(Join(t.Def.Dir(key), sub)), false, 0);
        return layers;
    }

    private List<(string Dir, bool FromBase)> AircraftLayers(Theater t) =>
        Layers(t, SimDataKey, SimDataDefault, AcdataSub);

    private List<(string Dir, bool FromBase)> ModelLayers(Theater t) =>
        Layers(t, ModelKey, ModelDefault, ModelsSub);

    /// <summary>Asks each layer for one file and returns the first hit, or null when none has it.</summary>
    private static ResolvedPath? Resolve(List<(string Dir, bool FromBase)> layers, string[] segments)
    {
        foreach ((string dir, bool fromBase) in layers)
        {
            if (FindFile(dir, segments) is string hit) return new ResolvedPath(hit, dir, fromBase);
        }
        return null;
    }

    private static string? Join(string? head, string? tail) =>
        head is null ? null : tail is null ? head : head.TrimEnd('\\', '/') + "\\" + tail;

    private static string Normalise(string declared) =>
        declared.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

    private static bool SamePath(string a, string? b) =>
        b is not null && string.Equals(
            Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar),
            Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Resolves a value declared in a <c>.tdf</c>, which is relative to <c>Data</c>, against the
    /// disk. The declared casing and the disk's disagree in practice ("Add-on UOAF 80s" against
    /// "Add-On UOAF 80s"), and either separator may appear, so each segment is matched
    /// case-insensitively. Returns null when the directory is not there, and also when the value
    /// tries to leave <c>Data</c>: see the check in the loop.
    /// </summary>
    private string? ResolveDeclaredDir(string? declared)
    {
        if (string.IsNullOrWhiteSpace(declared)) return null;
        string current = DataDir;
        foreach (string segment in declared.Split(
                     ['\\', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // A value out of a third-party .tdf is untrusted text, so a segment that would leave
            // Data behind - ".." - or start a path of its own is refused rather than resolved.
            if (segment == ".." || Path.IsPathRooted(segment)) return null;
            if (FindDirectory(current, segment) is not string next) return null;
            current = next;
        }
        return current;
    }

    /// <summary>A child directory of <paramref name="parent"/> named <paramref name="name"/>, ignoring case.</summary>
    private static string? FindDirectory(string parent, string name)
    {
        string direct = Path.Combine(parent, name);
        if (Directory.Exists(direct)) return direct;
        if (!Directory.Exists(parent)) return null;
        return Directory.EnumerateDirectories(parent)
            .FirstOrDefault(d => string.Equals(Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Walks <paramref name="segments"/> under <paramref name="dir"/> - directories first, then
    /// the file - matching each segment case-insensitively, and returns the file or null.
    /// </summary>
    private static string? FindFile(string dir, string[] segments)
    {
        string current = dir;
        for (int i = 0; i < segments.Length - 1; i++)
        {
            if (FindDirectory(current, segments[i]) is not string next) return null;
            current = next;
        }
        string file = Path.Combine(current, segments[^1]);
        if (File.Exists(file)) return file;
        if (!Directory.Exists(current)) return null;
        return Directory.EnumerateFiles(current)
            .FirstOrDefault(f => string.Equals(Path.GetFileName(f), segments[^1], StringComparison.OrdinalIgnoreCase));
    }
}
