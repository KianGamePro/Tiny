using System.Diagnostics;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.Storage;

namespace Tiny;

public enum LaunchMode { Open, Compress, Extract }

public sealed partial class LoadingWindow : Window
{
    readonly string _file;
    readonly LaunchMode _mode;
    readonly CancellationTokenSource _cts = new();

    public LoadingWindow(string file, LaunchMode mode)
    {
        InitializeComponent();
        _file = file;
        _mode = mode;
        Title = "Tiny";
        NameText.Text = Path.GetFileName(file);
        TitleText.Text = mode switch
        {
            LaunchMode.Compress => "Compressing…",
            LaunchMode.Extract => "Extracting…",
            _ => "Opening…",
        };

        var assets = Path.Combine(AppContext.BaseDirectory, "Assets");
        if (File.Exists(Path.Combine(assets, "Logo.png")))
            Logo.Source = new BitmapImage(new Uri(Path.Combine(assets, "Logo.png")));
        if (File.Exists(Path.Combine(assets, "Tiny.ico")))
            AppWindow.SetIcon(Path.Combine(assets, "Tiny.ico"));

        ExtendsContentIntoTitleBar = true;
        AppWindow.Resize(new SizeInt32(460, 110));
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.IsResizable = false;
            p.IsMaximizable = false;
            p.IsMinimizable = false;
            p.SetBorderAndTitleBar(true, false);
        }
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        AppWindow.Move(new PointInt32(area.X + (area.Width - 460) / 2, area.Y + (area.Height - 110) / 2));

        _ = RunAsync();
    }

    void Cancel_Click(object sender, RoutedEventArgs e)
    {
        CancelButton.IsEnabled = false;
        TitleText.Text = "Cancelling…";
        _cts.Cancel();
    }

    async Task RunAsync()
    {
        var linger = TimeSpan.Zero;
        try
        {
            var minimumShow = Task.Delay(100);   // just enough to avoid a one-frame flash
            switch (_mode)
            {
                case LaunchMode.Compress: linger = await CompressAsync(); break;
                case LaunchMode.Extract:
                    var extracted = await Task.Run(() => TinyFile.ExtractBeside(_file));
                    NameText.Text = $"Saved {Path.GetFileName(extracted)}";
                    linger = TimeSpan.FromMilliseconds(700);
                    break;
                default:
                    var restored = await Task.Run(() => TinyFile.UnpackToTemp(_file));
                    await minimumShow;
                    Process.Start(new ProcessStartInfo(restored) { UseShellExecute = true });
                    break;
            }
            LaunchLog.Ok();   // lets the Windows 11 menu handler see that this launch worked (see also the catch blocks)
        }
        catch (OperationCanceledException)
        {
            TitleText.Text = "Cancelled";
            NameText.Text = "Nothing was changed";
            linger = TimeSpan.FromMilliseconds(900);
            LaunchLog.Ok();   // the launch itself worked; the menu handler must not start a second copy
        }
        catch (Exception ex)
        {
            TitleText.Text = "Something went wrong";
            NameText.Text = ex.Message;
            linger = TimeSpan.FromMilliseconds(3500);
            LaunchLog.Ok();   // handled error shown to the user: Tiny started fine, so no retry by the menu handler
        }
        finally
        {
            if (linger > TimeSpan.Zero) await Task.Delay(linger);
            // End the process for certain: Application.Exit can leave a hidden Tiny running in the background.
            Environment.Exit(0);
        }
    }

    // Uses the same settings as the Advanced page.
    async Task<TimeSpan> CompressAsync()
    {
        var settings = TinySettings.Load();
        var dest = Path.ChangeExtension(_file, TinyFile.Extension);
        var source = await StorageFile.GetFileFromPathAsync(_file);

        var thumb = settings.IncludePreview ? await MainWindow.GetThumbnailBytesAsync(source) : null;
        var isVideo = settings.SmartVideo && VideoOptimizer.IsVideo(_file) && VideoOptimizer.IsAvailable;
        if (isVideo) TitleText.Text = "Re-encoding video…";
        CancelButton.Visibility = Visibility.Visible;
        var name = Path.GetFileName(_file);
        var progress = new Progress<double>(v => { if (isVideo) NameText.Text = $"{name} · {v:P0}"; });
        var outcome = await Task.Run(() => TinyCompression.PackAsync(_file, dest, settings, thumb, progress, _cts.Token));
        CancelButton.Visibility = Visibility.Collapsed;

        var saved = outcome.OriginalSize == 0 ? 0 : 100.0 * (outcome.OriginalSize - outcome.ArchiveSize) / outcome.OriginalSize;
        TitleText.Text = "Done";
        NameText.Text = $"{Path.GetFileName(dest)} · {(saved >= 0 ? $"{saved:0.#}% smaller" : "stored")}" +
                        (outcome.ChangesContent ? " · re-encoded" : outcome.Result.Transform != TinyTransform.None ? " · lossless repack" : "");

        // Never delete the original when the archive holds a re-encoded version of it.
        if (settings.DeleteOriginal && !outcome.ChangesContent && await Task.Run(() => TinyFile.Verify(dest)))
            await source.DeleteAsync();

        return TimeSpan.FromMilliseconds(700);
    }
}
