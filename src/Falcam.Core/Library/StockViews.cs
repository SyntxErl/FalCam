using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Falcam.Core.Data;
using Falcam.Core.Editing;
using Falcam.Core.Files;
using Falcam.Core.Install;

namespace Falcam.Core.Library;

/// <summary>A view that BMS ships.</summary>
/// <param name="View">The view, named after its aircraft and slot. It is not in the user's library.</param>
/// <param name="OnAircraft">How many aircraft of that kind have it.</param>
/// <param name="Comment">What an aircraft file says about it, or null.</param>
public sealed record StockView(SavedView View, int OnAircraft, string? Comment);

/// <summary>What to read for one aircraft.</summary>
public sealed record StockFile(AircraftEntry Entry, AppliedSet? Applied, string? FirstCopy);

/// <summary>
/// The views BMS ships, read from the aircraft files every time. Aircraft of one kind mostly share theirs, so
/// each different one is listed once per kind.
/// </summary>
public static class StockViews
{
    /// <summary>The files of these aircraft. Quick, for the thread that owns the stores.</summary>
    public static IReadOnlyList<StockFile> ToRead(IEnumerable<AircraftEntry> aircraft, AppliedStore applied, BackupStore backups)
    {
        ArgumentNullException.ThrowIfNull(aircraft);
        ArgumentNullException.ThrowIfNull(applied);
        ArgumentNullException.ThrowIfNull(backups);
        // One without a 3D model has views too.
        return aircraft.Select(a => new StockFile(a, applied.Get(a.File.FullPath), backups.First(a.File.FullPath)?.CopyPath)).ToList();
    }

    /// <summary>Reads them. Any thread.</summary>
    /// <param name="files">The files.</param>
    /// <param name="kindOf">The kind of an aircraft by its name, such as F-16.</param>
    public static IReadOnlyList<StockView> Read(IReadOnlyList<StockFile> files, Func<string, string> kindOf)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(kindOf);
        var stock = new List<StockView>();
        foreach (var kind in files.AsParallel().AsOrdered().Select(f => (f.Entry.Name, Views: Of(f))).ToList().Where(f => f.Views.Count > 0).GroupBy(f => kindOf(f.Name), StringComparer.OrdinalIgnoreCase))
        {
            int aircraft = kind.Count();
            var taken = new HashSet<string>();
            foreach (var same in kind.SelectMany(f => f.Views.Select(v => (f.Name, v.Slot, v.View, v.Comment))).GroupBy(v => v.View)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.First().Slot).ToList())
            {
                var first = same.First();
                // Named after the kind when most of it has the view, else after the one aircraft.
                string name = $"{(same.Count() * 2 > aircraft ? kind.Key : first.Name)} view {first.Slot + 1}";
                if (!taken.Add(name)) taken.Add(name = $"{first.Name} view {first.Slot + 1}");
                stock.Add(new StockView(new SavedView(IdOf(kind.Key, same.Key), name, "", same.Key, first.Name, DateTimeOffset.UnixEpoch),
                    same.Select(v => v.Name).Distinct().Count(), same.Select(v => v.Comment).OfType<string>().FirstOrDefault()));
            }
        }
        return stock.OrderBy(s => kindOf(s.View.Aircraft), StringComparer.OrdinalIgnoreCase).ThenBy(s => s.View.Name.Length).ThenBy(s => s.View.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The stock views of one file. Where the user put a view, the first backup has the one from BMS.</summary>
    private static List<(int Slot, BmsView View, string? Comment)> Of(StockFile f)
    {
        var found = new List<(int, BmsView, string?)>();
        if (Parse(f.Entry.File.FullPath) is not AircraftViews now) return found;
        IReadOnlyList<BmsView>? first = f.FirstCopy is not null ? Parse(f.FirstCopy)?.Views : null;
        for (int i = 0; i < BmsView.Count; i++)
        {
            BmsView view = now.Views[i];
            string? comment = now.Comments[i];
            // Without a record of what was applied, only the backup can tell.
            bool mine = f.Applied is null ? first is not null && !first[i].IsSameAs(view)
                : f.Applied.Slots[i] is AppliedSlot was && was.View.IsSameAs(view) && (was.Mine ?? (first is null || !first[i].IsSameAs(view)));
            if (mine)
            {
                if (first is null) continue;
                view = first[i];
            }
            if (!view.IsUnused) found.Add((i, view, comment));
        }
        return found;
    }

    private static AircraftViews? Parse(string file)
    {
        try { return AircraftViews.Parse(File.ReadAllBytes(file)); }
        catch (Exception e) when (e is ViewFormatException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The same at every start, so that a chosen view and its picture stay what they are.</summary>
    private static Guid IdOf(string kind, BmsView v) => new(SHA256.HashData(Encoding.UTF8.GetBytes(
        string.Create(CultureInfo.InvariantCulture, $"{kind.ToUpperInvariant()}|{v.X:R}|{v.Y:R}|{v.Z:R}|{v.Yaw:R}|{v.Pitch:R}|{v.Roll:R}|{v.Fov:R}")))[..16]);
}
