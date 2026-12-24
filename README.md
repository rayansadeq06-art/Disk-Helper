# Disk Helper

A lightweight Windows desktop storage utility that separates safe cache cleanup from personal media you preview before deleting.

## Download (Windows)

Go to the **Releases** page on the right and download **`Disk-Helper-Share.zip`** (self-contained `win-x64` — no extra `.NET` install required).

1. Extract the zip anywhere (for example, `D:\Disk Helper` or `C:\Apps\Disk Helper`).
2. Double-click **`Create Desktop Shortcut.bat`** to add a **Disk Helper** shortcut to your Desktop.
3. Launch **Disk Helper** from your Desktop.

## Features

- **Custom dark frameless window** with drag-to-move, resize edges, and custom minimize/maximize/close controls.
- **Startup splash animation** that crossfades straight into the storage overview while the first scan runs.
- **Multi-drive overview** with a clean donut chart showing used, free, and selected space across all drives.
- **Two-tier "brain" scanner:**
  - **Safe to clean (checked by default):** Edge & Copilot safe caches (never touches logins, passwords, history, or bookmarks), temporary files, Recycle Bin, thumbnail & shader caches, other browser/app caches, and crash dumps.
  - **Review with preview (unchecked by default):** Medal clips, screenshots & captures, old installers/archives in Downloads, and large forgotten files.
- **In-app visual cover gallery** with real Windows shell thumbnails, video durations (`1:20`), `Photo` badges, lazy loading, sorting, `Select > 30 days`, custom folder picker, and inline image/video playback.
- **Confirmed permanent deletion** that reports freed space and safely skips locked/in-use files.

## Building from Source

Requires the `.NET 10` SDK on Windows (uses the built-in Microsoft Edge WebView2 runtime).

```powershell
dotnet publish DiskHelper.csproj -c Release -r win-x64 --self-contained true -o "share\Disk Helper"
```
