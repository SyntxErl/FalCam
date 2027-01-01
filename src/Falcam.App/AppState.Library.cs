using System.Text.RegularExpressions;
using Falcam.Core.Data;
using Falcam.Core.Editing;
using Falcam.Core.Files;
using Falcam.Core.Library;
using Falcam.Core.Text;

namespace Falcam.App;

/// <summary>The views of one category that fit the search.</summary>
/// <param name="Category">The category, or empty for none.</param>
/// <param name="Views">The views.</param>
/// <param name="IsStock">Whether these are the views BMS ships.</param>
/// <param name="IsIncluded">Whether these are the views that come with FalCam.</param>
public sealed record ViewGroup(string Category, IReadOnlyList<SavedView> Views, bool IsStock = false, bool IsIncluded = false)
{
    /// <summary>Whether this is not a category of the user's, so that its views can be used but not changed.</summary>
    public bool IsFixed => IsStock || IsIncluded;
}

public sealed partial class AppState
{
    private Guid? _selectedView;

    /// <summary>What the user typed to find a view.</summary>
    public string LibrarySearch { get; set; } = "";

    /// <summary>What the group of the views that BMS ships is called.</summary>
    public const string StockName = "Stock views";

    /// <summary>The views BMS ships, of every aircraft.</summary>
    public IReadOnlyList<StockView> Stock { get; private set; } = [];

    /// <summary>The kind of the aircraft on screen, such as F-16, or null.</summary>
    public string? Kind => Current is null ? null : AircraftGroup.FamilyOf(Current.Entry.Name);

    /// <summary>Whether only views for the kind of aircraft on screen are shown.</summary>
    public bool OnlyThisKind
    {
        get => !Settings.AllKinds;
        set
        {
            Settings = Settings with { AllKinds = !value };
            Changed?.Invoke();
        }
    }

    /// <summary>How many of the user's views the filter hides.</summary>
    public int HiddenViews => Session?.Library.Views.Count(v => !Fits(v)) ?? 0;

    /// <summary>The view chosen in the library, or null when there is none, or it is gone or hidden.</summary>
    public Guid? SelectedView => _selectedView is Guid id && FindView(id) is SavedView v && Fits(v) ? id : null;

    /// <summary>A view of the user's, of BMS or of FalCam, or null.</summary>
    public SavedView? FindView(Guid id) => Session?.Library.Views.FirstOrDefault(v => v.Id == id) ?? Stock.FirstOrDefault(s => s.View.Id == id)?.View ?? IncludedViews.All.FirstOrDefault(v => v.Id == id);

    /// <summary>Whether a view comes with BMS.</summary>
    public bool IsStock(Guid id) => Stock.Any(s => s.View.Id == id);

    /// <summary>Whether a view comes with FalCam.</summary>
    public static bool IsIncluded(Guid id) => IncludedViews.All.Any(v => v.Id == id);

    /// <summary>Whether a view comes with BMS or FalCam, so that it can be used but not changed.</summary>
    public bool IsFixed(Guid id) => IsStock(id) || IsIncluded(id);

    /// <summary>What a slot is called: its view's name, or whether it is what BMS ships.</summary>
    public string NameOf(SlotState slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (slot.View.IsUnused || slot.Name != $"Slot {slot.Index + 1}") return slot.Name;
        if (Stock.Count == 0) return "";
        return Stock.Any(s => s.View.View.IsSameAs(slot.View) && AircraftGroup.FamilyOf(s.View.Aircraft).Equals(Kind, StringComparison.OrdinalIgnoreCase)) ? "Stock" : "Unnamed";
    }

    /// <summary>
    /// The library by category, and last the views that come with BMS and with FalCam. Categories without a fitting view are left out
    /// while searching, and when all they hold is for another kind of aircraft.
    /// </summary>
    public IReadOnlyList<ViewGroup> LibraryGroups
    {
        get
        {
            ILookup<string, SavedView> all = Session.Library.Views.ToLookup(v => v.Category);
            bool Found(SavedView v, string category) => Fits(v) && SearchText.Matches($"{v.Name}\n{category}\n{v.Aircraft}", LibrarySearch);
            List<ViewGroup> groups = Session.Library.Categories.Select(c => new ViewGroup(c, all[c].Where(v => Found(v, c)).ToList()))
                .Where(g => g.Views.Count > 0 || (g.Category.Length > 0 && LibrarySearch.Length == 0 && !all[g.Category].Any())).ToList();
            List<SavedView> stock = Stock.Select(s => s.View).Where(v => Found(v, StockName)).ToList();
            if (stock.Count > 0) groups.Add(new ViewGroup(StockName, stock, IsStock: true));
            List<SavedView> included = IncludedViews.All.Where(v => Found(v, IncludedViews.Title)).ToList();
            if (included.Count > 0) groups.Add(new ViewGroup(IncludedViews.Title, included, IsIncluded: true));
            return groups;
        }
    }

