using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using DiskHelper.Models;
using DiskHelper.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace DiskHelper;

public partial class MainWindow : Window
{
    private readonly DriveService _driveService = new();
    private readonly SettingsService _settingsService = new();
    private readonly ScannerService _scannerService;
    private readonly ThumbnailService _thumbnailService = new();
    private readonly CleanupService _cleanupService = new();

    private ScanReportDto? _lastReport;
    private CancellationTokenSource? _scanCts;
    private readonly HashSet<string> _mappedDrives = new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public MainWindow()
    {
        InitializeComponent();
        _scannerService = new ScannerService(_driveService, _settingsService);

        StateChanged += OnWindowStateChanged;
        Loaded += OnWindowLoaded;
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            RootBorder.BorderThickness = new Thickness(0);
            RootBorder.Margin = new Thickness(7);
        }
        else
        {
            RootBorder.BorderThickness = new Thickness(1);
            RootBorder.Margin = new Thickness(0);
        }

        SendMessage("window.state", new { maximized = WindowState == WindowState.Maximized });
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var baseDir = AppContext.BaseDirectory;
            var userDataRoot = Directory.Exists(@"D:\DiskHelper")
                ? Path.Combine(@"D:\DiskHelper", ".webview2")
                : Path.Combine(baseDir, ".webview2");
            Directory.CreateDirectory(userDataRoot);

            var env = await CoreWebView2Environment.CreateAsync(null, userDataRoot);
            await WebView.EnsureCoreWebView2Async(env);

            var core = WebView.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;

            // Map UI folder
            var wwwrootPath = Path.Combine(baseDir, "wwwroot");
            core.SetVirtualHostNameToFolderMapping(
                "app.diskhelper",
                wwwrootPath,
                CoreWebView2HostResourceAccessKind.Allow);

            // Map local drives so in-app <video> and <img> previews stream smoothly
            MapDriveVirtualHosts();

