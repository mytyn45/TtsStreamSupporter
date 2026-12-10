using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TtsStreamSupporter.Models;

namespace TtsStreamSupporter.ViewModels;

public sealed class VoicePickerItemViewModel
{
    public IndividualVoiceSettings Voice { get; }
    public bool IsEngineEnabled { get; }

    public string Name => Voice.Name;
    public string Engine => Voice.Engine;
    public IBrush EngineBadgeBackground => Voice.EngineBadgeBackground;
    public IBrush RowBackground => Voice.EngineRowBackground;
    public IBrush RowBorderBrush => Voice.EngineRowBorderBrush;
    public TextDecorationCollection? NameTextDecorations => IsEngineEnabled ? null : TextDecorations.Strikethrough;
    public double ItemOpacity => IsEngineEnabled ? 1.0 : 0.55;
    public string? DisabledToolTip => IsEngineEnabled ? null : $"Движок {Engine} выключен";

    public VoicePickerItemViewModel(IndividualVoiceSettings voice, bool isEngineEnabled)
    {
        Voice = voice;
        IsEngineEnabled = isEngineEnabled;
    }
}

public partial class VoicePickerViewModel : ViewModelBase
{
    private readonly IReadOnlyList<VoicePickerItemViewModel> _allVoices;
    private readonly Action<IndividualVoiceSettings> _onVoicePicked;

    public string HeaderTitle { get; }
    public ObservableCollection<VoicePickerItemViewModel> FilteredVoices { get; } = new();

    [ObservableProperty]
    private string _searchText = string.Empty;

    public VoicePickerViewModel(
        string username,
        string platform,
        IEnumerable<IndividualVoiceSettings> availableVoices,
        bool useSapi,
        bool usePiper,
        bool useNtts,
        Action<IndividualVoiceSettings> onVoicePicked)
    {
        HeaderTitle = string.IsNullOrWhiteSpace(platform)
            ? $"Выбор голоса для {username}"
            : $"Выбор голоса: {username} ({platform})";

        _allVoices = availableVoices
            .Select(v =>
            {
                bool engineEnabled = v.Engine switch
                {
                    "Piper" => usePiper,
                    "NTTS" => useNtts,
                    _ => useSapi
                };
                return new VoicePickerItemViewModel(v, engineEnabled);
            })
            .ToList();

        _onVoicePicked = onVoicePicked;

        RefreshFilter();
    }

    partial void OnSearchTextChanged(string value)
    {
        RefreshFilter();
    }

    private void RefreshFilter()
    {
        FilteredVoices.Clear();
        string query = SearchText?.Trim() ?? string.Empty;

        foreach (var item in _allVoices)
        {
            if (string.IsNullOrEmpty(query) ||
                item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Engine.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                FilteredVoices.Add(item);
            }
        }
    }

    [RelayCommand]
    private void SelectVoice(VoicePickerItemViewModel? item)
    {
        if (item != null && item.IsEngineEnabled)
        {
            _onVoicePicked(item.Voice);
        }
    }
}
