using System.Globalization;
using System.Text.RegularExpressions;
using Falcam.Core.Files;
using Falcam.Core.Setup;

namespace Falcam.Core.Library;

/// <summary>The user's saved views, in memory. <see cref="LibraryStore"/> keeps them on disk.</summary>
public sealed partial class ViewLibrary
{
    private static readonly StringComparer Same = StringComparer.InvariantCultureIgnoreCase;

    private readonly Dictionary<Guid, SavedView> _views = [];
    private readonly HashSet<string> _categories = new(Same);
    private IReadOnlyList<SavedView>? _sorted;

    public ViewLibrary() { }

    internal ViewLibrary(IEnumerable<SavedView> views, IEnumerable<string> categories)
    {
        _categories.UnionWith(categories.Where(c => c.Length > 0));
        foreach (SavedView v in views) _views[v.Id] = v with { Category = Known(v.Category), Setup = v.Setup?.IsWhole == true ? v.Setup : null };
    }

    /// <summary>Raised after every change.</summary>
    public event Action? Changed;

    /// <summary>Every view, by category and then name. Numbers in names count as numbers.</summary>
    public IReadOnlyList<SavedView> Views => _sorted ??= _views.Values
        .OrderBy(v => v.Category.Length == 0).ThenBy(v => v.Category, Same)
        .ThenBy(v => Natural(v.Name), Same).ThenBy(v => v.Id).ToList();

    /// <summary>Every category by name, also empty ones, and last the empty name for views without one.</summary>
    public IReadOnlyList<string> Categories => [.. _categories.Order(Same), ""];

    public SavedView Add(string name, string category, BmsView view, string aircraft, AircraftSetup? setup = null)
    {
        var saved = new SavedView(Guid.NewGuid(), name, Known(category), view, aircraft, DateTimeOffset.Now, setup);
        _views[saved.Id] = saved;
        Announce();
        return saved;
    }

    /// <summary>
    /// Adds views from elsewhere, all in one step. One with the name and numbers of a view that is here is
    /// left out; one whose name is taken gets a number. Gives the ids of those added.
    /// </summary>
    public IReadOnlySet<Guid> AddNew(IEnumerable<SavedView> views)
    {
        ArgumentNullException.ThrowIfNull(views);
        var added = new HashSet<Guid>();
        foreach (SavedView v in views)
        {
            if (_views.Values.Any(o => o.View.IsSameAs(v.View) && Same.Equals(Numbered().Replace(o.Name, ""), Numbered().Replace(v.Name, "")))) continue;
            _views[v.Id] = v with { Name = FreeName(v.Name), Category = Known(v.Category) };
            added.Add(v.Id);
        }
        if (added.Count > 0) Announce();
        return added;
    }

    /// <summary>Replaces the view with the same id, or adds it back.</summary>
    public void Put(SavedView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        _views[view.Id] = view with { Category = Known(view.Category) };
        Announce();
    }

    public bool Remove(Guid id)
    {
        bool removed = _views.Remove(id);
        if (removed) Announce();
        return removed;
    }

    public void AddCategory(string name)
    {
        Known(name);
        Announce();
    }

    /// <summary>Renames a category. When the new name exists already, the two become one.</summary>
    public void RenameCategory(string from, string to)
    {
        if (!_categories.Remove(from)) return;
        Move(from, Known(to));
    }

    /// <summary>Removes a category. Its views stay, without one.</summary>
    public void RemoveCategory(string name)
    {
        if (_categories.Remove(name)) Move(name, "");
    }

    /// <summary>The wanted name, with the next free number behind it when it is taken.</summary>
    public string FreeName(string wanted)
    {
        var taken = _views.Values.Select(v => v.Name).ToHashSet(Same);
        if (!taken.Contains(wanted)) return wanted;
        string stem = Numbered().Replace(wanted, "");
        for (int n = 2; ; n++)
        {
            string name = string.Create(CultureInfo.InvariantCulture, $"{stem} {n}");
            if (!taken.Contains(name)) return name;
        }
    }

    /// <summary>A saved view with these numbers, to the precision an aircraft file holds.</summary>
    public SavedView? Matching(BmsView view) => Views.FirstOrDefault(v => v.View.IsSameAs(view));

    /// <summary>Everything in the library, to go back to later.</summary>
    internal (SavedView[] Views, string[] Categories) Snapshot() => ([.. _views.Values], [.. _categories]);

    internal void Restore((SavedView[] Views, string[] Categories) then)
    {
        _views.Clear();
        _categories.Clear();
        _categories.UnionWith(then.Categories);
        foreach (SavedView v in then.Views) _views[v.Id] = v;
        Announce();
    }

    private void Move(string from, string to)
    {
        foreach (SavedView v in _views.Values.Where(v => Same.Equals(v.Category, from)).ToList())
            _views[v.Id] = v with { Category = to };
        Announce();
    }

    /// <summary>The category as it is already spelled, or a new one.</summary>
    private string Known(string category)
    {
        category = category.Trim();
        if (category.Length == 0) return "";
        if (_categories.TryGetValue(category, out string? known)) return known;
        _categories.Add(category);
        return category;
    }

    private void Announce()
    {
        _sorted = null;
        Changed?.Invoke();
    }

    private static string Natural(string name) => Digits().Replace(name, m => m.Value.PadLeft(12, '0'));

    [GeneratedRegex("[0-9]+")]
    private static partial Regex Digits();

    [GeneratedRegex(" [0-9]+$")]
    private static partial Regex Numbered();
}
