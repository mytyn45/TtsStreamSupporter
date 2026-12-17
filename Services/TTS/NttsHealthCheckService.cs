using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace TtsStreamSupporter.Services;

/// <summary>
/// Сервис мониторинга доступности серверов NTTS.
/// Поддерживает:
/// 1. Регулярный фоновый опрос раз в минуту (если включена опция в настройках).
/// 2. Аварийный режим при сбое обоих серверов (отключение NTTS, опрос каждые 10 сек с авто-включением).
/// 3. Постоянное отображение статуса серверов в нижней части окна.
/// </summary>
public partial class NttsHealthCheckService : ObservableObject, IDisposable
{
    private enum VisualStateKind { Gray, Green, Orange, Red }

    private static readonly IBrush GreenBgLight = Brush.Parse("#E8F5E9");
    private static readonly IBrush GreenBorder = Brush.Parse("#4CAF50");
    private static readonly IBrush GreenFgLight = Brush.Parse("#2E7D32");
    private static readonly IBrush GreenBgDark = Brush.Parse("#1B3324");
    private static readonly IBrush GreenFgDark = Brush.Parse("#81C784");

    private static readonly IBrush OrangeBgLight = Brush.Parse("#FFF3E0");
    private static readonly IBrush OrangeBorder = Brush.Parse("#FF9800");
    private static readonly IBrush OrangeFgLight = Brush.Parse("#E65100");
    private static readonly IBrush OrangeBgDark = Brush.Parse("#3B2A14");
    private static readonly IBrush OrangeFgDark = Brush.Parse("#FFB74D");

    private static readonly IBrush RedBgLight = Brush.Parse("#FFEBEE");
    private static readonly IBrush RedBorder = Brush.Parse("#EF5350");
    private static readonly IBrush RedFgLight = Brush.Parse("#C62828");
    private static readonly IBrush RedBgDark = Brush.Parse("#3B1C20");
    private static readonly IBrush RedFgDark = Brush.Parse("#EF9A9A");

    private static readonly IBrush GrayBgLight = Brush.Parse("#F5F5F5");
    private static readonly IBrush GrayBorderLight = Brush.Parse("#BDBDBD");
    private static readonly IBrush GrayFgLight = Brush.Parse("#616161");
    private static readonly IBrush GrayBgDark = Brush.Parse("#262B35");
    private static readonly IBrush GrayBorderDark = Brush.Parse("#4A5568");
    private static readonly IBrush GrayFgDark = Brush.Parse("#A0AEC0");

    private VisualStateKind _currentVisualKind = VisualStateKind.Gray;

    private readonly SettingsService _settings;
    private readonly object _lock = new();

    private CancellationTokenSource? _periodicCts;
    private CancellationTokenSource? _emergencyCts;

    private static readonly HttpClient PrimaryHttpClient = new()
    {
        BaseAddress = new Uri("https://nttsfuckrkn.fdev.team"),
        Timeout = TimeSpan.FromSeconds(4)
    };

    private static readonly HttpClient FallbackHttpClient = new()
    {
        BaseAddress = new Uri("https://ntts.fdev.team"),
        Timeout = TimeSpan.FromSeconds(4)
    };

    [ObservableProperty]
    private bool _isStatusVisible;

    [ObservableProperty]
    private string _statusText = "NTTS: проверка связи...";

    [ObservableProperty]
    private string _statusIcon = "🔄";

    [ObservableProperty]
    private IBrush _statusBackgroundBrush = GrayBgLight;

    [ObservableProperty]
    private IBrush _statusBorderBrush = GrayBorderLight;

    [ObservableProperty]
    private IBrush _statusForegroundBrush = GrayFgLight;

    [ObservableProperty]
    private bool _isEmergencyActive;

    [ObservableProperty]
    private int _secondsUntilNextEmergencyPing = 10;

    [ObservableProperty]
    private bool _isCheckingNow;

    /// <summary>
    /// Запрос на изменение состояния чекбокса NTTS (вызывается из сервиса на UI-потоке)
    /// </summary>
    public event Action<bool>? RequestSetNttsEnabled;

    /// <summary>
    /// Запрос на переключение активного сервера (основной/запасной)
    /// </summary>
    public event Action<bool>? RequestSetFallbackServer;

