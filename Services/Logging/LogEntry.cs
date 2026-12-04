using System;
using Avalonia;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog.Events;

namespace TtsStreamSupporter.Services;

public enum LogSourceService
{
    General,
    Twitch,
    GoodGame,
    Kick,
    Bluestar
}

public class LogEntry : ObservableObject
{
    // =========================================================
    // БЕЙДЖИ СЕРВИСОВ
    // =========================================================

    private static readonly IBrush TwitchBackground = Brush.Parse("#9146FF");
    private static readonly IBrush GoodGameBackground = Brush.Parse("#233056");
    private static readonly IBrush KickBackground = Brush.Parse("#00E701");
    private static readonly IBrush KickForeground = Brushes.Black;

    private static readonly IBrush BluestarBackground = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
        GradientStops = new GradientStops
        {
            new GradientStop(Color.Parse("#1E88E5"), 0.0),
            new GradientStop(Color.Parse("#1E88E5"), 0.5),
            new GradientStop(Color.Parse("#FF8C00"), 0.5),
            new GradientStop(Color.Parse("#FF8C00"), 1.0)
        }
    };

    private static readonly IBrush GeneralBackground = Brush.Parse("#6C757D");

    // =========================================================
    // ЦВЕТА УРОВНЕЙ ЛОГОВ (СВЕТЛАЯ И ТЁМНАЯ ТЕМА)
    // =========================================================

    // Важные (Warning) - Жёлтый / Янтарный
    private static readonly IBrush WarningRowBgLight = Brush.Parse("#FFFDE7");
    private static readonly IBrush WarningRowBorderLight = Brush.Parse("#FBC02D");
    private static readonly IBrush WarningTextFgLight = Brush.Parse("#78350F");

    private static readonly IBrush WarningRowBgDark = Brush.Parse("#382E14");
    private static readonly IBrush WarningRowBorderDark = Brush.Parse("#D97706");
    private static readonly IBrush WarningTextFgDark = Brush.Parse("#FDE68A");

    private static readonly IBrush WarningBadgeBackground = Brush.Parse("#F59E0B");
    private static readonly IBrush WarningBadgeForeground = Brushes.White;

    // Критические (Error / Fatal) - Красный
    private static readonly IBrush ErrorRowBgLight = Brush.Parse("#FFEBEE");
    private static readonly IBrush ErrorRowBorderLight = Brush.Parse("#EF5350");
    private static readonly IBrush ErrorTextFgLight = Brush.Parse("#991B1B");

    private static readonly IBrush ErrorRowBgDark = Brush.Parse("#3B1A1E");
    private static readonly IBrush ErrorRowBorderDark = Brush.Parse("#DC2626");
    private static readonly IBrush ErrorTextFgDark = Brush.Parse("#FCA5A5");

    private static readonly IBrush ErrorBadgeBackground = Brush.Parse("#DC2626");
    private static readonly IBrush ErrorBadgeForeground = Brushes.White;

    // Обычные (Information / Debug / Verbose)
    private static readonly IBrush NormalRowBackground = Brushes.Transparent;
    private static readonly IBrush NormalRowBorderLight = Brush.Parse("#E5E7EB");
    private static readonly IBrush NormalTextFgLight = Brush.Parse("#1F2937");
    private static readonly IBrush NormalBadgeBgLight = Brush.Parse("#E5E7EB");
    private static readonly IBrush NormalBadgeFgLight = Brush.Parse("#4B5563");

    private static readonly IBrush NormalRowBorderDark = Brush.Parse("#323846");
    private static readonly IBrush NormalTextFgDark = Brush.Parse("#E5E7EB");
    private static readonly IBrush NormalBadgeBgDark = Brush.Parse("#343B4A");
    private static readonly IBrush NormalBadgeFgDark = Brush.Parse("#CBD5E1");

    public DateTime Timestamp { get; init; } = DateTime.Now;
    public LogEventLevel Level { get; init; } = LogEventLevel.Information;
    public LogSourceService Service { get; init; } = LogSourceService.General;
    public string Message { get; init; } = string.Empty;
    public Exception? Exception { get; init; }

    public string TimeText => Timestamp.ToString("HH:mm:ss");

    public string ServiceName => Service switch
    {
        LogSourceService.Twitch => "Twitch",
        LogSourceService.GoodGame => "GoodGame",
        LogSourceService.Kick => "Kick",
        LogSourceService.Bluestar => "Bluestar",
        _ => "Система"
    };

    public string LevelText => Level switch
    {
        LogEventLevel.Fatal => "КРИТ",
        LogEventLevel.Error => "ОШИБКА",
        LogEventLevel.Warning => "ВАЖНО",
        LogEventLevel.Debug => "DEBUG",
        LogEventLevel.Verbose => "TRACE",
        _ => "ИНФО"
    };

    public IBrush ServiceBackground => Service switch
    {
        LogSourceService.Twitch => TwitchBackground,
        LogSourceService.GoodGame => GoodGameBackground,
        LogSourceService.Kick => KickBackground,
        LogSourceService.Bluestar => BluestarBackground,
        _ => GeneralBackground
    };

    public IBrush ServiceForeground => Service switch
    {
        LogSourceService.Kick => KickForeground,
        _ => Brushes.White
    };

    public IBrush RowBackground => Level switch
    {
        LogEventLevel.Fatal or LogEventLevel.Error => ThemePalette.IsDark ? ErrorRowBgDark : ErrorRowBgLight,
        LogEventLevel.Warning => ThemePalette.IsDark ? WarningRowBgDark : WarningRowBgLight,
        _ => NormalRowBackground
    };

    public IBrush RowBorderBrush => Level switch
    {
        LogEventLevel.Fatal or LogEventLevel.Error => ThemePalette.IsDark ? ErrorRowBorderDark : ErrorRowBorderLight,
        LogEventLevel.Warning => ThemePalette.IsDark ? WarningRowBorderDark : WarningRowBorderLight,
        _ => ThemePalette.IsDark ? NormalRowBorderDark : NormalRowBorderLight
    };

    public IBrush TextForeground => Level switch
    {
        LogEventLevel.Fatal or LogEventLevel.Error => ThemePalette.IsDark ? ErrorTextFgDark : ErrorTextFgLight,
        LogEventLevel.Warning => ThemePalette.IsDark ? WarningTextFgDark : WarningTextFgLight,
        _ => ThemePalette.IsDark ? NormalTextFgDark : NormalTextFgLight
    };

    public IBrush LevelBadgeBackground => Level switch
    {
        LogEventLevel.Fatal or LogEventLevel.Error => ErrorBadgeBackground,
        LogEventLevel.Warning => WarningBadgeBackground,
        _ => ThemePalette.IsDark ? NormalBadgeBgDark : NormalBadgeBgLight
    };

    public IBrush LevelBadgeForeground => Level switch
    {
        LogEventLevel.Fatal or LogEventLevel.Error => ErrorBadgeForeground,
        LogEventLevel.Warning => WarningBadgeForeground,
        _ => ThemePalette.IsDark ? NormalBadgeFgDark : NormalBadgeFgLight
    };

    public void RefreshTheme()
    {
        OnPropertyChanged(nameof(RowBackground));
        OnPropertyChanged(nameof(RowBorderBrush));
        OnPropertyChanged(nameof(TextForeground));
        OnPropertyChanged(nameof(LevelBadgeBackground));
        OnPropertyChanged(nameof(LevelBadgeForeground));
    }

    public static LogSourceService DetectService(string message, LogEvent? logEvent = null)
    {
        if (logEvent != null && logEvent.Properties.TryGetValue("Service", out var propVal))
        {
            string cleanProp = propVal.ToString().Trim('"', '\'');
            if (Enum.TryParse<LogSourceService>(cleanProp, true, out var svc))
                return svc;
        }

        if (message.Contains("[Twitch]", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Twitch", StringComparison.OrdinalIgnoreCase))
        {
            return LogSourceService.Twitch;
        }

        if (message.Contains("[GoodGame]", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("GoodGame", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Гудгейм", StringComparison.OrdinalIgnoreCase))
        {
            return LogSourceService.GoodGame;
        }

        if (message.Contains("[Kick]", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Kick", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Pusher", StringComparison.OrdinalIgnoreCase))
        {
            return LogSourceService.Kick;
        }

        if (message.Contains("[Bluestar]", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Bluestar", StringComparison.OrdinalIgnoreCase))
        {
            return LogSourceService.Bluestar;
        }

        return LogSourceService.General;
    }
}
