using System.Collections.ObjectModel;
using AnderUninstaller.App.Localization;
using AnderUninstaller.App.Services;
using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Cleaners;
using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnderUninstaller.App.ViewModels;

public sealed partial class ToolsHubViewModel : ObservableObject
{
    private readonly AutorunManagerService _autorunManager;
    private readonly Dictionary<CleanerToolKind, ICleanerModule> _cleanerModules;
    private readonly SecureFileShredder _shredder;
    private readonly WindowsQuickToolsCatalog _quickTools;
    private readonly IDialogService _dialogs;
    private readonly AppSessionState _session;

    public ToolsHubViewModel(
        AutorunManagerService autorunManager,
        IEnumerable<ICleanerModule> cleanerModules,
        SecureFileShredder shredder,
        WindowsQuickToolsCatalog quickTools,
        IDialogService dialogs,
        AppSessionState session)
    {
        _autorunManager = autorunManager ?? throw new ArgumentNullException(nameof(autorunManager));
        _cleanerModules = (cleanerModules ?? throw new ArgumentNullException(nameof(cleanerModules)))
            .ToDictionary(m => m.ToolKind);
        _shredder = shredder ?? throw new ArgumentNullException(nameof(shredder));
        _quickTools = quickTools ?? throw new ArgumentNullException(nameof(quickTools));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _session = session ?? throw new ArgumentNullException(nameof(session));

        foreach (var tool in WindowsQuickToolsCatalog.GetTools())
        {
            QuickTools.Add(tool);
        }
    }

    public ObservableCollection<AutorunEntry> AutorunEntries { get; } = [];
    public ObservableCollection<CleanerItem> ScannedCleanerItems { get; } = [];
    public ObservableCollection<string> ShredTargets { get; } = [];
    public ObservableCollection<WindowsQuickTool> QuickTools { get; } = [];

    public IReadOnlyList<SecureDeletePasses> ShredPassOptions { get; } =
    [
        SecureDeletePasses.OnePass,
        SecureDeletePasses.ThreePass,
        SecureDeletePasses.SevenPass
    ];

    [ObservableProperty]
    private CleanerToolKind _activeTool = CleanerToolKind.AutorunManager;

    [ObservableProperty]
    private AutorunEntry? _selectedAutorun;

    [ObservableProperty]
    private SecureDeletePasses _selectedShredPasses = SecureDeletePasses.ThreePass;

    [ObservableProperty]
    private string _executionOutput = string.Empty;

    [ObservableProperty]
    private long _totalScannedBytes;

    public bool IsAutorunView => ActiveTool == CleanerToolKind.AutorunManager;
    public bool IsCleanerModuleView => ActiveTool is CleanerToolKind.JunkFilesCleaner
        or CleanerToolKind.BrowserCleaner
        or CleanerToolKind.MicrosoftOfficeCleaner
        or CleanerToolKind.WindowsCleaner
        or CleanerToolKind.UsageTraceCleaner;
    public bool IsShredderView => ActiveTool == CleanerToolKind.SecureFileShredder;
    public bool IsQuickToolsView => ActiveTool == CleanerToolKind.WindowsQuickTools;

    partial void OnActiveToolChanged(CleanerToolKind value)
    {
        OnPropertyChanged(nameof(IsAutorunView));
        OnPropertyChanged(nameof(IsCleanerModuleView));
        OnPropertyChanged(nameof(IsShredderView));
        OnPropertyChanged(nameof(IsQuickToolsView));
        ScannedCleanerItems.Clear();
        TotalScannedBytes = 0;
        ExecutionOutput = string.Empty;
    }

    [RelayCommand]
    private void SelectTool(CleanerToolKind kind)
    {
        ActiveTool = kind;
        if (kind == CleanerToolKind.AutorunManager)
        {
            _ = LoadAutorunsAsync();
        }
    }

