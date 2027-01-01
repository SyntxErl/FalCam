using System.Buffers.Binary;
using System.Text;

namespace Falcam.Core.Models;

/// <summary>One thing in a 3D model's list: triangles, or the start or end of a group.</summary>
internal abstract record ModelNode(int Number);

/// <summary>Triangles of one material, or in version 1 of one texture.</summary>
internal sealed record Triangles(int Number, int Material, float[] Positions, float[] Normals, float[] Uvs, int[] Indices) : ModelNode(Number);

internal enum PartMotion { Turn, Slide, Scale }

/// <summary>The start of a part that moves.</summary>
internal sealed record PartStart(int Number, int Version, int Part, PartMotion Motion, float Least, float Most, float Factor, int Flags,
    float[] Scale, float[] Shift, float[] Turn) : ModelNode(Number)
{
    internal bool IsLimited => (Flags & 1) != 0;
    internal bool IsReversed => (Flags & 2) != 0;

    /// <summary>Whether the part moves from 0 to 1 between its limits.</summary>
    internal bool IsShare => (Flags & 4) != 0;
}

/// <summary>The start of something that is shown or not.</summary>
internal sealed record SwitchStart(int Number, int Switch, int Branch, bool IsOn) : ModelNode(Number);

/// <summary>A place where another model is attached, and the start of what belongs to it.</summary>
internal sealed record SlotStart(int Number, int Slot, float[] Turn, float[] Shift) : ModelNode(Number);

/// <summary>The end of a group. It carries the number of its start.</summary>
internal sealed record GroupEnd(int Number, GroupKind Kind) : ModelNode(Number);

internal enum GroupKind { Part, Switch, Slot }

/// <summary>
/// A BMS 3D model file (<c>.bml</c>), version 1 or 2. Version 2 is as the BMS Blender plugin writes it;
/// what version 1 has instead was learnt from the editor that comes with BMS.
/// </summary>
internal sealed class ModelFile
{
    private const int HeaderSize = 28, MostBytes = 1 << 30, TriangleList = 4, Version2 = -1;

    private ModelFile(int version, IReadOnlyList<string> materials, IReadOnlyList<int> textures, IReadOnlyList<ModelNode> nodes) =>
        (Version, Materials, Textures, Nodes) = (version, materials, textures, nodes);

    internal int Version { get; }

    /// <summary>The names of the materials, in version 2.</summary>
    internal IReadOnlyList<string> Materials { get; }

    /// <summary>The numbers of the textures, in version 1.</summary>
    internal IReadOnlyList<int> Textures { get; }

    internal IReadOnlyList<ModelNode> Nodes { get; }

