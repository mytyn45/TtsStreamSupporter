using System;
using System.IO;

namespace TtsStreamSupporter.Services;

public sealed class PreparedAudio : IDisposable
{
    public MemoryStream Wav { get; }
    public float VoiceVolumeMultiplier { get; }
    public int[]? SegmentSampleCounts { get; }

    public PreparedAudio(
        MemoryStream wav,
        float voiceVolumeMultiplier = 1.0f,
        int[]? segmentSampleCounts = null)
    {
        Wav = wav;
        VoiceVolumeMultiplier = voiceVolumeMultiplier;
        SegmentSampleCounts = segmentSampleCounts;
    }

    public void Dispose()
    {
        Wav.Dispose();
    }
}