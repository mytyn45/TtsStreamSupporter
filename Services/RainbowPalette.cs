using System;
using Avalonia.Media;

namespace TtsStreamSupporter.Services;

/// <summary>
/// Палитра из 7 классических цветов радуги (1 — Красный ... 7 — Фиолетовый) с адаптацией под светлую и тёмную тему.
/// </summary>
public static class RainbowPalette
{
    private static readonly IBrush[] BadgeBackgrounds =
    [
        Brush.Parse("#E53935"), // 1. Красный
        Brush.Parse("#FB8C00"), // 2. Оранжевый
        Brush.Parse("#FDD835"), // 3. Жёлтый
        Brush.Parse("#43A047"), // 4. Зелёный
        Brush.Parse("#00ACC1"), // 5. Голубой
        Brush.Parse("#1E88E5"), // 6. Синий
        Brush.Parse("#8E24AA")  // 7. Фиолетовый
    ];

    private static readonly IBrush DarkBadgeForeground = Brush.Parse("#1F2937");

    private static readonly IBrush[] RowBgLight =
    [
        Brush.Parse("#FFEBEE"), // 1. Красный
        Brush.Parse("#FFF3E0"), // 2. Оранжевый
        Brush.Parse("#FFFDE7"), // 3. Жёлтый
        Brush.Parse("#E8F5E9"), // 4. Зелёный
        Brush.Parse("#E0F7FA"), // 5. Голубой
        Brush.Parse("#E8EAF6"), // 6. Синий
        Brush.Parse("#F3E5F5")  // 7. Фиолетовый
    ];

    private static readonly IBrush[] RowBorderLight =
    [
        Brush.Parse("#EF9A9A"),
        Brush.Parse("#FFCC80"),
        Brush.Parse("#FFF176"),
        Brush.Parse("#A5D6A7"),
        Brush.Parse("#80DEEA"),
        Brush.Parse("#9FA8DA"),
        Brush.Parse("#CE93D8")
    ];

    private static readonly IBrush[] RowBgDark =
    [
        Brush.Parse("#381B1F"), // 1. Красный
        Brush.Parse("#382616"), // 2. Оранжевый
        Brush.Parse("#363115"), // 3. Жёлтый
        Brush.Parse("#1A3222"), // 4. Зелёный
        Brush.Parse("#163138"), // 5. Голубой
        Brush.Parse("#1B243E"), // 6. Синий
        Brush.Parse("#2C1D38")  // 7. Фиолетовый
    ];

    private static readonly IBrush[] RowBorderDark =
    [
        Brush.Parse("#9E2E38"),
        Brush.Parse("#A8601A"),
        Brush.Parse("#9E8D1F"),
        Brush.Parse("#2F7D47"),
        Brush.Parse("#1D7E8F"),
        Brush.Parse("#38529E"),
        Brush.Parse("#7B3F9E")
    ];

    public static IBrush GetBadgeBackground(int zeroBasedIndex)
    {
        int i = Math.Clamp(zeroBasedIndex, 0, 6);
        return BadgeBackgrounds[i];
    }

    public static IBrush GetBadgeForeground(int zeroBasedIndex)
    {
        int i = Math.Clamp(zeroBasedIndex, 0, 6);
        // На жёлтом фоне тёмный шрифт читается намного чётче белого
        return i == 2 ? DarkBadgeForeground : Brushes.White;
    }

    public static IBrush GetRowBackground(int zeroBasedIndex, bool isDark)
    {
        int i = Math.Clamp(zeroBasedIndex, 0, 6);
        return isDark ? RowBgDark[i] : RowBgLight[i];
    }

    public static IBrush GetRowBorder(int zeroBasedIndex, bool isDark)
    {
        int i = Math.Clamp(zeroBasedIndex, 0, 6);
        return isDark ? RowBorderDark[i] : RowBorderLight[i];
    }
}
