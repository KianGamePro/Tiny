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
    CancellationTokenSource? _cts;

    public MainWindow()
    {
        InitializeComponent();
        var appVersion = typeof(App).Assembly.GetName().Version;
        VersionText.Text = $"Version {appVersion?.Major}.{appVersion?.Minor}.{appVersion?.Build} · file format v{TinyFile.FormatVersion} (.tiny)";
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
        // Check once the window is on screen (the dialog needs it), and not on every start: at most every 6 hours.
        if (Content is FrameworkElement root)
        {
            async void OnLoaded(object s, RoutedEventArgs e)
            {
                root.Loaded -= OnLoaded;
                // One dialog at a time: the ffmpeg popup first, then the update check.
                await PromptForFfmpegAsync();
                if (_s.AutoUpdate && DateTime.UtcNow - _s.LastUpdateCheckUtc > TimeSpan.FromHours(6))
                    _ = CheckUpdatesAsync(automatic: true);
            }
            root.Loaded += OnLoaded;
        }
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
        SmartPhotosSwitch.IsOn = _s.SmartPhotos;
        SmartAudioSwitch.IsOn = _s.SmartAudio;
        SmartPngSwitch.IsOn = _s.SmartPng;
        SmartExecutablesSwitch.IsOn = _s.SmartExecutables;
        SkipIncompressibleSwitch.IsOn = _s.SkipIncompressible;
        SmartVideoSwitch.IsOn = _s.SmartVideo;
        GpuSwitch.IsOn = _s.UseGpu;
        VideoCodecBox.SelectedIndex = (int)_s.VideoCodec;
        VideoQualityBox.SelectedIndex = (int)_s.VideoQuality;
        VideoSpeedBox.SelectedIndex = (int)_s.VideoSpeed;
        UpdateSmartUi();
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
        _s.SmartPhotos = SmartPhotosSwitch.IsOn;
        _s.SmartAudio = SmartAudioSwitch.IsOn;
        _s.SmartPng = SmartPngSwitch.IsOn;
        _s.SmartExecutables = SmartExecutablesSwitch.IsOn;
        _s.SkipIncompressible = SkipIncompressibleSwitch.IsOn;
        _s.SmartVideo = SmartVideoSwitch.IsOn;
        _s.UseGpu = GpuSwitch.IsOn;
        UpdateSmartUi();
        Changed();
    }

    void VideoBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || VideoCodecBox.SelectedIndex < 0 || VideoQualityBox.SelectedIndex < 0 || VideoSpeedBox.SelectedIndex < 0) return;
        _s.VideoCodec = (VideoCodec)VideoCodecBox.SelectedIndex;
        _s.VideoQuality = (VideoQuality)VideoQualityBox.SelectedIndex;
        _s.VideoSpeed = (VideoSpeed)VideoSpeedBox.SelectedIndex;
        Changed();
        _ = UpdateGpuStatusAsync();
    }

    void UpdateSmartUi()
    {
        var ffmpeg = VideoOptimizer.IsAvailable;
        VideoCodecBox.IsEnabled = SmartVideoSwitch.IsOn;
        VideoQualityBox.IsEnabled = SmartVideoSwitch.IsOn;
        VideoSpeedBox.IsEnabled = SmartVideoSwitch.IsOn;
        GpuSwitch.IsEnabled = SmartVideoSwitch.IsOn;
        _ = UpdateGpuStatusAsync();
        VideoStatusText.Text = ffmpeg
            ? $"ffmpeg found: {TinyTools.Find("ffmpeg")}. Videos are re-encoded at constant quality, only when that is clearly smaller."
            : $"Needs ffmpeg, which was not found. Click Install ffmpeg, or run: {FfmpegInstallCommand}";
        FfmpegButton.Visibility = ffmpeg ? Visibility.Collapsed : Visibility.Visible;
    }

    // Says what the graphics card can do. The test encode takes a moment, so it runs in the background.
    async Task UpdateGpuStatusAsync()
    {
        if (!GpuSwitch.IsOn || !SmartVideoSwitch.IsOn || !VideoOptimizer.IsAvailable) { GpuStatusText.Text = ""; return; }
        GpuStatusText.Text = "Checking your graphics card…";
        var codec = _s.VideoCodec;
        var report = await Task.Run(() => VideoOptimizer.CheckGpu(codec));
        if (!GpuSwitch.IsOn) { GpuStatusText.Text = ""; return; }
        GpuStatusText.Text = report.Explain() +
            (report.FfmpegVersion.Length > 0 ? $"\n{report.FfmpegVersion}\n{report.FfmpegPath}" : "");
    }

    async void GpuTestButton_Click(object sender, RoutedEventArgs e)
    {
        VideoOptimizer.ClearGpuCache();
        await UpdateGpuStatusAsync();
    }

    // For a card that the current ffmpeg cannot use (for example an ffmpeg that is newer than the NVIDIA driver):
    // pick a different ffmpeg.exe (its folder must also contain ffprobe.exe).
    async void FfmpegPickButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        picker.FileTypeFilter.Add(".exe");
        if (await picker.PickSingleFileAsync() is not { } file) return;

        var folder = Path.GetDirectoryName(file.Path)!;
        if (!string.Equals(Path.GetFileName(file.Path), "ffmpeg.exe", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(Path.Combine(folder, "ffprobe.exe")))
        {
            VideoStatusText.Text = "Choose ffmpeg.exe from a folder that also contains ffprobe.exe (the bin folder of an ffmpeg download).";
            return;
        }

        _s.FfmpegFolder = folder;
        TinyTools.FfmpegDirectory = folder;
        _s.Save();
        VideoOptimizer.ClearGpuCache();
        UpdateSmartUi();
    }

    const string FfmpegInstallCommand = "winget install \"FFmpeg (Essentials Build)\"";

    async void FfmpegButton_Click(object sender, RoutedEventArgs e) => await InstallFfmpegAsync();

    // Runs the winget command in a visible console, so the user can follow it and accept any prompts.
    async Task InstallFfmpegAsync()
    {
        FfmpegButton.IsEnabled = false;
        VideoStatusText.Text = "Installing ffmpeg… follow the console window, then close it.";
        string? error = null;
        try
        {
            using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c {FfmpegInstallCommand} & pause")
            {
                UseShellExecute = true
            });
            if (process is not null) await process.WaitForExitAsync();
            RefreshPath();
            VideoOptimizer.ClearGpuCache();
        }
        catch (Exception ex)
        {
            error = "Couldn't start the installation: " + ex.Message;
        }
        FfmpegButton.IsEnabled = true;
        UpdateSmartUi();
        if (error is not null) VideoStatusText.Text = error;
        else if (!VideoOptimizer.IsAvailable)
            VideoStatusText.Text = $"ffmpeg still wasn't found. Restart Tiny, or run: {FfmpegInstallCommand}";
    }

    // A running app keeps its old PATH, so read it again to find the newly installed ffmpeg.
    static void RefreshPath()
    {
        var paths = new[]
        {
            Environment.GetEnvironmentVariable("PATH"),
            Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine),
            Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links")
        };
        Environment.SetEnvironmentVariable("PATH", string.Join(Path.PathSeparator,
            paths.SelectMany(p => (p ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)).Distinct()));
    }

    async Task PromptForFfmpegAsync()
    {
        if (_s.HideFfmpegPrompt || VideoOptimizer.IsAvailable) return;
        var dialog = new ContentDialog
        {
            XamlRoot = ((FrameworkElement)Content).XamlRoot,
            Title = "ffmpeg is not installed",
            Content = new TextBlock
            {
                Text = "Tiny needs ffmpeg to make videos smaller. Everything else works without it.",
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = "Install ffmpeg",
            SecondaryButtonText = "Don't show again",
            CloseButtonText = "Not now",
            DefaultButton = ContentDialogButton.Primary
        };
        var choice = await dialog.ShowAsync();
        if (choice == ContentDialogResult.Secondary)
        {
            _s.HideFfmpegPrompt = true;
            _s.Save();
        }
        else if (choice == ContentDialogResult.Primary) await InstallFfmpegAsync();
    }

    void AutoUpdate_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.AutoUpdate = AutoUpdateSwitch.IsOn;
        _s.Save();
        UpdateStatusText.Text = _s.AutoUpdate ? "Update checks are on." : "Update checks are off.";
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
            _s.LastUpdateCheckUtc = DateTime.UtcNow;
            _s.Save();
            if (release is null)
            {
                UpdateStatusText.Text = "Tiny is up to date.";
                return;
            }

            var version = release.Version.ToString();
            UpdateStatusText.Text = $"Tiny {version} is available.";
            // An automatic check stays quiet about a version the user chose to skip; "Check for updates" always shows it.
            if (automatic && string.Equals(_s.SkippedUpdateVersion, version, StringComparison.Ordinal)) return;

            // Always show what's new first. Nothing is downloaded or installed until the user chooses to.
            var dialog = new ContentDialog
            {
                XamlRoot = ((FrameworkElement)Content).XamlRoot,
                Title = $"Tiny {version} is available",
                Content = ChangelogView.Build(release.Notes),
                PrimaryButtonText = "Install update",
                SecondaryButtonText = "Remind me later",
                CloseButtonText = "Skip this version",
                DefaultButton = ContentDialogButton.Primary
            };
            var choice = await dialog.ShowAsync();
            if (choice == ContentDialogResult.Secondary) return;
            if (choice != ContentDialogResult.Primary)
            {
                _s.SkippedUpdateVersion = version;
                _s.Save();
                UpdateStatusText.Text = $"Tiny {version} skipped. \"Check for updates\" still shows it.";
                return;
            }

            UpdateStatusText.Text = $"Downloading Tiny {version}…";
            await TinyUpdater.DownloadAndInstallAsync(release);
            UpdateStatusText.Text = "Update installer started. Tiny will close to finish the update.";
            Application.Current.Exit();
        }
        catch (Exception ex)
        {
            // Being offline is normal: stay quiet for the automatic check, say so for a manual one.
            UpdateStatusText.Text = automatic ? "Couldn't check for updates right now." : "Update failed: " + ex.Message;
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
        _s.SmartPhotos = d.SmartPhotos; _s.SmartAudio = d.SmartAudio; _s.SmartPng = d.SmartPng; _s.SmartExecutables = d.SmartExecutables;
        _s.SkipIncompressible = d.SkipIncompressible; _s.SmartVideo = d.SmartVideo;
        _s.VideoCodec = d.VideoCodec; _s.VideoQuality = d.VideoQuality; _s.VideoSpeed = d.VideoSpeed; _s.UseGpu = d.UseGpu;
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

        var settings = TinySettings.Load();   // snapshot, so changes made while compressing don't matter
        Bar.Value = 0;
        Bar.Visibility = Visibility.Visible;
        Result.IsOpen = false;
        using var cts = new CancellationTokenSource();
        _cts = cts;
        CancelButton.IsEnabled = true;
        CancelButton.Visibility = Visibility.Visible;
        try
        {
            var thumb = _s.IncludePreview ? await GetThumbnailBytesAsync(source) : null;
            var progress = new Progress<double>(v => Bar.Value = v);
            if (settings.SmartVideo && VideoOptimizer.IsVideo(source.Path) && VideoOptimizer.IsAvailable)
                Show(InfoBarSeverity.Informational, "Re-encoding video",
                    "This can take a while, often longer than the video itself. You can cancel at any time.");
            var outcome = await Task.Run(() => TinyCompression.PackAsync(source.Path, dest, settings, thumb, progress, cts.Token));
            var message = TinyCompression.Summarize(outcome, Path.GetFileName(dest), includeSizes: true);

            if (settings.DeleteOriginal)
            {
                if (outcome.ChangesContent)
                    message += ". Original kept, because the archive holds a re-encoded version";
                else if (await Task.Run(() => TinyFile.Verify(dest)))
                {
                    await source.DeleteAsync();
                    message += ". Original removed";
                }
                else message += ". Original kept, because the check failed";
            }
            Show(InfoBarSeverity.Success, "Done", message);
        }
        catch (OperationCanceledException) { Show(InfoBarSeverity.Informational, "Cancelled", "Nothing was changed."); }
        catch (Exception ex) { Show(InfoBarSeverity.Error, "Couldn't compress", ex.Message); }
        finally
        {
            Bar.Visibility = Visibility.Collapsed;
            CancelButton.Visibility = Visibility.Collapsed;
            _cts = null;
        }
    }

    void Cancel_Click(object sender, RoutedEventArgs e)
    {
        CancelButton.IsEnabled = false;
        _cts?.Cancel();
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
