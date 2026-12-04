using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using TtsStreamSupporter.Services;

namespace TtsStreamSupporter.Models;

/// <summary>
/// Настройки одного голоса (SAPI, Piper или NTTS) для индивидуальных привязок.
/// </summary>
public partial class IndividualVoiceSettings : ObservableObject
{
    private static readonly IBrush SapiRowBgLight = Brush.Parse("#F0F7FF");
    private static readonly IBrush SapiRowBorderLight = Brush.Parse("#BBDEFB");
    private static readonly IBrush SapiRowBgDark = Brush.Parse("#1A2738");
    private static readonly IBrush SapiRowBorderDark = Brush.Parse("#2B4C7E");
    private static readonly IBrush SapiBadgeBg = Brush.Parse("#1976D2");

    private static readonly IBrush PiperRowBgLight = Brush.Parse("#F1F8E9");
    private static readonly IBrush PiperRowBorderLight = Brush.Parse("#C5E1A5");
    private static readonly IBrush PiperRowBgDark = Brush.Parse("#1E2E22");
    private static readonly IBrush PiperRowBorderDark = Brush.Parse("#386641");
    private static readonly IBrush PiperBadgeBg = Brush.Parse("#388E3C");

    private static readonly IBrush NttsRowBgLight = Brush.Parse("#F3E5F5");
    private static readonly IBrush NttsRowBorderLight = Brush.Parse("#CE93D8");
    private static readonly IBrush NttsRowBgDark = Brush.Parse("#2B1F36");
    private static readonly IBrush NttsRowBorderDark = Brush.Parse("#6A3B82");
    private static readonly IBrush NttsBadgeBg = Brush.Parse("#7B1FA2");

    [ObservableProperty]
    private string _name = "";

    [ObservableProperty]
    private int _volume = 100;

    [ObservableProperty]
    private int _speed = 0;

    [ObservableProperty]
    private bool _isEnabled = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EngineRowBackground))]
    [NotifyPropertyChangedFor(nameof(EngineRowBorderBrush))]
    [NotifyPropertyChangedFor(nameof(EngineBadgeBackground))]
    private string _engine = "SAPI";

    public IBrush EngineRowBackground => Engine switch
    {
        "Piper" => ThemePalette.IsDark ? PiperRowBgDark : PiperRowBgLight,
        "NTTS" => ThemePalette.IsDark ? NttsRowBgDark : NttsRowBgLight,
        _ => ThemePalette.IsDark ? SapiRowBgDark : SapiRowBgLight
    };

    public IBrush EngineRowBorderBrush => Engine switch
    {
        "Piper" => ThemePalette.IsDark ? PiperRowBorderDark : PiperRowBorderLight,
        "NTTS" => ThemePalette.IsDark ? NttsRowBorderDark : NttsRowBorderLight,
        _ => ThemePalette.IsDark ? SapiRowBorderDark : SapiRowBorderLight
    };

    public IBrush EngineBadgeBackground => Engine switch
    {
        "Piper" => PiperBadgeBg,
        "NTTS" => NttsBadgeBg,
        _ => SapiBadgeBg
    };

    public void RefreshTheme()
    {
        OnPropertyChanged(nameof(EngineRowBackground));
        OnPropertyChanged(nameof(EngineRowBorderBrush));
    }

    public IndividualVoiceSettings()
    {
    }

    public IndividualVoiceSettings(
        string name,
        int volume = 100,
        int speed = 0,
        bool isEnabled = true,
        string engine = "SAPI")
    {
        Name = name;
        Volume = volume;
        Speed = speed;
        IsEnabled = isEnabled;
        Engine = engine;
    }
}
