using Falcam.Core.Install;
using Falcam.Core.Models;

namespace Falcam.Core.Data;

/// <summary>
/// The numbered places in a 3D model where others are attached. They come from the model itself: the
/// <c>AddSlot</c> lines of <c>Parent.dat</c> are wrong for some aircraft.
/// </summary>
public static class ModelSlots
{
    /// <summary>
    /// The slots of an installed model, as 3 rows of 4 in its own axes; none when it is missing or
    /// cannot be read. Where a number repeats, the first place counts.
    /// </summary>
    public static IReadOnlyDictionary<int, double[]> Read(BmsInstall install, Theater theater, int modelNumber)
    {
        ArgumentNullException.ThrowIfNull(install);
        try { return Open(install, theater, modelNumber, 0) is BmsModel model ? model.Slots() : new Dictionary<int, double[]>(); }
        catch (Exception e) when (IsBadModel(e)) { return new Dictionary<int, double[]>(); }
    }

    /// <summary>Reads the most detailed form of an installed model, or null when it is not installed.</summary>
    public static BmsModel? Open(BmsInstall install, Theater theater, int modelNumber, int textureSet)
    {
        ArgumentNullException.ThrowIfNull(install);
        if (install.ResolveModelFile(theater, modelNumber, "Parent.dat") is not ResolvedPath file) return null;
        ModelParent? parent = ModelParent.Read(Path.GetDirectoryName(file.FullPath)!);
        return parent is null ? null
            : BmsModel.Load(parent, textureSet, install.ListModelTextureDirectories(theater));
    }

    /// <summary>What the model reader throws for a file that is damaged, unreadable or not a model.</summary>
    public static bool IsBadModel(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException
        or ArgumentException or IndexOutOfRangeException or OverflowException or NotSupportedException;
}
