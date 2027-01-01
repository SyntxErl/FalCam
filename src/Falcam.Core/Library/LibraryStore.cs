namespace Falcam.Core.Library;

/// <summary>Keeps the library and its pictures in a folder of the user's.</summary>
public sealed class LibraryStore(string folder)
{
    private const int Version = 1;

    private sealed record Contents(int Version, List<SavedView>? Views, List<string>? Categories);

    private readonly string _file = Path.Combine(folder, "library.json");
    private bool _readOnly;

    /// <summary>
    /// Whether this library is the only one there is. Not when there is no file, nor after it could not be read, nor while an earlier,
    /// damaged one is kept beside it that someone may still repair.
    /// </summary>
    public bool IsOnlyOne { get; private set; }

    /// <summary>Reads the library. The problem is a sentence for the user, or null.</summary>
    public (ViewLibrary Library, string? Problem) Load()
    {
        Contents? read = JsonFile.Read<Contents>(_file, IsWhole, out string? problem);
        // A file that is there but cannot be read now must not be replaced by an empty one.
        _readOnly = read is null && File.Exists(_file);
        IsOnlyOne = problem is null && read?.Version == Version && !(Directory.Exists(folder) && Directory.EnumerateFiles(folder, "library.json.damaged-*").Any());
        if (read is null) return (new ViewLibrary(), problem);
        if (read.Version > Version) (_readOnly, problem) = (true, "This library was made by a newer FalCam.");
        return (new ViewLibrary(read.Views!, read.Categories!), problem);
    }

    /// <exception cref="IOException">It could not be written, or belongs to a newer FalCam.</exception>
    /// <exception cref="UnauthorizedAccessException">It could not be written.</exception>
    public void Save(ViewLibrary library)
    {
        ArgumentNullException.ThrowIfNull(library);
        if (_readOnly) throw new IOException("The library on disk cannot be changed by this FalCam.");
        JsonFile.Write(_file, new Contents(Version, [.. library.Views], library.Categories.Where(c => c.Length > 0).ToList()));
    }

    /// <summary>Where a view's picture is kept.</summary>
    public string ThumbnailPath(Guid id) => Path.Combine(folder, "thumbnails", $"{id:N}.png");

    private static bool IsWhole(Contents c) => c is { Version: > 0, Views: not null, Categories: not null } &&
        c.Categories.All(n => n is not null) && c.Views.All(v => v is { Name: not null, Category: not null, Aircraft: not null });
}
