using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace Falcam.App.Scene;

/// <summary>The two Windows settings that open a question when Shift is pressed often or held long.</summary>
internal interface IShiftPrompts
{
    /// <summary>The flags of Sticky Keys and Filter Keys.</summary>
    (uint Sticky, uint Filter) Flags { get; set; }
}

/// <summary>
/// Shift flies the camera up, and pressing it five times or holding it for eight seconds makes Windows
/// ask about accessibility. While the 3D view has the keyboard, this switches off those two shortcuts
/// only: Sticky Keys and Filter Keys themselves stay as the user has them.
/// <para>
/// The old values are written down first, so that they come back even if FalCam is ended by force.
/// </para>
/// </summary>
internal sealed class ShiftPromptGuard(IShiftPrompts windows, string file)
{
    private const uint Shortcut = 0x4;

    private (uint Sticky, uint Filter)? _before;

    /// <summary>Puts back what an earlier FalCam could not.</summary>
    internal void RepairAfterCrash()
    {
        try
        {
            if (!File.Exists(file)) return;
            string[] parts = File.ReadAllText(file).Split(' ');
            if (parts.Length == 2 && Read(parts[0], out uint sticky) && Read(parts[1], out uint filter)) windows.Flags = (sticky, filter);
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    internal void Begin()
    {
        if (_before is not null) return;
        (uint Sticky, uint Filter) now = windows.Flags;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, string.Create(CultureInfo.InvariantCulture, $"{now.Sticky} {now.Filter}"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;     // Without the note a crash could not be repaired, so nothing is changed.
        }
        _before = now;
        windows.Flags = (now.Sticky & ~Shortcut, now.Filter & ~Shortcut);
    }

    internal void End()
    {
        if (_before is not { } before) return;
        windows.Flags = before;
        _before = null;
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static bool Read(string text, out uint value) => uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
}

/// <summary>The real settings. They are changed for this Windows session only, never in the user's profile.</summary>
internal sealed class WindowsShiftPrompts : IShiftPrompts
{
    private const uint GetFilter = 0x32, SetFilter = 0x33, GetSticky = 0x3A, SetSticky = 0x3B;

    [StructLayout(LayoutKind.Sequential)]
    private struct StickyKeys { public uint Size, Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct FilterKeys { public uint Size, Flags, Wait, Delay, Repeat, Bounce; }

    public (uint Sticky, uint Filter) Flags
    {
        get => (Sticky().Flags, Filter().Flags);
        set
        {
            StickyKeys s = Sticky();
            if (s.Flags != value.Sticky) { s.Flags = value.Sticky; SystemParametersInfo(SetSticky, s.Size, ref s, 0); }
            FilterKeys f = Filter();
            if (f.Flags != value.Filter) { f.Flags = value.Filter; SystemParametersInfo(SetFilter, f.Size, ref f, 0); }
        }
    }

    private static StickyKeys Sticky()
    {
        var s = new StickyKeys { Size = (uint)Marshal.SizeOf<StickyKeys>() };
        SystemParametersInfo(GetSticky, s.Size, ref s, 0);
        return s;
    }

    private static FilterKeys Filter()
    {
        var f = new FilterKeys { Size = (uint)Marshal.SizeOf<FilterKeys>() };
        SystemParametersInfo(GetFilter, f.Size, ref f, 0);
        return f;
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfo(uint action, uint size, ref StickyKeys value, uint save);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfo(uint action, uint size, ref FilterKeys value, uint save);
}
