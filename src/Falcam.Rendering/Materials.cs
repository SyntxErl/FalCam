using System.Collections.Concurrent;
using System.IO;
using HelixToolkit.Maths;
using HelixToolkit.SharpDX;
using HelixToolkit.Wpf.SharpDX;
using Falcam.Core.Models;

namespace Falcam.Rendering;

/// <summary>
/// The materials BMS models draw with, copied from Pit Studio's cockpit view.
/// Files are only read.
/// </summary>
internal static class Materials
{
    private static readonly ConcurrentDictionary<string, TextureModel?> Textures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every texture file a mesh may draw with.</summary>
    internal static IEnumerable<string> FilesOf(ModelMesh mesh) =>
        new[] { mesh.Texture, mesh.Maps?.Albedo, mesh.Maps?.Armw, mesh.Maps?.Normal, mesh.Maps?.Emissive }.OfType<string>();

    /// <summary>
    /// Lets go of every texture that is not in the list. One aircraft can hold a gigabyte of them, so
    /// looking through many would otherwise fill the memory.
    /// </summary>
    internal static void KeepOnly(IReadOnlySet<string> files)
    {
        foreach (string file in Textures.Keys.Where(f => !files.Contains(f)).ToList()) Textures.TryRemove(file, out _);
    }

    /// <summary>
    /// The material one mesh draws with: an emissive surface, glass, a PBR material built from the
    /// model's maps, or - for a pre-PBR model - its texture or its flat colour.
    /// </summary>
    /// <param name="mesh">The mesh, for its flags and textures.</param>
    /// <returns>The material.</returns>
    internal static Material Make(ModelMesh mesh) =>
        WithAmbient(Surface(mesh));

    /// <summary>
    /// The surface itself - its maps, colours and factors - before the viewport's ambient light is
    /// attached to it. Split out so that every material gets that light from one place.
    /// </summary>
    /// <param name="mesh">The mesh, for its flags and textures.</param>
    /// <returns>The material.</returns>
    private static PBRMaterial Surface(ModelMesh mesh)
    {
        SurfaceMaps? maps = mesh.Maps;
        if (mesh.Light)
        {
            // A lit surface glows with its own colour: the emissive map where the model has one,
            // otherwise white. Its albedo is black, because what is seen is the glow and not light
            // falling on it.
            TextureModel? texture = Texture(maps?.Emissive ?? maps?.Albedo ?? mesh.Texture);
            return new PBRMaterial
            {
                AlbedoColor = new Color4(0, 0, 0, 1),
                EmissiveColor = new Color4(1, 1, 1, 1),
                EmissiveMap = texture,
                RoughnessFactor = 1,
                MetallicFactor = 0,
            };
        }

        if (mesh.Glass)
        {
            return new PBRMaterial
            {
                AlbedoColor = new Color4(0.55f, 0.62f, 0.68f, 0.28f),
                RoughnessFactor = 0.08,
                MetallicFactor = 0,
                ReflectanceFactor = 0.9,
                AlbedoMap = null,
                RenderShadowMap = false,
            };
        }

        if (maps != null)
        {
            // A PBR material that names no albedo map - BMS's mixed-reality cover is one - would
            // otherwise be pure white, which blows out under any rig bright enough to read a pit
            // by. It gets the same neutral grey a pre-PBR model's untextured mesh gets.
            TextureModel? albedo = Texture(maps.Albedo);
            var material = new PBRMaterial
            {
                AlbedoColor = albedo != null ? new Color4(1, 1, 1, 1) : Grey,
                AlbedoMap = albedo,

                // ARMW: R ambient occlusion, G roughness, B metallic - which is the channel order
                // HelixToolkit reads a roughness/metallic map in, so the map goes in both slots
                // and the factors are left at 1 to act as plain multipliers.
                RoughnessMetallicMap = Texture(maps.Armw),
                AmbientOcculsionMap = Texture(maps.Armw),
                RoughnessFactor = maps.Armw != null ? 1 : 0.7,
                MetallicFactor = maps.Armw != null ? 1 : 0,
                AmbientOcclusionFactor = 1,
                ReflectanceFactor = 0.5,

                // A BMS normal map is BC5, which stores X and Y only. HelixToolkit reconstructs Z
                // from them when the tangent frame comes with the mesh, so auto-tangent is off and
                // SceneGeometry's computed tangents are used instead.
                NormalMap = Texture(maps.Normal),
                EnableAutoTangent = false,
                RenderShadowMap = false,
            };

            if (maps.Emissive != null && !maps.EmissiveOnly)
            {
                material.EmissiveMap = Texture(maps.Emissive);
                float k = (float)Math.Clamp(maps.EmissionIntensity, 0, 3) * 0.5f;
                material.EmissiveColor = new Color4(k, k, k, 1);
            }

            return material;
        }

        // A pre-PBR model: one texture at most, and otherwise a flat grey. Nothing here invents a
        // texture a model does not name, so a pit built before BMS's PBR materials draws as shaded
        // grey geometry.
        return new PBRMaterial
        {
            AlbedoColor = mesh.Texture == null ? Grey : new Color4(1, 1, 1, 1),
            AlbedoMap = Texture(mesh.Texture),
            RoughnessFactor = 0.75,
            MetallicFactor = 0.05,
            ReflectanceFactor = 0.4,
            RenderShadowMap = false,
        };
    }

