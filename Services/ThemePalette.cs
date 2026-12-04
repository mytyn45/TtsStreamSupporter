using System;
using Avalonia;
using Avalonia.Styling;

namespace TtsStreamSupporter.Services;

public static class ThemePalette
{
    public static bool IsDark =>
        Application.Current?.ActualThemeVariant == ThemeVariant.Dark;

    public static event Action? ThemeChanged;

    public static void Attach(Application app)
    {
        app.ActualThemeVariantChanged += (_, _) =>
        {
            ThemeChanged?.Invoke();
        };
    }

    public static void SetDarkTheme(bool isDark)
    {
        if (Application.Current != null)
        {
            Application.Current.RequestedThemeVariant = isDark
                ? ThemeVariant.Dark
                : ThemeVariant.Light;
        }
    }
}
