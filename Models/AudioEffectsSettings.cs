namespace TtsStreamSupporter.Models;

public class AudioEffectSettings
{
    public bool OnlyOneEffect { get; set; } = false;
    public PerWordRmsSetting PerWordRms { get; set; } = new();
    public TimedSwitchEffectSetting TimedEffectSwitch { get; set; } = new();
    public CommandSwitchEffectSetting CommandEffectSwitch { get; set; } = new();

    // NAudio эффекты
    public EffectSetting PitchShift { get; set; } = new() { Strength = 0 };
    public DynamicPitchEffectSetting DynamicPitch { get; set; } = new();
    public EffectSetting Radio { get; set; } = new() { Strength = 70 };

    // NWaves эффекты
    public EffectSetting Echo { get; set; } = new() { Strength = 45 };
    public EffectSetting Chorus { get; set; } = new() { Strength = 55 };
    public EffectSetting Distortion { get; set; } = new() { Strength = 50 };
    public EffectSetting BitCrusher { get; set; } = new() { Strength = 60 };
    public EffectSetting Robot { get; set; } = new() { Strength = 65 };
    public EffectSetting Vibrato { get; set; } = new() { Strength = 50 };
    public EffectSetting Whisper { get; set; } = new() { Strength = 60 };
    public EffectSetting Tremolo { get; set; } = new() { Strength = 55 };

    // Оставлено для обратной совместимости
    public EffectSetting Delay { get; set; } = new();
    public EffectSetting Normalization { get; set; } = new();
}

public class EffectSetting
{
    public bool Enabled { get; set; } = false;
    public int Strength { get; set; } = 50;
    public int Chance { get; set; } = 100;
}

public class DynamicPitchEffectSetting : EffectSetting
{
    public int MinSemitones { get; set; } = -5;
    public int MaxSemitones { get; set; } = 5;
    public double FrequencyHz { get; set; } = 0.8;
}

public class PerWordRmsSetting
{
    public bool Enabled { get; set; } = false;
    public int Strength { get; set; } = 50;
}

public class TimedSwitchEffectSetting
{
    public bool Enabled { get; set; } = false;
    public double IntervalSeconds { get; set; } = 1.0;
}

public class CommandSwitchEffectSetting
{
    public bool Enabled { get; set; } = false;
    public string Command { get; set; } = "|";
}
