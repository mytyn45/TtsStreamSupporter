using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TtsStreamSupporter.Models;
using TtsStreamSupporter.Services;

namespace TtsStreamSupporter.ViewModels;

public partial class AvailableVoicesTabViewModel : ViewModelBase
{
    private readonly SettingsService _settings;
    private readonly IndividualVoiceService _individualVoiceService;
    private readonly IVoiceDiscoveryService _voiceDiscoveryService;
    private readonly HashSet<IndividualVoiceSettings> _subscribedVoices = new();

    public ObservableCollection<IndividualVoiceSettings> FilteredVoices { get; } = new();

    [ObservableProperty]
    private string _voiceChangeCommand = string.Empty;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string _voicesCommandListText = string.Empty;

    [ObservableProperty]
    private string _voicesCountText = string.Empty;

    [ObservableProperty]
    private string _copyStatusText = string.Empty;

    [ObservableProperty]
    private bool _showSapiInTextBox = true;

    [ObservableProperty]
    private bool _showPiperInTextBox = true;

    [ObservableProperty]
    private bool _showNttsInTextBox = true;

    [ObservableProperty]
    private bool _groupByEngineInTextBox;

    public AvailableVoicesTabViewModel(
        SettingsService settings,
        IndividualVoiceService individualVoiceService,
        IVoiceDiscoveryService? voiceDiscoveryService = null)
    {
        _settings = settings;
        _individualVoiceService = individualVoiceService;
        _voiceDiscoveryService = voiceDiscoveryService ?? new VoiceDiscoveryService();

        _voiceChangeCommand = _settings.Settings.VoiceChangeCommand ?? string.Empty;

        _individualVoiceService.VoicesCatalogChanged += () =>
        {
            Dispatcher.UIThread.Post(RebuildVoicesList);
        };

        if (Design.IsDesignMode)
            return;

        EnsureLocalVoicesLoaded();
        RebuildVoicesList();
    }

    private void EnsureLocalVoicesLoaded()
    {
        var saved = VoiceSettingsStorage.Load();
        var piperNames = new HashSet<string>(_voiceDiscoveryService.GetPiperModelNames(), StringComparer.OrdinalIgnoreCase);

        foreach (var voiceName in _voiceDiscoveryService.GetAvailableVoices())
        {
            if (_individualVoiceService.Voices.Any(v => string.Equals(v.Name, voiceName, StringComparison.OrdinalIgnoreCase)))
                continue;

            string engine = piperNames.Contains(voiceName) ? "Piper" : "SAPI";
            var settings = saved.TryGetValue(voiceName, out var dto)
                ? new IndividualVoiceSettings(voiceName, dto.Volume, dto.Speed, dto.IsEnabled, engine)
                : new IndividualVoiceSettings(voiceName, 100, 0, true, engine);

            _individualVoiceService.AddVoice(settings);
        }
    }

    partial void OnVoiceChangeCommandChanged(string value)
    {
        _settings.Settings.VoiceChangeCommand = value ?? string.Empty;
        _ = _settings.DelayedSave();
        UpdateVoicesCommandListText();
    }

    partial void OnSearchTextChanged(string value)
    {
        RebuildVoicesList();
    }

    partial void OnShowSapiInTextBoxChanged(bool value) => UpdateVoicesCommandListText();
    partial void OnShowPiperInTextBoxChanged(bool value) => UpdateVoicesCommandListText();
    partial void OnShowNttsInTextBoxChanged(bool value) => UpdateVoicesCommandListText();
    partial void OnGroupByEngineInTextBoxChanged(bool value) => UpdateVoicesCommandListText();

    private IEnumerable<IndividualVoiceSettings> GetAllVoices()
    {
        return _individualVoiceService.Voices
            .Concat(_individualVoiceService.NttsVoicesSettings);
    }

    private void RebuildVoicesList()
    {
        var all = GetAllVoices().ToList();
        string query = SearchText?.Trim() ?? string.Empty;

        FilteredVoices.Clear();
        foreach (var voice in all)
        {
            if (_subscribedVoices.Add(voice))
            {
                voice.PropertyChanged += OnVoicePropertyChanged;
            }

            if (string.IsNullOrEmpty(query) ||
                voice.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                voice.Engine.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                FilteredVoices.Add(voice);
            }
        }

        VoicesCountText = $"Показано: {FilteredVoices.Count} из {all.Count}";
        UpdateVoicesCommandListText();
    }

    private void OnVoicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IndividualVoiceSettings.IsEnabled))
        {
            UpdateVoicesCommandListText();
        }
    }

    private void UpdateVoicesCommandListText()
    {
        string cmd = VoiceChangeCommand?.Trim() ?? string.Empty;
        var sb = new StringBuilder();

        string FormatLine(string voiceName) =>
            !string.IsNullOrEmpty(cmd) ? $"{cmd} {voiceName}" : voiceName;

        var selectedVoices = FilteredVoices.Where(v => v.IsEnabled && (v.Engine switch
        {
            "SAPI" => ShowSapiInTextBox,
            "Piper" => ShowPiperInTextBox,
            "NTTS" => ShowNttsInTextBox,
            _ => true
        })).ToList();

        if (GroupByEngineInTextBox)
        {
            var groups = new[]
            {
                ("SAPI", "SAPI"),
                ("PIPER", "Piper"),
                ("NTTS", "NTTS")
            };

            bool firstGroup = true;
            foreach (var (header, engineKey) in groups)
            {
                var items = selectedVoices
                    .Where(v => string.Equals(v.Engine, engineKey, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (items.Count == 0)
                    continue;

                if (!firstGroup)
                    sb.AppendLine();

                sb.AppendLine(header);
                foreach (var voice in items)
                {
                    sb.AppendLine(FormatLine(voice.Name));
                }

                firstGroup = false;
            }
        }
        else
        {
            foreach (var voice in selectedVoices)
            {
                sb.AppendLine(FormatLine(voice.Name));
            }
        }

        VoicesCommandListText = sb.ToString().TrimEnd();
    }

    [RelayCommand]
    private void RefreshVoices()
    {
        EnsureLocalVoicesLoaded();
        _individualVoiceService.ReloadNttsVoices();
        RebuildVoicesList();
    }

    [RelayCommand]
    private async Task CopyVoicesListAsync()
    {
        if (string.IsNullOrEmpty(VoicesCommandListText))
            return;

        try
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop &&
                desktop.MainWindow?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(VoicesCommandListText);
                CopyStatusText = "Скопировано!";
                await Task.Delay(2000);
                CopyStatusText = string.Empty;
            }
        }
        catch
        {
            CopyStatusText = "Ошибка копирования";
        }
    }
}
