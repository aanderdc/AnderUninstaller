using AnderUninstaller.Core.Abstractions;
using AnderUninstaller.Core.Models;

namespace AnderUninstaller.Core.Cleaners;

/// <summary>
/// Tool #8: Quick launcher catalog of built-in Windows system administration and diagnostic utilities.
/// </summary>
public sealed class WindowsQuickToolsCatalog
{
    private static readonly IReadOnlyList<WindowsQuickTool> BuiltInTools =
    [
        new("services", "Tool_Services", "Tool_Services_Desc", "services.msc", string.Empty, true),
        new("taskschd", "Tool_TaskScheduler", "Tool_TaskScheduler_Desc", "taskschd.msc", string.Empty, true),
        new("msconfig", "Tool_MsConfig", "Tool_MsConfig_Desc", "msconfig.exe", string.Empty, true),
        new("taskmgr", "Tool_TaskManager", "Tool_TaskManager_Desc", "taskmgr.exe", string.Empty, false),
        new("resmon", "Tool_ResourceMonitor", "Tool_ResourceMonitor_Desc", "resmon.exe", string.Empty, false),
        new("eventvwr", "Tool_EventViewer", "Tool_EventViewer_Desc", "eventvwr.msc", string.Empty, true),
        new("regedit", "Tool_RegistryEditor", "Tool_RegistryEditor_Desc", "regedit.exe", string.Empty, true),
        new("devmgmt", "Tool_DeviceManager", "Tool_DeviceManager_Desc", "devmgmt.msc", string.Empty, true),
        new("diskmgmt", "Tool_DiskManagement", "Tool_DiskManagement_Desc", "diskmgmt.msc", string.Empty, true),
        new("cleanmgr", "Tool_DiskCleanup", "Tool_DiskCleanup_Desc", "cleanmgr.exe", string.Empty, false),
        new("msinfo32", "Tool_SystemInfo", "Tool_SystemInfo_Desc", "msinfo32.exe", string.Empty, false),
        new("compmgmt", "Tool_ComputerManagement", "Tool_ComputerManagement_Desc", "compmgmt.msc", string.Empty, true)
    ];

    private readonly IProcessProvider _processProvider;

    public WindowsQuickToolsCatalog(IProcessProvider processProvider)
    {
        _processProvider = processProvider ?? throw new ArgumentNullException(nameof(processProvider));
    }

    public static IReadOnlyList<WindowsQuickTool> GetTools() => BuiltInTools;

    public void Launch(string toolId)
    {
        var tool = BuiltInTools.FirstOrDefault(t => t.Id.Equals(toolId, StringComparison.OrdinalIgnoreCase))
                   ?? throw new ArgumentException($"Unknown quick tool id '{toolId}'.", nameof(toolId));

        _processProvider.StartDetached(tool.Command, tool.Arguments, runAsAdmin: tool.RequiresAdmin);
    }
}
