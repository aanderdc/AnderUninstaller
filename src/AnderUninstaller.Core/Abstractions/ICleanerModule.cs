using AnderUninstaller.Core.Models;

namespace AnderUninstaller.Core.Abstractions;

public interface ICleanerModule
{
    CleanerToolKind ToolKind { get; }
    bool RequiresExplicitConfirmation { get; }

    Task<CleanerScanResult> ScanAsync(
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<CleanerExecutionResult> CleanAsync(
        IReadOnlyList<CleanerItem> selectedItems,
        bool dryRun = false,
        bool userConfirmed = false,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
