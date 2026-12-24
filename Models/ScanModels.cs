namespace DiskHelper.Models;

public sealed class DriveInfoDto
{
    public string Name { get; set; } = "";
    public string Label { get; set; } = "";
    public long TotalBytes { get; set; }
    public long FreeBytes { get; set; }
    public long UsedBytes { get; set; }
}

public sealed class ScanItemDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string CategoryId { get; set; } = "";
    public long SizeBytes { get; set; }
    public string LastModifiedUtc { get; set; } = "";
    public string MediaType { get; set; } = "file"; // "image" | "video" | "file"
    public double? DurationSeconds { get; set; }
    public string? Drive { get; set; }
}

public sealed class ScanCategoryDto
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string Tier { get; set; } = "safe"; // "safe" | "review"
    public long TotalBytes { get; set; }
    public int ItemCount { get; set; }
    public bool DefaultChecked { get; set; }
    public bool CustomPathsAllowed { get; set; }
    public List<string> ActivePaths { get; set; } = [];
    public List<ScanItemDto> Items { get; set; } = [];
}

public sealed class ScanReportDto
{
    public string ScannedAtUtc { get; set; } = "";
    public string? DriveFilter { get; set; }
    public List<DriveInfoDto> Drives { get; set; } = [];
    public List<ScanCategoryDto> Categories { get; set; } = [];
    public List<string> Notes { get; set; } = [];
}

public sealed class CleanupRequestDto
{
    public List<string> CategoryIds { get; set; } = [];
    public List<string> SelectedFilePaths { get; set; } = [];
    public bool EmptyRecycleBin { get; set; }
    public List<string> SafeCacheCategoryIds { get; set; } = [];
}

public sealed class CleanupProgressDto
{
    public int Percent { get; set; }
    public string Status { get; set; } = "";
    public long FreedBytesSoFar { get; set; }
}

public sealed class CleanupResultDto
{
    public long FreedBytes { get; set; }
    public int DeletedCount { get; set; }
    public int SkippedCount { get; set; }
    public long SkippedBytes { get; set; }
    public List<string> Notes { get; set; } = [];
}

public sealed class AppSettings
{
    public List<string> CustomMedalFolders { get; set; } = [];
    public List<string> CustomScreenshotFolders { get; set; } = [];
    public List<string> CustomLargeScanFolders { get; set; } = [];
}
