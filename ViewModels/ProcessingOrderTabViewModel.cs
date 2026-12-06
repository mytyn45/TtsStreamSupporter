using System;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TtsStreamSupporter.Models;
using TtsStreamSupporter.Services;

namespace TtsStreamSupporter.ViewModels;

public partial class ProcessingStepItemViewModel : ViewModelBase
{
    private readonly Action<ProcessingStepItemViewModel> _moveUpAction;
    private readonly Action<ProcessingStepItemViewModel> _moveDownAction;
    private readonly Action _onToggledAction;

    public ProcessingStepType StepType { get; }
    public string Title => ProcessingPipelineDefaults.GetStepTitle(StepType);
    public string Subtitle => ProcessingPipelineDefaults.GetStepSubtitle(StepType);

    public bool IsLocked => StepType == ProcessingStepType.SpeakMessage;
    public bool IsPlaceholder => StepType == ProcessingStepType.RainbowPlaceholder;
    public bool CanToggleEnabled => !IsLocked && !IsPlaceholder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StepNumber))]
    [NotifyPropertyChangedFor(nameof(CanMoveUp))]
    [NotifyPropertyChangedFor(nameof(CanMoveDown))]
    [NotifyPropertyChangedFor(nameof(BadgeBackground))]
    [NotifyPropertyChangedFor(nameof(BadgeForeground))]
    [NotifyPropertyChangedFor(nameof(RowBackground))]
    [NotifyPropertyChangedFor(nameof(RowBorderBrush))]
    private int _zeroBasedIndex;

    [ObservableProperty]
    private bool _isEnabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowOpacity))]
    [NotifyPropertyChangedFor(nameof(RowBorderThickness))]
    private bool _isDragging;

    public double RowOpacity => IsDragging ? 0.88 : 1.0;
    public Thickness RowBorderThickness => IsDragging ? new Thickness(2.5) : new Thickness(1.5);

    public int StepNumber => ZeroBasedIndex + 1;

    // Шаги 0..5 (пункты 1..6) можно менять местами друг с другом, а шаг 6 (пункт 7) фиксирован внизу
    public bool CanMoveUp => !IsLocked && ZeroBasedIndex > 0;
    public bool CanMoveDown => !IsLocked && ZeroBasedIndex < 5;

    public IBrush BadgeBackground => RainbowPalette.GetBadgeBackground(ZeroBasedIndex);
    public IBrush BadgeForeground => RainbowPalette.GetBadgeForeground(ZeroBasedIndex);
    public IBrush RowBackground => RainbowPalette.GetRowBackground(ZeroBasedIndex, ThemePalette.IsDark);
    public IBrush RowBorderBrush => RainbowPalette.GetRowBorder(ZeroBasedIndex, ThemePalette.IsDark);

    public ProcessingStepItemViewModel(
        ProcessingStepType stepType,
        int zeroBasedIndex,
        bool isEnabled,
        Action<ProcessingStepItemViewModel> moveUpAction,
        Action<ProcessingStepItemViewModel> moveDownAction,
        Action onToggledAction)
    {
        StepType = stepType;
        _zeroBasedIndex = zeroBasedIndex;
        _isEnabled = isEnabled;
        _moveUpAction = moveUpAction;
        _moveDownAction = moveDownAction;
        _onToggledAction = onToggledAction;
    }

    partial void OnIsEnabledChanged(bool value)
    {
        if (IsLocked && !value)
        {
            _isEnabled = true;
            OnPropertyChanged(nameof(IsEnabled));
            return;
        }

        _onToggledAction();
    }

    [RelayCommand]
    private void MoveUp()
    {
        if (CanMoveUp)
            _moveUpAction(this);
    }

    [RelayCommand]
    private void MoveDown()
    {
        if (CanMoveDown)
            _moveDownAction(this);
    }

    public void RefreshTheme()
    {
        OnPropertyChanged(nameof(RowBackground));
        OnPropertyChanged(nameof(RowBorderBrush));
    }
}

