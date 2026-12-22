# ShadowPlay Fix

Minimalist Windows utility that keeps **NVIDIA Instant Replay (ShadowPlay)** active when DRM-protected applications or browser tabs are open on your desktop.

## Features

- **In-Memory Bypass** — Keeps Instant Replay recording without modifying any NVIDIA system files on disk.
- **Clean Reset** — Disabling the bypass stops the background watchdog and refreshes the user-session overlay process immediately.
- **Silent Windows Startup** — Optional auto-start (`--silent`) applies the bypass at sign-in with zero console windows.
- **Hook Verification** — Live status indicator (`ACTIVE` / `WAITING` / `INACTIVE`) based on actual hook placement and NVIDIA Overlay detection.
- **Minimalist Dark UI** — Custom frameless dark interface with single-instance protection.

## Usage

1. Download **`ShadowPlayFix.exe`** from the [Releases](../../releases/latest) page (requires [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) on Windows x64).
2. Click **Enable** under **Instant Replay Bypass** to apply the fix for the current session.
3. Click **Enable** under **Windows Startup** to apply it automatically every time you sign in.

## Build from Source

```powershell
dotnet publish src\ShadowPlayFix.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o out
```