    /// <exception cref="InvalidDataException">It is damaged or not a model.</exception>
    internal static ModelFile Parse(byte[] file)
    {
        if (file.Length < HeaderSize || !file.AsSpan(0, 4).SequenceEqual("BML\0"u8)) throw new InvalidDataException("This is not a BMS 3D model.");
        int version = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4)), packing = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(8));
        ulong size = BinaryPrimitives.ReadUInt64LittleEndian(file.AsSpan(12)), packed = BinaryPrimitives.ReadUInt64LittleEndian(file.AsSpan(20));
        if (version is not (1 or 2)) throw new InvalidDataException($"3D models of version {version} are not known.");
        if (size > MostBytes || packed > (ulong)(file.Length - HeaderSize)) throw new InvalidDataException("The 3D model is damaged: its size is wrong.");

        byte[] data = packing switch
        {
            0 => file[HeaderSize..(HeaderSize + (int)Math.Min(size, packed))],
            1 => Lz4.Unpack(file.AsSpan(HeaderSize, (int)packed), (int)size),
            2 => Lzma.Unpack(file.AsSpan(HeaderSize, (int)packed), (int)size),
            _ => throw new InvalidDataException($"The 3D model is packed in an unknown way ({packing})."),
        };
        return Read(version, data);
    }

    private static ModelFile Read(int version, byte[] data)
    {
        var from = new Bytes(data);
        from.Int();    // a script of the game's
        int count = from.Count(4);
        var materials = new List<string>();
        var textures = new List<int>();
        for (int i = 0; i < count; i++)
        {
            if (version == 1) textures.Add(from.Int());
            else materials.Add(from.Text(from.Count(1)));
        }

        bool wide = from.Int() == 2;
        from.Skip(8);    // how many indices and vertices there are in all
        var plans = new List<Func<Bytes, Bytes, ModelNode>>();
        int nodes = from.Count(12);
        for (int i = 0; i < nodes; i++) if (Node(ref from) is { } plan) plans.Add(plan);

        // The nodes say what they want of the two blocks that follow them.
        Bytes indices = from.Block(from.Count(1)), vertices = from.Block(from.Count(1));
        indices.Wide = wide;
        return new ModelFile(version, materials, textures, plans.Select(p => p(indices, vertices)).ToList());
    }

    private static Func<Bytes, Bytes, ModelNode>? Node(ref Bytes from)
    {
        int type = from.Int(), number = from.Int(), version = from.Int();
        switch (type)
        {
            case 1: return Triangles(ref from, number, version);
            case 2:
                int part = from.Int(), motion = from.Int();
                if (motion is < 0 or > 2) throw new InvalidDataException($"The 3D model moves a part in an unknown way ({motion}).");
                var start = new PartStart(number, version, part, (PartMotion)motion, from.Float(), from.Float(), from.Float(), from.Int(), from.Floats(3), from.Floats(3), from.Floats(9));
                return (_, _) => start;
            case 4:
                var choice = new SwitchStart(number, from.Int(), from.Int(), from.Byte() != 0);
                return (_, _) => choice;
            case 6:
                var slot = new SlotStart(number, from.Int(), from.Floats(9), from.Floats(3));
                return (_, _) => slot;
            case 3 or 5 or 7:
                var end = new GroupEnd(number, (GroupKind)((type - 3) / 2));
                return (_, _) => end;
            // How one moving part follows from others, which only the game knows.
            case 8: from.Skip(36); return null;
            default: throw new InvalidDataException($"The 3D model holds something unknown ({type}).");
        }
    }

    private static Func<Bytes, Bytes, ModelNode>? Triangles(ref Bytes from, int number, int version)
    {
        int topology = from.Int();
        from.Float();    // how far it is pulled towards the eye
        int indexCount = from.Int(), firstIndex = from.Int(), firstVertex = from.Int(), offset = from.Int(), vertexCount = from.Int(), size = from.Int();
        from.Skip(14);   // for sorting what is transparent
        int material, layout;
        if (version == 1)
        {
            layout = from.Int();
            from.Skip(8);    // how it is blended
            material = from.Int();
            from.Skip(4);    // a second texture
            // Without a texture it is a placeholder, or a flame or glow that the game draws in its own way.
            if (material < 0) return null;
        }
        else (material, layout) = (from.Short(), Version2);

        // Points and lines are lights and wires, and the corners of a glow all stand in one place.
        if (topology != TriangleList || vertexCount == 0 || (layout, size) is (13, _) or (Version2, 44)) return null;
        int uv = UvOf(layout, size);
        return (indices, vertices) =>
        {
            Bytes mine = vertices.At(offset);
            mine.Need(vertexCount, size);
            (float[] positions, float[] normals, float[] uvs) = (new float[vertexCount * 3], new float[vertexCount * 3], new float[vertexCount * 2]);
            for (int i = 0; i < vertexCount; i++)
            {
                int at = i * size;
                for (int k = 0; k < 3; k++) (positions[i * 3 + k], normals[i * 3 + k]) = (mine.FloatAt(at + k * 4), mine.FloatAt(at + 12 + k * 4));
                if (uv >= 0) (uvs[i * 2], uvs[i * 2 + 1]) = (mine.FloatAt(at + uv), mine.FloatAt(at + uv + 4));
            }
            // Without indices the vertices are taken as they come. Both count from this node's own first vertex.
            int[] list = indexCount == 0 ? Enumerable.Range(0, vertexCount).ToArray() : indices.Indices(firstIndex, indexCount);
            for (int i = 0; i < list.Length; i++)
                if ((list[i] += firstVertex) < 0 || list[i] >= vertexCount) throw new InvalidDataException("The 3D model is damaged: a triangle has no corner.");
            return new Triangles(number, material, positions, normals, uvs, list[..(list.Length / 3 * 3)]);
        };
    }

    /// <summary>Where in a vertex its texture position stands, or -1. Position and normal always come first.</summary>
    private static int UvOf(int layout, int size) => (layout, size) switch
    {
        (0, 32) => 24,
        (1, 36) => 28,
        (2 or 6, 40) => 32,
        (Version2, 48) => 36,
        (_, >= 24) => -1,
        _ => throw new InvalidDataException($"The 3D model has vertices of an unknown kind ({layout}, {size} bytes)."),
    };

    /// <summary>Reads on through bytes, and refuses to leave them.</summary>
    private struct Bytes(byte[] data)
    {
        private int _at, _start;
        private int _end = data.Length;

        internal bool Wide { get; set; }

        internal void Skip(int count) => Take(count);
        internal byte Byte() => data[Take(1)];
        internal int Short() => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(Take(2)));
        internal int Int() => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(Take(4)));
        internal float Float() => BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(Take(4)));
        internal string Text(int length) => Encoding.Latin1.GetString(data, Take(length), length);

        internal float[] Floats(int count)
        {
            var all = new float[count];
            for (int i = 0; i < count; i++) all[i] = Float();
            return all;
        }

        /// <summary>A number of things of at least this many bytes each, which must fit in what is left.</summary>
        internal int Count(int bytesEach)
        {
            int count = Int();
            return count >= 0 && count <= (_end - _at) / bytesEach ? count : throw Short_();
        }

        internal Bytes Block(int length)
        {
            int at = Take(length);
            return this with { _start = at, _at = at, _end = at + length };
        }

        internal readonly Bytes At(int offset) => offset >= 0 && offset <= _end - _start ? this with { _start = _start + offset, _at = _start + offset } : throw Short_();

        internal readonly void Need(int count, int bytesEach)
        {
            if (count < 0 || bytesEach <= 0 || (long)count * bytesEach > _end - _start) throw Short_();
        }

        internal readonly float FloatAt(int offset) => BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(_start + offset));
        internal readonly int IntAt(int offset) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(_start + offset));

        internal readonly int[] Indices(int first, int count)
        {
            int each = Wide ? 4 : 2;
            if (first < 0) throw Short_();
            Need(count, each);
            Need(checked(first + count), each);
            var all = new int[count];
            for (int i = 0; i < count; i++)
                all[i] = Wide ? IntAt((first + i) * 4) : BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(_start + (first + i) * 2));
            return all;
        }

        private int Take(int count)
        {
            if (count < 0 || count > _end - _at) throw Short_();
            (int at, _at) = (_at, _at + count);
            return at;
        }

        private static InvalidDataException Short_() => new("The 3D model is damaged: it ends too early.");
    }
}
