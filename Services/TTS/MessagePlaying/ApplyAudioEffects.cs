using System;
using System.Collections.Generic;
using NAudio.Dsp;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NWaves.Effects;
using NWaves.Effects.Base;
using NWaves.Filters.Base;
using NWaves.Utils;
using TtsStreamSupporter.Models;

namespace TtsStreamSupporter.Services;

public static class ApplyAudioEffects
{
    /// <summary>
    /// Применяет включённые звуковые эффекты (NAudio и NWaves) перед нормализацией.
    /// </summary>
    public static ISampleProvider ApplyPreNormalizationEffects(
        ISampleProvider chain,
        AudioEffectSettings? effects,
        Random? random = null,
        int[]? segmentSampleCounts = null)
    {
        if (effects == null)
            return chain;

        var rng = random ?? Random.Shared;

        bool useCommandSegments = effects.CommandEffectSwitch?.Enabled == true &&
                                  segmentSampleCounts is { Length: > 1 };
        bool useTimedSwitch = effects.TimedEffectSwitch?.Enabled == true &&
                              ShouldRollChance(effects.TimedEffectSwitch.Chance, rng);

        if (useCommandSegments || useTimedSwitch)
        {
            var dynamicPool = effects.DynamicEffects ?? effects;
            var dynamicCandidates = BuildEffectCandidates(dynamicPool);
            var enabledFactories = new List<(EffectSetting Setting, Func<ISampleProvider, ISampleProvider> Apply)>();
            foreach (var candidate in dynamicCandidates)
            {
                if (candidate.Setting.Enabled)
                {
                    enabledFactories.Add(candidate);
                }
            }

            if (enabledFactories.Count > 0)
            {
                return new DynamicSwitchingEffectSampleProvider(
                    chain,
                    enabledFactories,
                    useTimedSwitch ? effects.TimedEffectSwitch!.IntervalSeconds : 0,
                    useCommandSegments ? segmentSampleCounts : null,
                    rng);
            }
        }

        var candidates = BuildEffectCandidates(effects);

        if (effects.OnlyOneEffect)
        {
            var triggered = new List<Func<ISampleProvider, ISampleProvider>>();
            foreach (var (setting, apply) in candidates)
            {
                if (ShouldApply(setting, rng))
                {
                    triggered.Add(apply);
                }
            }

            if (triggered.Count > 0)
            {
                var chosen = triggered[rng.Next(triggered.Count)];
                chain = chosen(chain);
            }

            return chain;
        }

        foreach (var (setting, apply) in candidates)
        {
            if (ShouldApply(setting, rng))
            {
                chain = apply(chain);
            }
        }

        return chain;
    }

    private static bool ShouldRollChance(int chance, Random rng) =>
        chance > 0 && (chance >= 100 || rng.Next(100) < chance);

    private static bool ShouldApply(EffectSetting setting, Random rng) =>
        setting.Enabled && ShouldRollChance(setting.Chance, rng);

