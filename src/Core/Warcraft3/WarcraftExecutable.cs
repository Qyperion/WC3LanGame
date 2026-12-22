using Microsoft.Win32;

using System.ComponentModel;
using System.Diagnostics;
using System.Security;

using WC3LanGame.Core.Warcraft3.Types;

namespace WC3LanGame.Core.Warcraft3;

public static class WarcraftExecutable
{
    // Registry sub-keys where Warcraft III installations may be registered.
    private static readonly string[] RegistrySubKeys =
    [
        @"SOFTWARE\Blizzard Entertainment\Warcraft III",
        @"SOFTWARE\WOW6432Node\Blizzard Entertainment\Warcraft III",
    ];

    private static readonly string[] ExecutableNames =
    [
        "Warcraft III.exe",
        "war3.exe",
    ];

    // Known process names (without .exe) for detecting a running instance
    private static readonly string[] ProcessNames =
    [
        "Warcraft III",
        "war3",
    ];

    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan StopPollInterval = TimeSpan.FromMilliseconds(250);

    public static string ResolveExecutablePath(string preferredPath = null, WarcraftType? warcraftType = null)
    {
        var resolved = NormalizeExecutablePath(preferredPath);
        if (resolved != null)
            return resolved;

        foreach (var valueName in GetRegistryValueNames(warcraftType))
        {
            foreach (var subKey in RegistrySubKeys)
            {
                resolved = TryReadRegistryPath(RegistryHive.CurrentUser, subKey, valueName)
                           ?? TryReadRegistryPath(RegistryHive.LocalMachine, subKey, valueName);
                if (resolved != null)
                    return resolved;
            }
        }

        return null;
    }

    public static string RunWC3(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            return "Unable to locate Warcraft III executable";

        try
        {
            // Shell execution lets Windows ask for permission when the game is set to run as administrator
            ProcessStartInfo startInfo = new(executablePath) { UseShellExecute = true };
            var workingDirectory = Path.GetDirectoryName(executablePath);
            if (!string.IsNullOrWhiteSpace(workingDirectory))
                startInfo.WorkingDirectory = workingDirectory;

            using var process = Process.Start(startInfo);
            return "Warcraft III process started!";
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return $"Unable to launch WC3 ({executablePath}).\nException: {ex.Message}";
        }
    }

    public static string GetInstalledWC3Version(string preferredPath = null)
    {
        var executablePath = ResolveExecutablePath(preferredPath);
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            return "";

        try
        {
            var versionInfo = FileVersionInfo.GetVersionInfo(executablePath);
            return $"{versionInfo.FileMajorPart}.{versionInfo.FileMinorPart}";
        }
        catch (Exception e) when (e is FileNotFoundException or Win32Exception)
        {
            return "";
        }
    }

    public static bool IsWC3ProcessRunning(string preferredPath = null)
    {
        var processes = FindWarcraftProcesses(preferredPath);
        try
        {
            return processes.Count > 0;
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }

    /// <summary>
    /// Asks every running Warcraft III to close and waits until they are gone.
    /// </summary>
    public static async Task<(bool IsStopped, string Message)> StopWC3Async(string preferredPath = null)
    {
        var processes = FindWarcraftProcesses(preferredPath);
        if (processes.Count == 0)
            return (true, "WC3 isn't running.");

        foreach (var process in processes)
        {
            using (process)
            {
                try
                {
                    process.CloseMainWindow();
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException)
                {
                    // Already closed or not accessible, the check below tells which
                }
            }
        }

        var startTimestamp = Stopwatch.GetTimestamp();
        while (IsWC3ProcessRunning(preferredPath))
        {
            if (Stopwatch.GetElapsedTime(startTimestamp) > StopTimeout)
                return (false, "WC3 is still running. Close it from the game.");

            await Task.Delay(StopPollInterval);
        }

        return (true, "WC3 process was stopped.");
    }

    private static string[] GetRegistryValueNames(WarcraftType? warcraftType) => warcraftType switch
    {
        WarcraftType.ReignOfChaos => ["GamePath", "Program", "ProgramX", "InstallPath"],
        _ => ["GamePath", "ProgramX", "Program", "InstallPath"],
    };

    private static string TryReadRegistryPath(RegistryHive hive, string subKey, string valueName)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
            using var key = baseKey.OpenSubKey(subKey);

            return NormalizeExecutablePath(key?.GetValue(valueName) as string);
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or SecurityException)
        {
            return null;
        }
    }

    private static string NormalizeExecutablePath(string candidatePath)
    {
        if (string.IsNullOrWhiteSpace(candidatePath))
            return null;

        try
        {
            var path = Environment.ExpandEnvironmentVariables(candidatePath.Trim().Trim('"'));

            if (File.Exists(path))
                return Path.GetFullPath(path);

            return Directory.Exists(path)
                ? FindExecutableInDirectory(path)
                : null;
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException)
        {
            return null;
        }
    }

    private static string FindExecutableInDirectory(string directoryPath)
    {
        foreach (var name in ExecutableNames)
        {
            var path = Path.Combine(directoryPath, name);
            if (File.Exists(path))
                return Path.GetFullPath(path);
        }

        return null;
    }

    private static List<Process> FindWarcraftProcesses(string preferredPath)
    {
        HashSet<int> seen = [];
        List<Process> result = [];

        foreach (var processName in CollectProcessNames(preferredPath))
        {
            try
            {
                foreach (var process in Process.GetProcessesByName(processName))
                {
                    if (seen.Add(process.Id))
                    {
                        result.Add(process);
                        continue;
                    }

                    process.Dispose();
                }
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
        }

        return result;
    }

    // Builds a deduplicated set of process names from known names + user-configured path.
    private static HashSet<string> CollectProcessNames(string preferredPath)
    {
        HashSet<string> names = new(ProcessNames, StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(preferredPath))
            names.Add(Path.GetFileNameWithoutExtension(preferredPath));

        return names;
    }
}
