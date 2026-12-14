using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Hosting;
using System.Numerics;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using WinRT.Interop;

namespace Tiny;

public sealed partial class MainWindow : Window
{
    readonly TinySettings _s = TinySettings.Load();
    bool _loading = true;

    public MainWindow()
    {
        InitializeComponent();
        // Subscribe after XAML has finished creating the panels. The selected
        // NavigationView item can raise SelectionChanged during InitializeComponent.
        Nav.SelectionChanged += Nav_SelectionChanged;
        Title = "Tiny";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.Resize(new SizeInt32(940, 700));

        var assets = Path.Combine(AppContext.BaseDirectory, "Assets");
        var logo = Path.Combine(assets, "Logo.png");
        if (File.Exists(logo))
        {
            TitleLogo.Source = new BitmapImage(new Uri(logo));
            AboutLogo.Source = new BitmapImage(new Uri(logo));
        }
        if (File.Exists(Path.Combine(assets, "Tiny.ico")))
            AppWindow.SetIcon(Path.Combine(assets, "Tiny.ico"));

        AutoUpdateSwitch.IsOn = _s.AutoUpdate;
        ApplySettingsToUi();
        _loading = false;
        RefreshSummary();
        if (_s.AutoUpdate) _ = CheckUpdatesAsync(automatic: true);
    }

    // ---------- navigation ----------

