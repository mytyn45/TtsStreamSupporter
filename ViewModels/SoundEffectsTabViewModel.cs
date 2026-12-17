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

    public string ChanceDisplay => $"{Chance}%";

    public SoundEffectItemViewModel(
        string title,
        string description,
        string engineBadge,
        EffectSetting model,
        Action onChanged,
        int minStrength = 0,
        int maxStrength = 100,
        string strengthUnit = "%",
        int? defaultStrength = null)
    {
        Title = title;
        Description = description;
        EngineBadge = engineBadge;
        _model = model;
        _onChanged = onChanged;
        MinStrength = minStrength;
        MaxStrength = maxStrength;
        StrengthUnit = strengthUnit;
        _defaultStrength = defaultStrength ?? model.Strength;
    }

    public void Reset()
    {
        Enabled = false;
        Strength = _defaultStrength;
        Chance = 100;
    }
}

public partial class SoundEffectsTabViewModel : ViewModelBase
{
    private readonly SettingsService _settings;

    public ObservableCollection<SoundEffectItemViewModel> Effects { get; } = new();

    private DynamicPitchEffectSetting DynamicPitchModel =>
        _settings.Settings.AudioEffects.DynamicPitch ??= new DynamicPitchEffectSetting();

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

    private PerWordRmsSetting PerWordRmsModel =>
        _settings.Settings.AudioEffects.PerWordRms ??= new PerWordRmsSetting();

    private TimedSwitchEffectSetting TimedEffectSwitchModel =>
        _settings.Settings.AudioEffects.TimedEffectSwitch ??= new TimedSwitchEffectSetting();

    private CommandSwitchEffectSetting CommandEffectSwitchModel =>
        _settings.Settings.AudioEffects.CommandEffectSwitch ??= new CommandSwitchEffectSetting();

    [ObservableProperty]
    private bool _hasCommandConflict;

    [ObservableProperty]
    private string _commandConflictMessage = string.Empty;

    public bool PerWordRmsEnabled
    {
        get => PerWordRmsModel.Enabled;
        set
        {
            if (PerWordRmsModel.Enabled != value)
            {
                PerWordRmsModel.Enabled = value;
                if (value)
                {
                    DisableOtherDynamicModes(except: "rms");
                }

                OnPropertyChanged();
                ValidateCommandConflicts();
                _ = _settings.DelayedSave();
            }
        }
    }

    public bool TimedEffectSwitchEnabled
    {
        get => TimedEffectSwitchModel.Enabled;
        set
        {
            if (TimedEffectSwitchModel.Enabled != value)
            {
                TimedEffectSwitchModel.Enabled = value;
                if (value)
                {
                    DisableOtherDynamicModes(except: "timed");
                }

                OnPropertyChanged();
                ValidateCommandConflicts();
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
                if (value)
                {
                    DisableOtherDynamicModes(except: "command");
                }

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

    private void DisableOtherDynamicModes(string except)
    {
        if (except != "rms" && PerWordRmsModel.Enabled)
        {
            PerWordRmsModel.Enabled = false;
            OnPropertyChanged(nameof(PerWordRmsEnabled));
        }

        if (except != "timed" && TimedEffectSwitchModel.Enabled)
        {
            TimedEffectSwitchModel.Enabled = false;
            OnPropertyChanged(nameof(TimedEffectSwitchEnabled));
        }

        if (except != "command" && CommandEffectSwitchModel.Enabled)
        {
            CommandEffectSwitchModel.Enabled = false;
            OnPropertyChanged(nameof(CommandEffectSwitchEnabled));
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

    public string TimedEffectSwitchDisplay => $"{TimedEffectSwitchSeconds:0.0} сек";

    public int PerWordRmsStrength
    {
        get => PerWordRmsModel.Strength;
        set
        {
            int clamped = Math.Clamp(value, 0, 100);
            if (PerWordRmsModel.Strength != clamped)
            {
                PerWordRmsModel.Strength = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(PerWordRmsStrengthDisplay));
                OnPropertyChanged(nameof(PerWordRmsDetailsText));
                _ = _settings.DelayedSave();
            }
        }
    }

    public string PerWordRmsStrengthDisplay => $"{PerWordRmsStrength}%";

    public string PerWordRmsDetailsText
    {
        get
        {
            float t = PerWordRmsStrength / 100f;
            float thresholdDb = -46f + t * 18f;
            double minPauseMs = 130.0 - t * 80.0;
            return $"Порог тишины: {thresholdDb:0} дБ  •  Мин. пауза: {minPauseMs:0} мс";
        }
    }

    public string ActivePoolCountText
    {
        get
        {
            int count = (DynamicPitchEnabled ? 1 : 0);
            foreach (var fx in Effects)
            {
                if (fx.Enabled) count++;
            }

            return count == 0
                ? "В пуле сейчас 0 эффектов — включите нужные эффекты на подвкладке «Эффекты»."
                : $"В пуле активных эффектов: {count} (выбираются динамически).";
        }
    }

    public bool DynamicPitchEnabled
    {
        get => DynamicPitchModel.Enabled;
        set
        {
            if (DynamicPitchModel.Enabled != value)
            {
                DynamicPitchModel.Enabled = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ActivePoolCountText));
                _ = _settings.DelayedSave();
            }
        }
    }

    public int DynamicPitchMinSemitones
    {
        get => DynamicPitchModel.MinSemitones;
        set
        {
            int clamped = Math.Clamp(value, -12, 12);
            if (DynamicPitchModel.MinSemitones != clamped)
            {
                DynamicPitchModel.MinSemitones = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DynamicPitchMinDisplay));
                _ = _settings.DelayedSave();
            }
        }
    }

