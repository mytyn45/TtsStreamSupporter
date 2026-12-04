using System;
using Avalonia;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using TtsStreamSupporter.Services;

namespace TtsStreamSupporter.ViewModels;

public partial class WordReplacementItemViewModel : ViewModelBase
{
    private static readonly IBrush MatchBackgroundLight = Brush.Parse("#BBDEFB");
    private static readonly IBrush MatchBorderBrushLight = Brush.Parse("#1976D2");
    private static readonly IBrush MatchForegroundLight = Brush.Parse("#0D47A1");

    private static readonly IBrush MatchBackgroundDark = Brush.Parse("#1A365D");
    private static readonly IBrush MatchBorderBrushDark = Brush.Parse("#42A5F5");
    private static readonly IBrush MatchForegroundDark = Brush.Parse("#90CAF9");

    private static readonly IBrush ConflictBackgroundLight = Brush.Parse("#FFF3E0");
    private static readonly IBrush ConflictBorderBrushLight = Brush.Parse("#FF9800");

    private static readonly IBrush ConflictBackgroundDark = Brush.Parse("#3B2A14");
    private static readonly IBrush ConflictBorderBrushDark = Brush.Parse("#F57C00");

    private static readonly IBrush NormalForegroundLight = Brush.Parse("#1F2937");
    private static readonly IBrush NormalForegroundDark = Brush.Parse("#EAECF0");

    [ObservableProperty]
    private string _word;

    [ObservableProperty]
    private string _replacement;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WordBackground))]
    [NotifyPropertyChangedFor(nameof(WordForeground))]
    [NotifyPropertyChangedFor(nameof(WordBorderBrush))]
    [NotifyPropertyChangedFor(nameof(WordBorderThickness))]
    [NotifyPropertyChangedFor(nameof(WordFontWeight))]
    private bool _isWordExactMatch;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReplacementBackground))]
    [NotifyPropertyChangedFor(nameof(ReplacementForeground))]
    [NotifyPropertyChangedFor(nameof(ReplacementBorderBrush))]
    [NotifyPropertyChangedFor(nameof(ReplacementBorderThickness))]
    [NotifyPropertyChangedFor(nameof(ReplacementFontWeight))]
    private bool _isReplacementExactMatch;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WordBackground))]
    [NotifyPropertyChangedFor(nameof(WordBorderBrush))]
    [NotifyPropertyChangedFor(nameof(WordBorderThickness))]
    private bool _isConflict;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConflictBadgeText))]
    private string? _conflictWith;

    public string ConflictBadgeText => string.IsNullOrWhiteSpace(ConflictWith)
        ? "Конфликт"
        : $"Конфликт с '{ConflictWith}'";

    [ObservableProperty]
    private bool _isException;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CreatedAtText))]
    private DateTime _createdAt;

    public string CreatedAtText => CreatedAt == DateTime.MinValue ? "—" : CreatedAt.ToString("dd.MM.yyyy HH:mm");

    public WordReplacementItemViewModel(string word, string replacement, DateTime createdAt = default)
    {
        _word = word;
        _replacement = replacement;
        _createdAt = createdAt;
    }

    public IBrush WordBackground => IsWordExactMatch
        ? (ThemePalette.IsDark ? MatchBackgroundDark : MatchBackgroundLight)
        : IsConflict
            ? (ThemePalette.IsDark ? ConflictBackgroundDark : ConflictBackgroundLight)
            : Brushes.Transparent;

    public IBrush WordForeground => IsWordExactMatch
        ? (ThemePalette.IsDark ? MatchForegroundDark : MatchForegroundLight)
        : (ThemePalette.IsDark ? NormalForegroundDark : NormalForegroundLight);

    public IBrush WordBorderBrush => IsWordExactMatch
        ? (ThemePalette.IsDark ? MatchBorderBrushDark : MatchBorderBrushLight)
        : IsConflict
            ? (ThemePalette.IsDark ? ConflictBorderBrushDark : ConflictBorderBrushLight)
            : Brushes.Transparent;

    public Thickness WordBorderThickness => (IsWordExactMatch || IsConflict) ? new Thickness(1) : new Thickness(0);
    public FontWeight WordFontWeight => IsWordExactMatch ? FontWeight.Bold : FontWeight.Normal;

    public IBrush ReplacementBackground => IsReplacementExactMatch
        ? (ThemePalette.IsDark ? MatchBackgroundDark : MatchBackgroundLight)
        : Brushes.Transparent;

    public IBrush ReplacementForeground => IsReplacementExactMatch
        ? (ThemePalette.IsDark ? MatchForegroundDark : MatchForegroundLight)
        : (ThemePalette.IsDark ? NormalForegroundDark : NormalForegroundLight);

    public IBrush ReplacementBorderBrush => IsReplacementExactMatch
        ? (ThemePalette.IsDark ? MatchBorderBrushDark : MatchBorderBrushLight)
        : Brushes.Transparent;

    public Thickness ReplacementBorderThickness => IsReplacementExactMatch ? new Thickness(1) : new Thickness(0);
    public FontWeight ReplacementFontWeight => IsReplacementExactMatch ? FontWeight.Bold : FontWeight.Normal;

    public void RefreshTheme()
    {
        OnPropertyChanged(nameof(WordBackground));
        OnPropertyChanged(nameof(WordForeground));
        OnPropertyChanged(nameof(WordBorderBrush));
        OnPropertyChanged(nameof(ReplacementBackground));
        OnPropertyChanged(nameof(ReplacementForeground));
        OnPropertyChanged(nameof(ReplacementBorderBrush));
    }
}
