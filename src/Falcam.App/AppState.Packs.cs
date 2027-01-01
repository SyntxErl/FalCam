using System.IO;
using Falcam.Core.Library;

namespace Falcam.App;

/// <summary>Giving views to others and taking theirs.</summary>
public sealed partial class AppState
{
    /// <summary>Writes views into a pack and says how it went.</summary>
    public string Export(string file, IReadOnlyList<SavedView> views)
    {
        ArgumentNullException.ThrowIfNull(views);
        string said;
        try
        {
            ViewPack.Write(file, views, Library.ThumbnailPath);
            said = $"{(views.Count == 1 ? "1 view is" : $"{views.Count} views are")} in {Path.GetFileName(file)}.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { said = $"The pack could not be written: {e.Message}"; }
        Say(said);
        return said;
    }

    /// <summary>Adds the views of packs to the library, in one step. Views that are here already are left out.</summary>
    public async Task ImportAsync(IReadOnlyList<string> files)
    {
        var read = await Task.Run(() => files.Select(ViewPack.Read).ToList());
        List<string> problems = read.Select(r => r.Problem).OfType<string>().ToList();
        List<PackedView> packed = read.SelectMany(r => r.Views ?? []).ToList();
        if (packed.Count == 0)
        {
            Say(problems.Count > 0 ? string.Join(" ", problems) : "There are no views in it.");
            return;
        }

        // Each gets an id of its own, so that nothing here can be replaced, not even its picture.
        List<(SavedView View, byte[]? Picture)> own = packed.Select(p => (p.View with { Id = Guid.NewGuid() }, p.Picture)).ToList();
        string said = Session.ImportToLibrary(own.Select(o => o.View).ToList(), out IReadOnlySet<Guid> added);
        foreach ((SavedView view, byte[]? picture) in own)
        {
            if (picture is null || !added.Contains(view.Id)) continue;
            string file = Library.ThumbnailPath(view.Id);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                await File.WriteAllBytesAsync(file, picture);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // The view is there; its picture is made on its own aircraft.
        }
        // Otherwise it looks as if they had not arrived.
        int hidden = own.Count(o => added.Contains(o.View.Id) && !Fits(o.View));
        if (hidden > 0) said += hidden == 1 ? $" 1 is for another type of aircraft and hidden by \"Only {Kind}\"." : $" {hidden} are for other types of aircraft and hidden by \"Only {Kind}\".";
        Say(string.Join(" ", problems.Prepend(said)), added.Count > 0);
    }
}