public partial class ProcessingOrderTabViewModel : ViewModelBase
{
    private readonly SettingsService _settings;
    private readonly MessagePipelineLogService _pipelineLogService;
    private readonly TtsMessageProcessing _ttsProcessor;

    public ObservableCollection<ProcessingStepItemViewModel> PipelineSteps { get; } = new();
    public ObservableCollection<PipelineMessageLogEntry> PipelineLogs => _pipelineLogService.Entries;

    [ObservableProperty]
    private string _testMessageInput = string.Empty;

    public ProcessingOrderTabViewModel(
        SettingsService settings,
        MessagePipelineLogService pipelineLogService,
        TtsMessageProcessing ttsProcessor)
    {
        _settings = settings;
        _pipelineLogService = pipelineLogService;
        _ttsProcessor = ttsProcessor;

        LoadStepsFromSettings();

        ThemePalette.ThemeChanged += () =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                foreach (var step in PipelineSteps)
                {
                    step.RefreshTheme();
                }
            });
        };
    }

    private void LoadStepsFromSettings()
    {
        var normalized = ProcessingPipelineDefaults.NormalizeOrder(_settings.Settings.MessageProcessingOrder);
        _settings.Settings.MessageProcessingOrder = normalized;

        PipelineSteps.Clear();
        for (int i = 0; i < normalized.Count; i++)
        {
            var cfg = normalized[i];
            PipelineSteps.Add(new ProcessingStepItemViewModel(
                cfg.StepType,
                i,
                cfg.IsEnabled,
                MoveStepUp,
                MoveStepDown,
                SaveCurrentOrder));
        }
    }

    private void MoveStepUp(ProcessingStepItemViewModel item)
    {
        int idx = PipelineSteps.IndexOf(item);
        if (idx <= 0 || item.IsLocked)
            return;

        PipelineSteps.Move(idx, idx - 1);
        ReindexAndSave();
    }

    private void MoveStepDown(ProcessingStepItemViewModel item)
    {
        int idx = PipelineSteps.IndexOf(item);
        // Нельзя опускать ниже 6-го места (индекс 5), т.к. индекс 6 — фиксированное озвучивание
        if (idx < 0 || idx >= 5 || item.IsLocked)
            return;

        PipelineSteps.Move(idx, idx + 1);
        ReindexAndSave();
    }

    public void MoveStepToIndex(ProcessingStepItemViewModel item, int targetIndex)
    {
        if (item.IsLocked)
            return;

        targetIndex = Math.Clamp(targetIndex, 0, 5);
        int currentIndex = PipelineSteps.IndexOf(item);
        if (currentIndex < 0 || currentIndex == targetIndex)
            return;

        PipelineSteps.Move(currentIndex, targetIndex);
        for (int i = 0; i < PipelineSteps.Count; i++)
        {
            PipelineSteps[i].ZeroBasedIndex = i;
        }
    }

    public void CommitDraggedOrder()
    {
        SaveCurrentOrder();
    }

    private void ReindexAndSave()
    {
        for (int i = 0; i < PipelineSteps.Count; i++)
        {
            PipelineSteps[i].ZeroBasedIndex = i;
        }

        SaveCurrentOrder();
    }

    private void SaveCurrentOrder()
    {
        _settings.Settings.MessageProcessingOrder = PipelineSteps
            .Select(s => new ProcessingStepConfig
            {
                StepType = s.StepType,
                IsEnabled = s.IsEnabled
            })
            .ToList();

        _ = _settings.DelayedSave();
    }

    [RelayCommand]
    private void ResetDefaultOrder()
    {
        _settings.Settings.MessageProcessingOrder = ProcessingPipelineDefaults.CreateDefaultOrder();
        _ = _settings.DelayedSave();
        LoadStepsFromSettings();
    }

    [RelayCommand]
    private void ClearPipelineLogs()
    {
        _pipelineLogService.Clear();
    }

    [RelayCommand]
    private void RunTestMessage()
    {
        if (string.IsNullOrWhiteSpace(TestMessageInput))
            return;

        _ttsProcessor.SimulatePipelineForLog(TestMessageInput);
    }
}
