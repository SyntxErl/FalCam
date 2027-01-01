using HelixToolkit;
using HelixToolkit.Geometry;
using HelixToolkit.SharpDX;
using Falcam.Core.Models;
using HxMesh = HelixToolkit.SharpDX.MeshGeometry3D;
using V2 = System.Numerics.Vector2;
using V3 = System.Numerics.Vector3;

namespace Falcam.Rendering;

/// <summary>
/// From an aircraft model's <see cref="ModelMesh"/> to the Direct3D geometry the viewport draws.
/// <para>
/// <b>BMS and Direct3D disagree about handedness.</b> A model's vertices are right-handed, the
/// renderer is left-handed, so Z changes sign here - and because flipping one axis reverses which
/// way a triangle faces, the order of each triangle's vertices is reversed to match. Doing one
/// without the other leaves every surface inside-out, which looks like a lighting bug rather than
/// a winding bug.
/// </para>
/// <para>
/// Copied from Pit Studio.
/// </para>
/// </summary>
public static class SceneGeometry
{
    /// <summary>
    /// Builds the drawable geometry of one mesh: positions, normals, texture coordinates and
    /// triangles, with Z flipped and the triangle winding reversed to match.
    /// <para>
    /// Tangents are computed, because a BC5 normal map carries only X and Y and the shader needs a
    /// tangent frame to use it. If they cannot be computed the geometry is returned without them,
    /// which costs the normal map on that mesh and nothing else.
    /// </para>
    /// <para>
    /// A vertex with no normal in the source is given one pointing up, and a vertex with no
    /// texture coordinate is given (0, 0). Both are better than a shorter array than the position
    /// list, which the renderer reads as a mismatched buffer.
    /// </para>
    /// </summary>
    /// <param name="mesh">The mesh to build, as the model reader produced it.</param>
    /// <returns>The geometry, ready to hand to a <c>MeshGeometryModel3D</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="mesh"/> is null.</exception>
    public static HxMesh Build(ModelMesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        // The renderer refuses such a mesh later, with an exception that says nothing about the model.
        if (Array.Exists(mesh.Positions, v => !float.IsFinite(v))) throw new System.IO.InvalidDataException("It has a vertex that is not a number.");

        int count = mesh.Positions.Length / 3;
        var positions = new Vector3Collection(count);
        var normals = new Vector3Collection(count);
        var uvs = new Vector2Collection(count);

        for (int i = 0; i < count; i++)
        {
            positions.Add(new V3(mesh.Positions[i * 3], mesh.Positions[i * 3 + 1], -mesh.Positions[i * 3 + 2]));

            if (i * 3 + 2 < mesh.Normals.Length)
            {
                var n = new V3(mesh.Normals[i * 3], mesh.Normals[i * 3 + 1], -mesh.Normals[i * 3 + 2]);

                // A zero-length normal normalises to NaN, which spreads through the lighting and
                // turns the whole mesh black, so it is replaced rather than normalised.
                normals.Add(n.LengthSquared() > 1e-12f ? V3.Normalize(n) : V3.UnitY);
            }
            else
            {
                normals.Add(V3.UnitY);
            }

            uvs.Add(i * 2 + 1 < mesh.Uvs.Length ? new V2(mesh.Uvs[i * 2], mesh.Uvs[i * 2 + 1]) : V2.Zero);
        }

        // The winding reversal that goes with the sign change on Z: second and third swapped.
        var indices = new IntCollection(mesh.Indices.Length);
        for (int i = 0; i + 2 < mesh.Indices.Length; i += 3)
        {
            indices.Add(mesh.Indices[i]);
            indices.Add(mesh.Indices[i + 2]);
            indices.Add(mesh.Indices[i + 1]);
        }

        var geometry = new HxMesh
        {
            Positions = positions,
            Normals = normals,
            TextureCoordinates = uvs,
            Indices = indices,
        };

        if (count > 0 && indices.Count > 0)
        {
            try
            {
                MeshBuilder.ComputeTangents(positions, normals, uvs, indices, out var tangents, out var biTangents);
                geometry.Tangents = new Vector3Collection(tangents);
                geometry.BiTangents = new Vector3Collection(biTangents);
            }
            catch (Exception e) when (e is IndexOutOfRangeException or ArgumentOutOfRangeException or ArgumentException)
            {
                // An index outside the vertex list, or arrays the computation will not accept.
                // Without tangents the mesh still draws; its normal map is simply not used.
            }
        }

        return geometry;
    }
}