    public NttsHealthCheckService(SettingsService settings)
    {
        _settings = settings;
        ApplyVisualBrushes(VisualStateKind.Gray);

        ThemePalette.ThemeChanged += () =>
        {
            Dispatcher.UIThread.Post(() => ApplyVisualBrushes(_currentVisualKind));
        };

        // Пингуем серверы NTTS только если сам движок NTTS включён и включён периодический пинг
        if (_settings.Settings.CheckBoxNttsVoicesIsEnabled && _settings.Settings.NttsPeriodicPingEnabled)
        {
            StartPeriodicPingLoop();
        }
    }

    /// <summary>
    /// Включает или выключает периодический пинг серверов (раз в минуту).
    /// </summary>
    public void SetPeriodicPingEnabled(bool enabled)
    {
        UpdatePingLoopState();
    }

    /// <summary>
    /// Синхронизирует состояние периодического пинга с настройками включения NTTS и периодической проверки.
    /// </summary>
    public void UpdatePingLoopState()
    {
        lock (_lock)
        {
            bool shouldPing = _settings.Settings.CheckBoxNttsVoicesIsEnabled &&
                              _settings.Settings.NttsPeriodicPingEnabled;

            if (shouldPing)
            {
                StartPeriodicPingLoop();
            }
            else
            {
                StopPeriodicPingLoop();
            }
        }
    }

    private void StartPeriodicPingLoop()
    {
        lock (_lock)
        {
            _periodicCts?.Cancel();
            _periodicCts?.Dispose();
            _periodicCts = new CancellationTokenSource();

            IsStatusVisible = true;
            _ = RunPeriodicPingLoopAsync(_periodicCts.Token);
        }
    }

    private void StopPeriodicPingLoop()
    {
        lock (_lock)
        {
            _periodicCts?.Cancel();
            _periodicCts?.Dispose();
            _periodicCts = null;

            if (!IsEmergencyActive)
            {
                IsStatusVisible = false;
            }
        }
    }

    private async Task RunPeriodicPingLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                // Не запускаем обычный опрос, если сейчас активен аварийный режим
                if (!IsEmergencyActive)
                {
                    await PerformHealthCheckAndUpdateStatusAsync(ct);
                }

