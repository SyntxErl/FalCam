using System.Globalization;

namespace Falcam.Core.Tests;

/// <summary>Runs a test the way it would run on a Windows set to another language.</summary>
internal static class Culture
{
    internal static void With(string name, Action body)
    {
        CultureInfo old = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
        try { body(); }
        finally { CultureInfo.CurrentCulture = old; }
    }

    internal static readonly string[] Several = ["en-US", "tr-TR", "de-DE"];
}
