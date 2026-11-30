using System.Collections.ObjectModel;
using AnderUninstaller.App.Localization;
using AnderUninstaller.App.Services;
using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AnderUninstaller.App.ViewModels;

public sealed partial class UninstallerViewModel : ObservableObject
{
    private readonly UninstallRegistryParser _registryParser;
    private readonly IStoreAppProvider _storeAppProvider;
    private readonly UninstallOrchestrator _orchestrator;
    private readonly IProcessProvider _processProvider;
    private readonly IUacElevationService _uacService;
    private readonly IDialogService _dialogs;
    private readonly AppSessionState _session;

    private List<InstalledProgram> _allPrograms = [];

    public UninstallerViewModel(
        UninstallRegistryParser registryParser,
        IStoreAppProvider storeAppProvider,
        UninstallOrchestrator orchestrator,
        IProcessProvider processProvider,
        IUacElevationService uacService,
        IDialogService dialogs,
        AppSessionState session)
    {
        _registryParser = registryParser ?? throw new ArgumentNullException(nameof(registryParser));
        _storeAppProvider = storeAppProvider ?? throw new ArgumentNullException(nameof(storeAppProvider));
        _orchestrator = orchestrator ?? throw new ArgumentNullException(nameof(orchestrator));
        _processProvider = processProvider ?? throw new ArgumentNullException(nameof(processProvider));
        _uacService = uacService ?? throw new ArgumentNullException(nameof(uacService));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _session = session ?? throw new ArgumentNullException(nameof(session));
    }

    public ObservableCollection<InstalledProgram> FilteredPrograms { get; } = [];
    public ObservableCollection<LeftoverItem> DiscoveredLeftovers { get; } = [];

    public IReadOnlyList<ScanMode> ScanModes { get; } = [ScanMode.Safe, ScanMode.Moderate, ScanMode.Advanced];
    public IReadOnlyList<string> SourceFilters { get; } = ["All", "Desktop", "Microsoft Store"];
    public IReadOnlyList<string> SortOptions { get; } = ["Name", "Size (Desc)", "Install Date (Desc)", "Publisher"];

    [ObservableProperty]
    private InstalledProgram? _selectedProgram;

    [ObservableProperty]
    private LeftoverItem? _selectedLeftover;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private string _selectedSourceFilter = "All";

    [ObservableProperty]
    private string _selectedSort = "Name";

    [ObservableProperty]
    private ScanMode _selectedScanMode = ScanMode.Moderate;

    [ObservableProperty]
    private bool _includeSystemComponents;

    [ObservableProperty]
    private bool _isLeftoverReviewVisible;

    [ObservableProperty]
    private string _activeUninstallProgramName = string.Empty;

    [ObservableProperty]
    private string _forcedProgramName = string.Empty;

    [ObservableProperty]
    private string _forcedInstallFolder = string.Empty;

    [ObservableProperty]
    private bool _isForcedPanelOpen;

    [ObservableProperty]
    private string _lastOperationLog = string.Empty;

    partial void OnSearchQueryChanged(string value) => ApplyFiltersAndSort();
    partial void OnSelectedSourceFilterChanged(string value) => ApplyFiltersAndSort();
    partial void OnSelectedSortChanged(string value) => ApplyFiltersAndSort();
    partial void OnIncludeSystemComponentsChanged(bool value) => _ = LoadProgramsAsync();

    [RelayCommand]
    public async Task LoadProgramsAsync()
    {
        var token = _session.BeginOperation("Loading installed Desktop and Microsoft Store programs...");
        try
        {
            var desktop = await Task.Run(() => _registryParser.LoadInstalledPrograms(IncludeSystemComponents), token);
            var storeApps = await _storeAppProvider.GetInstalledStoreAppsAsync(token);

            _allPrograms = desktop.Concat(storeApps).ToList();
            ApplyFiltersAndSort();
            _session.EndOperation($"Loaded {_allPrograms.Count} installed programs.");
        }
        catch (OperationCanceledException)
        {
            _session.EndOperation("Program refresh cancelled.");
        }
        catch (Exception ex)
        {
            _session.EndOperation($"Error loading programs: {ex.Message}");
            _dialogs.ShowError("AnderUninstaller", ex.Message);
        }
    }

