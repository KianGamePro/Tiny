using Microsoft.UI.Xaml;

namespace Tiny;

public partial class App : Application
{
    Window? _window;

    public App()
    {
        LaunchLog.Started(Environment.GetCommandLineArgs().Skip(1).ToArray());   // before any UI exists
        UnhandledException += (_, e) => LogStartupFailure(e.Exception);
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            var a = Environment.GetCommandLineArgs().Skip(1).ToArray();

            // Right-click: Tiny.exe --compress "file"  /  Tiny.exe --extract "file.tiny"
            if (a.Length >= 2 && File.Exists(a[1]) && a[0].Equals("--compress", StringComparison.OrdinalIgnoreCase))
                _window = new LoadingWindow(a[1], LaunchMode.Compress);
            else if (a.Length >= 2 && File.Exists(a[1]) && a[0].Equals("--extract", StringComparison.OrdinalIgnoreCase))
                _window = new LoadingWindow(a[1], LaunchMode.Extract);
            else if (a.FirstOrDefault(x => x.EndsWith(TinyFile.Extension, StringComparison.OrdinalIgnoreCase)
                                           && File.Exists(x)) is { } tiny)
                _window = new LoadingWindow(tiny, LaunchMode.Open);   // double-click
            else
                _window = new MainWindow();

            _window.Activate();
            _ = Task.Run(TinyFile.CleanupOldTemp);   // housekeeping after the window is up, not before
        }
        catch (Exception ex)
        {
            LogStartupFailure(ex);
            throw;
        }
    }

    static void LogStartupFailure(Exception exception)
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tiny");
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "startup-errors.log"),
                $"{DateTimeOffset.Now:O}{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { }
    }
}
