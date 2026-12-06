using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TtsStreamSupporter.Services;

public partial class PipelineStepTrace : ObservableObject
{
    private static readonly IBrush TextPrimaryLight = Brush.Parse("#1F2937");
    private static readonly IBrush TextPrimaryDark = Brush.Parse("#EAECF0");

    private static readonly IBrush TextMutedLight = Brush.Parse("#6B7280");
    private static readonly IBrush TextMutedDark = Brush.Parse("#9CA3AF");

    public int ZeroBasedIndex { get; init; }
    public int StepNumber => ZeroBasedIndex + 1;
    public string StepTitle { get; init; } = string.Empty;
    public string DetailText { get; init; } = string.Empty;
    public bool WasModified { get; init; }
    public bool IsSkipped { get; init; }
    public bool IsSpeakStep { get; init; }

    public IBrush BadgeBackground => RainbowPalette.GetBadgeBackground(ZeroBasedIndex);
    public IBrush BadgeForeground => RainbowPalette.GetBadgeForeground(ZeroBasedIndex);
    public IBrush RowBackground => RainbowPalette.GetRowBackground(ZeroBasedIndex, ThemePalette.IsDark);
    public IBrush RowBorderBrush => RainbowPalette.GetRowBorder(ZeroBasedIndex, ThemePalette.IsDark);

    public IBrush DetailForeground => IsSkipped
        ? (ThemePalette.IsDark ? TextMutedDark : TextMutedLight)
        : (WasModified || IsSpeakStep)
            ? (ThemePalette.IsDark ? TextPrimaryDark : TextPrimaryLight)
            : (ThemePalette.IsDark ? TextMutedDark : TextMutedLight);

    public FontWeight DetailFontWeight => (WasModified || IsSpeakStep) ? FontWeight.SemiBold : FontWeight.Normal;

    public void RefreshTheme()
    {
        OnPropertyChanged(nameof(RowBackground));
        OnPropertyChanged(nameof(RowBorderBrush));
        OnPropertyChanged(nameof(DetailForeground));
    }
}

public partial class PipelineMessageLogEntry : ObservableObject
{
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public string Platform { get; init; } = string.Empty;
    public string Username { get; init; } = string.Empty;
    public string OriginalMessage { get; init; } = string.Empty;
    public string FinalStatus { get; init; } = string.Empty;
    public IReadOnlyList<PipelineStepTrace> Steps { get; init; } = Array.Empty<PipelineStepTrace>();

    public string TimeText => Timestamp.ToString("HH:mm:ss");
    public string HeaderText => string.IsNullOrWhiteSpace(Platform)
        ? Username
        : $"[{Platform}] {Username}";

    public void RefreshTheme()
    {
        foreach (var step in Steps)
        {
            step.RefreshTheme();
        }
    }
}

public class MessagePipelineLogService
{
    private const int MaxEntries = 100;

    public ObservableCollection<PipelineMessageLogEntry> Entries { get; } = new();

    public MessagePipelineLogService()
    {
        ThemePalette.ThemeChanged += () =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                foreach (var entry in Entries)
                {
                    entry.RefreshTheme();
                }
            });
        };
    }

    public void AddEntry(PipelineMessageLogEntry entry)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            AddInternal(entry);
        }
        else
        {
            Dispatcher.UIThread.Post(() => AddInternal(entry));
        }
    }

    private void AddInternal(PipelineMessageLogEntry entry)
    {
        Entries.Insert(0, entry);
        while (Entries.Count > MaxEntries)
        {
            Entries.RemoveAt(Entries.Count - 1);
        }
    }

    public void Clear()
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            Entries.Clear();
        }
        else
        {
            Dispatcher.UIThread.Post(() => Entries.Clear());
        }
    }
}
