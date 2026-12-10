using Avalonia.Controls;
using Avalonia.Input;

namespace TtsStreamSupporter.Views;

public partial class VoicePickerWindow : Window
{
    private bool _isClosing;

    public VoicePickerWindow()
    {
        InitializeComponent();

        Opened += (_, _) => SearchBox.Focus();
        Deactivated += (_, _) => SafeClose();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                SafeClose();
            }
        };
    }

    public void SafeClose()
    {
        if (_isClosing)
            return;

        _isClosing = true;
        Close();
    }
}
