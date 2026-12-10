using System;
using System.Diagnostics;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace TtsStreamSupporter.ViewModels;

public partial class WhereToGetVoicesTabViewModel : ViewModelBase
{
    [RelayCommand]
    private void OpenUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Не удалось открыть ссылку {Url}", url);
        }
    }
}
