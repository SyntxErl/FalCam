using System.IO;
using Falcam.Core.Install;
using Microsoft.Win32;

namespace Falcam.App;

/// <summary>Finds Falcon BMS without asking.</summary>
internal static class BmsFinder
{
    /// <summary>Every place worth trying, best first: where it was last time, the registry with the newest version first, then each drive.</summary>
    internal static IEnumerable<string> Candidates(string? remembered)
    {
        if (!string.IsNullOrWhiteSpace(remembered)) yield return remembered;
        foreach (string dir in Registered()) yield return dir;
        foreach (string dir in OnDrives()) yield return dir;
    }

    /// <summary>
    /// Opens the first place that holds a BMS FalCam can work with. The problem tells why none did.
    /// </summary>
    internal static (BmsInstall? Install, string? Problem) Open(IEnumerable<string> places)
    {
        string? problem = null;
        foreach (string place in places.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (!Directory.Exists(place)) continue;
                BmsInstall install = BmsInstall.Open(place);
                if (install.ListAircraftData(install.BaseTheater).Count > 0) return (install, null);
                problem ??= "FalCam needs Falcon BMS 4.38 or newer.";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotSupportedException) { }
        }
        return (null, problem ?? "Falcon BMS was not found.");
    }

    private static List<string> Registered()
    {
        try
        {
            using RegistryKey? versions = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Benchmark Sims");
            return versions is null ? [] : versions.GetSubKeyNames().OrderDescending(StringComparer.OrdinalIgnoreCase).Select(name =>
            {
                using RegistryKey? key = versions.OpenSubKey(name);
                return key?.GetValue("baseDir") as string;
            }).OfType<string>().ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return []; }
    }

    private static IEnumerable<string> OnDrives()
    {
        foreach (DriveInfo drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            foreach (string parent in new[] { "", "Games", "Program Files", "Program Files (x86)" })
            {
                string[] found;
                try { found = Directory.GetDirectories(Path.Combine(drive.Name, parent), "Falcon BMS*"); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                foreach (string dir in found.OrderDescending(StringComparer.OrdinalIgnoreCase)) yield return dir;
            }
        }
    }
}
