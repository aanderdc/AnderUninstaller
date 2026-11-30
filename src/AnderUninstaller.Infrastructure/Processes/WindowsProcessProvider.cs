using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Models;

namespace AnderUninstaller.Infrastructure.Processes;

[SupportedOSPlatform("windows")]
public sealed class WindowsProcessProvider : IProcessProvider
{
    private const uint GaRoot = 2;
    private const uint ProcessQueryLimitedInformation = 0x1000;

    private readonly IAppLogger _logger;

    public WindowsProcessProvider(IAppLogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<ProcessExecutionResult> RunAndWaitAsync(
        string fileName,
        string arguments,
        bool captureOutput = false,
        CancellationToken cancellationToken = default)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = !captureOutput,
                RedirectStandardOutput = captureOutput,
                RedirectStandardError = captureOutput,
                CreateNoWindow = captureOutput
            }
        };

        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start process '{fileName}'.");
        }

        Task<string>? stdoutTask = captureOutput ? process.StandardOutput.ReadToEndAsync(cancellationToken) : null;
        Task<string>? stderrTask = captureOutput ? process.StandardError.ReadToEndAsync(cancellationToken) : null;

        await process.WaitForExitAsync(cancellationToken);

        var stdout = stdoutTask is not null ? await stdoutTask : string.Empty;
        var stderr = stderrTask is not null ? await stderrTask : string.Empty;
        return new ProcessExecutionResult(process.ExitCode, stdout, stderr);
    }

    public void StartDetached(string fileName, string arguments = "", bool runAsAdmin = false)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = true
        };

        if (runAsAdmin)
        {
            startInfo.Verb = "runas";
        }

        Process.Start(startInfo);
    }

    public bool TerminateProcess(int processId)
    {
        try
        {
            using var proc = Process.GetProcessById(processId);
            proc.Kill(entireProcessTree: true);
            return proc.WaitForExit(5000);
        }
        catch (Exception ex)
        {
            _logger.LogWarning($"Unable to terminate process {processId}: {ex.Message}");
            return false;
        }
    }

    public HunterTarget? GetTargetAtScreenPoint(int screenX, int screenY)
    {
        try
        {
            var pt = new NativePoint { X = screenX, Y = screenY };
            var hwnd = NativeMethods.WindowFromPoint(pt);
            if (hwnd == IntPtr.Zero)
            {
                return null;
            }

            var rootHwnd = NativeMethods.GetAncestor(hwnd, GaRoot);
            if (rootHwnd != IntPtr.Zero)
            {
                hwnd = rootHwnd;
            }

            _ = NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0)
            {
                return null;
            }

            var title = ReadWindowTitle(hwnd);
            var exePath = QueryProcessImagePath(pid);
            var procName = string.Empty;
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                procName = proc.ProcessName;
            }
            catch (Exception)
            {
                procName = Path.GetFileNameWithoutExtension(exePath);
            }

            return new HunterTarget((int)pid, procName, exePath, title);
        }
        catch (Exception ex)
        {
            _logger.LogWarning($"Hunter window lookup failed at ({screenX},{screenY}): {ex.Message}");
            return null;
        }
    }

    public void OpenFolderInExplorer(string folderPath)
    {
        if (Directory.Exists(folderPath))
        {
            StartDetached("explorer.exe", $"\"{folderPath}\"");
        }
        else if (File.Exists(folderPath))
        {
            StartDetached("explorer.exe", $"/select,\"{folderPath}\"");
        }
    }

    private static string ReadWindowTitle(IntPtr hwnd)
    {
        var buffer = new char[512];
        var len = NativeMethods.GetWindowText(hwnd, buffer, buffer.Length);
        return len > 0 ? new string(buffer, 0, len) : string.Empty;
    }

    private static string QueryProcessImagePath(uint processId)
    {
        var handle = NativeMethods.OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero)
        {
            return string.Empty;
        }

        try
        {
            var buffer = new char[1024];
            var size = (uint)buffer.Length;
            return NativeMethods.QueryFullProcessImageName(handle, 0, buffer, ref size)
                ? new string(buffer, 0, (int)size)
                : string.Empty;
        }
        finally
        {
            _ = NativeMethods.CloseHandle(handle);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    private static class NativeMethods
    {
        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern IntPtr WindowFromPoint(NativePoint point);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetWindowTextW")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern int GetWindowText(IntPtr hWnd, [Out] char[] lpString, int nMaxCount);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "QueryFullProcessImageNameW")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool QueryFullProcessImageName(IntPtr hProcess, uint dwFlags, [Out] char[] lpExeName, ref uint lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseHandle(IntPtr hObject);
    }
}
