using System.Collections.ObjectModel;
using AnderUninstaller.App.Localization;
using AnderUninstaller.App.Services;
using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnderUninstaller.App.ViewModels;

public sealed partial class RestoreCenterViewModel : ObservableObject
{
    private readonly BackupManager _backupManager;
    private readonly IDialogService _dialogs;
    private readonly AppSessionState _session;

    public RestoreCenterViewModel(
        BackupManager backupManager,
        IDialogService dialogs,
        AppSessionState session)
    {
        _backupManager = backupManager ?? throw new ArgumentNullException(nameof(backupManager));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _session = session ?? throw new ArgumentNullException(nameof(session));
    }

    public ObservableCollection<BackupManifest> Backups { get; } = [];

    [ObservableProperty]
    private BackupManifest? _selectedBackup;

    [ObservableProperty]
    private string _previewContent = string.Empty;

    partial void OnSelectedBackupChanged(BackupManifest? value)
    {
        if (value is null)
        {
            PreviewContent = string.Empty;
            return;
        }

        var regContent = _backupManager.GetRegistryBackupContent(value.BackupId);
        var filesSummary = value.Files.Count > 0
            ? string.Join(Environment.NewLine, value.Files.Select(f => $"• {f.OriginalPath} ({f.SizeBytes} B)"))
            : "(No files in snapshot)";

        PreviewContent = $"Files ({value.Files.Count}):{Environment.NewLine}{filesSummary}{Environment.NewLine}{Environment.NewLine}Registry Snapshot:{Environment.NewLine}{regContent ?? "(No registry keys in snapshot)"}";
    }

    [RelayCommand]
    public void RefreshBackups()
    {
        Backups.Clear();
        foreach (var manifest in _backupManager.ListBackups())
        {
            Backups.Add(manifest);
        }

        _session.StatusMessage = $"Loaded {Backups.Count} restorable backup snapshot(s).";
    }

    [RelayCommand]
    private async Task RestoreSelectedBackupAsync()
    {
        if (SelectedBackup is null)
        {
            return;
        }

        var msg = LocalizationService.Instance.Format("Confirm_RestoreBody", SelectedBackup.Title);
        if (!_session.IsDryRunMode && !_dialogs.Confirm(LocalizationService.Instance["Confirm_DestructiveTitle"], msg))
        {
            return;
        }

        var token = _session.BeginOperation($"Restoring backup '{SelectedBackup.Title}'...");
        try
        {
            var res = await _backupManager.RestoreBackupAsync(SelectedBackup.BackupId, _session.IsDryRunMode, token);
            var prefix = _session.IsDryRunMode ? "[DRY-RUN] " : string.Empty;
            var summary = $"{prefix}Restored {res.FilesRestored} file entries and {res.RegistryKeysRestored} registry keys.";
            _session.EndOperation(summary);
            _dialogs.ShowInfo("Restore Center", summary);
        }
        catch (Exception ex)
        {
            _session.EndOperation($"Restore failed: {ex.Message}");
            _dialogs.ShowError("Restore Error", ex.Message);
        }
    }
}