    /// <summary>
    /// What a surface with no colour of its own is drawn in: a neutral grey, light enough to read
    /// mouldings off and dark enough not to blow out.
    /// </summary>
    private static readonly Color4 Grey = new(0.66f, 0.67f, 0.68f, 1);

    /// <summary>
    /// The scene's ambient light. It is a cubemap rather than an <see cref="AmbientLight3D"/>
    /// because only the cubemap path is multiplied by the albedo; see <see cref="AmbientCube"/>.
    /// Built once per process, and shared, since every material binds the same one.
    /// <para>
    /// Deliberately not guarded. The cube is built in memory from constants in this assembly and
    /// reads nothing from the BMS install or from disk, so it cannot fail for any reason an author
    /// could act on; if it ever does fail it is a defect in <see cref="AmbientCube"/>, and the
    /// graphics stack's own exception as the first mesh attaches is the clearest report of that.
    /// Catching it would mean rendering a pit lit by two directionals and nothing else - black in
    /// every recess - and saying nothing about why.
    /// </para>
    /// </summary>
    private static readonly Lazy<TextureModel> Ambient = new(() => AmbientCube.Build(92, 96, 104));

    /// <summary>
    /// Gives a material the scene's ambient light.
    /// </summary>
    /// <param name="material">The material.</param>
    /// <returns>The same material.</returns>
    private static PBRMaterial WithAmbient(PBRMaterial material)
    {
        material.IrradianceMap = Ambient.Value;
        material.RenderIrradianceMap = true;
        return material;
    }

    /// <summary>
    /// A texture file, read once and then shared.
    /// <para>
    /// A DDS whose DX10 header declares an sRGB format is rewritten in memory to the plain format
    /// of the same layout. The viewport does not apply a gamma correction of its own, so a format
    /// the loader also decodes as sRGB is corrected twice and the albedo comes out too dark. The
    /// rewrite is to the copy in memory; the file is not touched.
    /// </para>
    /// </summary>
    /// <param name="path">The file's full path, or null for a material with no map in that slot.</param>
    /// <returns>The texture, or null when there is no path or the file could not be read.</returns>
    private static TextureModel? Texture(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;

        return Textures.GetOrAdd(path, p =>
        {
            try
            {
                if (!File.Exists(p)) return null;
                byte[] bytes = File.ReadAllBytes(p);

                // "DDS " at 0 and "DX10" as the four-character code at 84: a DDS with the extended
                // header, whose DXGI format is the four bytes at 128.
                if (bytes.Length > 148 &&
                    bytes[0] == 'D' && bytes[1] == 'D' && bytes[2] == 'S' &&
                    bytes[84] == 'D' && bytes[85] == 'X' && bytes[86] == '1' && bytes[87] == '0')
                {
                    int format = BitConverter.ToInt32(bytes, 128);
                    int plain = format switch
                    {
                        29 => 28,   // R8G8B8A8_UNORM_SRGB  -> R8G8B8A8_UNORM
                        72 => 71,   // BC1_UNORM_SRGB       -> BC1_UNORM
                        75 => 74,   // BC2_UNORM_SRGB       -> BC2_UNORM
                        78 => 77,   // BC3_UNORM_SRGB       -> BC3_UNORM
                        91 => 87,   // B8G8R8A8_UNORM_SRGB  -> B8G8R8A8_UNORM
                        93 => 88,   // B8G8R8X8_UNORM_SRGB  -> B8G8R8X8_UNORM
                        99 => 98,   // BC7_UNORM_SRGB       -> BC7_UNORM
                        _ => format,
                    };
                    if (plain != format) BitConverter.GetBytes(plain).CopyTo(bytes, 128);
                }

                return FitsTheCard(bytes) ? new TextureModel(new MemoryStream(bytes, writable: false)) : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException
                                       or ArgumentException or InvalidDataException)
            {
                // A texture that cannot be read costs that one map. The mesh still draws.
                return null;
            }
        });
    }

    /// <summary>
    /// Makes a DDS one Direct3D accepts, in the copy in memory. A refused texture is not one map lost:
    /// the refusal arrives while the mesh is being added and ends the application.
    /// </summary>
    /// <param name="dds">The file's bytes.</param>
    /// <returns>Whether it can be used.</returns>
    private static bool FitsTheCard(byte[] dds)
    {
        const int Largest = 16384;
        if (dds.Length < 128 || dds[0] != 'D' || dds[1] != 'D' || dds[2] != 'S') return true;      // another format: the loader's
        int height = BitConverter.ToInt32(dds, 12), width = BitConverter.ToInt32(dds, 16);
        if (width is < 1 or > Largest || height is < 1 or > Largest) return false;

        // A compressed texture is made of blocks of 4 by 4 and has to measure a multiple of 4. The
        // Mirage 2000D's 4047.dds is 4097 by 4103. Its blocks are all there, so it is only called
        // larger. Its smaller copies would be counted differently, so they are left out.
        bool compressed = (dds[80] & 4) != 0;
        if (compressed && (width % 4 != 0 || height % 4 != 0))
        {
            BitConverter.GetBytes((height + 3) / 4 * 4).CopyTo(dds, 12);
            BitConverter.GetBytes((width + 3) / 4 * 4).CopyTo(dds, 16);
            BitConverter.GetBytes(1).CopyTo(dds, 28);
        }

        return true;
    }
}
