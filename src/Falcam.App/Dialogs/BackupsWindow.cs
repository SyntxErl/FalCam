using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Falcam.Core.Install;
using Falcam.Core.Text;

namespace Falcam.App.Dialogs;

/// <summary>Every version FalCam replaced, by aircraft, and two ways back.</summary>
internal sealed class BackupsWindow : Window
{
    private readonly AppState _state;
    private readonly Action _writes;
    private readonly TextBox _search = new() { Tag = "Find an aircraft", Margin = new Thickness(10, 10, 10, 6) };
    private readonly ListBox _list = new();
    private readonly Button _views, _whole;
    private readonly TextBlock _said = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 0, 10, 8), MinHeight = 18 };

    /// <param name="state">The window's state.</param>
    /// <param name="writes">Called just before and just after a BMS file is written.</param>
    internal BackupsWindow(AppState state, Action? writes = null)
    {
        (_state, _writes) = (state, writes ?? (() => { }));
        Title = "Backups";
        SetResourceReference(StyleProperty, "AppWindow");
        (Width, Height, MinWidth, MinHeight, FontSize) = (560, 560, 440, 320, 13);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _views = Ui.Button("Restore views", () => Restore(_state.RestoreViews), "Puts back the four views and leaves the flight model as it is now", main: true);
        _whole = Ui.Button("Restore file", RestoreWhole, "Puts back the whole file, flight model included");
        var close = Ui.Button("Close", Close);
        close.IsCancel = true;
        var buttons = Ui.Row(_views, _whole, close);
        buttons.Margin = new Thickness(10, 8, 10, 10);
        var all = new DockPanel();
        all.Children.Add(_search.Dock(Dock.Top));
        all.Children.Add(buttons.Dock(Dock.Bottom));
        all.Children.Add(_said.Dock(Dock.Bottom));
        all.Children.Add(_list);
        Content = all;

        _search.TextChanged += (_, _) => Fill();
        _list.SelectionChanged += (_, _) => _views.IsEnabled = _whole.IsEnabled = Chosen is not null;
        Loaded += (_, _) => _search.Focus();
        // The aircraft on screen is most likely the one the user regrets.
        if (state.Current is { } jet && state.Backups.First(jet.Entry.File.FullPath) is not null) _search.Text = jet.Entry.Name;
        Fill();
    }

    private BackupEntry? Chosen => (_list.SelectedItem as ListBoxItem)?.Tag as BackupEntry;

    private void Fill()
    {
        _list.Items.Clear();
        IReadOnlyList<BackupEntry> backups = _state.Backups.List();
        foreach (var g in backups.GroupBy(b => b.OriginalPath, StringComparer.OrdinalIgnoreCase)
                     .Where(g => SearchText.Matches(Path.GetFileNameWithoutExtension(g.Key), _search.Text)).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            _list.Items.Add(new ListBoxItem
            {
                IsEnabled = false, ToolTip = g.Key,
                Content = new TextBlock { Text = Path.GetFileNameWithoutExtension(g.Key), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) },
            });
            BackupEntry first = g.Last();
            foreach (BackupEntry b in g)
            {
                string when = b.When.ToString("g", CultureInfo.CurrentCulture);
                _list.Items.Add(new ListBoxItem { Tag = b, Content = new TextBlock { Text = b == first ? $"{when}   Original, before FalCam changed it" : when, Margin = new Thickness(14, 0, 0, 0) } });
            }
        }
        if (_list.Items.Count == 0) _list.Items.Add(new ListBoxItem { IsEnabled = false, Content = new TextBlock { Text = backups.Count == 0 ? "FalCam makes a backup each time it applies." : "No aircraft fits.", Foreground = Ui.Brush("Dim") } });
        _views.IsEnabled = _whole.IsEnabled = false;
    }

    private void Restore(Func<BackupEntry, string> restore)
    {
        if (Chosen is not BackupEntry b) return;
        _writes();
        string said = restore(b);
        _writes();
        Fill();
        _said.Text = said;
    }

    private void RestoreWhole()
    {
        if (Chosen is not BackupEntry b) return;
        string when = b.When.ToString("d", CultureInfo.CurrentCulture);
        if (MessageBox.Show(this, $"This also puts back the flight model of {when}, and undoes anything a BMS update changed in this file since then.\n\nRestore the whole file?", "FalCam", MessageBoxButton.OKCancel, MessageBoxImage.None, MessageBoxResult.Cancel) == MessageBoxResult.OK)
            Restore(_state.RestoreWhole);
    }
}
