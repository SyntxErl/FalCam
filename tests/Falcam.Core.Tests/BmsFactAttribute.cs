using Microsoft.Win32;
using Xunit;

namespace Falcam.Core.Tests;

/// <summary>
/// A test that reads, and never writes, the installed Falcon BMS. Skipped where there is none.
/// </summary>
public sealed class BmsFactAttribute : FactAttribute
{
    /// <summary>The installation, or null.</summary>
    public static string? Root { get; } = Find();

    public BmsFactAttribute()
    {
        if (Root is null) Skip = "Falcon BMS 4.38 is not installed.";
    }

    private static string? Find()
    {
        if (!OperatingSystem.IsWindows()) return null;
        using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Benchmark Sims\Falcon BMS 4.38");
        return key?.GetValue("baseDir") is string dir && Directory.Exists(Path.Combine(dir, "Data")) ? dir : null;
    }
}
