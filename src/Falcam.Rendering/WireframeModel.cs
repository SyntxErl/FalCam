using System.Windows.Media;
using HelixToolkit;
using HelixToolkit.SharpDX;
using HelixToolkit.Wpf.SharpDX;
using V3 = System.Numerics.Vector3;

namespace Falcam.Rendering;

/// <summary>
/// A camera's wireframe in the scene: a light line on a darker, wider one, so that it shows against sky
/// and against paint.
/// </summary>
public sealed class WireframeModel : GroupModel3D
{
    private readonly LineGeometryModel3D _edge = new() { Thickness = 2.4, Color = Color.FromArgb(170, 0, 0, 0), IsHitTestVisible = false };
    private readonly LineGeometryModel3D _line = new() { Thickness = 1, IsHitTestVisible = false, DepthBias = -10 };

    public WireframeModel()
    {
        Children.Add(_edge);
        Children.Add(_line);
    }

    /// <summary>Draws these lines, given in a model's axes.</summary>
    public void Set(IReadOnlyList<(V3 From, V3 To)> lines, Color color, bool selected)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var positions = new Vector3Collection(lines.Count * 2);
        var indices = new IntCollection(lines.Count * 2);
        foreach ((V3 from, V3 to) in lines)
        {
            indices.Add(positions.Count);
            positions.Add(new V3(from.X, from.Y, -from.Z));
            indices.Add(positions.Count);
            positions.Add(new V3(to.X, to.Y, -to.Z));
        }
        var geometry = new LineGeometry3D { Positions = positions, Indices = indices };
        _edge.Geometry = geometry;
        _line.Geometry = geometry;
        _line.Color = color;
        _line.Thickness = selected ? 1.8 : 1;
        _edge.Thickness = selected ? 3.6 : 2.4;
    }
}
