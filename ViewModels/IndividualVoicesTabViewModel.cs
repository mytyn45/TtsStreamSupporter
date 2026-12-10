using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TtsStreamSupporter.Models;
using TtsStreamSupporter.Services;
using TtsStreamSupporter.Views;

namespace TtsStreamSupporter.ViewModels;

public partial class IndividualVoicesTabViewModel : ViewModelBase
{
    private readonly IndividualVoiceService _individualVoiceService;
    private readonly IVoiceDiscoveryService _voiceDiscoveryService;
    private readonly SettingsService? _settings;

    public ObservableCollection<IndividualVoiceSettings> IndividualVoices => _individualVoiceService.Voices;
    public ObservableCollection<IndividualVoiceSettings> FilteredIndividualVoices { get; } = new();
    public ObservableCollection<IndividualVoiceSettings> EnabledVoices { get; } = new();
    public ObservableCollection<IndividualVoiceAssignment> IndividualVoiceAssignments => _individualVoiceService.Assignments;
    public ObservableCollection<IndividualVoiceAssignment> FilteredIndividualVoiceAssignments { get; } = new();

    [ObservableProperty]
    private string _voicesSearchText = string.Empty;

    [ObservableProperty]
    private string _searchText = string.Empty;

    public IndividualVoicesTabViewModel(
        IndividualVoiceService individualVoiceService,
        IVoiceDiscoveryService? voiceDiscoveryService = null,
        SettingsService? settings = null)
    {
        _individualVoiceService = individualVoiceService;
        _voiceDiscoveryService = voiceDiscoveryService ?? new VoiceDiscoveryService();
        _settings = settings;

        _individualVoiceService.Assignments.CollectionChanged += Assignments_CollectionChanged;
        _individualVoiceService.NttsAssignments.CollectionChanged += Assignments_CollectionChanged;
        _individualVoiceService.VoicesCatalogChanged += () =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                InitializeSelectedVoices();
                RefreshFilteredAssignments();
            });
        };

        foreach (var assignment in IndividualVoiceAssignments.Concat(_individualVoiceService.NttsAssignments))
        {
            assignment.PropertyChanged += Assignment_PropertyChanged;
        }

        if (Design.IsDesignMode)
            return;

        LoadIndividualVoices();
        _individualVoiceService.Voices.CollectionChanged += (_, _) => RefreshFilteredVoices();
        RefreshFilteredVoices();
        UpdateEnabledVoices();
        InitializeSelectedVoices();
        RefreshFilteredAssignments();
    }

    private void LoadIndividualVoices()
    {
        var saved = VoiceSettingsStorage.Load();
        var piperNames = new HashSet<string>(_voiceDiscoveryService.GetPiperModelNames(), StringComparer.OrdinalIgnoreCase);
        var discoveredVoices = _voiceDiscoveryService.GetAvailableVoices();

        foreach (var voiceName in discoveredVoices)
        {
            string engine = piperNames.Contains(voiceName) ? "Piper" : "SAPI";
            AddVoice(voiceName, saved, engine);
        }
    }

    private void AddVoice(string name, Dictionary<string, VoiceSettingsDto> saved, string engine = "SAPI")
    {
        // Избегаем дубликатов, если голос уже добавлен в сервис
        if (IndividualVoices.Any(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase)))
            return;

        var settings = saved.TryGetValue(name, out var dto)
            ? new IndividualVoiceSettings(name, dto.Volume, dto.Speed, dto.IsEnabled, engine)
            : new IndividualVoiceSettings(name, 100, 0, true, engine);

        settings.PropertyChanged += VoiceSettings_PropertyChanged;
        _individualVoiceService.AddVoice(settings);
    }

    private void VoiceSettings_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IndividualVoiceSettings.IsEnabled))
        {
            UpdateEnabledVoices();
            InitializeSelectedVoices();
        }
    }

    private void UpdateEnabledVoices()
    {
        EnabledVoices.Clear();
        foreach (var voice in IndividualVoices)
        {
            if (voice.IsEnabled)
            {
                EnabledVoices.Add(voice);
            }
        }
    }

    private void InitializeSelectedVoices()
    {
        foreach (var assignment in IndividualVoiceAssignments.Concat(_individualVoiceService.NttsAssignments))
        {
            InitializeSelectedVoice(assignment);
        }
    }

    private void InitializeSelectedVoice(IndividualVoiceAssignment assignment)
    {
        bool isNtts = _individualVoiceService.IsNttsAssignment(assignment);
        IndividualVoiceSettings? voice = isNtts
            ? (_individualVoiceService.GetNttsVoiceSettings(assignment.VoiceName)
                ?? new IndividualVoiceSettings(assignment.VoiceName, 100, 0, true, "NTTS"))
            : (IndividualVoices.FirstOrDefault(
                x => string.Equals(x.Name, assignment.VoiceName, StringComparison.OrdinalIgnoreCase))
                ?? new IndividualVoiceSettings(assignment.VoiceName, 100, 0, true, "SAPI"));

        assignment.PropertyChanged -= Assignment_PropertyChanged;
        assignment.SelectedVoice = voice;
        assignment.PropertyChanged += Assignment_PropertyChanged;
    }

    private void Assignments_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems != null)
        {
            foreach (IndividualVoiceAssignment assignment in e.NewItems)
            {
                assignment.PropertyChanged += Assignment_PropertyChanged;
                InitializeSelectedVoice(assignment);
            }
        }

        if (e.OldItems != null)
        {
            foreach (IndividualVoiceAssignment assignment in e.OldItems)
            {
                assignment.PropertyChanged -= Assignment_PropertyChanged;
            }
        }

        RefreshFilteredAssignments();
    }

    private void Assignment_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(IndividualVoiceAssignment.SelectedVoice))
            return;

        if (sender is not IndividualVoiceAssignment assignment || assignment.SelectedVoice == null)
            return;

        _individualVoiceService.ChangeAssignmentVoice(assignment, assignment.SelectedVoice.Name);

        Dispatcher.UIThread.Post(RefreshFilteredAssignments, DispatcherPriority.Background);
    }

    public void ChangeAssignmentVoice(IndividualVoiceAssignment assignment, string? voiceName)
    {
        if (assignment == null || string.IsNullOrWhiteSpace(voiceName))
            return;

        var voice = IndividualVoices.FirstOrDefault(
            x => string.Equals(x.Name, voiceName, StringComparison.OrdinalIgnoreCase));

        if (voice == null || !voice.IsEnabled)
            return;

        _individualVoiceService.ChangeAssignmentVoice(assignment, voiceName);

        assignment.PropertyChanged -= Assignment_PropertyChanged;
        assignment.SelectedVoice = voice;
        assignment.PropertyChanged += Assignment_PropertyChanged;

        RefreshFilteredAssignments();
    }

    partial void OnVoicesSearchTextChanged(string value)
    {
        RefreshFilteredVoices();
    }

    private void RefreshFilteredVoices()
    {
        FilteredIndividualVoices.Clear();

        string query = VoicesSearchText?.Trim() ?? string.Empty;
        foreach (var voice in IndividualVoices)
        {
            if (string.IsNullOrEmpty(query) ||
                voice.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                voice.Engine.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                FilteredIndividualVoices.Add(voice);
            }
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        RefreshFilteredAssignments();
    }

    private VoicePickerWindow? _voicePickerWindow;

    [RelayCommand]
    private void OpenVoicePicker(IndividualVoiceAssignment? assignment)
    {
        if (assignment == null)
            return;

        if (_voicePickerWindow != null)
        {
            _voicePickerWindow.SafeClose();
            _voicePickerWindow = null;
        }

        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop ||
            desktop.MainWindow == null)
        {
            return;
        }

        // Собираем все включённые голоса со всех движков (SAPI, Piper, NTTS)
        var allAvailableVoices = IndividualVoices
            .Where(v => v.IsEnabled)
            .Concat(_individualVoiceService.NttsVoicesSettings.Where(v => v.IsEnabled))
            .ToList();

        bool useSapi = _settings?.Settings.UseSapiEngine ?? true;
        bool usePiper = _settings?.Settings.UsePiperEngine ?? true;
        bool useNtts = _settings?.Settings.CheckBoxNttsVoicesIsEnabled ?? false;

        VoicePickerWindow? window = null;
        var vm = new VoicePickerViewModel(
            assignment.Username,
            assignment.Platform,
            allAvailableVoices,
            useSapi,
            usePiper,
            useNtts,
            chosenVoice =>
            {
                _individualVoiceService.AssignVoiceAnyEngine(assignment, chosenVoice);
                InitializeSelectedVoices();
                RefreshFilteredAssignments();
                window?.SafeClose();
            });

        window = new VoicePickerWindow
        {
            DataContext = vm
        };
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_voicePickerWindow, window))
                _voicePickerWindow = null;
        };

        _voicePickerWindow = window;
        window.Show(desktop.MainWindow);
    }

    private void RefreshFilteredAssignments()
    {
        FilteredIndividualVoiceAssignments.Clear();

        var allAssignments = IndividualVoiceAssignments
            .Concat(_individualVoiceService.NttsAssignments)
            .ToList();

        IEnumerable<IndividualVoiceAssignment> query = allAssignments;

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            query = allAssignments.Where(a =>
                (a.Platform?.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (a.Username?.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (a.VoiceName?.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (a.SelectedVoice?.Engine?.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        foreach (var item in query)
        {
            if (item.SelectedVoice == null)
            {
                InitializeSelectedVoice(item);
            }
            FilteredIndividualVoiceAssignments.Add(item);
        }
    }
}
