using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Falcam.App.Scene;

/// <summary>
/// Reads the mouse itself instead of the pointer, so that aiming never stops at the edge of the screen.
/// While it is on, the pointer is hidden and kept inside the picture.
/// </summary>
internal sealed class MouseCapture(FrameworkElement over, Action<double, double> moved) : IDisposable
{
    private const int InputMessage = 0x00FF;
    private const uint ReadInput = 0x10000003, RemoveDevice = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct Device { public ushort Page, Usage; public uint Flags; public IntPtr Window; }

    /// <summary>A mouse report of a 64-bit program: a 24-byte header, then the mouse's own data.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 48)]
    private struct Report
    {
        [FieldOffset(0)] public uint Kind;
        [FieldOffset(24)] public ushort Flags;
        [FieldOffset(36)] public int X;
        [FieldOffset(40)] public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Area { public int Left, Top, Right, Bottom; }

    private HwndSource? _window;
    private (int X, int Y)? _last;

    internal bool IsOn => _window is not null;

    internal void Begin()
    {
        if (IsOn || PresentationSource.FromVisual(over) is not HwndSource window) return;
        Device[] mouse = [new Device { Page = 1, Usage = 2, Window = window.Handle }];
        if (!RegisterRawInputDevices(mouse, 1, (uint)Marshal.SizeOf<Device>())) return;
        _window = window;
        _last = null;
        window.AddHook(OnMessage);
        Mouse.OverrideCursor = Cursors.None;
        Confine();
    }

    /// <summary>Keeps the pointer inside the picture. Called again when the picture moves.</summary>
    internal void Confine()
    {
        if (!IsOn || over.ActualWidth < 1) return;
        Point a = over.PointToScreen(new Point(1, 1)), b = over.PointToScreen(new Point(over.ActualWidth - 1, over.ActualHeight - 1));
        var area = new Area { Left = (int)a.X, Top = (int)a.Y, Right = (int)b.X, Bottom = (int)b.Y };
        ClipCursor(ref area);
    }

    internal void End()
    {
        if (_window is null) return;
        _window.RemoveHook(OnMessage);
        _window = null;
        RegisterRawInputDevices([new Device { Page = 1, Usage = 2, Flags = RemoveDevice }], 1, (uint)Marshal.SizeOf<Device>());
        ClipCursor(IntPtr.Zero);
        Mouse.OverrideCursor = null;
    }

    public void Dispose() => End();

    private IntPtr OnMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != InputMessage) return IntPtr.Zero;
        uint size = (uint)Marshal.SizeOf<Report>();
        if (GetRawInputData(lParam, ReadInput, out Report r, ref size, 24) == uint.MaxValue || r.Kind != 0) return IntPtr.Zero;

        if ((r.Flags & 1) == 0)
        {
            if (r.X != 0 || r.Y != 0) moved(r.X, r.Y);
            return IntPtr.Zero;
        }

        // A tablet, a virtual machine or a remote desktop reports places on the screen, not movements.
        var at = ((int)(r.X / 65535.0 * SystemParameters.PrimaryScreenWidth), (int)(r.Y / 65535.0 * SystemParameters.PrimaryScreenHeight));
        if (_last is (int x, int y)) moved(at.Item1 - x, at.Item2 - y);
        _last = at;
        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices([In] Device[] devices, uint count, uint size);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr input, uint command, out Report data, ref uint size, uint header);

    [DllImport("user32.dll")]
    private static extern bool ClipCursor(ref Area area);

    [DllImport("user32.dll")]
    private static extern bool ClipCursor(IntPtr none);
}
