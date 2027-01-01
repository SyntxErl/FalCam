using System.IO;
using Falcam.Core.Install;

namespace Falcam.App;

/// <summary>Notices when something else changes the aircraft files, the database or the rack file.</summary>
internal sealed class BmsWatch : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly Action _changed;
    private DateTime _quietUntil;

    /// <param name="changed">Called from any thread when a file changed.</param>
    internal BmsWatch(Action changed) => _changed = changed;

    /// <summary>Watches the folders a theater reads from.</summary>
    internal void Watch(BmsInstall install, Theater theater)
    {
        Stop();
        IEnumerable<string?> folders = install.ListAircraftData(theater).Select(f => f.ResolvedDir)
            .Append(Path.GetDirectoryName(install.ResolveObjectFile(theater, "Falcon4_CT.xml")?.FullPath))
            .Append(Path.GetDirectoryName(install.ResolveObjectFile(theater, "BmsRack.dat")?.FullPath));
        foreach (string folder in folders.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var w = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
                foreach (string kind in new[] { "*.txtpb", "*.xml", "*.lst", "BmsRack.dat" }) w.Filters.Add(kind);
                w.Changed += OnChange;
                w.Created += OnChange;
                w.Deleted += OnChange;
                w.Renamed += OnChange;
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>FalCam is about to write, or has just written: that is no news.</summary>
    internal void Quiet() => _quietUntil = DateTime.UtcNow.AddSeconds(2);

    public void Dispose() => Stop();

    private void OnChange(object sender, FileSystemEventArgs e)
    {
        if (DateTime.UtcNow > _quietUntil) _changed();
    }

    private void Stop()
    {
        foreach (FileSystemWatcher w in _watchers) w.Dispose();
        _watchers.Clear();
    }
}
