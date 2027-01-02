using System.Runtime.InteropServices;
using SharpDX.D3DCompiler;

namespace Falcam.Rendering;

/// <summary>What is different when FalCam runs on Linux, where Wine stands in for Windows.</summary>
public static class Wine
{
    /// <summary>The name .NET gives Microsoft's shader compiler, which it brings along for WPF.</summary>
    internal const string BroughtAlong = "D3DCompiler_47_cor3.dll";

    private static readonly Lazy<bool> Ready = new(() =>
    {
        NativeLibrary.SetDllImportResolver(typeof(ShaderReflection).Assembly, (name, _, _) =>
            name.StartsWith("d3dcompiler", StringComparison.OrdinalIgnoreCase) ? Compiler() : IntPtr.Zero);
        return true;
    });

    /// <summary>Whether this is Wine. Only its ntdll has this function.</summary>
    public static bool IsHere { get; } = NativeLibrary.TryLoad("ntdll.dll", out IntPtr ntdll) && NativeLibrary.TryGetExport(ntdll, "wine_get_version", out _);

    /// <summary>
    /// Lets the 3D library use the compiler that comes with .NET. Wine's own one cannot say what a shader needs,
    /// and the 3D view would not start. On Windows it is the same compiler under another name.
    /// </summary>
    public static void UseOwnShaderCompiler() => _ = Ready.Value;

    /// <summary>The compiler, or zero to leave it to the system.</summary>
    internal static IntPtr Compiler() =>
        NativeLibrary.TryLoad(BroughtAlong, typeof(System.Windows.Media.Visual).Assembly, null, out IntPtr found) ? found : IntPtr.Zero;
}
