using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Falcam.App.Panels;
using Falcam.App.Scene;
using Falcam.Core.Camera;
using Falcam.Core.Files;
using Falcam.Core.Library;
using Xunit;

namespace Falcam.App.Tests;

/// <summary>The real window, never shown, on a synthetic installation.</summary>
public class WindowTests
{
    private static readonly BmsView Fin = new(-20, 0, -12, -10, 0, 0, 70);
    private static readonly CameraPose Shot = new(-18, -10, 7, 40, -12, 0, 62);

    /// <summary>One thread for all of them: what WPF makes belongs to the thread that made it.</summary>
    private static readonly Lazy<Dispatcher> Ui = new(() =>
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources = new ResourceDictionary { Source = new Uri("pack://application:,,,/FalCam;component/Theme.xaml") };
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.Result;
    });

    private static Task With(Func<Hangar, MainWindow, AppState, Task> body) => Ui.Value.InvokeAsync(() => Hangar.With(async h =>
    {
        var w = new MainWindow(h.State) { KeepSilently = true };
        h.State.ShowModel = (_, _, _) => { h.State.TakeModel(h.Parts, h.Slots); return Task.CompletedTask; };
        h.State.ShowSetup = _ => Task.CompletedTask;
        await h.State.StartAsync([h.Root]);
        await h.State.ChooseAircraftAsync(h.Entry("F-16CM-50"));
        await body(h, w, h.State);
    })).Task.Unwrap();

    private static Task With(Action<MainWindow, AppState> body) => With((_, w, s) => { body(w, s); return Task.CompletedTask; });

    private static IEnumerable<T> All<T>(DependencyObject e) where T : DependencyObject => LogicalTreeHelper.GetChildren(e).OfType<DependencyObject>()
        .SelectMany(d => (d is T t ? new[] { t } : []).Concat(All<T>(d)));

    private static bool Press(MainWindow w, Key key) => w.Scene.Command(key, ModifierKeys.None);
    private static void Click(ButtonBase b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    private static void Click(MenuItem m) => m.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    private static Button Named(DependencyObject e, string text) => All<Button>(e).First(b => b.Content as string == text);
    private static MenuItem Item(ContextMenu m, string start) => m.Items.OfType<MenuItem>().First(i => ((string)i.Header).StartsWith(start, StringComparison.Ordinal));

    private static void FrameAndKeep(MainWindow w)
    {
        Press(w, Key.N);
        w.Scene.EditPose = Shot;
        Press(w, Key.Enter);
        Assert.Equal((Visibility.Visible, Shot), (w.NameBox.Visibility, w.Scene.Held));
    }

    [Fact]
    public Task RestoringIsNotTakenForSomeoneElsesChange() => With(async (_, w, s) =>
    {
        s.Do(s.Session.SetSlot(s.Current!, 0, Fin, "Fin top"));
        w.ApplyNow(s.Apply.Plan());
        var window = w.NewBackups();
        // A restore comes whenever the user gets to it.
        await Task.Delay(2500);
        ListBox list = All<ListBox>(window).Single();
        list.SelectedItem = list.Items.OfType<ListBoxItem>().First(i => i.Tag is not null);
        Click(Named(window, "Restore views"));
        await Task.Delay(1000);
        Assert.False(w.FilesChanged);
    });

    [Fact]
    public Task WhileAViewIsNamedTheNumbersTouchNothingElse() => With((w, s) =>
    {
        s.SelectSlot(0);
        FrameAndKeep(w);
        NumberBox fov = All<NumberBox>(w).First();
        Assert.False(fov.IsEnabled);
        Slider slider = All<Slider>(w).First(x => System.Windows.Automation.AutomationProperties.GetName(x) == "FOV");
        slider.Value = 0.2;
        Assert.Empty(s.Session.ChangedAircraft);
        w.NameBox.Save();
        Assert.Equal(62, Assert.Single(s.Session.Library.Views).View.Fov);
        Assert.True(fov.IsEnabled);
    });

    [Fact]
    public Task EnterInTheSceneSavesTheNameToo() => With((w, s) =>
    {
        FrameAndKeep(w);
        Assert.True(Press(w, Key.Enter));
        Assert.Equal((Visibility.Collapsed, null), (w.NameBox.Visibility, w.Scene.Held));
        Assert.Single(s.Session.Library.Views);
    });

    [Fact]
    public Task EscInTheSceneGoesBackToTheShot() => With((w, s) =>
    {
        FrameAndKeep(w);
        Assert.True(Press(w, Key.Escape));
        Assert.Equal((Mode.CameraEdit, Shot, Visibility.Collapsed), (w.Scene.Mode, w.Scene.EditPose, w.NameBox.Visibility));
        Assert.Empty(s.Session.Library.Views);
    });

    [Theory]
    [InlineData(Key.Delete)]
    [InlineData(Key.N)]
    [InlineData(Key.F)]
    [InlineData(Key.Tab)]
    public Task OtherKeysWaitUntilTheViewHasItsName(Key key) => With((w, s) =>
    {
        s.SelectSlot(0);
        FrameAndKeep(w);
        CameraPose stood = w.Scene.Viewpoint;
        Press(w, key);
        Assert.Equal((Shot, Mode.FreeLook, stood), (w.Scene.Held, w.Scene.Mode, w.Scene.Viewpoint));
        Assert.Empty(s.Session.ChangedAircraft);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task OpeningWhatIsOpenKeepsItsChanges(bool stock) => With((w, s) =>
    {
        s.SaveView("Fin top", "", Fin, null, out SavedView? own);
        s.SelectView(stock ? s.Stock.First(v => v.View.Aircraft.StartsWith("F-16", StringComparison.Ordinal)).View.Id : own!.Id);
        Click(Named(w.LibraryPanel, "Edit"));
        w.Scene.EditPose = w.Scene.EditPose with { Fov = 20 };
        Click(Named(w.LibraryPanel, "Edit"));
        Assert.Equal((Mode.CameraEdit, 20), (w.Scene.Mode, w.Scene.EditPose.Fov));
        w.Scene.EndEdit(false);
    });

    [Fact]
    public Task ACategoryCalledStockIsNotTheStockViews() => With((w, s) =>
    {
        s.SaveView("Mine", "Stock", Fin, null, out SavedView? own);
        Assert.Equal([own!.Id], w.LibraryPanel.Sheet.Tiles);
    });

    [Fact]
    public Task MirroringAViewOfAnotherTypeKeepsItsOwnSetup() => With((w, s) =>
    {
        s.OnlyThisKind = false;
        s.Park();
        SavedView eagle = s.Stock.First(v => v.View.Aircraft == "F-15C").View;
        Click(Item(w.LibraryPanel.ViewMenu(eagle), "Mirror"));
        SavedView made = Assert.Single(s.Session.Library.Views);
        Assert.Equal(("F-15C", null), (made.Aircraft, made.Setup));
        Assert.True(w.Scene.Pictures.Finished.IsCompleted);
    });

    [Fact]
    public Task ACategoryExportsWhatIsInSightAndSaysHowMany() => With((w, s) =>
    {
        s.SaveView("Viper", "Mix", Fin, null, out SavedView? viper);
        s.SaveView("Eagle", "Mix", Fin with { X = 1 }, null, out _, "F-15C");
        MenuItem export = Item(w.LibraryPanel.CategoryMenu("Mix"), "Export");
        Assert.Equal("Export (1)", export.Header);
        Assert.Equal([viper!.Id], w.LibraryPanel.InSight("Mix").Select(v => v.Id));
    });

    [Fact]
    public Task ASlotLosesTheStockNameWithTheStockView() => With((w, s) =>
    {
        SavedView two = s.Stock.First(v => v.View.Name == "F-16 view 2").View;
        s.Assign(two, 3);
        Press(w, Key.Tab);
        w.Scene.EditPose = w.Scene.EditPose with { Fov = 12 };
        w.Scene.EndEdit(true);
        Assert.Equal((12, "Unnamed"), (s.Current!.Slots[3].View.Fov, s.NameOf(s.Current.Slots[3])));
    });

    [Fact]
    public Task AChangedLibraryViewIsOfferedToItsSlots() => With(async (h, w, s) =>
    {
        s.SaveView("Fin top", "", Fin, 0, out SavedView? fin);
        s.Do(s.Session.SetSlot(s.Current!, 1, Fin, "Fin top"));
        // The same numbers under another name are another view, and a slot changed since is the user's own.
        s.Do(s.Session.SetSlot(s.Current!, 2, Fin with { X = 5 }, "Fin top"));
        s.ApplyAll();
        await s.ChooseAircraftAsync(h.Entry("F-16CM-52"));
        s.Assign(fin!, 3);

        void Change(double fov)
        {
            s.SelectView(fin!.Id);
            Click(Named(w.LibraryPanel, "Edit"));
            w.Scene.EditPose = w.Scene.EditPose with { Fov = fov };
            w.Scene.EndEdit(true);
        }
        Change(33);
        Assert.Equal(("\"Fin top\" is changed in the library.", true, "Update slots (3)"), (s.Status, s.StatusHasUndo, s.StatusOffer?.Text));
        double[] Fovs(string jet) => s.Session.Open(h.Entry(jet)).Slots.Select(x => x.View.Fov).ToArray();
        Assert.Equal([70, 70, 70, 60], Fovs("F-16CM-50"));
        s.StatusOffer!.Value.Do();
        Assert.Equal(("\"Fin top\" is changed in 3 slots on 2 aircraft.", true, null), (s.Status, s.StatusHasUndo, s.StatusOffer?.Text));
        Assert.Equal([33, 33, 70, 60], Fovs("F-16CM-50"));
        Assert.Equal([60, 60, 60, 33], Fovs("F-16CM-52"));
        s.Undo();
        Assert.Equal(([70, 70, 70, 60], 70.0), (Fovs("F-16CM-50"), Fovs("F-16CM-52")[3]), new FovsEqual());
        // A view that only got another name needs no offer: its slots follow by themselves.
        s.Do(s.Session.ChangeInLibrary(fin!.Id, v => v with { Name = "Fin" }));
        Assert.Null(s.StatusOffer);
    });

    private sealed class FovsEqual : IEqualityComparer<(double[], double)>
    {
        public bool Equals((double[], double) a, (double[], double) b) => a.Item1.SequenceEqual(b.Item1) && a.Item2 == b.Item2;
        public int GetHashCode((double[], double) x) => x.Item2.GetHashCode();
    }

    [Fact]
    public Task NoOfferWhenNoSlotHoldsTheView() => With((w, s) =>
    {
        s.SaveView("Fin top", "", Fin, null, out SavedView? fin);
        s.SelectView(fin!.Id);
        Click(Named(w.LibraryPanel, "Edit"));
        w.Scene.EditPose = w.Scene.EditPose with { Fov = 33 };
        w.Scene.EndEdit(true);
        Assert.Null(s.StatusOffer);
    });

    [Fact]
    public Task TheQuantityIsAlwaysThere() => With((w, s) =>
    {
        w.ShowSetupTab(true);
        ComboBox count = All<ComboBox>(w.SetupPanel).Single();
        s.SelectStation(1);
        Assert.Equal((Visibility.Visible, false, -1), (count.Visibility, count.IsEnabled, count.SelectedIndex));
        s.Hang(1, SetupStateTests.Weapon(s, "AIM-120C"));
        Assert.Equal((Visibility.Visible, false, 0), (count.Visibility, count.IsEnabled, count.SelectedIndex));
        Assert.Contains(All<TextBlock>(w.SetupPanel), t => t.Text == "Quantity");
    });

    [Fact]
    public Task HeadingsFoldWithTheKeyboard() => With((w, s) =>
    {
        LibrarySheet sheet = w.LibraryPanel.Sheet;
        using var source = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("keys") { WindowStyle = 0 });
        void Enter() => sheet.Heading(null)!.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter) { RoutedEvent = UIElement.KeyDownEvent });
        Assert.True(sheet.Heading(null)!.Focusable);
        Assert.DoesNotContain(sheet.Tiles, s.IsStock);
        Enter();
        Assert.Contains(sheet.Tiles, s.IsStock);
        Enter();
        Assert.DoesNotContain(sheet.Tiles, s.IsStock);
    });

    [Fact]
    public Task AViewSavedOutOfSightSaysSo() => With((w, s) =>
    {
        s.SaveView("Unfinished view", "", Fin, null, out _, "F-15C");
        Assert.Equal("\"Unfinished view\" is in the library. It is for another type of aircraft and hidden by \"Only F-16\".", s.Status);
    });

    [Fact]
    public Task WithoutARecordTheBackupStillTellsWhatIsStock() => With(async (h, _, s) =>
    {
        s.Do(s.Session.SetSlot(s.Current!, 1, Fin with { X = 77 }, "Mine"));
        s.ApplyAll();
        File.Delete(Path.Combine(h.UserFolder, "applied.json"));
        AppState again = h.NewState();
        await again.StartAsync([h.Root]);
        Assert.DoesNotContain(again.Stock, v => v.View.View.X == 77);
        Assert.Equal(4, again.Stock.Count(v => v.View.Aircraft.StartsWith("F-16", StringComparison.Ordinal)));
    });
}
