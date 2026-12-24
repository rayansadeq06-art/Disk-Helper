using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DiskHelper.Models;

namespace DiskHelper.Services;

public sealed class ScannerService
{
    private readonly DriveService _driveService;
    private readonly SettingsService _settingsService;

    private static readonly string[] SafeChromiumCacheSubdirs =
    [
        "Cache",
        @"Cache\Cache_Data",
        "Code Cache",
        "GPUCache",
        "DawnCache",
        "DawnGraphiteCache",
        "DawnWebGPUCache",
        "ShaderCache",
        "GrShaderCache",
        @"Service Worker\CacheStorage",
        @"Service Worker\ScriptCache"
    ];

    private static readonly string[] ProtectedBrowserFragments =
    [
        @"\Login Data",
        @"\Cookies",
        @"\Bookmarks",
        @"\History",
        @"\Preferences",
        @"\Secure Preferences",
        @"\Extensions",
        @"\Sessions",
        @"\Web Data",
        @"\Network\Cookies"
    ];

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".mov", ".avi", ".webm", ".wmv", ".m4v"
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif"
    };

    private static readonly HashSet<string> InstallerExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".zip", ".rar", ".7z", ".iso", ".msix", ".msixbundle"
    };

    public ScannerService(DriveService driveService, SettingsService settingsService)
    {
        _driveService = driveService;
        _settingsService = settingsService;
    }

    public Task<ScanReportDto> ScanAsync(string? driveFilter, CancellationToken ct = default)
    {
        return Task.Run(() => RunScan(driveFilter, ct), ct);
    }

    private ScanReportDto RunScan(string? driveFilter, CancellationToken ct)
    {
        var drives = _driveService.GetDrives();
        var settings = _settingsService.Load();
        var normalizedFilter = string.IsNullOrWhiteSpace(driveFilter) || driveFilter.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? null
            : driveFilter.TrimEnd('\\');

        var report = new ScanReportDto
        {
            ScannedAtUtc = DateTime.UtcNow.ToString("o"),
            DriveFilter = normalizedFilter,
            Drives = drives
        };

        var categories = new List<ScanCategoryDto>
        {
            ScanEdgeAndCopilotCache(normalizedFilter, ct),
            ScanTempFiles(normalizedFilter, ct),
            ScanRecycleBin(normalizedFilter),
            ScanThumbnailAndShaderCache(normalizedFilter, ct),
            ScanOtherBrowserCaches(normalizedFilter, ct),
            ScanCrashDumps(normalizedFilter, ct),
            ScanMedalRecordings(drives, settings, normalizedFilter, ct),
            ScanScreenshots(drives, settings, normalizedFilter, ct),
            ScanOldInstallers(normalizedFilter, ct),
            ScanLargeForgottenFiles(drives, settings, normalizedFilter, ct)
        };

        report.Categories = categories;

        var edgeCat = categories.FirstOrDefault(c => c.Id == "edge-copilot");
        if (edgeCat != null && edgeCat.TotalBytes > 100L * 1024 * 1024)
        {
            report.Notes.Add("Edge & Copilot scan only includes disposable cache folders—your logins, passwords, history, and bookmarks are never touched.");
        }

        return report;
    }

    private ScanCategoryDto ScanEdgeAndCopilotCache(string? driveFilter, CancellationToken ct)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roots = new List<string>();

        var edgeUserData = Path.Combine(localAppData, "Microsoft", "Edge", "User Data");
        AddChromiumProfileCaches(roots, edgeUserData);

        var edgeBetaData = Path.Combine(localAppData, "Microsoft", "Edge Beta", "User Data");
        AddChromiumProfileCaches(roots, edgeBetaData);

        // Copilot / WebView2 cache directories (cache only, never user data)
        var packagesRoot = Path.Combine(localAppData, "Packages");
        if (Directory.Exists(packagesRoot))
        {
            try
            {
                foreach (var pkg in Directory.EnumerateDirectories(packagesRoot))
                {
                    var name = Path.GetFileName(pkg);
                    if (name.Contains("Copilot", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Microsoft.MicrosoftEdge", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("MicrosoftWindows.Client.WebExperience", StringComparison.OrdinalIgnoreCase))
                    {
                        AddChromiumProfileCaches(roots, Path.Combine(pkg, "LocalState", "EBWebView"));
                        AddIfExists(roots, Path.Combine(pkg, "LocalCache", "Local", "Microsoft", "Edge", "User Data", "Default", "Cache"));
                        AddIfExists(roots, Path.Combine(pkg, "AC", "INetCache"));
                        AddIfExists(roots, Path.Combine(pkg, "TempState"));
                    }
                }
            }
            catch
            {
                // Skip inaccessible package folders.
            }
        }

        AddChromiumProfileCaches(roots, Path.Combine(localAppData, "Microsoft", "Copilot"));
        AddChromiumProfileCaches(roots, Path.Combine(localAppData, "Microsoft", "EdgeWebView", "User Data"));

        var items = CollectFilesFromDirectories(
            roots,
            "edge-copilot",
            driveFilter,
            ct,
            fileFilter: path => !IsProtectedBrowserFile(path));

        return BuildCategory(
            id: "edge-copilot",
            title: "Edge & Copilot cache",
            subtitle: "Safe browser and Copilot caches only",
            tier: "safe",
            defaultChecked: true,
            customAllowed: false,
            activePaths: roots.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            items: items);
    }

    private ScanCategoryDto ScanTempFiles(string? driveFilter, CancellationToken ct)
    {
        var roots = new List<string>();
        AddIfExists(roots, Path.GetTempPath());
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        AddIfExists(roots, Path.Combine(winDir, "Temp"));

        var items = CollectFilesFromDirectories(roots, "temp-files", driveFilter, ct);

        return BuildCategory(
            id: "temp-files",
            title: "Temporary files",
            subtitle: "Windows and app temporary leftovers",
            tier: "safe",
            defaultChecked: true,
            customAllowed: false,
            activePaths: roots,
            items: items);
    }

    private ScanCategoryDto ScanRecycleBin(string? driveFilter)
    {
        long totalBytes = 0;
        long totalItems = 0;

        try
        {
            var root = string.IsNullOrEmpty(driveFilter) ? null : driveFilter + "\\";
            var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
            if (SHQueryRecycleBin(root, ref info) == 0)
            {
                totalBytes = Math.Max(0, info.i64Size);
                totalItems = Math.Max(0, info.i64NumItems);
            }
        }
        catch
        {
            // Ignore shell query failure.
        }

        return new ScanCategoryDto
        {
            Id = "recycle-bin",
            Title = "Recycle Bin",
            Subtitle = totalItems > 0 ? $"{totalItems:N0} items waiting to be emptied" : "Empty",
            Tier = "safe",
            TotalBytes = totalBytes,
            ItemCount = (int)Math.Min(int.MaxValue, totalItems),
            DefaultChecked = totalBytes > 0,
            CustomPathsAllowed = false,
            ActivePaths = [],
            Items = []
        };
    }

    private ScanCategoryDto ScanThumbnailAndShaderCache(string? driveFilter, CancellationToken ct)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roots = new List<string>();
        var items = new List<ScanItemDto>();

        var explorerDir = Path.Combine(localAppData, "Microsoft", "Windows", "Explorer");
        if (Directory.Exists(explorerDir) && MatchesDriveFilter(explorerDir, driveFilter))
        {
            roots.Add(explorerDir);
            try
            {
                foreach (var file in Directory.EnumerateFiles(explorerDir, "thumbcache_*.db"))
                {
                    ct.ThrowIfCancellationRequested();
                    TryAddFileItem(items, file, "thumbnails", "file");
                }
            }
            catch
            {
                // Skip locked/inaccessible files.
            }
        }

        var shaderRoots = new List<string>();
        AddIfExists(shaderRoots, Path.Combine(localAppData, "D3DSCache"));
        AddIfExists(shaderRoots, Path.Combine(localAppData, "NVIDIA", "DXCache"));
        AddIfExists(shaderRoots, Path.Combine(localAppData, "NVIDIA", "GLCache"));
        AddIfExists(shaderRoots, Path.Combine(localAppData, "AMD", "DxCache"));
        roots.AddRange(shaderRoots);

        items.AddRange(CollectFilesFromDirectories(shaderRoots, "thumbnails", driveFilter, ct));

        return BuildCategory(
            id: "thumbnails",
            title: "Thumbnail & shader cache",
            subtitle: "Rebuilt automatically when needed",
            tier: "safe",
            defaultChecked: true,
            customAllowed: false,
            activePaths: roots,
            items: items);
    }

    private ScanCategoryDto ScanOtherBrowserCaches(string? driveFilter, CancellationToken ct)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roots = new List<string>();

        AddChromiumProfileCaches(roots, Path.Combine(localAppData, "Google", "Chrome", "User Data"));
        AddChromiumProfileCaches(roots, Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data"));
        AddChromiumProfileCaches(roots, Path.Combine(localAppData, "Opera Software", "Opera Stable"));
        AddChromiumProfileCaches(roots, Path.Combine(localAppData, "Opera Software", "Opera GX Stable"));
        AddChromiumProfileCaches(roots, Path.Combine(localAppData, "Discord"));
        AddIfExists(roots, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "discord", "Cache"));
        AddIfExists(roots, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "discord", "Code Cache"));
        AddIfExists(roots, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "discord", "GPUCache"));

        // Firefox cache2 folders
        var ffProfiles = Path.Combine(localAppData, "Mozilla", "Firefox", "Profiles");
        if (Directory.Exists(ffProfiles))
        {
            try
            {
                foreach (var profile in Directory.EnumerateDirectories(ffProfiles))
                {
                    AddIfExists(roots, Path.Combine(profile, "cache2"));
                }
            }
            catch { }
        }

        var items = CollectFilesFromDirectories(
            roots,
            "other-caches",
            driveFilter,
            ct,
            fileFilter: path => !IsProtectedBrowserFile(path));

        return BuildCategory(
            id: "other-caches",
            title: "Other browser & app caches",
            subtitle: "Chrome, Brave, Opera, Firefox, Discord",
            tier: "safe",
            defaultChecked: true,
            customAllowed: false,
            activePaths: roots.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            items: items);
    }

    private ScanCategoryDto ScanCrashDumps(string? driveFilter, CancellationToken ct)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roots = new List<string>();
        AddIfExists(roots, Path.Combine(localAppData, "CrashDumps"));
        AddIfExists(roots, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows", "WER", "ReportArchive"));

        var items = CollectFilesFromDirectories(roots, "crash-dumps", driveFilter, ct);

        return BuildCategory(
            id: "crash-dumps",
            title: "Crash dumps & logs",
            subtitle: "Old error reports safe to remove",
            tier: "safe",
            defaultChecked: true,
            customAllowed: false,
            activePaths: roots,
            items: items);
    }

    private ScanCategoryDto ScanMedalRecordings(List<DriveInfoDto> drives, AppSettings settings, string? driveFilter, CancellationToken ct)
    {
        var candidateRoots = new List<string>();
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);

        AddIfExists(candidateRoots, Path.Combine(videos, "Medal"));
        AddIfExists(candidateRoots, Path.Combine(userProfile, "Videos", "Medal"));
        AddIfExists(candidateRoots, Path.Combine(userProfile, "Medal"));

        foreach (var drive in drives)
        {
            AddIfExists(candidateRoots, Path.Combine(drive.Name + "\\", "Medal"));
            AddIfExists(candidateRoots, Path.Combine(drive.Name + "\\", "Videos", "Medal"));
            AddIfExists(candidateRoots, Path.Combine(drive.Name + "\\", "Clips", "Medal"));
            AddIfExists(candidateRoots, Path.Combine(drive.Name + "\\", "Recordings", "Medal"));
        }

        // Attempt to read Medal's configured clip directory from AppData
        var medalSettingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Medal", "store", "settings.json");
        if (File.Exists(medalSettingsPath))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(medalSettingsPath));
                if (doc.RootElement.TryGetProperty("recorder", out var rec) &&
                    rec.TryGetProperty("clipFolder", out var clipFolderEl))
                {
                    var folder = clipFolderEl.GetString();
                    if (!string.IsNullOrWhiteSpace(folder))
                    {
                        AddIfExists(candidateRoots, folder);
                    }
                }
            }
            catch { }
        }

        foreach (var custom in settings.CustomMedalFolders)
        {
            AddIfExists(candidateRoots, custom);
        }

        var distinctRoots = candidateRoots.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var items = CollectFilesFromDirectories(
            distinctRoots,
            "medal",
            driveFilter,
            ct,
            fileFilter: path =>
            {
                var ext = Path.GetExtension(path);
                return VideoExtensions.Contains(ext) || ImageExtensions.Contains(ext);
            });

        items = items.OrderByDescending(i => i.SizeBytes).ToList();

        return BuildCategory(
            id: "medal",
            title: "Medal clips",
            subtitle: items.Count > 0 ? $"{items.Count} recordings ready to preview" : "No Medal clips found — add a folder",
            tier: "review",
            defaultChecked: false,
            customAllowed: true,
            activePaths: distinctRoots,
            items: items);
    }

    private ScanCategoryDto ScanScreenshots(List<DriveInfoDto> drives, AppSettings settings, string? driveFilter, CancellationToken ct)
    {
        var candidateRoots = new List<string>();
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        var videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);

        AddIfExists(candidateRoots, Path.Combine(pictures, "Screenshots"));
        AddIfExists(candidateRoots, Path.Combine(videos, "Captures"));
        AddIfExists(candidateRoots, Path.Combine(pictures, "Roblox"));

        foreach (var drive in drives)
        {
            AddIfExists(candidateRoots, Path.Combine(drive.Name + "\\", "Screenshots"));
            AddIfExists(candidateRoots, Path.Combine(drive.Name + "\\", "Pictures", "Screenshots"));
            AddIfExists(candidateRoots, Path.Combine(drive.Name + "\\", "Videos", "Captures"));
        }

        foreach (var custom in settings.CustomScreenshotFolders)
        {
            AddIfExists(candidateRoots, custom);
        }

        var distinctRoots = candidateRoots.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var items = CollectFilesFromDirectories(
            distinctRoots,
            "screenshots",
            driveFilter,
            ct,
            fileFilter: path =>
            {
                var ext = Path.GetExtension(path);
                return ImageExtensions.Contains(ext) || VideoExtensions.Contains(ext);
            });

        items = items.OrderByDescending(i => i.LastModifiedUtc).ToList();

        return BuildCategory(
            id: "screenshots",
            title: "Screenshots & captures",
            subtitle: items.Count > 0 ? $"{items.Count} captures ready to preview" : "No screenshots found",
            tier: "review",
            defaultChecked: false,
            customAllowed: true,
            activePaths: distinctRoots,
            items: items);
    }

    private ScanCategoryDto ScanOldInstallers(string? driveFilter, CancellationToken ct)
    {
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        var roots = new List<string>();
        AddIfExists(roots, downloads);

        var cutoff = DateTime.UtcNow.AddDays(-14);
        var items = CollectFilesFromDirectories(
            roots,
            "installers",
            driveFilter,
            ct,
            fileFilter: path =>
            {
                var ext = Path.GetExtension(path);
                if (!InstallerExtensions.Contains(ext))
                    return false;
                try
                {
                    return File.GetLastWriteTimeUtc(path) <= cutoff;
                }
                catch
                {
                    return false;
                }
            });

        items = items.OrderByDescending(i => i.SizeBytes).ToList();

        return BuildCategory(
            id: "installers",
            title: "Old installers & archives",
            subtitle: items.Count > 0 ? $"{items.Count} files in Downloads older than 14 days" : "Nothing old in Downloads",
            tier: "review",
            defaultChecked: false,
            customAllowed: false,
            activePaths: roots,
            items: items);
    }

    private ScanCategoryDto ScanLargeForgottenFiles(List<DriveInfoDto> drives, AppSettings settings, string? driveFilter, CancellationToken ct)
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roots = new List<string>();
        AddIfExists(roots, Path.Combine(userProfile, "Downloads"));
        AddIfExists(roots, Path.Combine(userProfile, "Desktop"));
        AddIfExists(roots, Path.Combine(userProfile, "Documents"));
        AddIfExists(roots, Path.Combine(userProfile, "Videos"));

        foreach (var custom in settings.CustomLargeScanFolders)
        {
            AddIfExists(roots, custom);
        }

        const long minBytes = 250L * 1024 * 1024; // 250 MB
        var cutoff = DateTime.UtcNow.AddDays(-60);

        var items = CollectFilesFromDirectories(
            roots.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            "large-files",
            driveFilter,
            ct,
            fileFilter: path =>
            {
                try
                {
                    var fi = new FileInfo(path);
                    return fi.Length >= minBytes && fi.LastWriteTimeUtc <= cutoff;
                }
                catch
                {
                    return false;
                }
            });

        items = items.OrderByDescending(i => i.SizeBytes).Take(100).ToList();

        return BuildCategory(
            id: "large-files",
            title: "Large forgotten files",
            subtitle: items.Count > 0 ? $"{items.Count} files over 250 MB untouched 60+ days" : "No large forgotten files found",
            tier: "review",
            defaultChecked: false,
            customAllowed: true,
            activePaths: roots.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            items: items);
    }

    private static ScanCategoryDto BuildCategory(
        string id,
        string title,
        string subtitle,
        string tier,
        bool defaultChecked,
        bool customAllowed,
        List<string> activePaths,
        List<ScanItemDto> items)
    {
        // Deduplicate by full path in case overlapping candidate folders were supplied
        var uniqueItems = items
            .GroupBy(i => i.Path, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        long total = uniqueItems.Sum(i => i.SizeBytes);

        return new ScanCategoryDto
        {
            Id = id,
            Title = title,
            Subtitle = subtitle,
            Tier = tier,
            TotalBytes = total,
            ItemCount = uniqueItems.Count,
            DefaultChecked = defaultChecked && total > 0,
            CustomPathsAllowed = customAllowed,
            ActivePaths = activePaths,
            Items = uniqueItems
        };
    }

    private static List<ScanItemDto> CollectFilesFromDirectories(
        IEnumerable<string> roots,
        string categoryId,
        string? driveFilter,
        CancellationToken ct,
        Func<string, bool>? fileFilter = null)
    {
        var items = new List<ScanItemDto>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                continue;
            if (!MatchesDriveFilter(root, driveFilter))
                continue;

            var stack = new Stack<string>();
            stack.Push(root);

            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var current = stack.Pop();
                if (!visited.Add(current))
                    continue;

                try
                {
                    foreach (var file in Directory.EnumerateFiles(current))
                    {
                        ct.ThrowIfCancellationRequested();
                        if (fileFilter != null && !fileFilter(file))
                            continue;

                        var ext = Path.GetExtension(file);
                        var mediaType = VideoExtensions.Contains(ext)
                            ? "video"
                            : ImageExtensions.Contains(ext)
                                ? "image"
                                : "file";

                        TryAddFileItem(items, file, categoryId, mediaType);
                    }
                }
                catch
                {
                    // Skip unreadable directories gracefully.
                }

                try
                {
                    foreach (var sub in Directory.EnumerateDirectories(current))
                    {
                        var attrs = File.GetAttributes(sub);
                        if ((attrs & FileAttributes.ReparsePoint) != 0)
                            continue; // Avoid symlink/junction loops.
                        stack.Push(sub);
                    }
                }
                catch
                {
                    // Skip inaccessible directories gracefully.
                }
            }
        }

        return items;
    }

    private static void TryAddFileItem(List<ScanItemDto> items, string filePath, string categoryId, string mediaType)
    {
        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists || info.Length <= 0)
                return;

            items.Add(new ScanItemDto
            {
                Id = ComputeId(filePath),
                Name = info.Name,
                Path = info.FullName,
                CategoryId = categoryId,
                SizeBytes = info.Length,
                LastModifiedUtc = info.LastWriteTimeUtc.ToString("o"),
                MediaType = mediaType,
                Drive = Path.GetPathRoot(info.FullName)?.TrimEnd('\\')
            });
        }
        catch
        {
            // Skip files removed mid-scan or lacking permission.
        }
    }

    private static void AddChromiumProfileCaches(List<string> target, string userDataRoot)
    {
        if (!Directory.Exists(userDataRoot))
            return;

        // Check root directly (for Electron apps like Discord)
        foreach (var sub in SafeChromiumCacheSubdirs)
        {
            AddIfExists(target, Path.Combine(userDataRoot, sub));
        }

        // Check Default & Profile N folders
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(userDataRoot))
            {
                var name = Path.GetFileName(dir);
                if (name.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Guest Profile", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var sub in SafeChromiumCacheSubdirs)
                    {
                        AddIfExists(target, Path.Combine(dir, sub));
                    }
                }
            }
        }
        catch
        {
            // Ignore unreadable user data root.
        }
    }

    private static void AddIfExists(List<string> list, string path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
            {
                list.Add(Path.GetFullPath(path));
            }
        }
        catch { }
    }

    private static bool MatchesDriveFilter(string path, string? driveFilter)
    {
        if (string.IsNullOrEmpty(driveFilter))
            return true;

        var root = Path.GetPathRoot(path)?.TrimEnd('\\');
        return string.Equals(root, driveFilter, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsProtectedBrowserFile(string path)
    {
        foreach (var fragment in ProtectedBrowserFragments)
        {
            if (path.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static string ComputeId(string path)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant()));
        return Convert.ToHexString(hash)[..12].ToLowerInvariant();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);
}