    public int DynamicPitchMaxSemitones
    {
        get => DynamicPitchModel.MaxSemitones;
        set
        {
            int clamped = Math.Clamp(value, -12, 12);
            if (DynamicPitchModel.MaxSemitones != clamped)
            {
                DynamicPitchModel.MaxSemitones = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DynamicPitchMaxDisplay));
                _ = _settings.DelayedSave();
            }
        }
    }

    public double DynamicPitchFrequencyHz
    {
        get => DynamicPitchModel.FrequencyHz;
        set
        {
            double rounded = Math.Round(Math.Clamp(value, 0.1, 5.0), 1);
            if (Math.Abs(DynamicPitchModel.FrequencyHz - rounded) > 0.001)
            {
                DynamicPitchModel.FrequencyHz = rounded;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DynamicPitchFrequencyDisplay));
                _ = _settings.DelayedSave();
            }
        }
    }

    public int DynamicPitchChance
    {
        get => DynamicPitchModel.Chance;
        set
        {
            int clamped = Math.Clamp(value, 0, 100);
            if (DynamicPitchModel.Chance != clamped)
            {
                DynamicPitchModel.Chance = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DynamicPitchChanceDisplay));
                _ = _settings.DelayedSave();
            }
        }
    }

    public string DynamicPitchMinDisplay => DynamicPitchMinSemitones > 0
        ? $"+{DynamicPitchMinSemitones} п/т"
        : $"{DynamicPitchMinSemitones} п/т";

    public string DynamicPitchMaxDisplay => DynamicPitchMaxSemitones > 0
        ? $"+{DynamicPitchMaxSemitones} п/т"
        : $"{DynamicPitchMaxSemitones} п/т";

    public string DynamicPitchFrequencyDisplay => $"{DynamicPitchFrequencyHz:0.0} Гц";
    public string DynamicPitchChanceDisplay => $"{DynamicPitchChance}%";

    public SoundEffectsTabViewModel(SettingsService settings)
    {
        _settings = settings;
        var fx = _settings.Settings.AudioEffects ??= new AudioEffectSettings();
        Action save = () =>
        {
            OnPropertyChanged(nameof(ActivePoolCountText));
            _ = _settings.DelayedSave();
        };

        Effects.Add(new SoundEffectItemViewModel(
            "Смена тона (Pitch Shift)",
            "Повышает или понижает высоту голоса от -12 до +12 полутонов",
            "NAudio", fx.PitchShift, save, minStrength: -12, maxStrength: 12, strengthUnit: "п/т", defaultStrength: 0));

        Effects.Add(new SoundEffectItemViewModel(
            "Рация / Телефон",
            "Полосовой фильтр (BiQuadFilter) с лёгким перегрузом как в рации",
            "NAudio", fx.Radio, save, defaultStrength: 70));

        Effects.Add(new SoundEffectItemViewModel(
            "Эхо (Echo)",
            "Повторяющееся затухающее эхо",
            "NWaves", fx.Echo, save, defaultStrength: 45));

        Effects.Add(new SoundEffectItemViewModel(
            "Хорус (Chorus)",
            "Объёмное многоголосное звучание",
            "NWaves", fx.Chorus, save, defaultStrength: 55));

        Effects.Add(new SoundEffectItemViewModel(
            "Дисторшн / Перегруз",
            "Мягкое перегруженное звучание (Soft Clipping)",
            "NWaves", fx.Distortion, save, defaultStrength: 50));

        Effects.Add(new SoundEffectItemViewModel(
            "Биткрашер (BitCrusher)",
            "Ретро-эффект пониженной разрядности звука (8-bit)",
            "NWaves", fx.BitCrusher, save, defaultStrength: 60));

        Effects.Add(new SoundEffectItemViewModel(
            "Робот (Robot)",
            "Металлический роботизированный голос",
            "NWaves", fx.Robot, save, defaultStrength: 65));

        Effects.Add(new SoundEffectItemViewModel(
            "Вибрато (Vibrato)",
            "Плавная пульсация высоты тона",
            "NWaves", fx.Vibrato, save, defaultStrength: 50));

        Effects.Add(new SoundEffectItemViewModel(
            "Шёпот (Whisper)",
            "Эффект шёпота / шипящего голоса",
            "NWaves", fx.Whisper, save, defaultStrength: 60));

        Effects.Add(new SoundEffectItemViewModel(
            "Тремоло (Tremolo)",
            "Ритмичная пульсация громкости",
            "NWaves", fx.Tremolo, save, defaultStrength: 55));

        _settings.SettingsSaved += () =>
        {
            Dispatcher.UIThread.Post(ValidateCommandConflicts);
        };
        ValidateCommandConflicts();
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
        PerWordRmsEnabled = false;
        TimedEffectSwitchEnabled = false;
        CommandEffectSwitchEnabled = false;
        DynamicPitchEnabled = false;
        foreach (var effect in Effects)
        {
            effect.Enabled = false;
        }
    }

    [RelayCommand]
    private void ResetAll()
    {
        PerWordRmsEnabled = false;
        PerWordRmsStrength = 50;
        TimedEffectSwitchEnabled = false;
        TimedEffectSwitchSeconds = 1.0;
        CommandEffectSwitchEnabled = false;
        CommandEffectSwitchCommand = "|";
        DynamicPitchEnabled = false;
        DynamicPitchMinSemitones = -5;
        DynamicPitchMaxSemitones = 5;
        DynamicPitchFrequencyHz = 0.8;
        DynamicPitchChance = 100;

        foreach (var effect in Effects)
        {
            effect.Reset();
        }
    }
}
