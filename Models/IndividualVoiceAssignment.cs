using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using TtsStreamSupporter.Services;

namespace TtsStreamSupporter.Models;

/// <summary>
/// Привязка пользователя к голосу. Хранится (Username/Platform/VoiceName) в JSON.
/// SelectedVoice — для UI (ComboBox), в JSON не сохраняется.
/// </summary>
public partial class IndividualVoiceAssignment : ObservableObject
{
    private static readonly IBrush TwitchBorderBrush = Brush.Parse("#9146FF");
    private static readonly IBrush GoodGameBorderBrush = Brush.Parse("#233056");
    private static readonly IBrush KickBorderBrush = Brush.Parse("#00E701");
    private static readonly IBrush BluestarBorderBrush = new LinearGradientBrush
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
    private static readonly IBrush DefaultBorderLight = Brush.Parse("#CBD5E1");
    private static readonly IBrush DefaultBorderDark = Brush.Parse("#323846");

    [ObservableProperty]
    private string _username = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlatformBorderBrush))]
    private string _platform = "";

    [ObservableProperty]
    private string _voiceName = "";

    [JsonIgnore]
    [ObservableProperty]
    private IndividualVoiceSettings? _selectedVoice;

    [JsonIgnore]
    public IBrush PlatformBorderBrush => Platform.Trim().ToLowerInvariant() switch
    {
        "twitch" => TwitchBorderBrush,
        "goodgame" or "gg" => GoodGameBorderBrush,
        "kick" => KickBorderBrush,
        "bluestar" => BluestarBorderBrush,
        _ => ThemePalette.IsDark ? DefaultBorderDark : DefaultBorderLight
    };
}
