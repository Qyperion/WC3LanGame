using System.Text.Json;
using System.Text.Json.Serialization;

using WC3LanGame.Core.Warcraft3.Types;

namespace WC3LanGame.Core;

public enum ThemeMode
{
    System,
    Light,
    Dark
}

public class AppSettings
{
    /// <summary>Folder for the settings and the log of the application.</summary>
    public static readonly string DataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WC3LanGame");

    private static readonly string SettingsFilePath = Path.Combine(
        DataDirectory, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string HostAddress { get; set; }
    public string WarcraftExecutablePath { get; set; }

    /// <summary>null means that the version is detected from the host's reply.</summary>
    public WarcraftVersion? Version { get; set; }

    public WarcraftType? GameType { get; set; }
    public bool AutoReconnect { get; set; }
    public bool LogExpanded { get; set; }
    public ThemeMode ThemeMode { get; set; } = ThemeMode.System;

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsFilePath))
                return new AppSettings();

            var json = File.ReadAllText(SettingsFilePath);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    /// <returns>false if the settings file cannot be written</returns>
    public bool Save()
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            var json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(SettingsFilePath, json);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Settings save is best-effort — don't crash if disk is unavailable
            return false;
        }
    }
}