    /// <summary>Puts a view that comes with BMS or FalCam into the user's library, where it can be changed.</summary>
    public void CopyFixed(SavedView view, string category)
    {
        ArgumentNullException.ThrowIfNull(view);
        string said = Session.AddToLibrary(Session.Library.FreeName(view.Name), category, view.View, view.Aircraft, out SavedView own);
        _selectedView = own.Id;
        Do(said);
    }

    private bool Fits(SavedView v) => !OnlyThisKind || Kind is not string kind || v.Aircraft.Length == 0 || AircraftGroup.FamilyOf(v.Aircraft).Equals(kind, StringComparison.OrdinalIgnoreCase);

    private async Task ReadStockAsync()
    {
        IReadOnlyList<StockFile> files = StockViews.ToRead(All, Applied, Backups);
        Stock = await Task.Run(() => StockViews.Read(files, AircraftGroup.FamilyOf));
        Changed?.Invoke();
    }

    public void SelectView(Guid? id)
    {
        if (_selectedView == id) return;
        _selectedView = id;
        Changed?.Invoke();
    }

    /// <summary>
    /// Saves a new view, and puts it in a slot in the same step when one is given. Returns what is wrong with
    /// the name, or null.
    /// </summary>
    /// <param name="name">Its name.</param>
    /// <param name="category">Its category, or empty.</param>
    /// <param name="view">Its numbers.</param>
    /// <param name="slot">A slot of the current aircraft to put it in, or null.</param>
    /// <param name="saved">The saved view.</param>
    /// <param name="aircraft">The aircraft it was framed on, when that is not the one on screen.</param>
    public string? SaveView(string name, string category, BmsView view, int? slot, out SavedView? saved, string? aircraft = null)
    {
        saved = null;
        name = OneLine(name);
        if (name.Length == 0) return "Give the view a name.";
        OpenAircraft? on = slot is null ? null : Current;
        string said = Session.AddToLibrary(name, OneLine(category), view, aircraft ?? Current?.Entry.Name ?? "", out SavedView added, on, slot ?? 0, aircraft is null ? SetupToSave : null);
        saved = added;
        (_selectedView, SelectedSlot) = (added.Id, slot ?? SelectedSlot);
        if (!Fits(added)) said += $" It is for another type of aircraft and hidden by \"Only {Kind}\".";
        Do(said);
        return null;
    }

    /// <summary>
    /// Whether a view was framed on another kind of aircraft, where the same numbers may stand inside the
    /// wing. Aircraft of one kind share their shape.
    /// </summary>
    public bool MustLookFirst(SavedView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return Current is not null && !AircraftGroup.FamilyOf(view.Aircraft).Equals(AircraftGroup.FamilyOf(Current.Entry.Name), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The slots that hold a library view, also on aircraft that were not opened since the start. Only where
    /// something was applied can one be.
    /// </summary>
    public IReadOnlyList<(OpenAircraft Aircraft, int Index)> SlotsHolding(SavedView view)
    {
        foreach (AircraftEntry a in All.Where(a => Applied.Get(a.File.FullPath) is not null)) Session.Open(a);
        return Session.Holding(view);
    }

    public void Assign(SavedView view, int slot)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (Current is not { Problem: null }) return;
        SelectedSlot = slot;
        Do(Session.SetSlot(Current, slot, view.View, view.Name));
    }

    /// <summary>Saves a view adjusted for this aircraft as one of its own, and puts it in the slot.</summary>
    public void AssignAdjusted(SavedView original, BmsView adjusted, int slot, out SavedView? saved)
    {
        ArgumentNullException.ThrowIfNull(original);
        saved = null;
        if (Current is not { Problem: null }) return;
        SaveView(Session.Library.FreeName($"{original.Name} ({Current.Entry.Name})"), original.Category, adjusted, slot, out saved);
    }

    /// <summary>The aircraft that can take the current one's views: its own kind first.</summary>
    public IReadOnlyList<OpenAircraft> CopyTargets
    {
        get
        {
            if (Current is null) return [];
            string kind = AircraftGroup.FamilyOf(Current.Entry.Name);
            return All.Select(Session.Open).Where(a => a != Current && a.Problem is null)
                .OrderBy(a => !AircraftGroup.FamilyOf(a.Entry.Name).Equals(kind, StringComparison.OrdinalIgnoreCase)).ToList();
        }
    }

    /// <summary>Text for one line: a name pasted from somewhere may hold line breaks.</summary>
    private static string OneLine(string text) => Blank().Replace(text, " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Blank();
}
