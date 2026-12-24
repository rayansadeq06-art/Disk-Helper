using System.IO;
using DiskHelper.Models;

namespace DiskHelper.Services;

public sealed class DriveService
{
    public List<DriveInfoDto> GetDrives()
    {
        var result = new List<DriveInfoDto>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady || (drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable))
                    continue;

                var total = drive.TotalSize;
                var free = drive.AvailableFreeSpace;
                var name = drive.Name.TrimEnd('\\');
                var label = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                    ? $"Local Disk ({name})"
                    : $"{drive.VolumeLabel} ({name})";

                result.Add(new DriveInfoDto
                {
                    Name = name,
                    Label = label,
                    TotalBytes = total,
                    FreeBytes = free,
                    UsedBytes = Math.Max(0, total - free)
                });
            }
            catch
            {
                // Skip unreadable or disconnected drives.
            }
        }

        return result.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
