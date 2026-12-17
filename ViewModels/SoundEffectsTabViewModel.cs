using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TtsStreamSupporter.Models;
using TtsStreamSupporter.Services;

namespace TtsStreamSupporter.ViewModels;

public partial class SoundEffectItemViewModel : ObservableObject
{
    private static readonly IBrush NaudioBadgeBrush = Brush.Parse("#1976D2");
    private static readonly IBrush NwavesBadgeBrush = Brush.Parse("#7B1FA2");

    private readonly EffectSetting _model;
    private readonly Action _onChanged;
    private readonly int _defaultStrength;

    public string Title { get; }
    public string Description { get; }
    public string EngineBadge { get; }
    public IBrush EngineBadgeBackground => EngineBadge == "NAudio" ? NaudioBadgeBrush : NwavesBadgeBrush;
    public int MinStrength { get; }
    public int MaxStrength { get; }
    public string StrengthUnit { get; }
    public bool ShowChance { get; }

    public bool Enabled
    {
        get => _model.Enabled;
        set
        {
            if (_model.Enabled != value)
            {
                _model.Enabled = value;
                OnPropertyChanged();
                _onChanged();
            }
        }
    }

    public int Strength
    {
        get => _model.Strength;
        set
        {
            int clamped = Math.Clamp(value, MinStrength, MaxStrength);
            if (_model.Strength != clamped)
            {
                _model.Strength = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StrengthDisplay));
                OnPropertyChanged(nameof(IsStrengthOver100));
                _onChanged();
            }
        }
    }

    public int Chance
    {
        get => _model.Chance;
        set
        {
            int clamped = Math.Clamp(value, 0, 100);
            if (_model.Chance != clamped)
            {
                _model.Chance = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ChanceDisplay));
                _onChanged();
            }
        }
    }

    public string StrengthDisplay => StrengthUnit == "п/т" && Strength > 0
        ? $"+{Strength} {StrengthUnit}"
        : $"{Strength} {StrengthUnit}".Trim();

    public bool IsStrengthOver100 => StrengthUnit == "%" && Strength > 100;

    public string ChanceDisplay => $"{Chance}%";

    public SoundEffectItemViewModel(
        string title,
        string description,
        string engineBadge,
        EffectSetting model,
        Action onChanged,
        int minStrength = 0,
        int maxStrength = 200,
        string strengthUnit = "%",
        int? defaultStrength = null,
        bool showChance = true)
    {
        Title = title;
        Description = description;
        EngineBadge = engineBadge;
        _model = model;
        _onChanged = onChanged;
        MinStrength = minStrength;
        MaxStrength = maxStrength;
        StrengthUnit = strengthUnit;
        ShowChance = showChance;
        _defaultStrength = defaultStrength ?? model.Strength;
    }

    public void Reset()
    {
        Enabled = false;
        Strength = _defaultStrength;
        Chance = 100;
    }
}

public class DynamicPitchOptionViewModel : ObservableObject
{
    private readonly DynamicPitchEffectSetting _model;
    private readonly Action _onChanged;

    public DynamicPitchOptionViewModel(DynamicPitchEffectSetting model, Action onChanged)
    {
        _model = model;
        _onChanged = onChanged;
    }

    public bool Enabled
    {
        get => _model.Enabled;
        set
        {
            if (_model.Enabled != value)
            {
                _model.Enabled = value;
                OnPropertyChanged();
                _onChanged();
            }
        }
    }

    public int MinSemitones
    {
        get => _model.MinSemitones;
        set
        {
            int clamped = Math.Clamp(value, -12, 12);
            if (_model.MinSemitones != clamped)
            {
                _model.MinSemitones = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(MinDisplay));
                _onChanged();
            }
        }
    }

    public int MaxSemitones
    {
        get => _model.MaxSemitones;
        set
        {
            int clamped = Math.Clamp(value, -12, 12);
            if (_model.MaxSemitones != clamped)
            {
                _model.MaxSemitones = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(MaxDisplay));
                _onChanged();
            }
        }
    }

    public double FrequencyHz
    {
        get => _model.FrequencyHz;
        set
        {
            double rounded = Math.Round(Math.Clamp(value, 0.1, 5.0), 1);
            if (Math.Abs(_model.FrequencyHz - rounded) > 0.001)
            {
                _model.FrequencyHz = rounded;
                OnPropertyChanged();
                OnPropertyChanged(nameof(FrequencyDisplay));
                _onChanged();
            }
        }
    }

    public int Chance
    {
        get => _model.Chance;
        set
        {
            int clamped = Math.Clamp(value, 0, 100);
            if (_model.Chance != clamped)
            {
                _model.Chance = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ChanceDisplay));
                _onChanged();
            }
        }
    }

    public string MinDisplay => MinSemitones > 0 ? $"+{MinSemitones} п/т" : $"{MinSemitones} п/т";
    public string MaxDisplay => MaxSemitones > 0 ? $"+{MaxSemitones} п/т" : $"{MaxSemitones} п/т";
    public string FrequencyDisplay => $"{FrequencyHz:0.0} Гц";
    public string ChanceDisplay => $"{Chance}%";

    public void Reset()
    {
        Enabled = false;
        MinSemitones = -5;
        MaxSemitones = 5;
        FrequencyHz = 0.8;
        Chance = 100;
    }
}