                // Ждём 60 секунд до следующего опроса
                await Task.Delay(TimeSpan.FromSeconds(60), ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Штатная отмена
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Ошибка в фоновом периодическом пинге NTTS");
        }
    }

    /// <summary>
    /// Выполняет немедленную проверку доступности серверов NTTS по клику пользователя
    /// </summary>
    [RelayCommand]
    private async Task CheckNowAsync()
    {
        if (IsCheckingNow)
            return;

        IsCheckingNow = true;
        try
        {
            if (!IsEmergencyActive)
            {
                StatusIcon = "🔄";
                StatusText = "NTTS: проверка связи...";
                ApplyVisualBrushes(VisualStateKind.Gray);
            }

            var (primaryOk, fallbackOk) = await CheckBothServersAsync(CancellationToken.None);

            Dispatcher.UIThread.Post(() =>
            {
                if (IsEmergencyActive)
                {
                    if (primaryOk || fallbackOk)
                    {
                        if (!primaryOk && fallbackOk)
                            RequestSetFallbackServer?.Invoke(true);
                        else if (primaryOk)
                            RequestSetFallbackServer?.Invoke(false);

                        RequestSetNttsEnabled?.Invoke(true);
                        CancelTemporaryDisable();
                    }
                    UpdateStatusDisplay(primaryOk, fallbackOk);
                }
                else
                {
                    TryAutoSwitchServer(primaryOk, fallbackOk);
                    UpdateStatusDisplay(primaryOk, fallbackOk);
                }
            });
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Не удалось выполнить ручную проверку серверов NTTS");
        }
        finally
        {
            IsCheckingNow = false;
        }
    }

    /// <summary>
    /// Выполняет один опрос серверов и обновляет плашку статуса
    /// </summary>
    public async Task PerformHealthCheckAndUpdateStatusAsync(CancellationToken ct = default)
    {
        try
        {
            var (primaryOk, fallbackOk) = await CheckBothServersAsync(ct);

            Dispatcher.UIThread.Post(() =>
            {
                if (IsEmergencyActive)
                    return; // В аварийном режиме статус управляется его циклом

                TryAutoSwitchServer(primaryOk, fallbackOk);
                UpdateStatusDisplay(primaryOk, fallbackOk);
            });
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Не удалось выполнить проверку серверов NTTS");
        }
    }

    private void TryAutoSwitchServer(bool primaryOk, bool fallbackOk)
    {
        if (!_settings.Settings.NttsAutoSwitchServerOnPing ||
            !_settings.Settings.CheckBoxNttsVoicesIsEnabled)
        {
            return;
        }

        bool usingFallback = _settings.Settings.NttsUseFallbackServer;
        if (!usingFallback && !primaryOk && fallbackOk)
        {
            Log.Warning("NTTS: основной сервер не отвечает на пинг, автоматически переключаемся на запасной (ntts.fdev.team).");
            RequestSetFallbackServer?.Invoke(true);
        }
        else if (usingFallback && primaryOk && !fallbackOk)
        {
            Log.Warning("NTTS: запасной сервер не отвечает на пинг, автоматически переключаемся на основной (nttsfuckrkn.fdev.team).");
            RequestSetFallbackServer?.Invoke(false);
        }
    }

    private void UpdateStatusDisplay(bool primaryOk, bool fallbackOk)
    {
        IsStatusVisible = (_settings.Settings.CheckBoxNttsVoicesIsEnabled && _settings.Settings.NttsPeriodicPingEnabled)
                          || IsEmergencyActive;

        if (primaryOk && fallbackOk)
        {
            StatusIcon = "✔";
            StatusText = "NTTS: основной ✔, запасной ✔";
            ApplyVisualBrushes(VisualStateKind.Green);
        }
        else if (primaryOk && !fallbackOk)
        {
            StatusIcon = "⚠";
            StatusText = "NTTS: основной ✔, запасной ❌";
            ApplyVisualBrushes(VisualStateKind.Orange);
        }
        else if (!primaryOk && fallbackOk)
        {
            StatusIcon = "⚠";
            StatusText = "NTTS: основной ❌, запасной ✔";
            ApplyVisualBrushes(VisualStateKind.Orange);
        }
        else
        {
            StatusIcon = "❌";
            StatusText = "NTTS: оба сервера недоступны ❌";
            ApplyVisualBrushes(VisualStateKind.Red);
        }
    }

    private void ApplyVisualBrushes(VisualStateKind kind)
    {
        _currentVisualKind = kind;
        bool dark = ThemePalette.IsDark;

        switch (kind)
        {
            case VisualStateKind.Green:
                StatusBackgroundBrush = dark ? GreenBgDark : GreenBgLight;
                StatusBorderBrush = GreenBorder;
                StatusForegroundBrush = dark ? GreenFgDark : GreenFgLight;
                break;
            case VisualStateKind.Orange:
                StatusBackgroundBrush = dark ? OrangeBgDark : OrangeBgLight;
                StatusBorderBrush = OrangeBorder;
                StatusForegroundBrush = dark ? OrangeFgDark : OrangeFgLight;
                break;
            case VisualStateKind.Red:
                StatusBackgroundBrush = dark ? RedBgDark : RedBgLight;
                StatusBorderBrush = RedBorder;
                StatusForegroundBrush = dark ? RedFgDark : RedFgLight;
                break;
            default:
                StatusBackgroundBrush = dark ? GrayBgDark : GrayBgLight;
                StatusBorderBrush = dark ? GrayBorderDark : GrayBorderLight;
                StatusForegroundBrush = dark ? GrayFgDark : GrayFgLight;
                break;
        }
    }

    /// <summary>
    /// Вызывается при сбое обоих NTTS серверов во время генерации речи.
    /// Переключает систему в аварийный режим с учащенным опросом (раз в 10 сек).
    /// </summary>
    public void NotifyBothServersFailed()
    {
        if (!_settings.Settings.NttsAutoDisableOnFailure)
        {
            Log.Debug("NTTS: авто-отключение при сбое выключено в настройках.");
            return;
        }

        lock (_lock)
        {
            if (IsEmergencyActive)
                return;

            IsEmergencyActive = true;
            IsStatusVisible = true;
            SecondsUntilNextEmergencyPing = 10;

            StatusIcon = "🔄";
            StatusText = "NTTS: серверы не отвечают! Пинг через 10 с...";
            ApplyVisualBrushes(VisualStateKind.Orange);

            _emergencyCts?.Cancel();
            _emergencyCts?.Dispose();
            _emergencyCts = new CancellationTokenSource();
        }

        Log.Warning("NTTS: оба сервера недоступны! Временно отключаем NTTS и запускаем проверку связи каждые 10 сек.");

        Dispatcher.UIThread.Post(() =>
        {
            RequestSetNttsEnabled?.Invoke(false);
        });

        _ = RunEmergencyPingLoopAsync(_emergencyCts.Token);
    }

    /// <summary>
    /// Прерывает режим аварийного отключения (например, если пользователь вручную включил/выключил галочку)
    /// </summary>
    public void CancelTemporaryDisable()
    {
        lock (_lock)
        {
            if (!IsEmergencyActive)
                return;

            _emergencyCts?.Cancel();
            _emergencyCts?.Dispose();
            _emergencyCts = null;
            IsEmergencyActive = false;

            Dispatcher.UIThread.Post(() =>
            {
                if (_settings.Settings.NttsPeriodicPingEnabled)
                {
                    _ = PerformHealthCheckAndUpdateStatusAsync();
                }
                else
                {
                    IsStatusVisible = false;
                }
            });
        }

        Log.Information("NTTS: аварийный пинг серверов отменен.");
    }

    private async Task RunEmergencyPingLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                // 10-секундный обратный отсчет
                for (int sec = 10; sec > 0; sec--)
                {
                    int currentSec = sec;
                    Dispatcher.UIThread.Post(() =>
                    {
                        SecondsUntilNextEmergencyPing = currentSec;
                        StatusIcon = "🔄";
                        StatusText = $"NTTS: серверы не отвечают! Пинг через {currentSec} с...";
                    });

                    await Task.Delay(1000, ct);
                }

                Dispatcher.UIThread.Post(() =>
                {
                    StatusText = "NTTS: проверка связи с серверами...";
                });

                var (primaryOk, fallbackOk) = await CheckBothServersAsync(ct);

                if (primaryOk || fallbackOk)
                {
                    string recoveredHost = primaryOk ? "nttsfuckrkn.fdev.team (основной)" : "ntts.fdev.team (запасной)";
                    Log.Information("NTTS: сервер {Host} снова доступен! Восстанавливаем работу NTTS.", recoveredHost);

                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!primaryOk && fallbackOk)
                        {
                            RequestSetFallbackServer?.Invoke(true);
                        }
                        else if (primaryOk)
                        {
                            RequestSetFallbackServer?.Invoke(false);
                        }

                        // Включаем обратно галочку NTTS
                        RequestSetNttsEnabled?.Invoke(true);

                        IsEmergencyActive = false;
                        UpdateStatusDisplay(primaryOk, fallbackOk);
                    });

                    lock (_lock)
                    {
                        _emergencyCts?.Dispose();
                        _emergencyCts = null;
                    }

                    return;
                }

                Log.Debug("NTTS: серверы по-прежнему не отвечают, следующий пинг через 10 сек.");
            }
        }
        catch (OperationCanceledException)
        {
            // Штатная отмена
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Ошибка в аварийном цикле проверки NTTS");
            Dispatcher.UIThread.Post(() =>
            {
                IsEmergencyActive = false;
                if (!_settings.Settings.NttsPeriodicPingEnabled)
                    IsStatusVisible = false;
            });
        }
    }

    private static async Task<(bool primaryOk, bool fallbackOk)> CheckBothServersAsync(CancellationToken ct)
    {
        var primaryTask = PingServerAsync(PrimaryHttpClient, ct);
        var fallbackTask = PingServerAsync(FallbackHttpClient, ct);

        await Task.WhenAll(primaryTask, fallbackTask);

        return (primaryTask.Result, fallbackTask.Result);
    }

    private static async Task<bool> PingServerAsync(HttpClient client, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(4));

            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/tts/speakers");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);

            int statusCode = (int)response.StatusCode;
            return statusCode is >= 200 and < 500;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        _periodicCts?.Cancel();
        _periodicCts?.Dispose();
        _periodicCts = null;

        _emergencyCts?.Cancel();
        _emergencyCts?.Dispose();
        _emergencyCts = null;
    }
}
