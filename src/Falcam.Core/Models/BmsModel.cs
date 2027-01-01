namespace Falcam.Core.Models;

/// <summary>All triangles of one surface, in the model's axes: x to the right, y up, z forward.</summary>
public sealed class ModelMesh
{
    /// <summary>The material's name in version 2, or a number that stands for it.</summary>
    public string Material { get; init; } = "";

    /// <summary>The texture of a version 1 model.</summary>
    public string? Texture { get; init; }

    /// <summary>The pictures of a version 2 material.</summary>
    public SurfaceMaps? Maps { get; init; }

    public bool Glass { get; init; }
    public bool Light { get; init; }

    public float[] Positions { get; init; } = [];
    public float[] Normals { get; init; } = [];
    public float[] Uvs { get; init; } = [];
    public int[] Indices { get; init; } = [];
}

/// <summary>A BMS 3D model with its surfaces, which can be shown with its parts in any position.</summary>
public sealed class BmsModel
{
    /// <summary>The number painted on an aircraft. The game always shows one of them, whatever the model says.</summary>
    private static readonly (int, int) PaintedNumber = (61, 0);

    private sealed record Look(string Material, string? Texture, SurfaceMaps? Maps, bool Glass, bool Light);

    private readonly IReadOnlyList<ModelNode> _nodes;
    private readonly IReadOnlyDictionary<Triangles, Look> _looks;

    private BmsModel(IReadOnlyList<ModelNode> nodes, IReadOnlyDictionary<Triangles, Look> looks)
    {
        (_nodes, _looks) = (nodes, looks);
        Parts = nodes.OfType<PartStart>().Select(p => p.Part).ToHashSet();
        Switches = nodes.OfType<SwitchStart>().Select(s => (s.Switch, s.Branch)).ToHashSet();
    }

    /// <summary>The numbers of the parts that move.</summary>
    public IReadOnlySet<int> Parts { get; }

    /// <summary>What can be shown or hidden.</summary>
    public IReadOnlySet<(int Number, int Branch)> Switches { get; }

    /// <summary>Reads the most detailed form of a model.</summary>
    /// <param name="parent">What its <c>Parent.dat</c> says.</param>
    /// <param name="livery">Which of its liveries, from 0.</param>
    /// <param name="textureFolders">Where numbered textures are, the nearest first.</param>
    /// <exception cref="InvalidDataException">It is damaged, or names no file.</exception>
    public static BmsModel Load(ModelParent parent, int livery, IReadOnlyList<string> textureFolders)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(textureFolders);
        string path = Path.Combine(parent.Folder, parent.Lods.Count > 0 ? parent.Lods[0] : throw new InvalidDataException("The 3D model names no file."));
        ModelFile file = ModelFile.Parse(File.ReadAllBytes(path));

        IReadOnlyList<string> names = ModelFolder.NamesFor(path, file.Materials, parent.TextureSets, livery);
        IReadOnlyDictionary<string, Surface> surfaces = file.Version == 2 ? ModelFolder.Surfaces(parent.Folder, textureFolders) : new Dictionary<string, Surface>();
        // The textures of all liveries stand behind each other.
        int each = file.Textures.Count / parent.TextureSets, first = Math.Clamp(livery, 0, parent.TextureSets - 1) * each;
        var numbered = new Dictionary<int, string?>();

        Look LookOf(Triangles t)
        {
            if (file.Version == 2)
            {
                string name = t.Material < names.Count ? names[t.Material] : "";
                return surfaces.TryGetValue(name, out Surface? s) ? new Look(name, null, s.Maps, s.IsGlass, s.IsLight) : new Look(name, null, null, false, false);
            }
            int at = first + t.Material;
            if (at >= file.Textures.Count) return new Look("", null, null, false, false);
            int number = file.Textures[at];
            if (!numbered.TryGetValue(number, out string? texture)) numbered[number] = texture = ModelFolder.Numbered(number, textureFolders);
            return new Look($"{number}", texture, null, false, false);
        }