    void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var tag = (args.SelectedItem as NavigationViewItem)?.Tag as string;
        var target = tag switch { "home" => HomePanel, "advanced" => AdvancedPanel, "about" => AboutPanel, _ => null };
        foreach (var panel in new[] { HomePanel, AdvancedPanel, AboutPanel })
            panel.Visibility = panel == target ? Visibility.Visible : Visibility.Collapsed;
        if (target is not null) AnimatePanel(target);
    }

    static void AnimatePanel(FrameworkElement panel)
    {
        var visual = ElementCompositionPreview.GetElementVisual(panel);
        var compositor = visual.Compositor;
        visual.Opacity = 0;
        visual.Offset = new Vector3(18, 0, 0);
        var easing = compositor.CreateCubicBezierEasingFunction(new Vector2(.18f, .75f), new Vector2(.25f, 1f));
        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1f, 1f, easing);
        fade.Duration = TimeSpan.FromMilliseconds(220);
        var slide = compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(1f, Vector3.Zero, easing);
        slide.Duration = TimeSpan.FromMilliseconds(220);
        visual.StartAnimation(nameof(visual.Opacity), fade);
        visual.StartAnimation(nameof(visual.Offset), slide);
    }

    void ViewSource_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("https://github.com/KianGamePro/Tiny") { UseShellExecute = true });

    // ---------- advanced settings ----------

    void ApplySettingsToUi()
    {
        AutoUpdateSwitch.IsOn = _s.AutoUpdate;
        PresetBox.SelectedIndex = (int)_s.Preset;
        MethodBox.SelectedIndex = _s.Method switch { TinyMethod.Brotli => 0, TinyMethod.Deflate => 1, _ => 2 };
        LevelSlider.Value = _s.Level;
        WindowSlider.Value = _s.Window;
        PreviewSwitch.IsOn = _s.IncludePreview;
        FallbackSwitch.IsOn = _s.StoreIfLarger;
        DeleteSwitch.IsOn = _s.DeleteOriginal;
        MediaOptimizeSwitch.IsOn = _s.OptimizeMedia;
        MediaQualitySlider.Value = _s.MediaQuality;
        MediaQualitySlider.IsEnabled = _s.OptimizeMedia;
        UpdateCustomLabels();
    }

    void UpdateCustomLabels()
    {
        var isBrotli = _s.Method == TinyMethod.Brotli;
        var isStore = _s.Method == TinyMethod.Store;
        LevelSlider.IsEnabled = !isStore;
        WindowSlider.IsEnabled = isBrotli;
        LevelText.Text = isStore ? "Not used for Store"
            : isBrotli ? $"{_s.Level}: 0 is fastest, 11 is smallest"
            : _s.Level <= 3 ? "Fast" : _s.Level <= 8 ? "Balanced" : "Maximum";
        WindowText.Text = isBrotli
            ? $"{TinySettings.FormatWindow(_s.Window)}: larger can be smaller for big files but uses more memory"
            : "Only used by Brotli";
    }

    void RefreshSummary()
    {
        CustomPanel.Visibility = _s.Preset == Preset.Custom ? Visibility.Visible : Visibility.Collapsed;
        var text = TinySettings.Describe(_s.ToOptions());
        SummaryText.Text = text;
        ModeLine.Text = $"Mode: {text}. Change it under Advanced.";
    }

    void Changed()
    {
        if (_loading) return;
        UpdateCustomLabels();
        RefreshSummary();
        _s.Save();
    }

    void PresetBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || PresetBox.SelectedIndex < 0) return;
        _s.Preset = (Preset)PresetBox.SelectedIndex;
        Changed();
    }

    void MethodBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || MethodBox.SelectedIndex < 0) return;
        _s.Method = MethodBox.SelectedIndex switch { 0 => TinyMethod.Brotli, 1 => TinyMethod.Deflate, _ => TinyMethod.Store };
        Changed();
    }

    void LevelSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_loading) return;
        _s.Level = (int)LevelSlider.Value;
        Changed();
    }

    void WindowSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_loading) return;
        _s.Window = (int)WindowSlider.Value;
        Changed();
    }

    void Option_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.IncludePreview = PreviewSwitch.IsOn;
        _s.StoreIfLarger = FallbackSwitch.IsOn;
        _s.DeleteOriginal = DeleteSwitch.IsOn;
        _s.OptimizeMedia = MediaOptimizeSwitch.IsOn;
        MediaQualitySlider.IsEnabled = _s.OptimizeMedia;
        Changed();
    }

    void AutoUpdate_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.AutoUpdate = AutoUpdateSwitch.IsOn;
        _s.Save();
        UpdateStatusText.Text = _s.AutoUpdate ? "Automatic updates are on." : "Automatic updates are off.";
        if (_s.AutoUpdate) _ = CheckUpdatesAsync(automatic: true);
    }

    async void CheckUpdates_Click(object sender, RoutedEventArgs e) => await CheckUpdatesAsync(automatic: false);

    async Task CheckUpdatesAsync(bool automatic)
    {
        CheckUpdatesButton.IsEnabled = false;
        UpdateStatusText.Text = "Checking GitHub for a release…";
        try
        {
            var release = await TinyUpdater.GetNewerReleaseAsync();
            if (release is null)
            {
                UpdateStatusText.Text = "Tiny is up to date.";
                return;
            }

            UpdateStatusText.Text = $"Tiny {release.Version} is available.";
            if (!automatic)
            {
                var dialog = new ContentDialog
                {
                    XamlRoot = ((FrameworkElement)Content).XamlRoot,
                    Title = $"Tiny {release.Version} is available",
                    Content = release.Notes.Length == 0 ? "Install the latest release from GitHub now?" : release.Notes,
                    PrimaryButtonText = "Install update",
                    CloseButtonText = "Later",
                    DefaultButton = ContentDialogButton.Primary
                };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            }

            UpdateStatusText.Text = $"Downloading Tiny {release.Version}…";
            await TinyUpdater.DownloadAndInstallAsync(release);
            UpdateStatusText.Text = "Update installer started. Tiny will close to finish the update.";
            Application.Current.Exit();
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = "Update failed: " + ex.Message;
        }
        finally
        {
            CheckUpdatesButton.IsEnabled = true;
        }
    }

    void MediaQualitySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_loading) return;
        _s.MediaQuality = (int)MediaQualitySlider.Value;
        Changed();
    }

    void Reset_Click(object sender, RoutedEventArgs e)
    {
        _loading = true;
        var d = new TinySettings();
        _s.Preset = d.Preset; _s.Method = d.Method; _s.Level = d.Level; _s.Window = d.Window;
        _s.IncludePreview = d.IncludePreview; _s.StoreIfLarger = d.StoreIfLarger; _s.DeleteOriginal = d.DeleteOriginal;
        _s.OptimizeMedia = d.OptimizeMedia;
        _s.MediaQuality = d.MediaQuality;
        _s.AutoUpdate = d.AutoUpdate;
        ApplySettingsToUi();
        _loading = false;
        RefreshSummary();
        _s.Save();
    }

    // ---------- compress / open ----------

    void DropZone_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Make Tiny";
    }

    async void DropZone_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var items = await e.DataView.GetStorageItemsAsync();
        if (items.FirstOrDefault() is StorageFile f)
        {
            if (f.FileType.Equals(TinyFile.Extension, StringComparison.OrdinalIgnoreCase)) await RestoreAsync(f);
            else await CompressAsync(f);
        }
    }

    async void Choose_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        picker.FileTypeFilter.Add("*");
        if (await picker.PickSingleFileAsync() is { } f)
        {
            if (f.FileType.Equals(TinyFile.Extension, StringComparison.OrdinalIgnoreCase)) await RestoreAsync(f);
            else await CompressAsync(f);
        }
    }

    async void Open_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        picker.FileTypeFilter.Add(TinyFile.Extension);
        if (await picker.PickSingleFileAsync() is not { } f) return;
        try
        {
            var restored = await Task.Run(() => TinyFile.UnpackToTemp(f.Path));
            Process.Start(new ProcessStartInfo(restored) { UseShellExecute = true });
        }
        catch (Exception ex) { Show(InfoBarSeverity.Error, "Couldn't open it", ex.Message); }
    }

    async void Restore_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        picker.FileTypeFilter.Add(TinyFile.Extension);
        if (await picker.PickSingleFileAsync() is not { } f) return;
        await RestoreAsync(f);
    }

    async Task RestoreAsync(StorageFile archive)
    {
        try
        {
            var restored = await Task.Run(() => TinyFile.ExtractBeside(archive.Path));
            Show(InfoBarSeverity.Success, "Original restored", $"Saved {Path.GetFileName(restored)} next to the .tiny file.");
        }
        catch (Exception ex) { Show(InfoBarSeverity.Error, "Couldn't restore it", ex.Message); }
    }

    async Task CompressAsync(StorageFile source)
    {
        var dest = Path.ChangeExtension(source.Path, TinyFile.Extension);
        if (string.Equals(dest, source.Path, StringComparison.OrdinalIgnoreCase))
        {
            Show(InfoBarSeverity.Warning, "Already a .tiny", "Pick a different file.");
            return;
        }

        var options = _s.ToOptions();
        var storeIfLarger = _s.StoreIfLarger;
        var optimizeMedia = _s.OptimizeMedia;
        Bar.Value = 0;
        Bar.Visibility = Visibility.Visible;
        Result.IsOpen = false;
        try
        {
            var thumb = _s.IncludePreview ? await GetThumbnailBytesAsync(source) : null;
            var progress = new Progress<double>(v => Bar.Value = v);
            var optimized = await Task.Run(() => TinyCompression.PackAsync(source.Path, dest, options,
                thumb, storeIfLarger, optimizeMedia, _s.MediaQuality, progress));

            long before = new FileInfo(source.Path).Length, after = new FileInfo(dest).Length;
            var saved = before == 0 ? 0 : 100.0 * (before - after) / before;
            var message = $"{Path.GetFileName(dest)}: {Format(before)} → {Format(after)} " +
                          (saved >= 0 ? $"({saved:0.#}% smaller)" : $"({-saved:0.#}% larger, mostly preview data)");

            if (optimizeMedia)
                message += optimized ? " Media was re-encoded; extraction can have lower quality." : " No smaller supported media version was available; original data was kept losslessly.";

            if (_s.DeleteOriginal)
            {
                if (await Task.Run(() => TinyFile.Verify(dest)))
                {
                    await source.DeleteAsync();
                    message += ". Original removed.";
                }
                else message += ". Original kept, because the check failed.";
            }
            Show(InfoBarSeverity.Success, "Done", message);
        }
        catch (Exception ex) { Show(InfoBarSeverity.Error, "Couldn't compress", ex.Message); }
        finally { Bar.Visibility = Visibility.Collapsed; }
    }

    internal static async Task<byte[]?> GetThumbnailBytesAsync(StorageFile file)
    {
        try
        {
            using StorageItemThumbnail t = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, 256);
            if (t is null || t.Size == 0) return null;
            var bytes = new byte[t.Size];
            using var reader = new DataReader(t.GetInputStreamAt(0));
            await reader.LoadAsync((uint)t.Size);
            reader.ReadBytes(bytes);
            return bytes;
        }
        catch { return null; }
    }

    void Show(InfoBarSeverity s, string title, string msg)
    {
        Result.Severity = s; Result.Title = title; Result.Message = msg; Result.IsOpen = true;
    }

    static string Format(long b) =>
        b >= 1 << 20 ? $"{b / 1048576.0:0.##} MB" : b >= 1 << 10 ? $"{b / 1024.0:0.#} KB" : $"{b} B";
}
