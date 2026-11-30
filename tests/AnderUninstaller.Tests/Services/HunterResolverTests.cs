using AnderUninstaller.Core.Models;
using AnderUninstaller.Core.Services;
using Xunit;

namespace AnderUninstaller.Tests.Services;

public sealed class HunterResolverTests
{
    [Fact]
    public void Resolve_MatchesProgramAndAutorunByInstallDirectory()
    {
        var programs = new List<InstalledProgram>
        {
            new()
            {
                Id = "p1",
                DisplayName = "VectorDraw Studio",
                InstallLocation = @"C:\Program Files\VectorDraw"
            },
            new()
            {
                Id = "p2",
                DisplayName = "Other App",
                InstallLocation = @"C:\Program Files\OtherApp"
            }
        };

        var autoruns = new List<AutorunEntry>
        {
            new()
            {
                Id = "a1",
                Name = "VectorDrawHelper",
                Command = @"C:\Program Files\VectorDraw\helper.exe --tray",
                Source = AutorunSourceKind.RegistryCurrentUserRun,
                Location = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Run"
            }
        };

        var target = new HunterTarget(
            4242,
            "vectordraw",
            @"C:\Program Files\VectorDraw\bin\vectordraw.exe",
            "VectorDraw Studio - Untitled");

        var result = HunterResolver.Resolve(target, programs, autoruns);

        Assert.NotNull(result.MatchedProgram);
        Assert.Equal("VectorDraw Studio", result.MatchedProgram!.DisplayName);
        Assert.Single(result.MatchedAutorunEntries);
        Assert.Equal(@"C:\Program Files\VectorDraw", result.InstallFolder);
    }

    [Fact]
    public void Resolve_UsesShortcutTargetWhenProvided()
    {
        var programs = new List<InstalledProgram>
        {
            new()
            {
                Id = "p1",
                DisplayName = "AudioMix Pro",
                InstallLocation = @"C:\Program Files\AudioMix"
            }
        };

        var target = new HunterTarget(
            0,
            "explorer",
            @"C:\Windows\explorer.exe",
            "Desktop",
            ShortcutTargetPath: @"C:\Program Files\AudioMix\audiomix.exe");

        var result = HunterResolver.Resolve(target, programs, []);
        Assert.Equal("AudioMix Pro", result.MatchedProgram?.DisplayName);
    }
}
