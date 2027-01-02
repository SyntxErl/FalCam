using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Falcam.App;

/// <summary>FalCam.</summary>
public partial class App : Application
{
    private OneInstance? _only;
    private AppState? _state;

    /// <summary>Where the user's library, settings and backups are.</summary>
    internal static string UserFolder { get; private set; } = FolderFrom([]);

    /// <summary>The folder named after <c>--data</c>, for trying FalCam without touching one's own data; else the usual one.</summary>
    /// <exception cref="ArgumentException">No usable folder is named.</exception>
    internal static string FolderFrom(IReadOnlyList<string> args) => args.Count > 0 && args[0] == "--data"
        ? args.Count > 1 ? Path.GetFullPath(args[1]) : throw new ArgumentException("--data needs a folder.") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FalCam");

    /// <summary>What every FalCam with this data shares.</summary>
    internal static string InstanceName(string folder) => "FalCam." +
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)).ToUpperInvariant())))[..16];

    internal static string Version => typeof(App).Assembly.GetName().Version?.ToString(3) ?? "";

    /// <summary>Credits, and the licence whole: whoever has only the exe must have it too.</summary>
    internal static string Notices()
    {
        static string Text(string name)
        {
            using Stream s = typeof(App).Assembly.GetManifestResourceStream(name)!;
            return new StreamReader(s).ReadToEnd();
        }
        // Written for a web page; here it is plain text.
        string credits = Text("NOTICES.md").Replace("**", "", StringComparison.Ordinal).Replace("## ", "", StringComparison.Ordinal).Replace("# FalCam", "", StringComparison.Ordinal).Trim();
        return $"{credits}\n\n\n{Text("LICENSE").Trim()}";
    }

    /// <summary>Why the 3D view cannot start. The engine's own words are for whoever is asked for help.</summary>
    /// <param name="e">What was thrown.</param>
    /// <param name="wine">Whether FalCam runs on Linux.</param>
    internal static string WhyNot3D(Exception e, bool? wine = null)
    {
        string why = e.GetBaseException().Message;
        bool graphics = why.Contains("HRESULT", StringComparison.Ordinal) || e.GetBaseException().GetType().Namespace?.StartsWith("SharpDX", StringComparison.Ordinal) == true;
        return $"{(graphics && (wine ?? Rendering.Wine.IsHere) ? "The 3D view could not start under Wine." : graphics ? "FalCam needs a graphics card with Direct3D 11. The 3D view could not start." : "FalCam could not start.")}\n\n{why}";
    }

    private void OnStartup(object sender, StartupEventArgs e)
    {
        try { UserFolder = FolderFrom(e.Args); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            MessageBox.Show($"FalCam could not start.\n\n{ex.Message}", "FalCam", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        _only = new OneInstance(InstanceName(UserFolder), () => Dispatcher.InvokeAsync(BringForward));
        if (!_only.IsFirst) { Shutdown(); return; }
        Exit += (_, _) => _only.Dispose();
        DispatcherUnhandledException += OnUnexpected;
        try
        {
            _state = new AppState(UserFolder);
            MainWindow = new MainWindow(_state);
            MainWindow.Show();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            MessageBox.Show(WhyNot3D(ex), "FalCam", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void BringForward()
    {
        if (MainWindow is not { } w) return;
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }

    /// <summary>Saves what can be saved, notes the error, and says what became of the user's work.</summary>
    internal static string AfterError(MainWindow? window, AppState? state, string folder, Exception error)
    {
        string kept = "";
        try
        {
            if (state?.Session is not null) kept = state.KeepForLater() ?? "Your changes are kept for the next start.";
            // The view that is open comes after the changes, because the error may have been in it.
            window?.SaveUnfinished();
            window?.Scene.LetGo();
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        Note(folder, error);
        return kept;
    }

    /// <summary>Keeps an error whole for whoever is asked for help.</summary>
    internal static void Note(string folder, Exception error)
    {
        try
        {
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "errors.txt"), $"{DateTime.Now:u} FalCam {Version}{(Rendering.Wine.IsHere ? " under Wine" : "")}\n{error}\n\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>A mistake in FalCam ends it, but not the user's work: changes are kept for the next start.</summary>
    private void OnUnexpected(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        string kept = AfterError(MainWindow as MainWindow, _state, UserFolder, e.Exception);
        MessageBox.Show($"FalCam has to close because of an error in it.\n\n{e.Exception.Message}\n\n{kept}", "FalCam", MessageBoxButton.OK, MessageBoxImage.Error);
        Environment.Exit(1);
    }
}
