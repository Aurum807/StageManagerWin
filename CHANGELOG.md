# Changelog / 更新日志

All notable changes to **StageManagerWin** are documented in this file.

---

## [v1.1.0] - 2026-12-14

### ✨ Added / 新增功能
- **Interactive Onboarding & Setup Guide (`OnboardingWindow.cs`) / 浅色风格安装引导与教学界面**
  - First-run light-themed setup guide with side-by-side **Left Mode / Top Mode** illustrations rendered on the Windows 11 default Bloom wallpaper with solid-color app icon blocks (clickable to set default mode).
  - Built-in shortcut & gesture tutorial, bug feedback contact (`jinchuanjin7@gmail.com`) with one-click copy/mail & GitHub Issues launcher.
  - Real-time Win32 `RegisterHotKey` global hotkey conflict detection with automatic fallback preset recommendations (`Ctrl+Alt+S`, `Ctrl+Alt+D`, `Ctrl+Alt+Q`, `Ctrl+Shift+S`, `Ctrl+Shift+M`).
  - Interactive **manual hotkey activation** step: users manually press their verified shortcut to launch Stage Manager on first run.
- **Settings Panel Upgrades (`SettingsWindow.cs`) / 设置界面全面改版**
  - Switched Settings & Onboarding UI to a clean **Light Theme** (`#F6F8FC` canvas + crisp white cards).
  - Added **Feedback & Support** section displaying `jinchuanjin7@gmail.com` (copy / send email) and a one-click **GitHub Issues** button.
  - Added live **Global Hotkey Switcher & Conflict Checker** plus a button to reopen the onboarding guide anytime.
- **Real-Time Blank / Gray Window Detection & Two-Tier Repair (`StageController.cs`) / 应用窗口灰屏实时检测与阶梯定向修补**
  - Automatically samples the central 60% of foreground windows (`6×6` grid) after mode switches, aspect-ratio changes, or restores to detect solid-gray/blank GPU swap-chain frames (e.g. WeChat 4.0 Qt5 ANGLE).
  - **Tier 1**: Zero-flicker `SWP_FRAMECHANGED` + `WM_SIZE (w-1 → w)` pulse + `RedrawWindow`.
  - **Tier 2**: Automatic `SW_RESTORE → SW_SHOWMAXIMIZED` (or `+2px → exact`) swap-chain rebuild if still blank.
- **Documentation & Visual Previews / 文档与示意图**
  - Added `assets/mode-left.png` and `assets/mode-top.png` preview illustrations to `README.md`.
  - Documented **Wallpaper Engine** live wallpaper compatibility and direct GitHub Releases installation guide.

### 🐛 Fixed & Improved / 修复与优化
- **Zero-Twitch Left ↔ Top Mode Switching**: Replaced `ABM_REMOVE` + `ABM_NEW` with single-step atomic `SHAppBarMessage(ABM_SETPOS)` edge switching combined with instant `SnapActiveGroupToTargetStage()` (accounting for DWM invisible borders), eliminating two-step maximized window resize twitching and mode-switch flicker.
- **Eliminated Blur Dark Border Bleed**: Removed out-of-bounds `padPx` sampling in `WallpaperHelper.cs` and applied `ImageAttributes` + `WrapMode.TileFlipXY` with `CompositingMode.SourceCopy` across all wallpaper crops.
- **Eliminated Exit / Pause Strip Flash & Stutter**: Atomically hide the strip off-screen via `SWP_HIDEWINDOW` on slide-out completion (never snapping back to `(0, 0)`), skip redundant wallpaper re-blurring when disabling, and lock edge-polling/card-refresh during shutdown via `PrepareForExit()`.
- **Curated Default Launchpad App Filter**: Expanded built-in `AppLauncherHelper.cs` exclusions to filter out MSYS2/MinGW, MSI Afterburner/RivaTuner, Skype for Business, WinRAR/7-Zip, Python/SDK CLI tools, Windows system utilities, and Steam/PC game libraries out of the box.

---

## [v1.0.0] - 2026-12-14

### ✨ Initial Release / 初始版本发布
- **macOS Stage Manager Strip (Left Mode & Top Mode)**: 2× Retina 3D-tilted rounded preview cards (`Viewport3D` + `Viewport2DVisual3D`), card recycling pool, hover animations, customizable card count (`3–7`), and offline 3-pass separable box-blurred wallpaper backdrop with 9-stop cosine feathered edge pinned to `HWND_BOTTOM`.
- **MiSans Tabular Clock & Lunar Date**: 8-slot fixed-width tabular clock (`HH:mm:ss`) with Gregorian date, weekday, and Chinese Lunar calendar (`ChineseLunisolarCalendar`).
- **Native Windows AppBar & Immersive Desktop Mode**: `SHAppBarMessage` work-area reservation, taskbar auto-hide + hide/restore, and **Windows 11 24H2 & Wallpaper Engine safe** desktop icon hiding (`WM_COMMAND 0x7402` without modifying `SHELLDLL_DefView` styles).
- **Built-in macOS-Style Launchpad**: Dedicated non-counting 3D Launchpad card, zero-cold-start off-screen GPU surface prewarm, `<3ms` live current-screen frosted blur, VSync-locked horizontal carousel paging, real-time search, built-in pinned quick apps (`系统设置`, `文件资源管理器`, `任务管理器`), and right-click Pin / Unpin / Hide.
- **Full Aspect-Ratio, Resolution & DPI Hot-Adaptation**: Live physical screen metrics (`GetSystemMetrics`) adapting strip dimensions, typography, card sizes, and Launchpad grids across ultrawide, 16:9, 16:10, 4:3/3:2 tablets, portrait monitors, and remote desktop sessions.
- **Smart Window Management**: Grouping by process, Antigravity companion widget binding, UIPI elevated-window filtering, WeChat `Ctrl+Alt+A` overlay exclusion, and high-refresh `SWP_ASYNCWINDOWPOS` pop-out switching animations.
- **Zero-Dependency Build & Packaging**: Compiles natively with built-in Windows .NET Framework 4.x `csc.exe` (`build.ps1` / `package.ps1`).