            core.WebMessageReceived += OnWebMessageReceived;
            core.Navigate("https://app.diskhelper/index.html");
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Disk Helper could not initialize WebView2.\n\n{ex.Message}",
                "Disk Helper",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Close();
        }
    }

    private void MapDriveVirtualHosts()
    {
        var core = WebView.CoreWebView2;
        if (core == null) return;

        foreach (var drive in _driveService.GetDrives())
        {
            var letter = drive.Name.TrimEnd(':', '\\').ToLowerInvariant();
            if (string.IsNullOrEmpty(letter) || !_mappedDrives.Add(letter))
                continue;

            try
            {
                core.SetVirtualHostNameToFolderMapping(
                    $"media-{letter}.diskhelper",
                    $"{letter.ToUpperInvariant()}:\\",
                    CoreWebView2HostResourceAccessKind.Allow);
            }
            catch
            {
                // Skip drives that cannot be mapped.
            }
        }
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string raw;
        try
        {
            raw = e.WebMessageAsJson;
        }
        catch
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var typeEl))
                return;

            var type = typeEl.GetString() ?? "";
            var reqId = root.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
            var payload = root.TryGetProperty("payload", out var payloadEl) ? payloadEl : default;

            switch (type)
            {
                case "window.minimize":
                    WindowState = WindowState.Minimized;
                    break;

                case "window.toggleMaximize":
                    WindowState = WindowState == WindowState.Maximized
                        ? WindowState.Normal
                        : WindowState.Maximized;
                    break;

                case "window.close":
                    Close();
                    break;

                case "window.drag":
                    ReleaseCapture();
                    var hwnd = new WindowInteropHelper(this).Handle;
                    SendMessage(hwnd, WM_NCLBUTTONDOWN, HT_CAPTION, 0);
                    break;

                case "app.ready":
                    SendMessage("window.state", new { maximized = WindowState == WindowState.Maximized });
                    SendMessage("app.settings", _settingsService.Load());
                    await HandleScanAsync("all");
                    break;

                case "app.scan":
                    var driveFilter = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("drive", out var dEl)
                        ? dEl.GetString()
                        : "all";
                    await HandleScanAsync(driveFilter);
                    break;

                case "app.getThumbnail":
                    await HandleGetThumbnailAsync(reqId, payload);
                    break;

                case "app.cleanup":
                    await HandleCleanupAsync(payload);
                    break;

                case "app.addCustomFolder":
                    await HandleAddCustomFolderAsync(payload);
                    break;

                case "app.removeCustomFolder":
                    await HandleRemoveCustomFolderAsync(payload);
                    break;
            }
        }
        catch (Exception ex)
        {
            SendMessage("app.error", new { message = ex.Message });
        }
    }

    private async Task HandleScanAsync(string? driveFilter)
    {
        _scanCts?.Cancel();
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;

        SendMessage("scan.started", new { drive = driveFilter ?? "all" });

        try
        {
            var report = await _scannerService.ScanAsync(driveFilter, ct);
            if (!ct.IsCancellationRequested)
            {
                _lastReport = report;
                MapDriveVirtualHosts();
                SendMessage("scan.completed", report);
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer scan.
        }
        catch (Exception ex)
        {
            SendMessage("app.error", new { message = $"Scan failed: {ex.Message}" });
        }
    }

    private async Task HandleGetThumbnailAsync(string? reqId, JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("path", out var pathEl))
            return;

        var path = pathEl.GetString() ?? "";
        var size = payload.TryGetProperty("size", out var sEl) && sEl.TryGetInt32(out var parsed) ? parsed : 320;
        var meta = await _thumbnailService.GetThumbnailMetaAsync(path, size);

        SendMessage("thumbnail.result", new
        {
            id = reqId,
            path,
            dataUrl = meta.DataUrl,
            durationSeconds = meta.DurationSeconds
        });
    }

    private async Task HandleCleanupAsync(JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object)
            return;

        var request = JsonSerializer.Deserialize<CleanupRequestDto>(payload.GetRawText(), JsonOptions) ?? new CleanupRequestDto();
        var filePaths = new List<string>();
        bool emptyRecycleBin = request.EmptyRecycleBin;
        long estimatedRecycleBytes = 0;
        bool touchedEdgeCache = false;

        if (_lastReport != null)
        {
            // Add files from checked safe cache categories
            foreach (var catId in request.SafeCacheCategoryIds)
            {
                var cat = _lastReport.Categories.FirstOrDefault(c => c.Id == catId);
                if (cat == null) continue;

                if (cat.Id == "recycle-bin")
                {
                    emptyRecycleBin = true;
                    estimatedRecycleBytes = cat.TotalBytes;
                    continue;
                }

                if (cat.Id == "edge-copilot")
                    touchedEdgeCache = true;

                filePaths.AddRange(cat.Items.Select(i => i.Path));
            }
        }

        // Add explicitly selected review-tier files
        if (request.SelectedFilePaths.Count > 0)
        {
            filePaths.AddRange(request.SelectedFilePaths);
        }

        var progress = new Progress<CleanupProgressDto>(p =>
        {
            SendMessage("cleanup.progress", p);
        });

        SendMessage("cleanup.started", new { });
        var result = await _cleanupService.DeletePermanentlyAsync(
            filePaths,
            emptyRecycleBin,
            estimatedRecycleBytes,
            touchedEdgeCache,
            progress);

        SendMessage("cleanup.completed", result);

        // Automatically refresh drive usage & scan state
        await HandleScanAsync(_lastReport?.DriveFilter ?? "all");
    }

    private async Task HandleAddCustomFolderAsync(JsonElement payload)
    {
        var categoryId = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("categoryId", out var cEl)
            ? cEl.GetString() ?? ""
            : "";

        var dialog = new OpenFolderDialog
        {
            Title = categoryId == "medal"
                ? "Select your Medal clips folder"
                : categoryId == "screenshots"
                    ? "Select your Screenshots folder"
                    : "Select a folder to scan",
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            var settings = _settingsService.AddCustomFolder(categoryId, dialog.FolderName);
            SendMessage("app.settings", settings);
            await HandleScanAsync(_lastReport?.DriveFilter ?? "all");
        }
    }

    private async Task HandleRemoveCustomFolderAsync(JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object) return;
        var categoryId = payload.TryGetProperty("categoryId", out var cEl) ? cEl.GetString() ?? "" : "";
        var folderPath = payload.TryGetProperty("folderPath", out var pEl) ? pEl.GetString() ?? "" : "";

        var settings = _settingsService.RemoveCustomFolder(categoryId, folderPath);
        SendMessage("app.settings", settings);
        await HandleScanAsync(_lastReport?.DriveFilter ?? "all");
    }

    private void SendMessage(string type, object payload)
    {
        Dispatcher.Invoke(() =>
        {
            var core = WebView.CoreWebView2;
            if (core == null) return;

            var envelope = new { type, payload };
            var json = JsonSerializer.Serialize(envelope, JsonOptions);
            core.PostWebMessageAsJson(json);
        });
    }

    private const int WM_NCLBUTTONDOWN = 0xA1;
    private const int HT_CAPTION = 0x2;

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint hWnd, int msg, nint wParam, nint lParam);
}