public partial class SoundEffectsTabViewModel : ViewModelBase
{
    private readonly SettingsService _settings;

    public ObservableCollection<SoundEffectItemViewModel> Effects { get; } = new();
    public ObservableCollection<SoundEffectItemViewModel> DynamicEffects { get; } = new();

    public DynamicPitchOptionViewModel MainDynamicPitch { get; }
    public DynamicPitchOptionViewModel DynamicModePitch { get; }

    public bool OnlyOneEffect
    {
        get => _settings.Settings.AudioEffects.OnlyOneEffect;
        set
        {
            if (_settings.Settings.AudioEffects.OnlyOneEffect != value)
            {
                _settings.Settings.AudioEffects.OnlyOneEffect = value;
                OnPropertyChanged();
                _ = _settings.DelayedSave();
            }
        }
    }

    private TimedSwitchEffectSetting TimedEffectSwitchModel =>
        _settings.Settings.AudioEffects.TimedEffectSwitch ??= new TimedSwitchEffectSetting();

    private CommandSwitchEffectSetting CommandEffectSwitchModel =>
        _settings.Settings.AudioEffects.CommandEffectSwitch ??= new CommandSwitchEffectSetting();

    [ObservableProperty]
    private bool _hasCommandConflict;

    [ObservableProperty]
    private string _commandConflictMessage = string.Empty;

    public bool TimedEffectSwitchEnabled
    {
        get => TimedEffectSwitchModel.Enabled;
        set
        {
            if (TimedEffectSwitchModel.Enabled != value)
            {
                TimedEffectSwitchModel.Enabled = value;
                OnPropertyChanged();
                ValidateCommandConflicts();
                _ = _settings.DelayedSave();
            }
        }
    }

