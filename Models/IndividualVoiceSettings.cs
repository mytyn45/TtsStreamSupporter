using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TtsStreamSupporter.Models;

/// <summary>
/// Настройки одного голоса (SAPI, Piper или NTTS) для индивидуальных привязок.
/// </summary>
public partial class IndividualVoiceSettings : ObservableObject
{
    private static readonly IBrush SapiRowBg = Brush.Parse("#F0F7FF");
    private static readonly IBrush SapiRowBorder = Brush.Parse("#BBDEFB");
    private static readonly IBrush SapiBadgeBg = Brush.Parse("#1976D2");

    private static readonly IBrush PiperRowBg = Brush.Parse("#F1F8E9");
    private static readonly IBrush PiperRowBorder = Brush.Parse("#C5E1A5");
    private static readonly IBrush PiperBadgeBg = Brush.Parse("#388E3C");

    private static readonly IBrush NttsRowBg = Brush.Parse("#F3E5F5");
    private static readonly IBrush NttsRowBorder = Brush.Parse("#CE93D8");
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
        "Piper" => PiperRowBg,
        "NTTS" => NttsRowBg,
        _ => SapiRowBg
    };

    public IBrush EngineRowBorderBrush => Engine switch
    {
        "Piper" => PiperRowBorder,
        "NTTS" => NttsRowBorder,
        _ => SapiRowBorder
    };

    public IBrush EngineBadgeBackground => Engine switch
    {
        "Piper" => PiperBadgeBg,
        "NTTS" => NttsBadgeBg,
        _ => SapiBadgeBg
    };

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
