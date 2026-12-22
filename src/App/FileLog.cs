using WC3LanGame.Core;

namespace WC3LanGame.App;

/// <summary>
/// Keeps the log on disk, so a player can attach it to a bug report.
/// </summary>
internal static class FileLog
{
    private const long MaxFileSize = 1024 * 1024;

    private static readonly Lock WriteLock = new();
    private static readonly string PreviousFilePath = Path.Combine(AppSettings.DataDirectory, "log.old.txt");

    public static readonly string FilePath = Path.Combine(AppSettings.DataDirectory, "log.txt");

    public static void Write(string message)
    {
        try
        {
            lock (WriteLock)
            {
                Directory.CreateDirectory(AppSettings.DataDirectory);

                FileInfo file = new(FilePath);
                if (file.Exists && file.Length > MaxFileSize)
                    file.MoveTo(PreviousFilePath, overwrite: true);

                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The log is best-effort — the app works without it
        }
    }
}
