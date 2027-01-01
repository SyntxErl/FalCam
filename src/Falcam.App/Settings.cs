using System.IO;
using Falcam.Core.Camera;
using Falcam.Core.Library;

namespace Falcam.App;

/// <summary>What FalCam remembers between starts, apart from the user's views.</summary>
public sealed record Settings
{
    public string? BmsRoot { get; init; }
    public string? Theater { get; init; }
    public string? Aircraft { get; init; }
    public CameraPose? Viewpoint { get; init; }
    public double Speed { get; init; }
    public double Sensitivity { get; init; } = 1;
    public bool InvertTilt { get; init; }
    public double Aspect { get; init; } = 16 / 9.0;
    public double PictureWidth { get; init; } = 150;
    public bool HideWireframes { get; init; }
    public bool Thirds { get; init; }
    public bool HideKeys { get; init; }

    /// <summary>Whether the Setup tab was open, and whether it fills only one side of the aircraft.</summary>
    public bool SetupOpen { get; init; }
    public bool OneSide { get; init; }

    /// <summary>Whether the library also shows views for other types of aircraft.</summary>
    public bool AllKinds { get; init; }

    /// <summary>Widths of the aircraft list and the library.</summary>
    public double ListWidth { get; init; } = 210;
    public double LibraryWidth { get; init; } = 360;
    public double SlotsHeight { get; init; } = 128;
    public IReadOnlyList<string> ClosedGroups { get; init; } = [];

    /// <summary>Left, top, width and height of the window; null for the first start.</summary>
    public double[]? Window { get; init; }
    public bool Maximised { get; init; }

    /// <summary>
    /// A window's place, moved and shrunk so that it can be reached on the screens there are now.
    /// </summary>
    /// <param name="window">Left, top, width, height as remembered.</param>
    /// <param name="screens">Left, top, width, height around all screens.</param>
    internal static double[] OnScreen(double[] window, double[] screens)
    {
        if (window.Length != 4 || window.Any(v => !double.IsFinite(v))) return [screens[0] + 40, screens[1] + 40, Math.Min(1400, screens[2]), Math.Min(850, screens[3])];
        double w = Math.Clamp(window[2], Math.Min(800, screens[2]), screens[2]), h = Math.Clamp(window[3], Math.Min(560, screens[3]), screens[3]);
        return [Math.Clamp(window[0], screens[0], screens[0] + screens[2] - w), Math.Clamp(window[1], screens[1], screens[1] + screens[3] - h), w, h];
    }

    internal static (Settings Settings, string? Problem) Load(string folder)
    {
        Settings read = JsonFile.Read<Settings>(FileIn(folder), s => s.ClosedGroups is not null, out string? problem) ?? new Settings();
        return (read with
        {
            Sensitivity = Within(read.Sensitivity, 0.05, 20, 1), Aspect = Within(read.Aspect, 0.5, 6, 16 / 9.0), PictureWidth = Within(read.PictureWidth, 96, 320, 150),
            ListWidth = Within(read.ListWidth, 140, 600, 210), LibraryWidth = Within(read.LibraryWidth, 200, 1600, 360),
            SlotsHeight = Within(read.SlotsHeight, 70, 400, 128),
        }, problem);
    }

    /// <summary>Saves what can be saved. Losing a setting is not worth stopping anyone for.</summary>
    internal void Save(string folder)
    {
        try { JsonFile.Write(FileIn(folder), this); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static string FileIn(string folder) => Path.Combine(folder, "settings.json");

    private static double Within(double value, double least, double most, double otherwise) =>
        double.IsFinite(value) && value >= least && value <= most ? value : otherwise;
}
