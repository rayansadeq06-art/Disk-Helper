using System.IO;
using System.Text.Json;
using DiskHelper.Models;

namespace DiskHelper.Services;

public sealed class SettingsService
{
    private readonly string _settingsPath;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public SettingsService()
    {
        var baseDir = AppContext.BaseDirectory;
        var rootDir = Directory.GetParent(baseDir.TrimEnd(Path.DirectorySeparatorChar))?.FullName ?? baseDir;
        var targetDir = Directory.Exists(@"D:\DiskHelper") ? @"D:\DiskHelper" : rootDir;
        _settingsPath = Path.Combine(targetDir, "settings.json");
    }

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var json = File.ReadAllText(_settingsPath);
                return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            }
        }
        catch
        {
            // Fall back to default empty settings if file is corrupted or unreadable.
        }

        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        try
        {
            var dir = Path.GetDirectoryName(_settingsPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(_settingsPath, json);
        }
        catch
        {
            // Ignore write errors gracefully.
        }
    }

    public AppSettings AddCustomFolder(string categoryId, string folderPath)
    {
        var settings = Load();
        var normalized = folderPath.Trim();
        if (string.IsNullOrWhiteSpace(normalized) || !Directory.Exists(normalized))
        {
            return settings;
        }

        var list = GetFolderList(settings, categoryId);
        if (list != null && !list.Any(p => string.Equals(p, normalized, StringComparison.OrdinalIgnoreCase)))
        {
            list.Add(normalized);
            Save(settings);
        }

        return settings;
    }

    public AppSettings RemoveCustomFolder(string categoryId, string folderPath)
    {
        var settings = Load();
        var list = GetFolderList(settings, categoryId);
        if (list != null)
        {
            list.RemoveAll(p => string.Equals(p, folderPath, StringComparison.OrdinalIgnoreCase));
            Save(settings);
        }

        return settings;
    }

    private static List<string>? GetFolderList(AppSettings settings, string categoryId) =>
        categoryId switch
        {
            "medal" => settings.CustomMedalFolders,
            "screenshots" => settings.CustomScreenshotFolders,
            "large-files" => settings.CustomLargeScanFolders,
            _ => null
        };
}