        return new BmsModel(file.Nodes, file.Nodes.OfType<Triangles>().ToDictionary(t => t, LookOf, ReferenceEqualityComparer.Instance as IEqualityComparer<Triangles>));
    }

    /// <summary>The places where other models are attached, by number. Of a number that repeats, the first counts.</summary>
    public IReadOnlyDictionary<int, double[]> Slots()
    {
        var slots = new Dictionary<int, double[]>();
        Walk(_ => 0, (_, _, normal) => normal, (_, _) => { }, (s, at) => slots.TryAdd(s.Slot, Matrix34.Multiply(at, Place(s.Turn, s.Shift))));
        return slots;
    }

    /// <summary>The model with its parts moved. Triangles of one surface become one mesh.</summary>
    /// <param name="part">How far a part is moved: an angle in radians, or what else BMS gives it. 0 is at rest.</param>
    /// <param name="shown">Whether a switch shows its branch. Gets what the model itself says.</param>
    public IReadOnlyList<ModelMesh> Pose(Func<int, double>? part = null, Func<int, int, bool, bool>? shown = null)
    {
        var bySurface = new Dictionary<Look, List<(Triangles What, double[] At)>>();
        var order = new List<Look>();
        Walk(part ?? (_ => 0), shown ?? ((_, _, normal) => normal), (t, at) =>
        {
            Look look = _looks[t];
            if (!bySurface.TryGetValue(look, out var list)) { bySurface[look] = list = []; order.Add(look); }
            list.Add((t, at));
        }, (_, _) => { });
        return order.Select(l => Join(l, bySurface[l])).ToList();
    }

    /// <summary>Goes through everything that is shown, with the place where it stands.</summary>
    private void Walk(Func<int, double> part, Func<int, int, bool, bool> shown, Action<Triangles, double[]> triangles, Action<SlotStart, double[]> slot)
    {
        double[] at = Matrix34.None;
        var outer = new Stack<double[]>();
        int? hidden = null;    // the switch that hides everything up to its end
        foreach (ModelNode node in _nodes)
        {
            if (hidden is int start)
            {
                if (node is GroupEnd { Kind: GroupKind.Switch } && node.Number == start) hidden = null;
                continue;
            }
            switch (node)
            {
                case Triangles t: triangles(t, at); break;
                case PartStart p:
                    outer.Push(at);
                    at = Matrix34.Multiply(at, Moved(p, part(p.Part)));
                    break;
                case GroupEnd { Kind: GroupKind.Part }:
                    if (!outer.TryPop(out double[]? back)) throw new InvalidDataException("The 3D model is damaged: a part ends that did not begin.");
                    at = back;
                    break;
                case SwitchStart s when !shown(s.Switch, s.Branch, s.IsOn || (s.Switch, s.Branch) == PaintedNumber): hidden = s.Number; break;
                case SlotStart s: slot(s, at); break;
            }
        }
    }

    /// <summary>Where a part stands, in what it belongs to, as the game moves it.</summary>
    private static double[] Moved(PartStart p, double value)
    {
        if (p.IsReversed) value = -value;
        if (p.IsLimited) value = Math.Min(Math.Max(value, p.Least), p.Most);
        if (p.IsShare && p.Most != p.Least)
        {
            value = (value - p.Least) / (p.Most - p.Least);
            if (p.Motion == PartMotion.Turn) value *= Math.PI / 180;
        }
        value *= p.Factor;

        switch (p.Motion)
        {
            case PartMotion.Turn:
                (double sin, double cos) = Math.SinCos(value);
                // About the part's own z axis, from y towards x.
                return Matrix34.Multiply(Place(p.Turn, p.Shift), [cos, sin, 0, 0, -sin, cos, 0, 0, 0, 0, 1, 0]);
            case PartMotion.Slide:
                return [1, 0, 0, p.Shift[0] * value, 0, 1, 0, p.Shift[1] * value, 0, 0, 1, p.Shift[2] * value];
            default:
                double x = 1 - (1 - p.Scale[0]) * value, z = 1 - (1 - p.Scale[2]) * value;
                // The first version of it grows downwards the other way.
                double y = 1 - (p.Version == 1 ? p.Scale[1] + 1 : 1 - p.Scale[1]) * value;
                return [x, 0, 0, p.Shift[0], 0, y, 0, p.Shift[1], 0, 0, z, p.Shift[2]];
        }
    }

    /// <summary>A turn and a shift from the file, which has the turn by columns.</summary>
    private static double[] Place(float[] turn, float[] shift) =>
        [turn[0], turn[3], turn[6], shift[0], turn[1], turn[4], turn[7], shift[1], turn[2], turn[5], turn[8], shift[2]];

    private static ModelMesh Join(Look look, List<(Triangles What, double[] At)> pieces)
    {
        int vertices = pieces.Sum(p => p.What.Positions.Length / 3);
        (float[] positions, float[] normals, float[] uvs) = (new float[vertices * 3], new float[vertices * 3], new float[vertices * 2]);
        var indices = new int[pieces.Sum(p => p.What.Indices.Length)];
        int v = 0, n = 0;
        foreach ((Triangles t, double[] m) in pieces)
        {
            foreach (int i in t.Indices) indices[n++] = v + i;
            t.Uvs.CopyTo(uvs, v * 2);
            for (int i = 0; i < t.Positions.Length; i += 3)
            {
                (double x, double y, double z) = (t.Positions[i], t.Positions[i + 1], t.Positions[i + 2]);
                int to = v * 3 + i;
                positions[to] = (float)(m[0] * x + m[1] * y + m[2] * z + m[3]);
                positions[to + 1] = (float)(m[4] * x + m[5] * y + m[6] * z + m[7]);
                positions[to + 2] = (float)(m[8] * x + m[9] * y + m[10] * z + m[11]);
                (x, y, z) = (t.Normals[i], t.Normals[i + 1], t.Normals[i + 2]);
                normals[to] = (float)(m[0] * x + m[1] * y + m[2] * z);
                normals[to + 1] = (float)(m[4] * x + m[5] * y + m[6] * z);
                normals[to + 2] = (float)(m[8] * x + m[9] * y + m[10] * z);
            }
            v += t.Positions.Length / 3;
        }
        return new ModelMesh { Material = look.Material, Texture = look.Texture, Maps = look.Maps, Glass = look.Glass, Light = look.Light, Positions = positions, Normals = normals, Uvs = uvs, Indices = indices };
    }
}
