using System.IO;
using AnderUninstaller.App.Services;
using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Cleaners;
using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnderUninstaller.App.ViewModels;

public sealed partial class HunterViewModel : ObservableObject
{
    private readonly IProcessProvider _processProvider;
    private readonly IFileSystemProvider _fileSystem;
    private readonly UninstallRegistryParser _registryParser;
    private readonly AutorunManagerService _autorunManager;
    private readonly UninstallerViewModel _uninstallerViewModel;
    private readonly IDialogService _dialogs;
    private readonly AppSessionState _session;

    public HunterViewModel(
        IProcessProvider processProvider,
        IFileSystemProvider fileSystem,
        UninstallRegistryParser registryParser,
        AutorunManagerService autorunManager,
        UninstallerViewModel uninstallerViewModel,
        IDialogService dialogs,
        AppSessionState session)
    {
        _processProvider = processProvider ?? throw new ArgumentNullException(nameof(processProvider));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _registryParser = registryParser ?? throw new ArgumentNullException(nameof(registryParser));
        _autorunManager = autorunManager ?? throw new ArgumentNullException(nameof(autorunManager));
        _uninstallerViewModel = uninstallerViewModel ?? throw new ArgumentNullException(nameof(uninstallerViewModel));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _session = session ?? throw new ArgumentNullException(nameof(session));
    }

    [ObservableProperty]
    private HunterMatchResult? _lastMatch;

    [ObservableProperty]
    private string _summaryText = "Drag crosshair onto any window or drop a desktop shortcut.";

    public async Task CaptureAtScreenPointAsync(int screenX, int screenY)
    {
        var target = _processProvider.GetTargetAtScreenPoint(screenX, screenY);
        if (target is null)
        {
            SummaryText = "No window or process detected at that point.";
            return;
        }

        await ResolveTargetAsync(target);
    }

    public async Task CaptureDroppedShortcutAsync(string filePath)
    {
        var targetPath = filePath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
            ? _fileSystem.ResolveShortcutTarget(filePath) ?? filePath
            : filePath;

        var target = new HunterTarget(
            0,
            Path.GetFileNameWithoutExtension(targetPath),
            targetPath,
            Path.GetFileName(filePath),
            ShortcutTargetPath: targetPath);

        await ResolveTargetAsync(target);
    }

    private async Task ResolveTargetAsync(HunterTarget target)
    {
        var programs = _registryParser.LoadInstalledPrograms();
        var autoruns = await _autorunManager.GetAutorunEntriesAsync();
        LastMatch = HunterResolver.Resolve(target, programs, autoruns);

        var appLabel = LastMatch.MatchedProgram?.DisplayName ?? "(Unregistered executable)";
        SummaryText = $"Process: {target.ProcessName} (PID {target.ProcessId}) | App: {appLabel} | Exe: {target.ExecutablePath}";
    }

    [RelayCommand]
    private async Task UninstallMatchedAsync()
    {
        if (LastMatch is null)
        {
            return;
        }

        if (LastMatch.MatchedProgram is not null)
        {
            await _uninstallerViewModel.StartUninstallForProgramAsync(LastMatch.MatchedProgram);
        }
        else if (!string.IsNullOrWhiteSpace(LastMatch.InstallFolder))
        {
            _uninstallerViewModel.ForcedProgramName = LastMatch.Target.ProcessName;
            _uninstallerViewModel.ForcedInstallFolder = LastMatch.InstallFolder;
            _uninstallerViewModel.IsForcedPanelOpen = true;
        }
    }

    [RelayCommand]
    private void TerminateMatchedProcess()
    {
        if (LastMatch is null || LastMatch.Target.ProcessId <= 0)
        {
            return;
        }

        if (_session.IsDryRunMode)
        {
            _dialogs.ShowInfo("Dry-Run", $"[DRY-RUN] Would terminate process {LastMatch.Target.ProcessName} (PID {LastMatch.Target.ProcessId}).");
            return;
        }

        if (_dialogs.Confirm("Terminate Process", $"Terminate '{LastMatch.Target.ProcessName}' (PID {LastMatch.Target.ProcessId})?", isWarning: true))
        {
            _processProvider.TerminateProcess(LastMatch.Target.ProcessId);
        }
    }

    [RelayCommand]
    private async Task DisableMatchedAutorunsAsync()
    {
        if (LastMatch is null || LastMatch.MatchedAutorunEntries.Count == 0)
        {
            _dialogs.ShowInfo("Hunter Mode", "No autorun entries found for this target.");
            return;
        }

        foreach (var entry in LastMatch.MatchedAutorunEntries)
        {
            await _autorunManager.DisableOrRemoveAsync(entry, _session.IsDryRunMode);
        }

        _dialogs.ShowInfo("Hunter Mode", $"Processed {LastMatch.MatchedAutorunEntries.Count} startup entries.");
    }

    [RelayCommand]
    private void OpenMatchedFolder()
    {
        if (!string.IsNullOrWhiteSpace(LastMatch?.InstallFolder))
        {
            _processProvider.OpenFolderInExplorer(LastMatch.InstallFolder);
        }
    }
}