    [RelayCommand]
    public async Task LoadAutorunsAsync()
    {
        var token = _session.BeginOperation("Loading startup entries...");
        try
        {
            var entries = await _autorunManager.GetAutorunEntriesAsync(token);
            AutorunEntries.Clear();
            foreach (var entry in entries)
            {
                AutorunEntries.Add(entry);
            }

            _session.EndOperation($"Loaded {AutorunEntries.Count} startup entries.");
        }
        catch (OperationCanceledException)
        {
            _session.EndOperation("Autorun load cancelled.");
        }
        catch (Exception ex)
        {
            _session.EndOperation($"Error loading autoruns: {ex.Message}");
            _dialogs.ShowError("Autorun Manager", ex.Message);
        }
    }

    [RelayCommand]
    private async Task DisableSelectedAutorunAsync()
    {
        if (SelectedAutorun is null)
        {
            return;
        }

        if (!_session.IsDryRunMode &&
            !_dialogs.Confirm("Autorun Manager", $"Disable or remove startup entry '{SelectedAutorun.Name}'? A backup will be created.", isWarning: true))
        {
            return;
        }

        var token = _session.BeginOperation($"Disabling startup entry '{SelectedAutorun.Name}'...");
        try
        {
            var result = await _autorunManager.DisableOrRemoveAsync(SelectedAutorun, _session.IsDryRunMode, token);
            ExecutionOutput = string.Join(Environment.NewLine, result.PlannedActions.Concat(result.Warnings).Concat(result.Errors));
            _session.EndOperation(result.WasDryRun ? "[DRY-RUN] Simulated autorun removal." : $"Removed '{SelectedAutorun.Name}'.");
            if (!result.WasDryRun)
            {
                await LoadAutorunsAsync();
            }
        }
        catch (Exception ex)
        {
            _session.EndOperation($"Error: {ex.Message}");
            _dialogs.ShowError("Autorun Manager", ex.Message);
        }
    }

    [RelayCommand]
    private async Task ScanActiveCleanerAsync()
    {
        if (!_cleanerModules.TryGetValue(ActiveTool, out var module))
        {
            return;
        }

        var token = _session.BeginOperation($"Scanning with {ActiveTool}...");
        var progress = new Progress<OperationProgress>(_session.UpdateProgress);
        try
        {
            var scan = await module.ScanAsync(progress, token);
            ScannedCleanerItems.Clear();
            foreach (var item in scan.Items)
            {
                ScannedCleanerItems.Add(item);
            }

            TotalScannedBytes = scan.TotalBytes;
            _session.EndOperation($"Found {scan.Items.Count} item(s) ({TotalScannedBytes / 1024.0:F1} KB).");
        }
        catch (OperationCanceledException)
        {
            _session.EndOperation("Scan cancelled.");
        }
        catch (Exception ex)
        {
            _session.EndOperation($"Scan error: {ex.Message}");
            _dialogs.ShowError("Cleaner Scan Error", ex.Message);
        }
    }

