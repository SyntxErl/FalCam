using Falcam.Core.Data;
using Falcam.Core.Install;
using Falcam.Core.Models;
using Xunit;

namespace Falcam.Core.Tests.Models;

/// <summary>Models made byte by byte, and every model of an installed BMS.</summary>
public class BmsModelTests
{
    /// <summary>Writes a model file: nodes, and one triangle per surface whose corners are at x, x+1 and x+2.</summary>
    private sealed class Maker(int version, params string[] materials)
    {
        private readonly List<byte[]> _nodes = [];
        private readonly MemoryStream _vertices = new(), _indices = new();
        private int _count;

        private static byte[] Bytes(params object[] values)
        {
            using var s = new MemoryStream();
            using var w = new BinaryWriter(s);
            foreach (object v in values) { if (v is int i) w.Write(i); else if (v is float f) w.Write(f); else if (v is byte b) w.Write(b); else if (v is ushort u) w.Write(u); else foreach (float x in (float[])v) w.Write(x); }
            return s.ToArray();
        }

        private Maker Add(int type, int number, int nodeVersion, params object[] more) { _nodes.Add([.. Bytes(type, number, nodeVersion), .. Bytes(more)]); return this; }

        internal Maker Triangle(float x, int material = 0, int topology = 4, int size = 0)
        {
            size = size > 0 ? size : version == 1 ? 36 : 48;
            int offset = (int)_vertices.Length;
            for (int i = 0; i < 3; i++)
            {
                byte[] v = new byte[size];
                Bytes(x + i, 0f, 0f, 0f, 1f, 0f).CopyTo(v, 0);
                if (size is 36 or 48) Bytes(0.25f, 0.5f).CopyTo(v, size == 36 ? 28 : 36);
                _vertices.Write(v);
            }
            object[] common = [topology, 0f, version == 1 ? 0 : 3, version == 1 ? 0 : _count, 0, offset, 3, size, new float[3], (byte)1, (byte)0];
            if (version == 2) { _indices.Write(Bytes((ushort)0, (ushort)2, (ushort)1)); _count += 3; }
            return version == 1 ? Add(1, _nodes.Count, 1, [.. common, size == 48 ? 13 : 1, 11, 6, material, -1]) : Add(1, _nodes.Count, 2, [.. common, (ushort)material]);
        }

        internal Maker Part(int number, int part, int motion, float least = 0, float most = 0, float factor = 1, int flags = 0, float[]? scale = null, float[]? shift = null, float[]? turn = null, int nodeVersion = 1) =>
            Add(2, number, nodeVersion, part, motion, least, most, factor, flags, scale ?? new float[3], shift ?? new float[3], turn ?? [1, 0, 0, 0, 1, 0, 0, 0, 1]);

        internal Maker End(int kind, int number) => Add(kind, number, 1);
        internal Maker Switch(int number, int id, int branch, bool on) => Add(4, number, 1, id, branch, (byte)(on ? 1 : 0));
        internal Maker Slot(int number, int slot, float[] turn, float[] shift) => Add(6, number, 1, slot, turn, shift);
        internal Maker Control() => Add(8, _nodes.Count, 1, 2, new float[8]);

        internal byte[] File(int? cut = null)
        {
            using var s = new MemoryStream();
            s.Write(Bytes(0, materials.Length));
            foreach (string m in materials) { if (version == 1) s.Write(Bytes(int.Parse(m))); else { s.Write(Bytes(m.Length)); s.Write(System.Text.Encoding.ASCII.GetBytes(m)); } }
            s.Write(Bytes(1, _count, 0, _nodes.Count));
            foreach (byte[] n in _nodes) s.Write(n);
            s.Write(Bytes((int)_indices.Length)); s.Write(_indices.ToArray());
            s.Write(Bytes((int)_vertices.Length)); s.Write(_vertices.ToArray());
            byte[] data = s.ToArray();
            data = data[..(cut ?? data.Length)];
            return [.. "BML\0"u8, .. Bytes(version, 0), .. BitConverter.GetBytes((long)data.Length), .. BitConverter.GetBytes((long)data.Length), .. data];
        }
    }

