using System.Runtime.InteropServices;
using System.Text;
using Falcam.Rendering;
using SharpDX.D3DCompiler;
using SharpDX.Direct3D;
using Xunit;

namespace Falcam.App.Tests;

/// <summary>What keeps the 3D view working on Linux, as far as Windows can tell.</summary>
public class WineTests
{
    [Fact] public void WindowsIsNotWine() => Assert.False(Wine.IsHere);

    [Fact]
    public void TheShaderCompilerIsTheOneDotNetBrings()
    {
        Wine.UseOwnShaderCompiler();
        IntPtr ours = Wine.Compiler();
        Assert.NotEqual(IntPtr.Zero, ours);
        var path = new StringBuilder(1024);
        Assert.True(GetModuleFileName(ours, path, path.Capacity) > 0);
        Assert.EndsWith(Wine.BroughtAlong, path.ToString(), StringComparison.OrdinalIgnoreCase);
        // The question that Wine's own compiler has no answer to.
        using CompilationResult made = ShaderBytecode.Compile("float4 main() : SV_Target { return 1; }", "main", "ps_5_0");
        using var reflection = new ShaderReflection(made.Bytecode);
        Assert.Equal(FeatureLevel.Level_11_0, reflection.MinFeatureLevel);
    }

    /// <summary>Copying reaches into the 3D library, so another version of it must be noticed.</summary>
    [Fact]
    public void TheLibraryStillHasWhatCopyingNeeds() => System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(SceneViewport).TypeHandle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleFileNameW")]
    private static extern uint GetModuleFileName(IntPtr module, StringBuilder path, int size);
}