    public double TimedEffectSwitchSeconds
    {
        get => TimedEffectSwitchModel.IntervalSeconds;
        set
        {
            double rounded = Math.Round(Math.Clamp(value, 0.2, 5.0), 1);
            if (Math.Abs(TimedEffectSwitchModel.IntervalSeconds - rounded) > 0.001)
            {
                TimedEffectSwitchModel.IntervalSeconds = rounded;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TimedEffectSwitchDisplay));
                _ = _settings.DelayedSave();
            }
        }
    }

    public int TimedEffectSwitchChance
    {
        get => TimedEffectSwitchModel.Chance;
        set
        {
            int clamped = Math.Clamp(value, 0, 100);
            if (TimedEffectSwitchModel.Chance != clamped)
            {
                TimedEffectSwitchModel.Chance = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TimedEffectSwitchChanceDisplay));
                _ = _settings.DelayedSave();
            }
        }
    }

    public bool CommandEffectSwitchEnabled
    {
        get => CommandEffectSwitchModel.Enabled;
        set
        {
            if (CommandEffectSwitchModel.Enabled != value)
            {
                CommandEffectSwitchModel.Enabled = value;
                OnPropertyChanged();
                ValidateCommandConflicts();
                _ = _settings.DelayedSave();
            }
        }
    }

    public string CommandEffectSwitchCommand
    {
        get => CommandEffectSwitchModel.Command;
        set
        {
            string next = value ?? string.Empty;
            if (CommandEffectSwitchModel.Command != next)
            {
                CommandEffectSwitchModel.Command = next;
                OnPropertyChanged();
                ValidateCommandConflicts();
                _ = _settings.DelayedSave();
            }
        }
    }

    public string TimedEffectSwitchDisplay => $"{TimedEffectSwitchSeconds:0.0} сек";
    public string TimedEffectSwitchChanceDisplay => $"{TimedEffectSwitchChance}%";

    public string ActivePoolCountText
    {
        get
        {
            int count = DynamicModePitch.Enabled ? 1 : 0;
            foreach (var fx in DynamicEffects)
            {
                if (fx.Enabled) count++;
            }

            return count == 0
                ? "В пуле динамичных эффектов сейчас 0 эффектов — включите нужные эффекты ниже."
                : $"В пуле динамичных эффектов: {count}";
        }
    }

    public SoundEffectsTabViewModel(SettingsService settings)
    {
        _settings = settings;
        var fx = _settings.Settings.AudioEffects ??= new AudioEffectSettings();
        fx.DynamicEffects ??= new AudioEffectPool();

        Action saveMain = () => _ = _settings.DelayedSave();
        Action saveDynamic = () =>
        {
            OnPropertyChanged(nameof(ActivePoolCountText));
            _ = _settings.DelayedSave();
        };

        MainDynamicPitch = new DynamicPitchOptionViewModel(fx.DynamicPitch ??= new DynamicPitchEffectSetting(), saveMain);
        DynamicModePitch = new DynamicPitchOptionViewModel(fx.DynamicEffects.DynamicPitch ??= new DynamicPitchEffectSetting(), saveDynamic);

        PopulateEffectsPool(Effects, fx, saveMain, showChance: true);
        PopulateEffectsPool(DynamicEffects, fx.DynamicEffects, saveDynamic, showChance: false);

        _settings.SettingsSaved += () =>
        {
            Dispatcher.UIThread.Post(ValidateCommandConflicts);
        };
        ValidateCommandConflicts();
    }

    private static void PopulateEffectsPool(
        ObservableCollection<SoundEffectItemViewModel> target,
        AudioEffectPool pool,
        Action onChanged,
        bool showChance)
    {
        target.Add(new SoundEffectItemViewModel(
            "Смена тона (Pitch Shift)",
            "Повышает или понижает высоту голоса от -12 до +12 полутонов",
            "NAudio", pool.PitchShift, onChanged, minStrength: -12, maxStrength: 12, strengthUnit: "п/т", defaultStrength: 0, showChance: showChance));

        target.Add(new SoundEffectItemViewModel(
            "Рация / Телефон",
            "Полосовой фильтр (BiQuadFilter) с лёгким перегрузом как в рации",
            "NAudio", pool.Radio, onChanged, defaultStrength: 70, showChance: showChance));

        target.Add(new SoundEffectItemViewModel(
            "Эхо (Echo)",
            "Повторяющееся затухающее эхо",
            "NWaves", pool.Echo, onChanged, defaultStrength: 45, showChance: showChance));

        target.Add(new SoundEffectItemViewModel(
            "Хорус (Chorus)",
            "Объёмное многоголосное звучание",
            "NWaves", pool.Chorus, onChanged, defaultStrength: 55, showChance: showChance));

        target.Add(new SoundEffectItemViewModel(
            "Дисторшн / Перегруз",
            "Мягкое перегруженное звучание (Soft Clipping)",
            "NWaves", pool.Distortion, onChanged, defaultStrength: 50, showChance: showChance));

        target.Add(new SoundEffectItemViewModel(
            "Биткрашер (BitCrusher)",
            "Ретро-эффект пониженной разрядности звука (8-bit)",
            "NWaves", pool.BitCrusher, onChanged, defaultStrength: 60, showChance: showChance));

        target.Add(new SoundEffectItemViewModel(
            "Робот (Robot)",
            "Металлический роботизированный голос",
            "NWaves", pool.Robot, onChanged, defaultStrength: 65, showChance: showChance));

        target.Add(new SoundEffectItemViewModel(
            "Вибрато (Vibrato)",
            "Плавная пульсация высоты тона",
            "NWaves", pool.Vibrato, onChanged, defaultStrength: 50, showChance: showChance));

        target.Add(new SoundEffectItemViewModel(
            "Шёпот (Whisper)",
            "Эффект шёпота / шипящего голоса",
            "NWaves", pool.Whisper, onChanged, defaultStrength: 60, showChance: showChance));

        target.Add(new SoundEffectItemViewModel(
            "Тремоло (Tremolo)",
            "Ритмичная пульсация громкости",
            "NWaves", pool.Tremolo, onChanged, defaultStrength: 55, showChance: showChance));
    }

    public void ValidateCommandConflicts()
    {
        if (!CommandEffectSwitchEnabled)
        {
            HasCommandConflict = false;
            CommandConflictMessage = string.Empty;
            return;
        }

        string cmd = CommandEffectSwitchCommand?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(cmd))
        {
            HasCommandConflict = true;
            CommandConflictMessage = "Конфликт: не задана команда смены эффекта (вкладка «Звук. эффекты» → «Динамичные эффекты»).";
            return;
        }

        var conflicts = new List<string>();
        var s = _settings.Settings;

        if (!string.IsNullOrWhiteSpace(s.VoiceChangeCommand) &&
            string.Equals(s.VoiceChangeCommand.Trim(), cmd, StringComparison.OrdinalIgnoreCase))
        {
            conflicts.Add($"дублирует команду смены голоса «{s.VoiceChangeCommand.Trim()}» (вкладка «Доступные голоса»)");
        }

        if (!string.IsNullOrWhiteSpace(s.SkipMessage) &&
            string.Equals(s.SkipMessage.Trim(), cmd, StringComparison.OrdinalIgnoreCase))
        {
            conflicts.Add($"дублирует команду пропуска сообщения «{s.SkipMessage.Trim()}» (вкладка «TTS»)");
        }

        if (!string.IsNullOrWhiteSpace(s.SkipAllMessages) &&
            string.Equals(s.SkipAllMessages.Trim(), cmd, StringComparison.OrdinalIgnoreCase))
        {
            conflicts.Add($"дублирует команду пропуска всех сообщений «{s.SkipAllMessages.Trim()}» (вкладка «TTS»)");
        }

        if (!string.IsNullOrWhiteSpace(s.DoNotTtsIfStartWith) &&
            string.Equals(s.DoNotTtsIfStartWith.Trim(), cmd, StringComparison.OrdinalIgnoreCase))
        {
            conflicts.Add($"совпадает с префиксом игнорирования «{s.DoNotTtsIfStartWith.Trim()}» (вкладка «TTS»)");
        }

        if (s.WordReplacements.ContainsKey(cmd))
        {
            conflicts.Add($"присутствует в «Замене слов» (вкладка «TTS» → «Замена слов», ключ «{cmd}»)");
        }

        foreach (var charKey in s.CharWordReplacements.Keys)
        {
            if (!string.IsNullOrEmpty(charKey) &&
                (cmd.Contains(charKey, StringComparison.OrdinalIgnoreCase) ||
                 charKey.Contains(cmd, StringComparison.OrdinalIgnoreCase)))
            {
                conflicts.Add($"пересекается с «Заменой символов» (вкладка «TTS» → «Замена символов», «{charKey}»)");
                break;
            }
        }

        foreach (var charToRemove in s.CharsToRemove)
        {
            if (!string.IsNullOrEmpty(charToRemove) &&
                (cmd.Contains(charToRemove, StringComparison.Ordinal) ||
                 charToRemove.Contains(cmd, StringComparison.Ordinal)))
            {
                conflicts.Add($"пересекается с «Удалить символ» (вкладка «TTS» → «Удалить символ», «{charToRemove}»)");
                break;
            }
        }

        HasCommandConflict = conflicts.Count > 0;
        CommandConflictMessage = HasCommandConflict
            ? $"Обнаружен конфликт команды «{cmd}»: {string.Join("; ", conflicts)}."
            : string.Empty;
    }

    [RelayCommand]
    private void DisableAll()
    {
        MainDynamicPitch.Enabled = false;
        foreach (var effect in Effects)
        {
            effect.Enabled = false;
        }
    }

    [RelayCommand]
    private void ResetAll()
    {
        OnlyOneEffect = false;
        MainDynamicPitch.Reset();
        foreach (var effect in Effects)
        {
            effect.Reset();
        }
    }

    [RelayCommand]
    private void DisableAllDynamic()
    {
        TimedEffectSwitchEnabled = false;
        CommandEffectSwitchEnabled = false;
        DynamicModePitch.Enabled = false;
        foreach (var effect in DynamicEffects)
        {
            effect.Enabled = false;
        }
    }

    [RelayCommand]
    private void ResetAllDynamic()
    {
        TimedEffectSwitchEnabled = false;
        TimedEffectSwitchSeconds = 1.0;
        TimedEffectSwitchChance = 100;
        CommandEffectSwitchEnabled = false;
        CommandEffectSwitchCommand = "|";
        DynamicModePitch.Reset();
        foreach (var effect in DynamicEffects)
        {
            effect.Reset();
        }
    }
}