    private static (EffectSetting Setting, Func<ISampleProvider, ISampleProvider> Apply)[] BuildEffectCandidates(
        AudioEffectPool pool) =>
        new (EffectSetting Setting, Func<ISampleProvider, ISampleProvider> Apply)[]
        {
            (pool.PitchShift, src =>
            {
                int semitones = Math.Clamp(pool.PitchShift.Strength, -12, 12);
                return semitones == 0
                    ? src
                    : new SmbPitchShiftingSampleProvider(src)
                    {
                        PitchFactor = MathF.Pow(2f, semitones / 12f)
                    };
            }),
            (pool.DynamicPitch, src => new DynamicPitchSampleProvider(
                src,
                pool.DynamicPitch.MinSemitones,
                pool.DynamicPitch.MaxSemitones,
                pool.DynamicPitch.FrequencyHz)),
            (pool.Radio, src =>
            {
                float t = Math.Clamp(pool.Radio.Strength, 0, 200) / 100f;
                return t <= 0f ? src : new RadioFilterSampleProvider(src, t);
            }),
            (pool.Vibrato, src =>
            {
                float t = Math.Clamp(pool.Vibrato.Strength, 0, 200) / 100f;
                return t <= 0f
                    ? src
                    : new NWavesEffectSampleProvider(
                        src,
                        sr => new VibratoEffect(sr, 4f + t * 6f, 0.002f + t * 0.006f, InterpolationMode.Linear, 0.02f),
                        wet: 0.4f + t * 0.6f);
            }),
            (pool.Tremolo, src =>
            {
                float t = Math.Clamp(pool.Tremolo.Strength, 0, 200) / 100f;
                return t <= 0f
                    ? src
                    : new NWavesEffectSampleProvider(
                        src,
                        sr => new TremoloEffect(sr, Math.Clamp(0.3f + t * 0.7f, 0f, 1f), 4f + t * 10f, 0.5f),
                        wet: 0.4f + t * 0.6f);
            }),
            (pool.Robot, src =>
            {
                float t = Math.Clamp(pool.Robot.Strength, 0, 200) / 100f;
                return t <= 0f
                    ? src
                    : new NWavesEffectSampleProvider(
                        src,
                        _ => new RobotEffect(128, 512),
                        wet: 0.35f + t * 0.65f);
            }),
            (pool.Whisper, src =>
            {
                float t = Math.Clamp(pool.Whisper.Strength, 0, 200) / 100f;
                return t <= 0f
                    ? src
                    : new NWavesEffectSampleProvider(
                        src,
                        _ => new WhisperEffect(128, 512),
                        wet: 0.35f + t * 0.65f);
            }),
            (pool.Chorus, src =>
            {
                float t = Math.Clamp(pool.Chorus.Strength, 0, 200) / 100f;
                return t <= 0f
                    ? src
                    : new NWavesEffectSampleProvider(
                        src,
                        sr => new ChorusEffect(
                            sr,
                            new[] { 1.2f + t * 1.5f, 1.8f + t * 2.0f },
                            new[] { 0.004f + t * 0.006f, 0.006f + t * 0.008f }),
                        wet: 0.3f + t * 0.5f);
            }),
            (pool.Distortion, src =>
            {
                float t = Math.Clamp(pool.Distortion.Strength, 0, 200) / 100f;
                return t <= 0f
                    ? src
                    : new NWavesEffectSampleProvider(
                        src,
                        _ => new DistortionEffect(
                            DistortionMode.SoftClipping,
                            inputGain: 1f + t * 9f,
                            outputGain: 1f / (1f + t * 2.5f)),
                        wet: 0.4f + t * 0.6f);
            }),
            (pool.BitCrusher, src =>
            {
                float t = Math.Clamp(pool.BitCrusher.Strength, 0, 200) / 100f;
                if (t <= 0f)
                    return src;

                int bitDepth = Math.Clamp((int)Math.Round(12 - t * 5), 2, 12);
                return new NWavesEffectSampleProvider(
                    src,
                    _ => new BitCrusherEffect(bitDepth),
                    wet: 0.5f + t * 0.5f);
            }),
            (pool.Echo, src =>
            {
                float t = Math.Clamp(pool.Echo.Strength, 0, 200) / 100f;
                return t <= 0f
                    ? src
                    : new NWavesEffectSampleProvider(
                        src,
                        sr => new EchoEffect(
                            sr,
                            delay: 0.12f + t * 0.25f,
                            feedback: Math.Clamp(0.25f + t * 0.35f, 0f, 0.92f),
                            InterpolationMode.Linear,
                            reserveDelay: 0.8f),
                        wet: 0.2f + t * 0.5f);
            })
        };

    /// <summary>
    /// Применяет динамическую компрессию: делает тихие места громче,
    /// а громкие — тише, выравнивая общую громкость.
    /// </summary>
    /// <param name="chain">Входная цепочка сэмплов.</param>
    /// <param name="strength">Сила эффекта от 0 (выкл.) до 10 (максимум).</param>
    public static ISampleProvider ApplyNormalizationIfEnabled(
        ISampleProvider chain,
        float strength)
    {
        strength = Math.Clamp(strength, 0f, 10f);

        if (strength <= 0f)
            return chain;

        // strength 0..10 → threshold от -6дБ (мягко) до -36дБ (жёстко)
        float thresholdDb = -6f - (strength / 10f) * 30f;

        // strength 0..10 → ratio от 1.5:1 до 10:1
        float ratio = 1.5f + (strength / 10f) * 8.5f;

        // компенсируем часть "потерянной" громкости, чтобы тихие
        // сообщения не тонули после компрессии
        float makeupDb = (strength / 10f) * 6f;

        return new CompressorSampleProvider(chain)
        {
            ThresholdDb = thresholdDb,
            Ratio = ratio,
            AttackMs = 8f,
            ReleaseMs = 150f,
            MakeupGainDb = makeupDb
        };
    }