    [RelayCommand]
    private async Task CleanActiveItemsAsync()
    {
        if (!_cleanerModules.TryGetValue(ActiveTool, out var module))
        {
            return;
        }

        var selectedCount = ScannedCleanerItems.Count(i => i.IsSelected);
        if (selectedCount == 0)
        {
            _dialogs.ShowInfo("Cleaner", "Select at least one item to clean.");
            return;
        }

        var confirmed = false;
        if (!_session.IsDryRunMode)
        {
            var confirmMsg = ActiveTool == CleanerToolKind.BrowserCleaner
                ? LocalizationService.Instance.Format("Confirm_BrowserCleanBody", selectedCount)
                : $"Clean {selectedCount} selected item(s)? A restorable backup will be saved first.";

            confirmed = _dialogs.Confirm(LocalizationService.Instance["Confirm_DestructiveTitle"], confirmMsg, isWarning: true);
            if (!confirmed)
            {
                return;
            }
        }

        var token = _session.BeginOperation($"Cleaning {selectedCount} items...");
        var progress = new Progress<OperationProgress>(_session.UpdateProgress);
        try
        {
            var result = await module.CleanAsync(ScannedCleanerItems.ToList(), _session.IsDryRunMode, confirmed, progress, token);
            ExecutionOutput = string.Join(Environment.NewLine, result.PlannedActions.Concat(result.Warnings).Concat(result.Errors));
            var prefix = result.WasDryRun ? "[DRY-RUN] " : string.Empty;
            _session.EndOperation($"{prefix}Processed {result.ItemsProcessed} item(s), skipped {result.ItemsSkipped}, failed {result.ItemsFailed}.");
        }
        catch (OperationCanceledException)
        {
            _session.EndOperation("Clean operation cancelled.");
        }
        catch (Exception ex)
        {
            _session.EndOperation($"Clean failed: {ex.Message}");
            _dialogs.ShowError("Cleaner Error", ex.Message);
        }
    }

    [RelayCommand]
    private void AddFilesToShred()
    {
        foreach (var file in _dialogs.PickFiles("Select files to permanently shred"))
        {
            if (!ShredTargets.Contains(file, StringComparer.OrdinalIgnoreCase))
            {
                ShredTargets.Add(file);
            }
        }
    }

    [RelayCommand]
    private void AddFolderToShred()
    {
        var folder = _dialogs.PickFolder("Select folder to permanently shred");
        if (!string.IsNullOrWhiteSpace(folder) && !ShredTargets.Contains(folder, StringComparer.OrdinalIgnoreCase))
        {
            ShredTargets.Add(folder);
        }
    }

    [RelayCommand]
    private void ClearShredTargets() => ShredTargets.Clear();

    [RelayCommand]
    private async Task ExecuteShredAsync()
    {
        if (ShredTargets.Count == 0)
        {
            _dialogs.ShowInfo("Shredder", "Add one or more files or folders first.");
            return;
        }

        var confirmed = false;
        if (!_session.IsDryRunMode)
        {
            var msg = LocalizationService.Instance.Format("Confirm_ShredBody", (int)SelectedShredPasses, ShredTargets.Count);
            confirmed = _dialogs.Confirm(LocalizationService.Instance["Confirm_DestructiveTitle"], msg, isWarning: true);
            if (!confirmed)
            {
                return;
            }
        }

        var token = _session.BeginOperation($"Shredding ({(int)SelectedShredPasses} passes)...");
        var progress = new Progress<OperationProgress>(_session.UpdateProgress);
        try
        {
            var res = await _shredder.ShredAsync(ShredTargets.ToList(), SelectedShredPasses, _session.IsDryRunMode, confirmed, progress, token);
            ExecutionOutput = string.Join(Environment.NewLine, res.PlannedActions.Concat(res.Warnings).Concat(res.Errors));
            _session.EndOperation(res.WasDryRun
                ? $"[DRY-RUN] Would shred {res.ItemsProcessed} file(s)."
                : $"Permanently shredded {res.ItemsProcessed} file(s) (blocked: {res.ItemsSkipped}).");
            if (!res.WasDryRun && res.ItemsFailed == 0)
            {
                ShredTargets.Clear();
            }
        }
        catch (OperationCanceledException)
        {
            _session.EndOperation("Shredding cancelled.");
        }
        catch (Exception ex)
        {
            _session.EndOperation($"Shredder error: {ex.Message}");
            _dialogs.ShowError("Shredder Error", ex.Message);
        }
    }

    [RelayCommand]
    private void LaunchQuickTool(string? toolId)
    {
        if (string.IsNullOrWhiteSpace(toolId))
        {
            return;
        }

        try
        {
            _quickTools.Launch(toolId);
            _session.StatusMessage = $"Launched Windows tool '{toolId}'.";
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("Windows Quick Tools", ex.Message);
        }
    }
}
