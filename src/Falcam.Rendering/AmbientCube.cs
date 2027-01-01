using System.IO;
using HelixToolkit.SharpDX;

namespace Falcam.Rendering;

/// <summary>
/// Builds the cubemap that carries the viewport's ambient light.
/// <para>
/// HelixToolkit's PBR shader has two ambient paths and only one of them is any use in a cockpit.
/// <c>vLightAmbient</c> - what <c>AmbientLight3D</c> sets - is applied twice: once multiplied by
/// the albedo, and once added flat to the lit pixel. The flat addition is the whole of the "pale
/// and low contrast" defect, because it raises a dark legend by exactly as much as the light panel
/// it is printed on, and because a neutral constant added to every pixel pushes every colour
/// toward grey. There is no way to keep the first application and drop the second.
/// </para>
/// <para>
/// The shader's other path - <c>texIrradianceMap</c>, reached through
/// <c>PBRMaterial.IrradianceMap</c> - is multiplied by the albedo and nothing else. So
/// the ambient is moved there and <c>AmbientLight3D</c> goes black. The cube this class builds is
/// a single constant colour: it is the ambient Pit Studio already had, moved out of the flat term
/// and into the modulated one, and it claims nothing more than that.
/// </para>
/// <para>
/// <b>It is not BMS's environment lighting, and it is not read from the BMS install.</b> BMS does
/// light a cockpit from an irradiance cubemap, but that cubemap is not a file: the install's
/// <c>Data\Engine\Materials\DynamicTextures.mtl</c> declares <c>TextureDiffuseIBL</c> and
/// <c>TextureSpecularIBL</c> as dynamic textures of types <c>IBL_DIFFUSE</c> and
/// <c>IBL_SPECULAR</c>, and <c>PBR.mtl</c> names the passes - <c>psDiffuseIrradiance</c> and
/// <c>psSpecularIrradiance</c> - that convolve them, each frame, from a live render of BMS's own
/// procedural sky. Reproducing that would mean reproducing BMS's atmosphere, which is a separate
/// piece of work. A constant cube therefore reproduces the part of BMS's model that this defect is
/// about - ambient multiplied by albedo - and not the part it is not about, which is the sky's
/// direction and colour.
/// </para>
/// </summary>
internal static class AmbientCube
{
    /// <summary>The edge of one face, in pixels. BMS's own diffuse irradiance cube is 32 square.</summary>
    private const int Face = 32;

    /// <summary>
    /// A cubemap whose every pixel is one colour, as a texture HelixToolkit can bind.
    /// </summary>
    /// <param name="r">The red channel, 0 to 255.</param>
    /// <param name="g">The green channel, 0 to 255.</param>
    /// <param name="b">The blue channel, 0 to 255.</param>
    /// <returns>The texture.</returns>
    /// <remarks>
    /// Written as a DDS with the extended header, because that is the one form in which a
    /// texture's cube-ness is stated unambiguously - <c>miscFlag</c> 4 - rather than inferred
    /// from the legacy capability bits. The array size that goes with it is <b>1</b>, for the
    /// reason the header writer below measures: it counts cubes, not faces.
    /// </remarks>
    public static TextureModel Build(byte r, byte g, byte b)
    {
        byte[] dds = new byte[148 + (6 * Face * Face * 4)];
        var w = new BinaryWriter(new MemoryStream(dds, writable: true));

        w.Write(new[] { (byte)'D', (byte)'D', (byte)'S', (byte)' ' });

        // DDS_HEADER: 124 bytes. Flags are CAPS | HEIGHT | WIDTH | PITCH | PIXELFORMAT.
        w.Write(124);
        w.Write(0x0000100F);
        w.Write(Face);
        w.Write(Face);
        w.Write(Face * 4);
        w.Write(0);
        w.Write(1);
        for (int i = 0; i < 11; i++) w.Write(0);

        // DDS_PIXELFORMAT: 32 bytes, FOURCC "DX10", which sends the format to the extended header.
        w.Write(32);
        w.Write(0x00000004);
        w.Write(new[] { (byte)'D', (byte)'X', (byte)'1', (byte)'0' });
        for (int i = 0; i < 5; i++) w.Write(0);

        // Capabilities: COMPLEX | TEXTURE. The cube flags are left out of caps2 on purpose - with
        // an extended header present, miscFlag below is what says this is a cube, and writing both
        // invites a loader to count the faces twice.
        w.Write(0x00001008);
        for (int i = 0; i < 4; i++) w.Write(0);

        // DDS_HEADER_DXT10: R8G8B8A8_UNORM, a 2D resource, a cube, one of them. arraySize counts
        // cubes and not faces - a loader multiplies it by six itself - so six here asks for 36
        // faces and the load fails on a short buffer. Measured: it did.
        w.Write(28);
        w.Write(3);
        w.Write(4);
        w.Write(1);
        w.Write(0);

        w.Flush();

        for (int i = 148; i < dds.Length; i += 4)
        {
            dds[i] = r;
            dds[i + 1] = g;
            dds[i + 2] = b;
            dds[i + 3] = 255;
        }

        return new TextureModel(new MemoryStream(dds, writable: false));
    }
}
