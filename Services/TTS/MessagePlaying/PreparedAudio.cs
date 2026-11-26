using System;
using System.IO;

namespace TtsStreamSupporter.Services;

public sealed class PreparedAudio : IDisposable
{
    public MemoryStream Wav { get; }
    public float VoiceVolumeMultiplier { get; }

    public PreparedAudio(MemoryStream wav, float voiceVolumeMultiplier = 1.0f)
    {
        Wav = wav;
        VoiceVolumeMultiplier = voiceVolumeMultiplier;
    }

    public void Dispose()
    {
        Wav.Dispose();
    }
}