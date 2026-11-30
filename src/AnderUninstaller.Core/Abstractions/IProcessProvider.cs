using AnderUninstaller.Core.Models;

namespace AnderUninstaller.Core.Abstractions;

public sealed record ProcessExecutionResult(
    int ExitCode,
    string StandardOutput,
    string StandardError);

public interface IProcessProvider
{
    Task<ProcessExecutionResult> RunAndWaitAsync(
        string fileName,
        string arguments,
        bool captureOutput = false,
        CancellationToken cancellationToken = default);

    void StartDetached(string fileName, string arguments = "", bool runAsAdmin = false);
    bool TerminateProcess(int processId);
    HunterTarget? GetTargetAtScreenPoint(int screenX, int screenY);
    void OpenFolderInExplorer(string folderPath);
}
