using System.Collections.Concurrent;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Falcam.Core.Data;
using Falcam.Core.Install;
using Falcam.Core.Models;
using Falcam.Core.Setup;
using HelixToolkit.SharpDX;
using HelixToolkit.Wpf.SharpDX;
using Material = HelixToolkit.Wpf.SharpDX.Material;
using HxMesh = HelixToolkit.SharpDX.MeshGeometry3D;
using V3 = System.Numerics.Vector3;

namespace Falcam.Rendering;

/// <summary>Something drawn in two viewports at once: the main one, and the one that makes small pictures.</summary>
/// <remarks>Both draw the same geometry and textures, which exist once.</remarks>
public sealed class DrawnGroup
{
    /// <summary>For the main viewport.</summary>
    public GroupModel3D Main { get; } = new();

    /// <summary>For small pictures.</summary>
    public GroupModel3D Small { get; } = new();

    internal void Add(Func<Element3D> make, bool last)
    {
        foreach (GroupModel3D group in new[] { Main, Small })
        {
            if (last) group.Children.Add(make()); else group.Children.Insert(0, make());
        }
    }
}

/// <summary>Opens aircraft and frees what is no longer drawn.</summary>
public static class AircraftScene
{
    /// <summary>Reads an aircraft's model. Nothing is drawn before it is posed.</summary>
    /// <exception cref="System.IO.FileNotFoundException">The model is not installed.</exception>
    public static async Task<OpenedAircraft> OpenAsync(BmsInstall install, Theater theater, int modelNumber, int livery, CancellationToken cancel)
    {
        var (scene, parts, slots) = await Task.Run(() =>
        {
            BmsModel scene = ModelSlots.Open(install, theater, modelNumber, livery) ?? throw new System.IO.FileNotFoundException($"3D model {modelNumber} is not installed.");
            return (scene, ModelParts.Of(scene), scene.Slots());
        }, cancel).ConfigureAwait(true);
        // What is drawn belongs to the thread that asked.
        return new OpenedAircraft(install, theater, scene, parts, slots);
    }

    /// <summary>Frees the textures that nothing drawn now uses.</summary>
    public static void ForgetOtherTextures(OpenedAircraft? drawn) =>
        Materials.KeepOnly((drawn?.Textures ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase));
}

/// <summary>
/// An aircraft whose model stays open, so that it can be posed and loaded again without reading it anew.
/// Its methods are called from the UI thread, one after another.
/// </summary>
public sealed class OpenedAircraft
{
    /// <summary>What makes two meshes the same one in another pose.</summary>
    internal readonly record struct Name(string Material, string? Texture, bool Glass, bool Light, int Repeat);

    /// <summary>A mesh as it is drawn.</summary>
    private sealed record Shown(ModelMesh Mesh, IReadOnlyList<MeshGeometryModel3D> Models);

    /// <summary>A mesh ready to draw.</summary>
    private sealed record Piece(ModelMesh Mesh, HxMesh Geometry);

    private static readonly Lazy<LineGeometry3D> Box = new(() =>
    {
        var lines = new LineBuilder();
        lines.AddBox(V3.Zero, 1, 1, 1);
        return lines.ToLineGeometry3D();
    });

    private readonly BmsInstall _install;
    private readonly Theater _theater;
    private readonly BmsModel _scene;
    private readonly Dictionary<Name, Shown> _shown = [];

    /// <summary>The weapons, pylons and racks read so far; null for one that cannot be read.</summary>
    private readonly ConcurrentDictionary<int, IReadOnlyList<Piece>?> _stores = new();
    private IReadOnlyList<string> _storeTextures = [];

    internal OpenedAircraft(BmsInstall install, Theater theater, BmsModel scene, ModelParts parts, IReadOnlyDictionary<int, double[]> slots) =>
        (_install, _theater, _scene, Parts, Slots) = (install, theater, scene, parts, slots);

    /// <summary>What of the model moves.</summary>
    public ModelParts Parts { get; }

    /// <summary>The places where weapons hang.</summary>
    public IReadOnlyDictionary<int, double[]> Slots { get; }

    /// <summary>The aircraft without its weapons.</summary>
    public DrawnGroup Body { get; } = new();

    /// <summary>How far it reaches from its own origin, in feet.</summary>
    public double Radius { get; private set; }

    /// <summary>How many meshes the last pose had to change.</summary>
    public int Changed { get; private set; }

    internal IEnumerable<string> Textures => _shown.Values.SelectMany(s => Materials.FilesOf(s.Mesh)).Concat(_storeTextures);

