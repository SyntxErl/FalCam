using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HelixToolkit.SharpDX;
using HelixToolkit.SharpDX.Render;
using HelixToolkit.Wpf.SharpDX;
using HelixToolkit.Wpf.SharpDX.Controls;
using SharpDX.Direct3D11;

namespace Falcam.Rendering;

/// <summary>
/// A 3D view that also works where a picture drawn by Direct3D 11 cannot be handed to WPF, which takes Direct3D 9
/// only. On Windows both share one texture. Wine has no such sharing, so there every picture is copied.
/// </summary>
public class SceneViewport : Viewport3DX
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private static readonly FieldInfo NewTexture = typeof(DX11RenderHostBase).GetField(nameof(DX11RenderHostBase.OnNewRenderTargetTexture), Hidden)
        ?? throw new MissingFieldException(nameof(DX11RenderHostBase), nameof(DX11RenderHostBase.OnNewRenderTargetTexture));
    private static readonly FieldInfo HasPicture = typeof(DX11ImageSourceRenderHost).GetField("hasBackBuffer", Hidden)
        ?? throw new MissingFieldException(nameof(DX11ImageSourceRenderHost), "hasBackBuffer");

    private DPFCanvas? _canvas;
    private Texture2D? _readable;
    private WriteableBitmap? _shown;

    /// <summary>Whether pictures are copied. For tests it can be switched on under Windows, before a view is made.</summary>
    public static bool Copies { get; set; } = Wine.IsHere;

    /// <summary>What views draw with. Several can share one.</summary>
    public static IEffectsManager NewEffects()
    {
        Wine.UseOwnShaderCompiler();
        return new DefaultEffectsManager();
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (!Copies || (GetTemplateChild("PART_Canvas") as ContentPresenter)?.Content is not DPFCanvas { RenderHost: DX11ImageSourceRenderHost host } canvas) return;
        // The host would open each new texture with Direct3D 9. It must not learn of them, but still finish its frames.
        NewTexture.SetValue(host, null);
        HasPicture.SetValue(host, true);
        // Nothing here draws with Direct2D, which is one more thing Wine has only in part.
        host.RenderConfiguration.RenderD2D = false;
        host.Rendered += (_, _) => Show();
        _canvas = canvas;
        // Without a picture the canvas has no size, and what has no size is not drawn.
        canvas.Source = new WriteableBitmap(1, 1, 96, 96, PixelFormats.Bgr32, null);
    }

    /// <summary>The view as it is now, drawn anew.</summary>
    public BitmapSource? Picture()
    {
        if (!Copies) return this.RenderBitmap();
        if (RenderHost is not { IsRendering: true } host) return null;
        host.UpdateAndRender();
        return _shown?.Clone();
    }

    private void Show()
    {
        if (_canvas is null || RenderHost is not { EffectsManager.Device: { } device, RenderBuffer.BackBuffer.Resource: Texture2D drawn } || drawn.IsDisposed) return;
        Texture2DDescription d = drawn.Description;
        if (_readable is null || _readable.IsDisposed || _readable.Device.NativePointer != device.NativePointer || (_readable.Description.Width, _readable.Description.Height) != (d.Width, d.Height))
        {
            _readable?.Dispose();
            (d.Usage, d.BindFlags, d.CpuAccessFlags, d.OptionFlags) = (ResourceUsage.Staging, BindFlags.None, CpuAccessFlags.Read, ResourceOptionFlags.None);
            _readable = new Texture2D(device, d);
        }
        if (_shown is null || (_shown.PixelWidth, _shown.PixelHeight) != (d.Width, d.Height)) _shown = new WriteableBitmap(d.Width, d.Height, 96, 96, PixelFormats.Bgr32, null);

        DeviceContext context = device.ImmediateContext;
        context.CopyResource(drawn, _readable);
        SharpDX.DataBox data = context.MapSubresource(_readable, 0, MapMode.Read, SharpDX.Direct3D11.MapFlags.None);
        try { _shown.WritePixels(new Int32Rect(0, 0, d.Width, d.Height), data.DataPointer, data.RowPitch * d.Height, data.RowPitch); }
        finally { context.UnmapSubresource(_readable, 0); }
        if (_canvas.Source != _shown) _canvas.Source = _shown;
    }
}
