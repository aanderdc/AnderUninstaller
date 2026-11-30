using AnderUninstaller.Core.Cleaners;
using AnderUninstaller.Core.Models;

namespace AnderUninstaller.Core.Services;

/// <summary>
/// Resolves a target captured by Hunter Mode (window, process, or desktop shortcut)
/// to its installed program, install directory, and related autorun entries.
/// </summary>
public sealed class HunterResolver
{
    public static HunterMatchResult Resolve(
        HunterTarget target,
        IReadOnlyList<InstalledProgram> installedPrograms,
        IReadOnlyList<AutorunEntry> autorunEntries)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(installedPrograms);
        ArgumentNullException.ThrowIfNull(autorunEntries);

        var effectiveExe = !string.IsNullOrWhiteSpace(target.ShortcutTargetPath)
            ? target.ShortcutTargetPath
            : target.ExecutablePath;

        var normalizedExe = effectiveExe.Trim().Trim('"').Replace('/', '\\');
        var exeDir = ExtractDirectory(normalizedExe);
        var exeBaseName = ExtractBaseName(normalizedExe);

        InstalledProgram? bestMatch = null;
        var bestScore = 0;

        foreach (var program in installedPrograms)
        {
            var score = ScoreMatch(program, normalizedExe, exeDir, exeBaseName, target.ProcessName);
            if (score > bestScore)
            {
                bestScore = score;
                bestMatch = program;
            }
        }

        var matchedAutoruns = autorunEntries
            .Where(a =>
                (!string.IsNullOrEmpty(normalizedExe) && a.Command.Contains(normalizedExe, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(exeDir) && a.Command.Contains(exeDir, StringComparison.OrdinalIgnoreCase)) ||
                (bestMatch is not null && !string.IsNullOrEmpty(bestMatch.InstallLocation) &&
                 a.Command.Contains(bestMatch.InstallLocation, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var installFolder = !string.IsNullOrWhiteSpace(bestMatch?.InstallLocation)
            ? bestMatch.InstallLocation
            : exeDir;

        return new HunterMatchResult(target, bestMatch, matchedAutoruns, installFolder);
    }

    private static int ScoreMatch(
        InstalledProgram program,
        string normalizedExe,
        string exeDir,
        string exeBaseName,
        string processName)
    {
        var score = 0;

        if (!string.IsNullOrWhiteSpace(program.InstallLocation) && !string.IsNullOrEmpty(normalizedExe))
        {
            var normInstall = program.InstallLocation.Trim().Trim('"').Replace('/', '\\').TrimEnd('\\');
            if (normalizedExe.StartsWith(normInstall + "\\", StringComparison.OrdinalIgnoreCase))
            {
                score += 100;
            }
            else if (!string.IsNullOrEmpty(exeDir) &&
                     exeDir.Equals(normInstall, StringComparison.OrdinalIgnoreCase))
            {
                score += 95;
            }
        }

        if (!string.IsNullOrWhiteSpace(program.DisplayIcon) &&
            !string.IsNullOrEmpty(normalizedExe) &&
            program.DisplayIcon.Contains(normalizedExe, StringComparison.OrdinalIgnoreCase))
        {
            score += 90;
        }

        if (!string.IsNullOrWhiteSpace(program.UninstallString) &&
            !string.IsNullOrEmpty(exeDir) &&
            program.UninstallString.Contains(exeDir, StringComparison.OrdinalIgnoreCase))
        {
            score += 75;
        }

        var compactName = Compact(program.DisplayName);
        if (!string.IsNullOrEmpty(exeBaseName) && exeBaseName.Length >= 4 &&
            compactName.Contains(Compact(exeBaseName), StringComparison.OrdinalIgnoreCase))
        {
            score += 40;
        }

        if (!string.IsNullOrEmpty(processName) && processName.Length >= 4 &&
            compactName.Contains(Compact(processName), StringComparison.OrdinalIgnoreCase))
        {
            score += 30;
        }

        return score;
    }

    private static string ExtractDirectory(string path)
    {
        var idx = path.LastIndexOf('\\');
        return idx > 2 ? path[..idx] : string.Empty;
    }

    private static string ExtractBaseName(string path)
    {
        var idx = path.LastIndexOf('\\');
        var file = idx >= 0 ? path[(idx + 1)..] : path;
        var dot = file.LastIndexOf('.');
        return dot > 0 ? file[..dot] : file;
    }

    private static string Compact(string s) => new(s.Where(char.IsLetterOrDigit).ToArray());
}