    /// <summary>Shows it in another pose. Only the meshes that differ are drawn anew.</summary>
    public async Task PoseAsync(ModelLook look, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(look);
        Dictionary<Name, ModelMesh> before = _shown.ToDictionary(s => s.Key, s => s.Value.Mesh);
        (List<(Name Name, Piece Piece)> changed, HashSet<Name> there, float reach) = await Task.Run(() =>
        {
            IReadOnlyList<ModelMesh> posed = _scene.Pose(look.Dofs.GetValueOrDefault, (number, branch, normal) => look.Switches.TryGetValue((number, branch), out bool on) ? on : normal);
            List<(Name Name, ModelMesh Mesh)> meshes = Named(posed);
            cancel.ThrowIfCancellationRequested();
            List<(Name, Piece)> made = meshes.Where(m => !before.TryGetValue(m.Name, out ModelMesh? old) || !LooksLike(old, m.Mesh))
                .Select(m => Task.Run(() => (m.Name, ToPiece(m.Mesh)), cancel)).ToList().Select(t => t.GetAwaiter().GetResult()).ToList();
            return (made, meshes.Select(m => m.Name).ToHashSet(), meshes.SelectMany(m => Reach(m.Mesh)).DefaultIfEmpty(1).Max());
        }, cancel).ConfigureAwait(true);
        cancel.ThrowIfCancellationRequested();

        if (Radius == 0) Radius = Math.Sqrt(reach);
        foreach (Name gone in _shown.Keys.Where(n => !there.Contains(n)).ToList())
        {
            foreach (MeshGeometryModel3D m in _shown[gone].Models) (Body.Main.Children.Contains(m) ? Body.Main : Body.Small).Children.Remove(m);
            _shown.Remove(gone);
        }
        foreach ((Name name, Piece piece) in changed)
        {
            if (_shown.TryGetValue(name, out Shown? old)) foreach (MeshGeometryModel3D m in old.Models) m.Geometry = piece.Geometry;
            _shown[name] = new Shown(piece.Mesh, old?.Models ?? Draw(Body, piece, Transform3D.Identity));
        }
        Changed = changed.Count;
    }

    /// <summary>Draws weapons with their pylons and racks. What has no readable model is a box.</summary>
    public async Task<DrawnGroup> LoadAsync(IReadOnlyList<PlacedModel> stores, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(stores);
        List<int> unread = stores.Select(s => s.ModelNumber).OfType<int>().Distinct().Where(n => !_stores.ContainsKey(n)).ToList();
        if (unread.Count > 0) await Task.Run(() => Parallel.ForEach(unread, new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = 4 }, n => _stores[n] = Read(n)), cancel).ConfigureAwait(true);
        cancel.ThrowIfCancellationRequested();

        var group = new DrawnGroup();
        var textures = new List<string>();
        foreach (PlacedModel store in stores)
        {
            Transform3D at = ToTransform(store.Matrix);
            if (store.ModelNumber is not int number || _stores[number] is not { } pieces)
            {
                group.Add(() => new LineGeometryModel3D { Geometry = Box.Value, Color = Colors.White, Thickness = 1, Transform = at }, last: true);
                continue;
            }
            foreach (Piece p in pieces)
            {
                Draw(group, p, at);
                textures.AddRange(Materials.FilesOf(p.Mesh));
            }
        }
        _storeTextures = textures;
        return group;
    }

    /// <summary>Whether a weapon's model can be drawn. False only once it was tried.</summary>
    public bool HasModel(int number) => !_stores.TryGetValue(number, out var pieces) || pieces is not null;

    private List<Piece>? Read(int number)
    {
        try
        {
            if (ModelSlots.Open(_install, _theater, number, 0) is not BmsModel scene) return null;
            return scene.Pose().Where(m => m.Indices.Length >= 3).Select(ToPiece).ToList() is { Count: > 0 } pieces ? pieces : null;
        }
        // Whatever is wrong with a weapon, the aircraft must still be shown.
        catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException)) { return null; }
    }

    internal static List<(Name Name, ModelMesh Mesh)> Named(IEnumerable<ModelMesh> meshes) =>
        // Materials of one model can share a name, so repeats are numbered.
        meshes.Where(m => m.Indices.Length >= 3).GroupBy(m => new Name(m.Material, m.Texture, m.Glass, m.Light, 0))
            .SelectMany(g => g.Select((m, i) => (g.Key with { Repeat = i }, m))).ToList();

    private static Piece ToPiece(ModelMesh mesh) => new(mesh, SceneGeometry.Build(mesh));

    private static bool LooksLike(ModelMesh a, ModelMesh b) =>
        a.Positions.AsSpan().SequenceEqual(b.Positions) && a.Indices.AsSpan().SequenceEqual(b.Indices);

    private static IEnumerable<float> Reach(ModelMesh m)
    {
        float far = 0;
        for (int i = 0; i + 2 < m.Positions.Length; i += 3)
            far = Math.Max(far, m.Positions[i] * m.Positions[i] + m.Positions[i + 1] * m.Positions[i + 1] + m.Positions[i + 2] * m.Positions[i + 2]);
        yield return far;
    }

    /// <summary>A place in the model's axes for the renderer, whose z points the other way.</summary>
    private static MatrixTransform3D ToTransform(double[] m) => new(new Matrix3D(
        m[0], m[4], -m[8], 0,
        m[1], m[5], -m[9], 0,
        -m[2], -m[6], m[10], 0,
        m[3], m[7], -m[11], 1));

    private static List<MeshGeometryModel3D> Draw(DrawnGroup group, Piece p, Transform3D at)
    {
        Material material = Materials.Make(p.Mesh);
        // Glass blends with what is already drawn, so it comes after everything solid.
        bool clear = p.Mesh.Glass || (p.Mesh.Maps?.Alpha ?? false);
        var made = new List<MeshGeometryModel3D>();
        group.Add(() =>
        {
            var model = new MeshGeometryModel3D
            {
                Geometry = p.Geometry, Material = material, CullMode = SharpDX.Direct3D11.CullMode.None, IsThrowingShadow = false,
                IsHitTestVisible = false, IsTransparent = clear, Transform = at,
            };
            made.Add(model);
            return model;
        }, last: clear);
        return made;
    }
}