    private static void With(byte[] file, Action<string, Func<int, BmsModel>> body, int sets = 1)
    {
        string folder = Directory.CreateTempSubdirectory("FalcamTests").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "Model_0.bml"), file);
            File.WriteAllText(Path.Combine(folder, "Parent.dat"), $"// a note\r\nTextureSets = {sets}\r\nAddLOD = Model_0.bml 200.5\r\nAddLOD = Model_1.bml 150\r\n");
            body(folder, livery => BmsModel.Load(ModelParent.Read(folder)!, livery, [folder]));
        }
        finally { Directory.Delete(folder, true); }
    }

    private static float[] Xs(IReadOnlyList<ModelMesh> meshes) => meshes.SelectMany(m => m.Positions.Where((_, i) => i % 3 == 0)).ToArray();
    private static double[] First(IReadOnlyList<ModelMesh> meshes) => meshes[0].Positions.Take(3).Select(v => Math.Round(v, 4)).ToArray();

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void BothVersionsGiveTheirTriangles(int version) => With(new Maker(version, "7", "8").Triangle(1).Control().Triangle(10, 1).Triangle(20).File(), (_, load) =>
    {
        IReadOnlyList<ModelMesh> all = load(0).Pose();
        // What shares a surface is one mesh.
        Assert.Equal(["7", "8"], all.Select(m => m.Material));
        Assert.Equal([1, 2, 3, 20, 21, 22, 10, 11, 12], Xs(all));
        Assert.Equal(version == 1 ? [0, 1, 2, 3, 4, 5] : [0, 2, 1, 3, 5, 4], all[0].Indices);
        Assert.Equal((0.25f, 0.5f, 1f), (all[0].Uvs[0], all[0].Uvs[1], all[0].Normals[1]));
    });

    [Fact]
    public void WhatCannotBeDrawnIsLeftOut()
    {
        // A placeholder without a texture, lines, and a glow.
        With(new Maker(1, "7").Triangle(1, -1).Triangle(2, 0, topology: 2).Triangle(3, 0, size: 48).Triangle(4).File(), (_, load) => Assert.Equal([4, 5, 6], Xs(load(0).Pose())));
        With(new Maker(2, "a").Triangle(1, 0, size: 44).Triangle(4).File(), (_, load) => Assert.Equal([4, 5, 6], Xs(load(0).Pose())));
    }

    /// <summary>As <c>bp::RTModel::draw</c> moves it in the game.</summary>
    [Theory]
    [InlineData(0, 0f, 0f, 1f, 0, Math.PI / 2, 10, -1)]              // a turn goes from y towards x
    [InlineData(0, 0f, 0f, 1f, 2, Math.PI / 2, 10, 1)]               // the other way
    [InlineData(0, 0f, 0.5f, 2f, 1, 99.0, 10.5403, -0.8415)]         // no further than its limit, and that times its factor
    [InlineData(0, 1f, 3f, 90f, 4, 3.0, 10, -1)]                     // a share of its way, in degrees
    [InlineData(1, 0f, 0f, 2f, 0, 0.5, 11, 0)]                       // a slide goes along its shift
    public void PartsMoveAsInTheGame(int motion, float least, float most, float factor, int flags, double value, double x, double y) =>
        With(new Maker(2, "a").Part(5, 30, motion, least, most, factor, flags, shift: [10, 0, 0]).Triangle(1).End(3, 5).File(), (_, load) =>
        {
            double[] at = First(load(0).Pose(p => p == 30 ? value : 0));
            Assert.Equal((x, y, 0), (at[0], at[1], at[2]));
        });

    /// <summary>y is 1 - (1 - 3) in version 2. Version 1 of the part has it the other way: 1 - (3 + 1).</summary>
    [Theory]
    [InlineData(1, -3)]
    [InlineData(2, 3)]
    public void AScaledPartGrows(int nodeVersion, double y) =>
        With(new Maker(2, "a").Part(1, 31, 2, scale: [2, 3, 1], shift: [10, 0, 0], nodeVersion: nodeVersion).Part(2, 30, 0, shift: [0, 1, 0]).Triangle(1).End(3, 2).End(3, 1).File(), (_, load) =>
        {
            BmsModel model = load(0);
            Assert.Equal([11, 1, 0], First(model.Pose()));
            Assert.Equal([12, y, 0], First(model.Pose(p => p == 31 ? 1 : 0)));
            Assert.Equal([30, 31], model.Parts.Order());
        });

    [Fact]
    public void PartsInPartsMoveTogetherAndTheOneBehindDoesNot() =>
        With(new Maker(2, "a", "b").Part(1, 30, 1, shift: [5, 0, 0]).Part(2, 31, 0, shift: [0, 2, 0]).Triangle(1).End(3, 2).End(3, 1).Triangle(1, 1).File(), (_, load) =>
        {
            IReadOnlyList<ModelMesh> all = load(0).Pose(p => p == 30 ? 1 : 0);
            Assert.Equal(([6, 2, 0], [1, 0, 0]), (First(all), First([all[1]])), new Pair());
        });

    private sealed class Pair : IEqualityComparer<(double[], double[])>
    {
        public bool Equals((double[], double[]) a, (double[], double[]) b) => a.Item1.SequenceEqual(b.Item1) && a.Item2.SequenceEqual(b.Item2);
        public int GetHashCode((double[], double[]) x) => 0;
    }

    [Fact]
    public void SwitchesHideEverythingInThemUpToTheirOwnEnd() =>
        With(new Maker(2, "a").Switch(1, 60, 0, false).Switch(2, 5, 1, true).Triangle(1).End(5, 2).Triangle(10).End(5, 1).Switch(3, 61, 0, false).Triangle(20).End(5, 3).Triangle(30).File(), (_, load) =>
        {
            BmsModel model = load(0);
            // The painted number is there although the model switches it off.
            Assert.Equal([20, 21, 22, 30, 31, 32], Xs(model.Pose()));
            Assert.Equal([1, 2, 3, 10, 11, 12, 20, 21, 22, 30, 31, 32], Xs(model.Pose(shown: (_, _, _) => true)));
            Assert.Equal([10, 11, 12, 20, 21, 22, 30, 31, 32], Xs(model.Pose(shown: (number, _, normal) => number == 60 || (number != 5 && normal))));
            Assert.Equal([(5, 1), (60, 0), (61, 0)], model.Switches.Order());
        });

    [Fact]
    public void SlotsStandWhereTheirPartStandsAndTheFirstCounts() =>
        // Turned a quarter: the file has the turn by columns.
        With(new Maker(2, "a").Part(1, 30, 1, shift: [5, 0, 0]).Slot(2, 3, [0, 1, 0, -1, 0, 0, 0, 0, 1], [1, 2, 3]).End(7, 2).End(3, 1).Slot(4, 3, new float[9], new float[3]).End(7, 4).File(), (_, load) =>
            Assert.Equal([0, -1, 0, 1, 1, 0, 0, 2, 0, 0, 1, 3], load(0).Slots()[3]));

    [Fact]
    public void ALiveryBringsItsOwnMaterials() => With(new Maker(2, "grey", "glass").Triangle(1).Triangle(9, 1).File(), (folder, load) =>
    {
        File.WriteAllText(Path.Combine(folder, "Model_0.mti"), "grey\nglass\nblue\nglass\n");
        foreach (string t in new[] { "grey.dds", "blue.dds", "blue_n.dds" }) File.WriteAllText(Path.Combine(folder, t), "");
        File.WriteAllText(Path.Combine(folder, "Materials.mtl"), """
            { "Materials": [
              { "Name": "grey", "Template": { "File": "PBR", "Material": "PBR" }, "Textures": [ { "File": "grey.dds", "Slot": 0 }, { "File": "gone.dds", "Slot": 1 } ] },
              { "Name": "blue", "Template": { "File": "PBR", "Material": "PBR-DefaultAlpha" }, "Textures": [ { "File": "blue.dds", "Slot": 0 }, { "File": "blue_n.dds", "Slot": 2 } ],
                "ShaderParams": [ { "Constants": { "emissionIntensity": 2.5 } } ] },
              { "Name": "glass", "Template": { "File": "PBR", "Material": "PBR-Glass" } } ] }
            """);
        IReadOnlyList<ModelMesh> first = load(0).Pose(), second = load(1).Pose();
        Assert.Equal(("grey.dds", null, false), (Path.GetFileName(first[0].Maps!.Albedo), first[0].Maps!.Armw, first[0].Maps!.Alpha));
        Assert.Equal(("blue.dds", "blue_n.dds", true, 2.5), (Path.GetFileName(second[0].Maps!.Albedo), Path.GetFileName(second[0].Maps!.Normal), second[0].Maps!.Alpha, second[0].Maps!.EmissionIntensity));
        Assert.Equal((false, true), (first[0].Glass, first[1].Glass));
    }, sets: 2);

    [Fact]
    public void ATextureCanBeThatOfAnotherModel() => With(new Maker(2, "grey").Triangle(1).File(), (folder, load) =>
    {
        string other = folder + "b";
        Directory.CreateDirectory(other);
        try
        {
            File.WriteAllText(Path.Combine(other, "wing.dds"), "");
            File.WriteAllText(Path.Combine(folder, "Materials.mtl"), $$"""{ "Materials": [ { "Name": "grey", "Textures": [ { "File": "{{Path.GetFileName(other)}}/wing.dds", "Slot": 0 } ] } ] }""");
            Assert.Equal(Path.Combine(other, "wing.dds"), load(0).Pose()[0].Maps!.Albedo);
        }
        finally { Directory.Delete(other, true); }
    });

    [Fact]
    public void Version1LiveriesHaveNumberedTextures() => With(new Maker(1, "7", "8").Triangle(1).File(), (folder, load) =>
    {
        File.WriteAllText(Path.Combine(folder, "8.dds"), "");
        Assert.Null(load(0).Pose()[0].Texture);
        Assert.Equal("8.dds", Path.GetFileName(load(1).Pose()[0].Texture));
    }, sets: 2);

    [Fact]
    public void DamagedModelsAreRefusedAndNeverMore()
    {
        var maker = new Maker(2, "a").Part(1, 30, 0).Triangle(1).End(3, 1);
        byte[] good = maker.File();
        void Bad(byte[] file) => With(file, (_, load) => Assert.True(Record.Exception(() => load(0).Pose()) is { } e && ModelSlots.IsBadModel(e)));
        Bad("not a model"u8.ToArray());
        Bad([.. good[..4], 9, .. good[5..]]);
        Bad(new Maker(2, "a").End(3, 1).File());
        for (int cut = 0; cut < good.Length - 28; cut += 7) Bad(maker.File(cut));
        var random = new Random(5);
        for (int i = 0; i < 400; i++)
        {
            byte[] file = [.. good];
            for (int k = 0; k < 3; k++) file[random.Next(28, file.Length)] = (byte)random.Next(256);
            With(file, (_, load) => { Exception? e = Record.Exception(() => load(0).Pose()); Assert.True(e is null || ModelSlots.IsBadModel(e), e?.ToString()); });
        }
    }

    [BmsFact]
    public void EveryAircraftOfAnInstalledBmsCanBeRead()
    {
        BmsInstall install = BmsInstall.Open(BmsFactAttribute.Root!);
        // Every fifth, which takes two seconds. A few name no file: BMS has no model for them.
        List<int> models = AircraftCatalog.Load(install, install.BaseTheater, BmsTables.Load(install, install.BaseTheater)).SelectMany(a => a.Models).Select(m => m.ModelNumber).Distinct()
            .Where(n => install.ResolveModelFile(install.BaseTheater, n, "Parent.dat") is ResolvedPath p && ModelParent.Read(Path.GetDirectoryName(p.FullPath)!)!.Lods.Count > 0).Order().Where((_, i) => i % 5 == 0).ToList();
        Assert.True(models.Count > 30);
        Assert.Empty(models.AsParallel().Where(n => ModelSlots.Open(install, install.BaseTheater, n, 0) is not BmsModel m || m.Pose().Sum(x => x.Indices.Length) < 300).ToList());
    }
}
