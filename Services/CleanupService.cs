using System.IO;
using System.Runtime.InteropServices;
using DiskHelper.Models;

namespace DiskHelper.Services;

public sealed class CleanupService
{
    public Task<CleanupResultDto> DeletePermanentlyAsync(
        List<string> filePaths,
        bool emptyRecycleBin,
        long estimatedRecycleBinBytes,
        bool touchedEdgeCache,
        IProgress<CleanupProgressDto>? progress = null,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var result = new CleanupResultDto();
            var distinctPaths = filePaths
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            int totalOps = distinctPaths.Count + (emptyRecycleBin ? 1 : 0);
            if (totalOps == 0)
            {
                progress?.Report(new CleanupProgressDto { Percent = 100, Status = "Nothing selected", FreedBytesSoFar = 0 });
                return result;
            }

            int completed = 0;

            foreach (var path in distinctPaths)
            {
                ct.ThrowIfCancellationRequested();
                long fileSize = 0;

                try
                {
                    if (!File.Exists(path))
                    {
                        completed++;
                        continue;
                    }

                    var info = new FileInfo(path);
                    fileSize = info.Length;
                    if (info.IsReadOnly)
                    {
                        info.IsReadOnly = false;
                    }

                    File.Delete(path);
                    result.FreedBytes += fileSize;
                    result.DeletedCount++;
                }
                catch
                {
                    result.SkippedCount++;
                    result.SkippedBytes += fileSize;
                }

                completed++;
                if (completed % 15 == 0 || completed == distinctPaths.Count)
                {
                    int pct = Math.Min(95, (int)((double)completed / totalOps * 100));
                    progress?.Report(new CleanupProgressDto
                    {
                        Percent = pct,
                        Status = $"Deleting {completed:N0} of {distinctPaths.Count:N0} files",
                        FreedBytesSoFar = result.FreedBytes
                    });
                }
            }

            if (emptyRecycleBin)
            {
                progress?.Report(new CleanupProgressDto
                {
                    Percent = 96,
                    Status = "Emptying Recycle Bin",
                    FreedBytesSoFar = result.FreedBytes
                });

                try
                {
                    // SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND
                    int hr = SHEmptyRecycleBin(IntPtr.Zero, null, 0x00000007);
                    if (hr == 0)
                    {
                        result.FreedBytes += Math.Max(0, estimatedRecycleBinBytes);
                        result.DeletedCount += estimatedRecycleBinBytes > 0 ? 1 : 0;
                    }
                    else
                    {
                        result.Notes.Add("Recycle Bin could not be fully emptied (it may already be empty).");
                    }
                }
                catch
                {
                    result.Notes.Add("Recycle Bin could not be emptied right now.");
                }
            }

            if (result.SkippedCount > 0)
            {
                result.Notes.Add(
                    touchedEdgeCache
                        ? $"{result.SkippedCount:N0} files were in use and skipped. Close Microsoft Edge or running apps and rescan to free the rest."
                        : $"{result.SkippedCount:N0} files were in use and skipped safely.");
            }

            progress?.Report(new CleanupProgressDto
            {
                Percent = 100,
                Status = "Cleanup complete",
                FreedBytesSoFar = result.FreedBytes
            });

            return result;
        }, ct);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);
}
