using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using TtsStreamSupporter.Services;

namespace TtsStreamSupporter.ViewModels;

public partial class UpdateTabViewModel : ViewModelBase, IDisposable
{
    private static readonly IBrush SeenBorderLight = Brush.Parse("#3B9B78");
    private static readonly IBrush SeenBorderDark = Brush.Parse("#48B08E");

    private static readonly IBrush UnseenTextLight = Brush.Parse("#1E3A4C");
    private static readonly IBrush UnseenTextDark = Brush.Parse("#D9F2EC");

    private readonly SettingsService _settings;
    private readonly UpdateService _updateService;

    private CancellationTokenSource? _startupCheckCts;
    private CancellationTokenSource? _downloadCts;
    private readonly DispatcherTimer _shimmerTimer;
    private double _shimmerPhase;

    private readonly GradientStop _stop0 = new(Color.Parse("#E0F2FE"), 0.0);
    private readonly GradientStop _stop1 = new(Color.Parse("#DCFCE7"), 0.5);
    private readonly GradientStop _stop2 = new(Color.Parse("#E6EFFE"), 1.0);

    private readonly GradientStop _borderStop0 = new(Color.Parse("#7DD3FC"), 0.0);
    private readonly GradientStop _borderStop1 = new(Color.Parse("#6EE7B7"), 1.0);

    public LinearGradientBrush ShimmerBackgroundBrush { get; }
    public LinearGradientBrush ShimmerBorderBrush { get; }

    public IBrush ShimmerForegroundBrush => ThemePalette.IsDark ? UnseenTextDark : UnseenTextLight;
    public IBrush SeenBorderBrush => ThemePalette.IsDark ? SeenBorderDark : SeenBorderLight;

    [ObservableProperty]
    private BoxShadows _shimmerBoxShadow;

    [ObservableProperty]
    private bool _checkForUpdatesEnabled;

    [ObservableProperty]
    private bool _isUpdateAvailable;

    public string CurrentVersionDisplay => $"v{UpdateService.GetCurrentVersionText()}";

    [ObservableProperty]
    private bool _isChecking;

    [ObservableProperty]
    private bool _hasCheckedOnce;

    [ObservableProperty]
    private string _statusMessage = "Проверка обновлений ещё не выполнялась";

    [ObservableProperty]
    private string _lastCheckedText = string.Empty;

    [ObservableProperty]
    private string _latestVersionText = string.Empty;

    [ObservableProperty]
    private string _releaseTagText = string.Empty;

    [ObservableProperty]
    private string _publishedAtText = string.Empty;

    [ObservableProperty]
    private string _assetSizeText = string.Empty;

    [ObservableProperty]
    private string _changelogText = string.Empty;

    [ObservableProperty]
    private bool _canDirectDownload;

    [ObservableProperty]
    private bool _isDownloading;

    [ObservableProperty]
    private double _downloadProgressValue;

    [ObservableProperty]
    private string _downloadStatusText = string.Empty;

    private UpdateReleaseInfo? _latestRelease;

    public UpdateTabViewModel(SettingsService settings, UpdateService updateService)
    {
        _settings = settings;
        _updateService = updateService;

        ShimmerBackgroundBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
            GradientStops = new GradientStops { _stop0, _stop1, _stop2 }
        };

        ShimmerBorderBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
            GradientStops = new GradientStops { _borderStop0, _borderStop1 }
        };

        _shimmerTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(65)
        };
        _shimmerTimer.Tick += OnShimmerTick;

        UpdateShimmerFrame();

        ThemePalette.ThemeChanged += () =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                OnPropertyChanged(nameof(ShimmerForegroundBrush));
                OnPropertyChanged(nameof(SeenBorderBrush));
                UpdateShimmerFrame();
            });
        };

        _checkForUpdatesEnabled = _settings.Settings.CheckForUpdatesEnabled;

        if (_checkForUpdatesEnabled)
        {
            RunStartupCheck();
        }
        else
        {
            StatusMessage = "Проверка обновлений при запуске отключена";
        }
    }

    partial void OnCheckForUpdatesEnabledChanged(bool value)
    {
        _settings.Settings.CheckForUpdatesEnabled = value;
        _ = _settings.DelayedSave();

        if (value)
        {
            _ = CheckNowAsync();
        }
        else
        {
            CancelStartupCheck();
            IsUpdateAvailable = false;
            SyncShimmerTimerState();
            StatusMessage = "Проверка обновлений при запуске отключена";
        }
    }

    partial void OnIsUpdateAvailableChanged(bool value)
    {
        SyncShimmerTimerState();
    }

    private void SyncShimmerTimerState()
    {
        if (IsUpdateAvailable)
        {
            UpdateShimmerFrame();
            if (!_shimmerTimer.IsEnabled)
                _shimmerTimer.Start();
        }
        else
        {
            if (_shimmerTimer.IsEnabled)
                _shimmerTimer.Stop();
        }
    }

    private void OnShimmerTick(object? sender, EventArgs e)
    {
        _shimmerPhase += 0.055;
        if (_shimmerPhase > Math.PI * 200)
            _shimmerPhase -= Math.PI * 200;

        UpdateShimmerFrame();
    }

    private void UpdateShimmerFrame()
    {
        double w0 = 0.5 + 0.5 * Math.Sin(_shimmerPhase);
        double w1 = 0.5 + 0.5 * Math.Sin(_shimmerPhase + 2.1);
        double w2 = 0.5 + 0.5 * Math.Sin(_shimmerPhase + 4.2);

        if (ThemePalette.IsDark)
        {
            // Спокойные приглушённые тёмные оттенки (мятно-сланцевый <-> сине-сланцевый)
            var bgA = Color.FromRgb(31, 56, 54);   // #1F3836
            var bgB = Color.FromRgb(34, 52, 72);   // #223448
            _stop0.Color = LerpColor(bgA, bgB, w0);
            _stop1.Color = LerpColor(bgA, bgB, w1);
            _stop2.Color = LerpColor(bgA, bgB, w2);

            var bdA = Color.FromRgb(72, 176, 142); // #48B08E
            var bdB = Color.FromRgb(86, 156, 204); // #569CCC
            _borderStop0.Color = LerpColor(bdA, bdB, w0);
            _borderStop1.Color = LerpColor(bdA, bdB, w2);

            byte alpha = (byte)(35 + 28 * w1);
            ShimmerBoxShadow = new BoxShadows(new BoxShadow
            {
                OffsetX = 0,
                OffsetY = 0,
                Blur = 5,
                Spread = 0,
                Color = Color.FromArgb(alpha, 72, 176, 142)
            });
        }
        else
        {
            // Мягкие пастельные светлые оттенки (нежно-мятный <-> нежно-голубой)
            var bgA = Color.FromRgb(223, 243, 234); // #DFF3EA
            var bgB = Color.FromRgb(222, 236, 250); // #DEECFA
            _stop0.Color = LerpColor(bgA, bgB, w0);
            _stop1.Color = LerpColor(bgA, bgB, w1);
            _stop2.Color = LerpColor(bgA, bgB, w2);

            var bdA = Color.FromRgb(94, 186, 152);  // #5EBA98
            var bdB = Color.FromRgb(108, 170, 224); // #6CAAE0
            _borderStop0.Color = LerpColor(bdA, bdB, w0);
            _borderStop1.Color = LerpColor(bdA, bdB, w2);

            byte alpha = (byte)(28 + 24 * w1);
            ShimmerBoxShadow = new BoxShadows(new BoxShadow
            {
                OffsetX = 0,
                OffsetY = 0,
                Blur = 4,
                Spread = 0,
                Color = Color.FromArgb(alpha, 94, 186, 152)
            });
        }
    }

    private static Color LerpColor(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        byte r = (byte)Math.Round(a.R + (b.R - a.R) * t);
        byte g = (byte)Math.Round(a.G + (b.G - a.G) * t);
        byte bl = (byte)Math.Round(a.B + (b.B - a.B) * t);
        return Color.FromRgb(r, g, bl);
    }

    private void RunStartupCheck()
    {
        CancelStartupCheck();
        _startupCheckCts = new CancellationTokenSource();
        var ct = _startupCheckCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1500, ct);
                if (!ct.IsCancellationRequested)
                {
                    await Dispatcher.UIThread.InvokeAsync(() => CheckNowAsync());
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, ct);
    }

    private void CancelStartupCheck()
    {
        try
        {
            _startupCheckCts?.Cancel();
            _startupCheckCts?.Dispose();
        }
        catch { }
        _startupCheckCts = null;
    }

    [RelayCommand]
    public async Task CheckNowAsync()
    {
        if (IsChecking)
            return;

        IsChecking = true;
        StatusMessage = "Проверка наличия обновлений на GitHub...";

        try
        {
            var info = await _updateService.CheckForUpdatesAsync();
            LastCheckedText = $"Последняя проверка: {DateTime.Now:HH:mm:ss}";

            if (info == null)
            {
                IsUpdateAvailable = false;
                HasCheckedOnce = true;
                StatusMessage = "Релизы на GitHub не найдены";
                return;
            }

            _latestRelease = info;

            LatestVersionText = $"v{info.VersionDisplay}";
            ReleaseTagText = string.IsNullOrWhiteSpace(info.ReleaseName) ? info.TagName : info.ReleaseName;
            PublishedAtText = info.PublishedAt.HasValue
                ? $"Опубликовано: {info.PublishedAt.Value:dd.MM.yyyy HH:mm}"
                : string.Empty;
            AssetSizeText = info.AssetSizeBytes > 0
                ? $"Размер: {info.AssetSizeBytes / (1024.0 * 1024.0):F1} МБ ({info.AssetName})"
                : string.Empty;
            ChangelogText = info.Changelog;
            CanDirectDownload = !string.IsNullOrWhiteSpace(info.DownloadUrl);
            HasCheckedOnce = true;

            if (info.IsUpdateAvailable)
            {
                IsUpdateAvailable = true;
                StatusMessage = $"Доступна новая версия: v{info.VersionDisplay} (у вас {CurrentVersionDisplay})";
                Log.Information("[Система] Найдена новая версия программы на GitHub: v{Latest} (текущая {Current})",
                    info.VersionDisplay, UpdateService.GetCurrentVersionText());
            }
            else
            {
                IsUpdateAvailable = false;
                StatusMessage = $"У вас установлена актуальная версия ({CurrentVersionDisplay})";
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[Система] Не удалось проверить обновления на GitHub");
            StatusMessage = $"Ошибка проверки обновлений: {ex.Message}";
        }
        finally
        {
            IsChecking = false;
        }
    }

    [RelayCommand]
    private async Task DownloadAndInstallAsync()
    {
        if (_latestRelease == null || IsDownloading)
            return;

        if (string.IsNullOrWhiteSpace(_latestRelease.DownloadUrl))
        {
            OpenReleasesPage();
            return;
        }

        IsDownloading = true;
        DownloadProgressValue = 0;
        DownloadStatusText = "Подготовка к загрузке обновления...";
        _downloadCts = new CancellationTokenSource();

        var progress = new Progress<UpdateDownloadProgress>(p =>
        {
            DownloadProgressValue = p.Percentage;
            if (p.TotalBytes > 0)
            {
                double dlMb = p.DownloadedBytes / (1024.0 * 1024.0);
                double totMb = p.TotalBytes / (1024.0 * 1024.0);
                DownloadStatusText = $"Скачивание: {dlMb:F1} / {totMb:F1} МБ ({p.Percentage:F0}%)";
            }
            else
            {
                double dlMb = p.DownloadedBytes / (1024.0 * 1024.0);
                DownloadStatusText = $"Скачано: {dlMb:F1} МБ";
            }
        });

        try
        {
            await _updateService.DownloadAndInstallAsync(_latestRelease, progress, _downloadCts.Token);
            DownloadStatusText = "Загрузка завершена! Перезапуск программы...";
        }
        catch (OperationCanceledException)
        {
            DownloadStatusText = "Загрузка обновления отменена";
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[Система] Ошибка при скачивании и установке обновления");
            DownloadStatusText = $"Ошибка обновления: {ex.Message}";
        }
        finally
        {
            IsDownloading = false;
            _downloadCts?.Dispose();
            _downloadCts = null;
        }
    }

    [RelayCommand]
    private void CancelDownload()
    {
        try
        {
            _downloadCts?.Cancel();
        }
        catch { }
    }

    [RelayCommand]
    private void OpenReleasesPage()
    {
        string url = _latestRelease?.HtmlUrl ?? UpdateService.ReleasesPageUrl;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Не удалось открыть страницу релизов {Url}", url);
        }
    }

    public void Dispose()
    {
        if (_shimmerTimer.IsEnabled)
            _shimmerTimer.Stop();
        CancelStartupCheck();
        try { _downloadCts?.Cancel(); _downloadCts?.Dispose(); } catch { }
    }
}
