# StageManagerWin

A lightweight, native Windows 10/11 desktop application replicating **macOS Stage Manager (台前调度)** and **macOS Launchpad (启动台)**, written in pure C# + WPF + Win32 API with **zero external runtime dependencies** (compiles directly with the built-in .NET Framework 4.x `csc.exe`).

## 🖼️ Preview / 模式示意

| 左侧模式 · Left Mode（卡片居左 · 应用居右） | 顶部模式 · Top Mode（卡片居上 · 应用居下） |
| :---: | :---: |
| ![Left Mode](assets/mode-left.png) | ![Top Mode](assets/mode-top.png) |

## 🚀 Download & Install / 下载与安装

### Option 1: Direct Download (Recommended / 推荐直接下载运行)
1. Go to the **[Releases](https://github.com/Aurum807/StageManagerWin/releases/latest)** page.
2. Download either:
   - **`StageManagerWin.exe`** — single-file portable executable, double-click to run directly (单文件绿色版，双击即用).
   - **`StageManagerWin-v1.1.0-win-x64.zip`** — full release archive including `StageManagerWin.exe`, one-click startup/uninstall scripts, and quick-restore helper (完整发行包，含开机自启脚本与紧急恢复脚本).
3. No installation or extra runtime required on Windows 10 / Windows 11. On first launch, an interactive onboarding window guides you through shortcuts, checks for global hotkey conflicts, and launches Stage Manager once you press your hotkey (`Ctrl + Alt + S` by default).
4. **Feedback / Bug Reports**: Email `jinchuanjin7@gmail.com` or open a [GitHub Issue](https://github.com/Aurum807/StageManagerWin/issues) (also accessible directly inside Settings).

### Option 2: Build from Source / 从源码一键编译
No Visual Studio or .NET SDK installation is required — just run `.\build.ps1` in PowerShell (see [Build & Package](#-build--package) below).

## ✨ Features

- **Authentic Stage Manager Strip (Left Mode & Top Mode)**
  - Switch live between **Left Mode** (vertical strip on the left) and **Top Mode** (horizontal strip on the top) with single-step atomic AppBar edge switching and instant target-proportion window snap (zero twitching).
  - **2× Retina 3D-tilted rounded cards** (`Viewport3D` + `Viewport2DVisual3D`) with hover straighten/glow, card recycling pool, and customizable card count (`3–7`).
  - **Seamless feathered-blur wallpaper backdrop** (offline 3-pass separable box blur with `TileFlipXY` edge-clamping + 9-stop cosine S-curve opacity mask, zero dark border bleed, pinned strictly to `HWND_BOTTOM` so foreground maximized apps are never obscured).
  - **Wallpaper Engine Live Wallpaper Compatible (兼容 Wallpaper Engine 动态壁纸)**: Desktop icon hiding uses native Explorer `WM_COMMAND 0x7402` without ever modifying `WorkerW` / `SHELLDLL_DefView` layering or transparency, keeping Wallpaper Engine live wallpapers running cleanly with zero black-screen conflicts; Launchpad also blurs the live current screen directly so dynamic wallpapers show through smoothly.
  - **MiSans Tabular Clock + Gregorian & Chinese Lunar Date** (8-slot fixed-width tabular numerals so `HH:mm` never jitters when seconds tick).
- **Native Windows AppBar Integration**
  - Reserves exact screen work area via `SHAppBarMessage` (`ABM_NEW` / `ABM_SETPOS`) so maximizing (`□`) any app automatically fits beside/below the strip while restoring (`❐`) preserves normal window size.
  - **Immersive Desktop Mode**: hides taskbar & desktop icons cleanly on Windows 11 24H2 (using native Explorer `WM_COMMAND 0x7402` without breaking DWM transparency) and restores everything on pause (`Ctrl+Alt+S`) or exit.
- **Built-in macOS-Style Launchpad (启动台)**
  - Dedicated 3D **Launchpad card** at the end of the strip (does **not** consume any slot from your configured card limit).
  - **Live current-screen frosted glass blur** (`<3ms` `StretchBlt` + fast box blur) without repeatedly hiding/re-showing the strip.
  - **Zero-cold-start GPU surface prewarm** + **VSync-locked** (`CompositionTarget.Rendering`) open/close & continuous pre-built horizontal carousel page gliding.
  - Smart app discovery (STA `WScript.Shell` target resolution + `.exe` path/name deduplication, filtering out system clutter, scripts, uninstallers, and broken links).
  - Built-in quick access & default pinning for **系统设置**, **文件资源管理器**, and **任务管理器**, plus **right-click Pin / Unpin / Hide** on any app icon.
- **Full Aspect-Ratio, Resolution & DPI Hot-Adaptation**
  - Automatically adapts strip width/height, clock typography, card sizes, and Launchpad grid (`8×5`, `7×5`, `6×5`, `5×5`, `4×6`) across ultrawide, 16:9, 16:10, 4:3/3:2 tablets, portrait screens, and remote desktop sessions.
- **Smart Window Filtering, Companion Binding & Blank-Screen Self-Healing**
  - Excludes UIPI-elevated windows when non-admin and borderless topmost screenshot overlays (e.g. WeChat `Ctrl+Alt+A`).
  - Supports binding floating companion widgets to their parent app's stage group.
  - **Real-time Gray/Blank Window Detection & Two-Tier Repair**: Automatically detects GPU/Qt5/Electron swap-chain blank frames (such as WeChat 4.0) after layout/aspect-ratio changes and repairs them automatically.

## 📝 Changelog / 更新日志

See **[CHANGELOG.md](CHANGELOG.md)** for the full version history and release notes.

## ⌨️ Shortcuts

| Shortcut | Action |
| --- | --- |
| `Ctrl + Alt + S` | Pause / Resume Stage Manager (restores taskbar & desktop icons on pause) |
| Click card | Switch to app group with high-refresh `SWP_ASYNCWINDOWPOS` pop-out slide |
| `Shift + Click` or `+` or drag | Merge app group into current active stage |
| Click empty strip area | Toggle Show Desktop |
| `Esc` / click empty space / right-click | Dismiss Launchpad |
| Mouse wheel / `←` `→` / `PgUp` `PgDn` | Switch Launchpad pages |

## 🛠️ Build & Package

No Visual Studio or .NET SDK installation is required on Windows 10/11 — just PowerShell:

```powershell
# Compile StageManagerWin.exe (x64, PerMonitorV2 DPI aware)
.\build.ps1

# Compile and package release ZIP with auto-start scripts
.\package.ps1
```

## 📁 Project Structure

- `Program.cs` — Single-instance entry point, tray icon, lifecycle & Launchpad wiring
- `StageController.cs` — Window enumeration, grouping, UIPI/overlay filtering, non-blocking VSync/high-refresh window switching
- `StageStripWindow.cs` — Native AppBar strip window, MiSans clock/lunar date, feathered offline-blurred backdrop, DWM hardware slide, card recycling pool
- `StageCardControl.cs` — 2× Retina 3D-tilted rounded preview card
- `LaunchpadCardControl.cs` — Non-counting 3D Launchpad entry card
- `LaunchpadWindow.cs` — Fullscreen hardware-composited Launchpad with live-screen blur, VSync carousel, search, pin & hide
- `AppLauncherHelper.cs` — STA shortcut scanner, `.exe` deduplicator, auto-cropped Jumbo icon extractor
- `DesktopEnvironmentManager.cs` — Taskbar & Windows 11 24H2 safe desktop-icon hide/restore manager
- `WallpaperHelper.cs` — Live physical screen metrics, offline 3-pass separable box blur, `<3ms` live screen capture
- `OnboardingWindow.cs` — First-run setup guide, bug feedback panel, live Win32 hotkey conflict detection, and interactive manual hotkey activation
- `SettingsWindow.cs` / `AppSettings.cs` — Settings UI (with GitHub feedback launcher, email copy/send, hotkey switcher) & `%AppData%\StageManagerWin\settings.json` persistence
- `NativeMethods.cs` — Win32 / DWM / Shell / AppBar / VirtualDesktop P/Invoke declarations

## 📄 License

MIT
