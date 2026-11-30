using AnderUninstaller.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AnderUninstaller.App.ViewModels;

public sealed partial class AppSessionState : ObservableObject, IDisposable
{
    private CancellationTokenSource? _activeCts;

    [ObservableProperty]
    private bool _isDryRunMode;

    [ObservableProperty]
    private ScanMode _defaultScanMode = ScanMode.Moderate;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = "Ready";

    [ObservableProperty]
    private double _progressPercentage;

    public CancellationToken BeginOperation(string status)
    {
        _activeCts?.Cancel();
        _activeCts?.Dispose();
        _activeCts = new CancellationTokenSource();
        IsBusy = true;
        StatusMessage = status;
        ProgressPercentage = 0;
        return _activeCts.Token;
    }

    public void UpdateProgress(OperationProgress progress)
    {
        StatusMessage = $"[{progress.Stage}] {progress.Message}";
        ProgressPercentage = progress.Percentage;
    }

    public void EndOperation(string status)
    {
        IsBusy = false;
        StatusMessage = status;
        ProgressPercentage = 100;
    }

    public void CancelCurrentOperation()
    {
        _activeCts?.Cancel();
        StatusMessage = "Cancelling operation...";
    }

    public void Dispose()
    {
        _activeCts?.Dispose();
        _activeCts = null;
    }
}