    /// <summary>
    /// Применяет умножение громкости (усиление готового сообщения) в реальном времени
    /// с мягким лимитером, предотвращающим цифровой клиппинг.
    /// </summary>
    public static ISampleProvider ApplyVolume(
        ISampleProvider chain,
        Func<float> volumeGetter)
    {
        return new VolumeSampleProvider(chain, volumeGetter);
    }
}

/// <summary>
/// Усилитель громкости готового аудио с мягким лимитером (soft limiter)
/// для предотвращения жесткого цифрового клиппинга при сильном усилении.
/// </summary>
public class VolumeSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly Func<float> _volumeGetter;

    public WaveFormat WaveFormat => _source.WaveFormat;

    public VolumeSampleProvider(ISampleProvider source, Func<float> volumeGetter)
    {
        _source = source;
        _volumeGetter = volumeGetter;
    }

    public int Read(float[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public int Read(Span<float> buffer)
    {
        int samplesRead = _source.Read(buffer);
        float volume = _volumeGetter();

        if (Math.Abs(volume - 1f) < 1e-4f)
        {
            return samplesRead;
        }

        for (int i = 0; i < samplesRead; i++)
        {
            buffer[i] = SoftLimit(buffer[i] * volume);
        }

        return samplesRead;
    }

    private static float SoftLimit(float x)
    {
        if (x > 0.8f)
        {
            return 0.8f + 0.2f * (float)Math.Tanh((x - 0.8f) / 0.2f);
        }
        if (x < -0.8f)
        {
            return -0.8f + 0.2f * (float)Math.Tanh((x + 0.8f) / 0.2f);
        }
        return x;
    }
}
/// <summary>
/// Простой feed-forward компрессор с envelope follower (attack/release).
/// Уменьшает динамический диапазон: тихие места остаются почти без
/// изменений, громкие — прижимаются к порогу.
/// </summary>
public class CompressorSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private float _envelope;

    /// <summary>Порог срабатывания компрессии, дБ (например, -24).</summary>
    public float ThresholdDb { get; set; } = -24f;

    /// <summary>Коэффициент сжатия, N:1 (например, 4 = 4:1).</summary>
    public float Ratio { get; set; } = 4f;

    /// <summary>Скорость реакции на нарастание громкости, мс.</summary>
    public float AttackMs { get; set; } = 8f;

    /// <summary>Скорость реакции на спад громкости, мс.</summary>
    public float ReleaseMs { get; set; } = 120f;

    /// <summary>Компенсирующее усиление после компрессии, дБ.</summary>
    public float MakeupGainDb { get; set; } = 0f;

    public WaveFormat WaveFormat => _source.WaveFormat;

    public CompressorSampleProvider(ISampleProvider source)
    {
        _source = source;
    }

    public int Read(float[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public int Read(Span<float> buffer)
    {
        int samplesRead = _source.Read(buffer);

        float attackCoef = TimeToCoef(AttackMs);
        float releaseCoef = TimeToCoef(ReleaseMs);
        float thresholdLinear = DbToLinear(ThresholdDb);
        float makeupLinear = DbToLinear(MakeupGainDb);

        for (int i = 0; i < samplesRead; i++)
        {
            float sample = buffer[i];
            float inputAbs = Math.Abs(sample);

            // envelope follower
            _envelope = inputAbs > _envelope
                ? attackCoef * _envelope + (1 - attackCoef) * inputAbs
                : releaseCoef * _envelope + (1 - releaseCoef) * inputAbs;

            float gain = 1f;

            if (_envelope > thresholdLinear && _envelope > 1e-6f)
            {
                float envelopeDb = LinearToDb(_envelope);
                float overDb = envelopeDb - ThresholdDb;
                float compressedOverDb = overDb / Ratio;
                float gainDb = compressedOverDb - overDb; // отрицательное значение
                gain = DbToLinear(gainDb);
            }

            buffer[i] = sample * gain * makeupLinear;
        }

        return samplesRead;
    }

    private float TimeToCoef(float ms) =>
        (float)Math.Exp(-1.0 / (WaveFormat.SampleRate * (ms / 1000.0)));

    private static float DbToLinear(float db) =>
        (float)Math.Pow(10, db / 20.0);

    private static float LinearToDb(float linear) =>
        20f * (float)Math.Log10(Math.Max(linear, 1e-6f));
}

/// <summary>
/// Полосно-пропускающий фильтр NAudio (эффект рации / телефона).
/// </summary>
public sealed class RadioFilterSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly float _wet;
    private readonly float _drive;
    private readonly BiQuadFilter[] _highPass;
    private readonly BiQuadFilter[] _lowPass;

    public WaveFormat WaveFormat => _source.WaveFormat;

    public RadioFilterSampleProvider(ISampleProvider source, float intensity)
    {
        _source = source;
        float clamped = Math.Clamp(intensity, 0f, 2f);
        _wet = Math.Clamp(clamped, 0f, 1f);
        _drive = 1.4f + clamped * 1.2f;

        int sr = source.WaveFormat.SampleRate;
        int channels = Math.Max(1, source.WaveFormat.Channels);
        float hpFreq = Math.Min(800f, 250f + clamped * 250f);
        float lpFreq = Math.Max(1400f, 4500f - clamped * 1700f);

        _highPass = new BiQuadFilter[channels];
        _lowPass = new BiQuadFilter[channels];
        for (int c = 0; c < channels; c++)
        {
            _highPass[c] = BiQuadFilter.HighPassFilter(sr, hpFreq, 0.9f);
            _lowPass[c] = BiQuadFilter.LowPassFilter(sr, lpFreq, 0.9f);
        }
    }

    public int Read(float[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public int Read(Span<float> buffer)
    {
        int samplesRead = _source.Read(buffer);
        int channels = _highPass.Length;

        for (int i = 0; i < samplesRead; i++)
        {
            int ch = i % channels;
            float dry = buffer[i];
            float filtered = _lowPass[ch].Transform(_highPass[ch].Transform(dry));
            float saturated = MathF.Tanh(filtered * _drive);
            buffer[i] = dry * (1f - _wet) + saturated * _wet;
        }

        return samplesRead;
    }
}

/// <summary>
/// Обёртка для применения эффектов NWaves в цепочке ISampleProvider (покадрово, с учётом каналов).
/// </summary>
public sealed class NWavesEffectSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly IOnlineFilter[] _channelEffects;

    public WaveFormat WaveFormat => _source.WaveFormat;

    public NWavesEffectSampleProvider(
        ISampleProvider source,
        Func<int, IOnlineFilter> effectFactory,
        float wet)
    {
        _source = source;
        float clampedWet = Math.Clamp(wet, 0f, 1f);
        int channels = Math.Max(1, source.WaveFormat.Channels);
        _channelEffects = new IOnlineFilter[channels];

        for (int c = 0; c < channels; c++)
        {
            var effect = effectFactory(source.WaveFormat.SampleRate);
            if (effect is IMixable mixable)
            {
                mixable.Wet = clampedWet;
                mixable.Dry = 1f - clampedWet;
            }

            _channelEffects[c] = effect;
        }
    }

    public int Read(float[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public int Read(Span<float> buffer)
    {
        int samplesRead = _source.Read(buffer);
        int channels = _channelEffects.Length;

        for (int i = 0; i < samplesRead; i++)
        {
            float processed = _channelEffects[i % channels].Process(buffer[i]);
            buffer[i] = float.IsFinite(processed) ? Math.Clamp(processed, -1.5f, 1.5f) : buffer[i];
        }

        return samplesRead;
    }
}

/// <summary>
/// Плавная динамическая смена тона по синусоиде (от минимального уровня к максимальному) на базе NAudio SmbPitchShiftingSampleProvider.
/// </summary>
public sealed class DynamicPitchSampleProvider : ISampleProvider
{
    private const int SubBlockFrames = 256;

    private readonly SmbPitchShiftingSampleProvider _pitchProvider;
    private readonly int _channels;
    private readonly int _sampleRate;
    private readonly float _minSemitones;
    private readonly float _maxSemitones;
    private readonly double _frequencyHz;
    private double _phase;

    public WaveFormat WaveFormat => _pitchProvider.WaveFormat;

    public DynamicPitchSampleProvider(
        ISampleProvider source,
        int minSemitones,
        int maxSemitones,
        double frequencyHz)
    {
        float clampedMin = Math.Clamp(minSemitones, -12, 12);
        float clampedMax = Math.Clamp(maxSemitones, -12, 12);
        _minSemitones = Math.Min(clampedMin, clampedMax);
        _maxSemitones = Math.Max(clampedMin, clampedMax);
        _frequencyHz = Math.Clamp(frequencyHz, 0.05, 10.0);

        _channels = Math.Max(1, source.WaveFormat.Channels);
        _sampleRate = Math.Max(1, source.WaveFormat.SampleRate);
        _pitchProvider = new SmbPitchShiftingSampleProvider(source)
        {
            PitchFactor = MathF.Pow(2f, _minSemitones / 12f)
        };
    }

    public int Read(float[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public int Read(Span<float> buffer)
    {
        int totalRead = 0;
        int maxChunkSamples = SubBlockFrames * _channels;

        while (totalRead < buffer.Length)
        {
            // Плавный переход по синусоиде от минимума (phase=0 -> 0) к максимуму (phase=PI -> 1) и обратно
            double lfo01 = 0.5 - 0.5 * Math.Cos(_phase);
            double semitones = _minSemitones + (_maxSemitones - _minSemitones) * lfo01;
            _pitchProvider.PitchFactor = MathF.Pow(2f, (float)(semitones / 12.0));

            int toRead = Math.Min(maxChunkSamples, buffer.Length - totalRead);
            int read = _pitchProvider.Read(buffer.Slice(totalRead, toRead));
            if (read <= 0)
                break;

            totalRead += read;

            double framesRead = (double)read / _channels;
            _phase += 2.0 * Math.PI * _frequencyHz * framesRead / _sampleRate;
            if (_phase >= 2.0 * Math.PI)
                _phase %= 2.0 * Math.PI;

            if (read < toRead)
                break;
        }

        return totalRead;
    }
}

/// <summary>
/// Динамически переключает звуковой эффект во время воспроизведения:
/// либо по команде (на границах сегментов), либо через заданный интервал времени (раз в N секунд).
/// </summary>
public sealed class DynamicSwitchingEffectSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly Random _rng;
    private readonly SwitchableWindowSource _windowSource;
    private readonly (EffectSetting Setting, ISampleProvider Provider)[] _effectSlots;

    private readonly int _channels;
    private readonly int _windowSamples;
    private readonly double _timedIntervalMs;
    private readonly int[]? _segmentSampleCounts;

    private readonly float[] _rawWindow;
    private readonly float[] _processedWindow;
    private int _pendingOffset;
    private int _pendingCount;

    private int _activeIndex;
    private double _elapsedMs;
    private int _currentSegmentIndex;
    private int _samplesInSegment;

    public WaveFormat WaveFormat => _source.WaveFormat;

    public DynamicSwitchingEffectSampleProvider(
        ISampleProvider source,
        IReadOnlyList<(EffectSetting Setting, Func<ISampleProvider, ISampleProvider> Apply)> enabledEffects,
        double timedIntervalSeconds,
        int[]? segmentSampleCounts,
        Random rng)
    {
        _source = source;
        _rng = rng;
        _channels = Math.Max(1, source.WaveFormat.Channels);
        int sampleRate = Math.Max(1, source.WaveFormat.SampleRate);

        int windowFrames = Math.Max(64, sampleRate / 100); // ~10 мс окно
        _windowSamples = windowFrames * _channels;

        _segmentSampleCounts = segmentSampleCounts is { Length: > 1 } ? segmentSampleCounts : null;
        _timedIntervalMs = timedIntervalSeconds > 0
            ? Math.Clamp(timedIntervalSeconds, 0.1, 30.0) * 1000.0
            : 0;

        _rawWindow = new float[_windowSamples];
        _processedWindow = new float[_windowSamples];
        _windowSource = new SwitchableWindowSource(source.WaveFormat);

        _effectSlots = new (EffectSetting, ISampleProvider)[enabledEffects.Count];
        for (int i = 0; i < enabledEffects.Count; i++)
        {
            _effectSlots[i] = (enabledEffects[i].Setting, enabledEffects[i].Apply(_windowSource));
        }

        _activeIndex = PickNextEffectIndex(initial: true);
    }

    public int Read(float[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public int Read(Span<float> buffer)
    {
        int totalWritten = 0;

        while (totalWritten < buffer.Length)
        {
            if (_pendingCount > 0)
            {
                int toCopy = Math.Min(_pendingCount, buffer.Length - totalWritten);
                _processedWindow.AsSpan(_pendingOffset, toCopy).CopyTo(buffer.Slice(totalWritten, toCopy));
                _pendingOffset += toCopy;
                _pendingCount -= toCopy;
                totalWritten += toCopy;
                continue;
            }

            int toReadFromSource = _windowSamples;
            if (_segmentSampleCounts != null && _currentSegmentIndex < _segmentSampleCounts.Length)
            {
                int remainingInSegment = _segmentSampleCounts[_currentSegmentIndex] - _samplesInSegment;
                if (remainingInSegment <= 0 && _currentSegmentIndex + 1 < _segmentSampleCounts.Length)
                {
                    _currentSegmentIndex++;
                    _samplesInSegment = 0;
                    _activeIndex = PickNextEffectIndex(initial: false);
                    remainingInSegment = _segmentSampleCounts[_currentSegmentIndex];
                }

                if (remainingInSegment > 0)
                {
                    toReadFromSource = Math.Min(toReadFromSource, remainingInSegment);
                }
            }

            int read = _source.Read(_rawWindow.AsSpan(0, toReadFromSource));
            if (read <= 0)
                break;

            if (_segmentSampleCounts != null)
                _samplesInSegment += read;

            if (_timedIntervalMs > 0)
                UpdateTimedSwitchState(read);

            _windowSource.SetWindow(_rawWindow, read);
            var active = _effectSlots[_activeIndex];
            int processed = active.Provider.Read(_processedWindow.AsSpan(0, read));
            if (processed <= 0)
                break;

            _pendingOffset = 0;
            _pendingCount = processed;

            if (read < toReadFromSource)
            {
                int toCopy = Math.Min(_pendingCount, buffer.Length - totalWritten);
                _processedWindow.AsSpan(_pendingOffset, toCopy).CopyTo(buffer.Slice(totalWritten, toCopy));
                _pendingOffset += toCopy;
                _pendingCount -= toCopy;
                totalWritten += toCopy;
                break;
            }
        }

        return totalWritten;
    }

    private void UpdateTimedSwitchState(int sampleCount)
    {
        double windowDurationMs = ((double)sampleCount / _channels) * 1000.0 / _source.WaveFormat.SampleRate;
        _elapsedMs += windowDurationMs;

        if (_elapsedMs >= _timedIntervalMs)
        {
            _elapsedMs %= _timedIntervalMs;
            _activeIndex = PickNextEffectIndex(initial: false);
        }
    }

    private int PickNextEffectIndex(bool initial)
    {
        if (_effectSlots.Length <= 1)
            return 0;

        if (initial)
            return _rng.Next(_effectSlots.Length);

        int next = _rng.Next(_effectSlots.Length - 1);
        return next >= _activeIndex ? next + 1 : next;
    }

    private sealed class SwitchableWindowSource : ISampleProvider
    {
        private float[] _window = Array.Empty<float>();
        private int _length;
        private int _offset;

        public WaveFormat WaveFormat { get; }

        public SwitchableWindowSource(WaveFormat waveFormat)
        {
            WaveFormat = waveFormat;
        }

        public void SetWindow(float[] buffer, int length)
        {
            _window = buffer;
            _length = length;
            _offset = 0;
        }

        public int Read(float[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public int Read(Span<float> buffer)
        {
            int available = _length - _offset;
            if (available <= 0)
                return 0;

            int toCopy = Math.Min(available, buffer.Length);
            _window.AsSpan(_offset, toCopy).CopyTo(buffer);
            _offset += toCopy;
            return toCopy;
        }
    }
}