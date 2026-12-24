using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace DiskHelper.Services;

public sealed class ThumbnailService
{
    public sealed record MediaMetaResult(string? DataUrl, double? DurationSeconds);

    private readonly ConcurrentDictionary<string, MediaMetaResult> _cache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".mov", ".avi", ".webm", ".wmv", ".m4v"
    };

    public Task<MediaMetaResult> GetThumbnailMetaAsync(string filePath, int size = 320)
    {
        return Task.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return new MediaMetaResult(null, null);

            var key = $"{filePath}|{size}";
            if (_cache.TryGetValue(key, out var cached))
                return cached;

            string? dataUrl = null;
            double? durationSeconds = null;

            try
            {
                dataUrl = ExtractShellThumbnailDataUrl(filePath, size);
            }
            catch
            {
                // Keep going so we can still attempt duration lookup.
            }

            if (VideoExtensions.Contains(Path.GetExtension(filePath)))
            {
                try
                {
                    durationSeconds = ExtractShellDurationSeconds(filePath);
                }
                catch
                {
                    // Duration unavailable for this codec/container.
                }
            }

            var result = new MediaMetaResult(dataUrl, durationSeconds);
            if (_cache.Count > 400)
                _cache.Clear();
            _cache[key] = result;

            return result;
        });
    }

    private static double? ExtractShellDurationSeconds(string path)
    {
        var iid = typeof(IShellItem2).GUID;
        int hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out IShellItem2? item);
        if (hr != 0 || item == null)
            return null;

        try
        {
            // PKEY_Media_Duration: {64440490-4C8B-11D1-8B70-080036B11A03}, pid 3
            var key = new PROPERTYKEY
            {
                fmtid = new Guid("64440490-4C8B-11D1-8B70-080036B11A03"),
                pid = 3
            };

            if (item.GetUInt64(ref key, out ulong hundredNsTicks) == 0 && hundredNsTicks > 0)
            {
                return hundredNsTicks / 10_000_000.0;
            }
            return null;
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }

    private static string? ExtractShellThumbnailDataUrl(string path, int size)
    {
        var iid = typeof(IShellItemImageFactory).GUID;
        int hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out IShellItemImageFactory? factory);
        if (hr != 0 || factory == null)
            return null;

        IntPtr hBitmap = IntPtr.Zero;
        try
        {
            var requested = new SIZE { cx = size, cy = size };
            hr = factory.GetImage(requested, SIIGBF.SIIGBF_BIGGERSIZEOK | SIIGBF.SIIGBF_THUMBNAILONLY, out hBitmap);
            if (hr != 0 || hBitmap == IntPtr.Zero)
            {
                hr = factory.GetImage(requested, SIIGBF.SIIGBF_RESIZETOFIT, out hBitmap);
            }

            if (hr != 0 || hBitmap == IntPtr.Zero)
                return null;

            var source = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();

            var encoder = new JpegBitmapEncoder { QualityLevel = 82 };
            encoder.Frames.Add(BitmapFrame.Create(source));

            using var ms = new MemoryStream();
            encoder.Save(ms);
            return "data:image/jpeg;base64," + Convert.ToBase64String(ms.ToArray());
        }
        finally
        {
            if (hBitmap != IntPtr.Zero)
                DeleteObject(hBitmap);
            Marshal.ReleaseComObject(factory);
        }
    }

    [Flags]
    private enum SIIGBF
    {
        SIIGBF_RESIZETOFIT = 0x00,
        SIIGBF_BIGGERSIZEOK = 0x01,
        SIIGBF_MEMORYONLY = 0x02,
        SIIGBF_ICONONLY = 0x04,
        SIIGBF_THUMBNAILONLY = 0x08,
        SIIGBF_INCACHEONLY = 0x10
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, SIIGBF flags, out IntPtr phbm);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93")]
    private interface IShellItem2
    {
        // IShellItem methods (vtable slots 3-7)
        [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetParent(out IntPtr ppsi);
        [PreserveSig] int GetDisplayName(uint sigdnName, out IntPtr ppszName);
        [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        [PreserveSig] int Compare(IntPtr psi, uint hint, out int piOrder);

        // IShellItem2 methods
        [PreserveSig] int GetPropertyStore(int flags, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetPropertyStoreWithCreateObject(int flags, IntPtr punkCreateObject, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetPropertyStoreForKeys(IntPtr rgKeys, uint cKeys, int flags, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetPropertyDescriptionList(ref PROPERTYKEY keyType, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int Update(IntPtr pbc);
        [PreserveSig] int GetProperty(ref PROPERTYKEY key, IntPtr ppropvar);
        [PreserveSig] int GetCLSID(ref PROPERTYKEY key, out Guid pclsid);
        [PreserveSig] int GetFileTime(ref PROPERTYKEY key, out System.Runtime.InteropServices.ComTypes.FILETIME pft);
        [PreserveSig] int GetInt32(ref PROPERTYKEY key, out int pi);
        [PreserveSig] int GetString(ref PROPERTYKEY key, out IntPtr ppsz);
        [PreserveSig] int GetUInt32(ref PROPERTYKEY key, out uint pui);
        [PreserveSig] int GetUInt64(ref PROPERTYKEY key, out ulong pull);
        [PreserveSig] int GetBool(ref PROPERTYKEY key, out bool pf);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? ppv);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem2? ppv);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);
}
