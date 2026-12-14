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
        AppWindow.Resize(new SizeInt32(380, 110));
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.IsResizable = false;
            p.IsMaximizable = false;
            p.IsMinimizable = false;
            p.SetBorderAndTitleBar(true, false);
        }
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        AppWindow.Move(new PointInt32(area.X + (area.Width - 380) / 2, area.Y + (area.Height - 110) / 2));

        _ = RunAsync();
    }

    async Task RunAsync()
    {
        var linger = TimeSpan.Zero;
        try
        {
            var minimumShow = Task.Delay(450);
            switch (_mode)
            {
                case LaunchMode.Compress: linger = await CompressAsync(); break;
                case LaunchMode.Extract:
                    var extracted = await Task.Run(() => TinyFile.ExtractBeside(_file));
                    NameText.Text = $"Saved {Path.GetFileName(extracted)}";
                    linger = TimeSpan.FromMilliseconds(1200);
                    break;
                default:
                    var restored = await Task.Run(() => TinyFile.UnpackToTemp(_file));
                    await minimumShow;
                    Process.Start(new ProcessStartInfo(restored) { UseShellExecute = true });
                    break;
            }
        }
        catch (Exception ex)
        {
            TitleText.Text = "Something went wrong";
            NameText.Text = ex.Message;
            linger = TimeSpan.FromMilliseconds(3500);
        }
        finally
        {
            if (linger > TimeSpan.Zero) await Task.Delay(linger);
            Application.Current.Exit();
        }
    }

    // Uses the same settings as the Advanced page.
    async Task<TimeSpan> CompressAsync()
    {
        var settings = TinySettings.Load();
        var options = settings.ToOptions();
        var dest = Path.ChangeExtension(_file, TinyFile.Extension);
        var source = await StorageFile.GetFileFromPathAsync(_file);

        var thumb = settings.IncludePreview ? await MainWindow.GetThumbnailBytesAsync(source) : null;
        var optimized = await Task.Run(() => TinyCompression.PackAsync(_file, dest, options, thumb,
            settings.StoreIfLarger, settings.OptimizeMedia, settings.MediaQuality));

        long before = new FileInfo(_file).Length, after = new FileInfo(dest).Length;
        var saved = before == 0 ? 0 : 100.0 * (before - after) / before;
        TitleText.Text = "Done";
        NameText.Text = $"{Path.GetFileName(dest)} · {(saved >= 0 ? $"{saved:0.#}% smaller" : "stored")}";

        if (settings.OptimizeMedia)
            NameText.Text += optimized ? " - optimized" : " - no smaller media version";

        if (settings.DeleteOriginal && await Task.Run(() => TinyFile.Verify(dest)))
            await source.DeleteAsync();

        return TimeSpan.FromMilliseconds(1200);
    }
}