    [RelayCommand]
    public async Task UninstallSelectedAsync()
    {
        if (SelectedProgram is null)
        {
            return;
        }

        await StartUninstallForProgramAsync(SelectedProgram);
    }

    public async Task StartUninstallForProgramAsync(InstalledProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);

        if (!_session.IsDryRunMode &&
            program.RegistryHive == RegistryHiveType.LocalMachine &&
            !_uacService.IsRunningAsAdministrator())
        {
            var elevate = _dialogs.Confirm(
                "UAC",
                "This program is installed machine-wide (HKLM). Restart AnderUninstaller as Administrator now?",
                isWarning: true);
            if (elevate)
            {
                _uacService.RequestElevation();
                return;
            }
        }

        var confirmMsg = LocalizationService.Instance.Format("Confirm_UninstallBody", program.DisplayName);
        if (!_session.IsDryRunMode && !_dialogs.Confirm(LocalizationService.Instance["Confirm_DestructiveTitle"], confirmMsg, isWarning: true))
        {
            return;
        }

        var token = _session.BeginOperation($"Uninstalling {program.DisplayName}...");
        var progress = new Progress<OperationProgress>(_session.UpdateProgress);

        try
        {
            var result = await _orchestrator.PrepareAndRunUninstallAsync(
                program,
                new UninstallOptions
                {
                    ScanMode = SelectedScanMode,
                    CreateRestorePoint = true,
                    CreateRegistryBackup = true,
                    DryRun = _session.IsDryRunMode
                },
                progress,
                token);

            DiscoveredLeftovers.Clear();
            foreach (var item in result.DiscoveredLeftovers)
            {
                DiscoveredLeftovers.Add(item);
            }

            ActiveUninstallProgramName = program.DisplayName;
            IsLeftoverReviewVisible = true;
            LastOperationLog = string.Join(Environment.NewLine, result.Warnings.Concat(result.Errors));
            _session.EndOperation($"Found {DiscoveredLeftovers.Count} leftover items for '{program.DisplayName}'. Review before deleting.");
        }
        catch (OperationCanceledException)
        {
            _session.EndOperation("Uninstall operation cancelled.");
        }
        catch (Exception ex)
        {
            _session.EndOperation($"Uninstall failed: {ex.Message}");
            _dialogs.ShowError("Uninstall Error", ex.Message);
        }
    }

    [RelayCommand]
    private void ToggleForcedPanel() => IsForcedPanelOpen = !IsForcedPanelOpen;

    [RelayCommand]
    private void BrowseForcedFolder()
    {
        var folder = _dialogs.PickFolder("Select broken program installation folder");
        if (!string.IsNullOrWhiteSpace(folder))
        {
            ForcedInstallFolder = folder;
        }
    }

    [RelayCommand]
    private async Task RunForcedUninstallAsync()
    {
        if (string.IsNullOrWhiteSpace(ForcedProgramName) && string.IsNullOrWhiteSpace(ForcedInstallFolder))
        {
            _dialogs.ShowError("Forced Uninstall", "Enter a program name or select an installation folder.");
            return;
        }

        var token = _session.BeginOperation("Running forced leftover scan...");
        var progress = new Progress<OperationProgress>(_session.UpdateProgress);
        try
        {
            var res = await _orchestrator.RunForcedUninstallScanAsync(
                ForcedProgramName,
                ForcedInstallFolder,
                SelectedScanMode,
                _session.IsDryRunMode,
                progress,
                token);

            DiscoveredLeftovers.Clear();
            foreach (var item in res.DiscoveredLeftovers)
            {
                DiscoveredLeftovers.Add(item);
            }

            ActiveUninstallProgramName = string.IsNullOrWhiteSpace(ForcedProgramName) ? ForcedInstallFolder : ForcedProgramName;
            IsForcedPanelOpen = false;
            IsLeftoverReviewVisible = true;
            _session.EndOperation($"Forced scan found {DiscoveredLeftovers.Count} leftover items.");
        }
        catch (OperationCanceledException)
        {
            _session.EndOperation("Forced scan cancelled.");
        }
        catch (Exception ex)
        {
            _session.EndOperation($"Forced scan failed: {ex.Message}");
            _dialogs.ShowError("Forced Uninstall Error", ex.Message);
        }
    }

    [RelayCommand]
    private async Task DeleteSelectedLeftoversAsync()
    {
        var count = DiscoveredLeftovers.Count(i => i.IsSelected);
        if (count == 0)
        {
            _dialogs.ShowInfo("Leftovers", "No leftover items are checked.");
            return;
        }

        if (!_session.IsDryRunMode)
        {
            var msg = LocalizationService.Instance.Format("Confirm_DeleteLeftoversBody", count);
            if (!_dialogs.Confirm(LocalizationService.Instance["Confirm_DestructiveTitle"], msg, isWarning: true))
            {
                return;
            }
        }

        var token = _session.BeginOperation($"Cleaning {count} leftovers...");
        var progress = new Progress<OperationProgress>(_session.UpdateProgress);

        try
        {
            var summary = await _orchestrator.DeleteSelectedLeftoversAsync(
                ActiveUninstallProgramName,
                DiscoveredLeftovers.ToList(),
                _session.IsDryRunMode,
                progress,
                token);

            LastOperationLog = string.Join(
                Environment.NewLine,
                summary.PlannedActions.Concat(summary.Warnings).Concat(summary.Errors));

            var modePrefix = summary.WasDryRun ? "[DRY-RUN] " : string.Empty;
            _session.EndOperation($"{modePrefix}Processed {summary.DeletedCount} leftovers (Blocked: {summary.SkippedProtectedCount}, Failed: {summary.FailedCount}).");

            if (!summary.WasDryRun)
            {
                IsLeftoverReviewVisible = false;
                await LoadProgramsAsync();
            }
        }
        catch (OperationCanceledException)
        {
            _session.EndOperation("Leftover cleanup cancelled.");
        }
        catch (Exception ex)
        {
            _session.EndOperation($"Leftover cleanup failed: {ex.Message}");
            _dialogs.ShowError("Cleanup Error", ex.Message);
        }
    }

    [RelayCommand]
    private void CloseLeftoverReview() => IsLeftoverReviewVisible = false;

    [RelayCommand]
    private void OpenSelectedInstallFolder()
    {
        if (!string.IsNullOrWhiteSpace(SelectedProgram?.InstallLocation))
        {
            _processProvider.OpenFolderInExplorer(SelectedProgram.InstallLocation);
        }
    }

    private void ApplyFiltersAndSort()
    {
        IEnumerable<InstalledProgram> query = _allPrograms;

        if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            var q = SearchQuery.Trim();
            query = query.Where(p =>
                p.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                p.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                p.InstallLocation.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        query = SelectedSourceFilter switch
        {
            "Desktop" => query.Where(p => p.Source != ProgramSource.MicrosoftStore),
            "Microsoft Store" => query.Where(p => p.Source == ProgramSource.MicrosoftStore),
            _ => query
        };

        query = SelectedSort switch
        {
            "Size (Desc)" => query.OrderByDescending(p => p.EstimatedSizeBytes),
            "Install Date (Desc)" => query.OrderByDescending(p => p.InstallDate ?? DateTime.MinValue),
            "Publisher" => query.OrderBy(p => p.Publisher, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase),
            _ => query.OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
        };

        FilteredPrograms.Clear();
        foreach (var item in query)
        {
            FilteredPrograms.Add(item);
        }
    }
}
