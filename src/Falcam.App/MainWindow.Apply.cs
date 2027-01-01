using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Falcam.App.Dialogs;
using Falcam.App.Scene;
using Falcam.Core.Editing;

namespace Falcam.App;

/// <summary>Applying, backups, what the user should know about BMS, and leaving.</summary>
public sealed partial class MainWindow
{
    private readonly Button _apply = new() { Content = "Apply", Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _backups = new() { Content = "Backups", Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly DockPanel _notice = new() { Height = 30, Visibility = Visibility.Collapsed, LastChildFill = false };
    private readonly TextBlock _noticeText = Ui.Text();
    private readonly Button _reload = new() { Content = "Reload", VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _look = new() { Interval = TimeSpan.FromSeconds(3) };
    private BmsWatch _watch = null!;
    private object? _watched;
    private readonly Button _reapply = new() { Content = "Reapply", ToolTip = "Puts your views back. Nothing is written before Apply" }, _keepFiles = new() { Content = "Keep file", ToolTip = "Leaves the files as they are and does not ask again" },
        _openOffered = new() { Content = "Open" }, _dropOffered = new() { Content = "Discard" };
    private bool _bmsRuns, _filesChanged;

    internal Button ApplyButton => _apply;
    internal bool FilesChanged => _filesChanged;
    internal string Notice => _notice.IsVisible ? _noticeText.Text : "";

    private void AddApply(DockPanel head)
    {
        _apply.SetResourceReference(StyleProperty, "Default");
        head.Children.Add(_backups.Dock(Dock.Right));
        head.Children.Add(_apply.Dock(Dock.Right));
        _apply.Click += (_, _) => ApplyToBms();
        _backups.Click += (_, _) => { var window = NewBackups(); window.Owner = this; window.ShowDialog(); };

        _notice.Background = Ui.Brush("Selected");
        _noticeText.Margin = new Thickness(12, 0, 10, 0);
        _notice.Children.Add(_noticeText.Dock(Dock.Left));
        _notice.Children.Add(_reload.Dock(Dock.Left));
        foreach (Button b in new[] { _openOffered, _dropOffered, _reapply, _keepFiles })
        {
            b.VerticalAlignment = VerticalAlignment.Center;
            b.Margin = new Thickness(0, 0, 6, 0);
            _notice.Children.Add(b.Dock(Dock.Left));
        }
        _reapply.Click += (_, _) =>
        {
            if (PutAside() is string aside) _state.Say(aside);
            _state.ReapplyMine();
            ApplyToBms();
        };
        _keepFiles.Click += (_, _) => _state.KeepTheFiles();
        _openOffered.Click += (_, _) => _ = OpenOfferedAsync();
        _dropOffered.Click += (_, _) => { _state.TakeOffered(); ShowNotice(); };
        _reload.Click += async (_, _) => { _filesChanged = false; ShowNotice(); await _state.ReloadAsync(); };

        _watch = new BmsWatch(() => Dispatcher.InvokeAsync(() => { _filesChanged = true; ShowNotice(); }));
        _look.Tick += (_, _) => LookForBms();
        Activated += (_, _) => LookForBms();
        Loaded += (_, _) => _look.Start();
        Closing += OnClosing;
        Closed += (_, _) => { _look.Stop(); _watch.Dispose(); };
    }

    /// <summary>The backups, whose restores are FalCam's own writes.</summary>
    internal BackupsWindow NewBackups() => new(_state, _watch.Quiet);

    /// <summary>Looks again whether BMS runs. The look itself is quick, and is not made on the window's own time.</summary>
    private async void LookForBms()
    {
        bool runs = await Task.Run(_state.IsBmsRunning);
        if (runs == _bmsRuns) return;
        _bmsRuns = runs;
        ShowNotice();
    }

    private void ShowNotice()
    {
        int lost = _state.Lost.Count;
        // One thing at a time: the user's own work, then BMS, then reading the files again, then what is missing in them.
        bool offers = _state.Offered is not null, asks = !offers && !_bmsRuns && !_filesChanged && lost > 0;
        _noticeText.Text = offers ? "FalCam did not close properly. A view was still open." : _bmsRuns ? "Falcon BMS is running. You can edit; close it to apply." : _filesChanged ? "BMS files changed on disk."
            : lost == 1 ? $"{_state.Lost[0].Entry.Name} no longer holds the views you applied." : $"{lost} aircraft no longer hold the views you applied.";
        _noticeText.ToolTip = asks && lost > 1 ? string.Join("\n", _state.Lost.Select(l => l.Entry.Name)) : null;
        _openOffered.Show(offers);
        _dropOffered.Show(offers);
        _reload.Show(!offers && !_bmsRuns && _filesChanged);
        _reapply.Show(asks);
        _keepFiles.Show(asks);
        _notice.Show(offers || _bmsRuns || _filesChanged || asks);
    }

    private void ShowApply(int changed)
    {
        _apply.Content = changed == 0 ? "Apply" : $"Apply ({changed})";
        _apply.IsEnabled = changed > 0;
        ShowNotice();
        if (_state.Theater is null || ReferenceEquals(_watched, _state.Theater)) return;
        _watched = _state.Theater;
        _watch.Watch(_state.Install!, _state.Theater);
    }

    private void ApplyToBms()
    {
        if (_scene.Mode == Mode.CameraEdit) _scene.Pause();
        IReadOnlyList<ApplyItem> items = _state.Apply.Plan();
        if (items.Count == 0) return;
        if (new ApplyWindow(items, _slots.PictureOf) { Owner = this }.ShowDialog() == true) ApplyNow(items);
    }

    internal IReadOnlyList<ApplyResult> ApplyNow(IReadOnlyList<ApplyItem> items)
    {
        _watch.Quiet();
        IReadOnlyList<ApplyResult> results = _state.ApplyThese(items);
        _watch.Quiet();
        return results;
    }

    /// <summary>Work that is not applied is never lost without a word.</summary>
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!IsReady) return;
        // An open edit counts as kept: closing the window is not Esc. One that was only looked through is not.
        if (_editing is Editing editing) _scene.EndEdit(IsMoved(editing, _scene.EditPose));
        if (_unnamed is not null)
        {
            _state.Say("This view has no name yet. Save it, or press Esc twice to discard it.");
            e.Cancel = true;
            return;
        }
        if (!_state.SaveLibraryAgain() && (KeepSilently || MessageBox.Show(this, $"{_state.LibraryProblem}\n\nClose anyway and lose what is new in it?", "FalCam",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)) { Refresh(); e.Cancel = true; return; }
        int n = _state.Session.ChangedAircraft.Count;
        if (n > 0 && !KeepSilently)
        {
            var ask = new LeaveWindow(n) { Owner = this };
            ask.ShowDialog();
            if (ask.Answer == Leave.Cancel) { e.Cancel = true; return; }
            if (ask.Answer == Leave.Apply && ApplyNow(_state.Apply.Plan()).Any(r => !r.Written)) { e.Cancel = true; return; }
        }
        if (_state.KeepForLater() is string problem && _state.Session.ChangedAircraft.Count > 0) { _state.Say(problem); e.Cancel = true; }
    }

    /// <summary>For walking through the window without a hand: keeps changes for later without asking.</summary>
    internal bool KeepSilently { get; set; }
}
