using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace TtsStreamSupporter.Views;

public partial class EngineSelectionWindow : Window
{
    private bool _isClosing;

    public EngineSelectionWindow()
    {
        InitializeComponent();

        Deactivated += (_, _) => SafeClose();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                SafeClose();
            }
        };
    }

    private void OnCloseClicked(object? sender, RoutedEventArgs e)
    {
        SafeClose();
    }

    private void SafeClose()
    {
        if (_isClosing)
            return;

        _isClosing = true;
        Close();
    }
}
