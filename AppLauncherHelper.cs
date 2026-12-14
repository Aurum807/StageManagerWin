using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace StageManagerWin
{
    public class LaunchpadAppItem
    {
        public string DisplayName { get; set; }
        public string LaunchPath { get; set; }
        public string SearchKey { get; set; }
        public bool IsDesktopApp { get; set; }
        public BitmapSource Icon { get; set; }
    }

    public static class AppLauncherHelper
    {
        private const uint SHGFI_SYSICONINDEX = 0x000004000;
        private const uint SHGFI_ICON = 0x000000100;
        private const uint SHGFI_LARGEICON = 0x000000000;
        private const int SHIL_EXTRALARGE = 0x2; // 48x48
        private const int SHIL_JUMBO = 0x4;      // 256x256
        private const int ILD_TRANSPARENT = 0x00000001;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, out SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [DllImport("shell32.dll", EntryPoint = "#727")]
        private static extern int SHGetImageList(int iImageList, ref Guid riid, out IImageList ppv);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [ComImport]
        [Guid("46EB5926-582E-4017-9FDF-E8998DAA0950")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IImageList
        {
            int Add(IntPtr hbmImage, IntPtr hbmMask, ref int pi);
            int ReplaceIcon(int i, IntPtr hicon, ref int pi);
            int SetOverlayImage(int iImage, int iOverlay);
            int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);
            int AddMasked(IntPtr hbmImage, int crMask, ref int pi);
            int Draw(IntPtr pimldp);
            int Remove(int i);
            int GetIcon(int i, int flags, ref IntPtr picon);
        }

        [ComImport]
        [Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink
        {
        }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszName, int cchMaxName);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszDir, int cchMaxPath);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszArgs, int cchMaxPath);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszIconPath, int cchIconPath, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
            void Resolve(IntPtr hwnd, int fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("0000010b-0000-0000-C000-000000000046")]
        private interface IPersistFile
        {
            void GetClassID(out Guid pClassID);
            [PreserveSig]
            int IsDirty();
            void Load([In, MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
            void Save([In, MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [In, MarshalAs(UnmanagedType.Bool)] bool fRemember);
            void SaveCompleted([In, MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
            void GetCurFile([Out, MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
        }

        private static readonly HashSet<string> ExcludedTargetExes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "python.exe", "pythonw.exe", "py.exe", "node.exe",
            "cmd.exe", "powershell.exe", "pwsh.exe", "conhost.exe", "wt.exe",
            "wscript.exe", "cscript.exe", "mshta.exe", "hh.exe",
            "msiexec.exe", "rundll32.exe", "mmc.exe", "regedit.exe",
            "taskmgr.exe", "control.exe", "explorer.exe", "dfrgui.exe",
            "perfmon.exe", "msconfig.exe", "mstsc.exe", "notepad.exe",
            "mspaint.exe", "write.exe", "wordpad.exe", "snippingtool.exe",
            "unins000.exe", "unins001.exe", "uninst.exe", "uninstall.exe",
            "setup.exe", "updater.exe", "update.exe", "autohotkey.exe",
            "autohotkey64.exe", "autohotkey32.exe", "autohotkeyu64.exe",
            "git-bash.exe", "git-cmd.exe", "git-gui.exe", "mintty.exe", "wish.exe", "bash.exe", "sh.exe",
            "clang64.exe", "clang32.exe", "clangarm64.exe", "mingw64.exe", "mingw32.exe", "msys2.exe", "ucrt64.exe",
            "msiafterburner.exe", "rtss.exe", "rtsshooksloader64.exe",
            "winrar.exe", "7zfm.exe", "lync.exe", "ois.exe", "msoia.exe", "selfcert.exe",
            "vs_installer.exe", "vs_setup_bootstrapper.exe", "nvcplui.exe",
            "setlang.exe", "msoev.exe", "ocpubmgr.exe", "miserviceprivacy.exe",
            "screenoffhotkey.exe", "desktopoverlayhost.exe", "wmplayer.exe", "ksomisc.exe", "hipslog.exe"
        };

        private static readonly string[] ExcludedKeywords = new string[]
        {
            "uninstall", "卸载", "readme", "自述", "help", "帮助",
            "manual", "手册", "documentation", "license", "许可",
            "release notes", "website", "官网", "stagemanagerwin",
            "台前调度", "developer command prompt", "developer powershell",
            "native tools command prompt", "cross tools command prompt",
            "speech recognition", "narrator", "magnifier", "on-screen keyboard",
            "windows fax", "character map", "steps recorder", "iscsi",
            "odbc", "component services", "recovery drive", "memory diagnostic",
            "defragment", "disk cleanup", "system information", "resource monitor",
            "administrative tools", "command prompt", "computer management",
            "control panel", "desktop overlay host", "dfrgui", "event viewer",
            "local security policy", "performance monitor", "print management",
            "registry editor", "services", "task scheduler", "task manager",
            "windows powershell", "windows defender", "windows firewall",
            "windows media player", "windows security", "windows tools",
            "windows update", "remote desktop", "snipping tool", "wordpad",
            "notepad", "paint", "live captions", "voice access", "quick assist",
            "file explorer", "run", "msconfig", "system configuration",
            "powershell ise", "hyper-v", "wsl", "terminal",
            "命令提示符", "控制面板", "计算机管理", "管理工具", "事件查看器",
            "注册表", "任务管理器", "任务计划程序", "性能监视器", "打印管理",
            "本地安全策略", "远程桌面", "记事本", "画图", "写字板", "截图工具",
            "文件资源管理器", "系统配置", "磁盘清理", "碎片整理", "资源监视器",
            "系统信息", "语音识别", "讲述人", "放大镜", "屏幕键盘", "步骤记录器",
            "字符映射表", "快速助手", "实时字幕", "组件服务", "恢复驱动器",
            "内存诊断", "windows 安全性", "windows 工具", "windows 媒体播放器",
            "module docs", "manuals", "support center", "最新版本", "what's new",
            "spreadsheet compare", "telemetry", "火绒日志", "配置工具",
            "git bash", "git cmd", "git gui", "git faqs", "git release",
            "msys2", "mingw", "ucrt64", "clang64", "clangarm64", "cygwin",
            "msi afterburner", "rivatuner", "rtss", "skype for business",
            "winrar", "7-zip", "python 3.", "idle (", "anaconda", "miniconda",
            "visual studio installer", "blend for visual studio", "x64 native tools", "x86 native tools",
            "nvidia control panel", "windows backup", "crash reporter", "bug report", "steamvr"
        };

        private static readonly string[] ExcludedDirectorySegments = new string[]
        {
            "\\windows system\\",
            "\\windows accessories\\",
            "\\windows administrative tools\\",
            "\\windows powershell\\",
            "\\administrative tools\\",
            "\\accessibility\\",
            "\\system tools\\",
            "\\maintenance\\",
            "\\startup\\",
            "\\git\\",
            "\\msys2\\",
            "\\msys64\\",
            "\\mingw\\",
            "\\python",
            "\\anaconda",
            "\\rivatuner",
            "\\msi afterburner\\",
            "\\winrar\\",
            "\\7-zip\\",
            "\\windows kits\\",
            "\\microsoft sdk\\",
            "\\visual studio installer\\",
            "\\windows 系统\\",
            "\\windows 附件\\",
            "\\windows 管理工具\\",
            "\\windows 轻松使用\\",
            "\\系统工具\\",
            "\\维护\\",
            "\\启动\\"
        };

        private static readonly string[] ExcludedGameLibrarySegments = new string[]
        {
            "\\steamapps\\common\\",
            "\\ubisoft game launcher\\games\\",
            "\\ea games\\",
            "\\origin games\\",
            "\\xboxgames\\",
            "\\gog galaxy\\games\\"
        };

        private static readonly object _cacheLock = new object();
        private static List<LaunchpadAppItem> _cachedApps;
        private static DateTime _lastScanUtc = DateTime.MinValue;
        private static bool _prewarmStarted;

        public static void PrewarmAsync()
        {
            lock (_cacheLock)
            {
                if (_prewarmStarted) return;
                _prewarmStarted = true;
            }
            Task.Factory.StartNew(delegate
            {
                try
                {
                    GetInstalledApps(false);
                }
                catch
                {
                }
            });
        }

        public static List<LaunchpadAppItem> GetInstalledApps(bool forceRefresh)
        {
            lock (_cacheLock)
            {
                if (!forceRefresh && _cachedApps != null && (DateTime.UtcNow - _lastScanUtc).TotalMinutes < 10.0)
                {
                    return new List<LaunchpadAppItem>(_cachedApps);
                }
            }

            List<LaunchpadAppItem> items = ScanInstalledAppsOnStaThread();

            lock (_cacheLock)
            {
                _cachedApps = items;
                _lastScanUtc = DateTime.UtcNow;
                return new List<LaunchpadAppItem>(_cachedApps);
            }
        }

        public static bool LaunchApp(LaunchpadAppItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.LaunchPath)) return false;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = item.LaunchPath;
                psi.UseShellExecute = true;
                string dir = Path.GetDirectoryName(item.LaunchPath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    psi.WorkingDirectory = dir;
                }
                Process.Start(psi);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static List<LaunchpadAppItem> ScanInstalledAppsOnStaThread()
        {
            // COM (WScript.Shell / IShellLinkW / SHGetImageList) MUST run on an STA thread!
            if (System.Threading.Thread.CurrentThread.GetApartmentState() == System.Threading.ApartmentState.STA)
            {
                return ScanInstalledApps();
            }

            List<LaunchpadAppItem> result = new List<LaunchpadAppItem>();
            System.Threading.Thread sta = new System.Threading.Thread(new System.Threading.ThreadStart(delegate
            {
                try
                {
                    result = ScanInstalledApps();
                }
                catch
                {
                }
            }));
            sta.SetApartmentState(System.Threading.ApartmentState.STA);
            sta.IsBackground = true;
            sta.Start();
            sta.Join();
            return result;
        }

        private static List<LaunchpadAppItem> ScanInstalledApps()
        {
            Dictionary<string, LaunchpadAppItem> dedupByName = new Dictionary<string, LaunchpadAppItem>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> seenTargetPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            object wshShell = null;
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType != null) wshShell = Activator.CreateInstance(shellType);
            }
            catch
            {
            }

            // 0. Always include the 3 essential Windows quick apps (Settings, File Explorer, Task Manager)
            AddBuiltInQuickApps(dedupByName, seenTargetPaths);

            // 1. Desktop shortcuts first (user's primary daily apps!)
            string userDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string publicDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
            CollectFromDirectory(userDesktop, false, true, dedupByName, seenTargetPaths, wshShell);
            CollectFromDirectory(publicDesktop, false, true, dedupByName, seenTargetPaths, wshShell);

            // 2. Start Menu Programs shortcuts
            string userPrograms = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            string commonPrograms = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
            CollectFromDirectory(userPrograms, true, false, dedupByName, seenTargetPaths, wshShell);
            CollectFromDirectory(commonPrograms, true, false, dedupByName, seenTargetPaths, wshShell);

            if (wshShell != null)
            {
                try { Marshal.FinalReleaseComObject(wshShell); } catch { }
            }

            List<LaunchpadAppItem> result = dedupByName.Values
                .OrderByDescending(a => a.IsDesktopApp)
                .ThenBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            foreach (LaunchpadAppItem item in result)
            {
                if (item.Icon == null)
                {
                    item.Icon = ExtractCrispShellIcon(item.LaunchPath);
                }
            }

            return result;
        }

        private static void AddBuiltInQuickApps(
            Dictionary<string, LaunchpadAppItem> dedup,
            HashSet<string> seenTargetPaths)
        {
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string sysDir = Environment.GetFolderPath(Environment.SpecialFolder.System);

            // 1. 系统设置 (ms-settings:)
            string settingsIconSrc = Path.Combine(winDir, @"ImmersiveControlPanel\SystemSettings.exe");
            if (!File.Exists(settingsIconSrc)) settingsIconSrc = Path.Combine(sysDir, "control.exe");
            dedup["系统设置"] = new LaunchpadAppItem
            {
                DisplayName = "系统设置",
                LaunchPath = "ms-settings:",
                SearchKey = "系统设置 settings 设",
                IsDesktopApp = true,
                Icon = File.Exists(settingsIconSrc) ? ExtractCrispShellIcon(settingsIconSrc) : null
            };

            // 2. 文件资源管理器 (explorer.exe)
            string explorerExe = Path.Combine(winDir, "explorer.exe");
            if (File.Exists(explorerExe))
            {
                seenTargetPaths.Add(Path.GetFullPath(explorerExe));
                dedup["文件资源管理器"] = new LaunchpadAppItem
                {
                    DisplayName = "文件资源管理器",
                    LaunchPath = explorerExe,
                    SearchKey = "文件资源管理器 explorer 此电脑 文件夹",
                    IsDesktopApp = true,
                    Icon = ExtractCrispShellIcon(explorerExe)
                };
            }

            // 3. 任务管理器 (Taskmgr.exe)
            string taskmgrExe = Path.Combine(sysDir, "Taskmgr.exe");
            if (File.Exists(taskmgrExe))
            {
                seenTargetPaths.Add(Path.GetFullPath(taskmgrExe));
                dedup["任务管理器"] = new LaunchpadAppItem
                {
                    DisplayName = "任务管理器",
                    LaunchPath = taskmgrExe,
                    SearchKey = "任务管理器 taskmgr task manager 进程",
                    IsDesktopApp = true,
                    Icon = ExtractCrispShellIcon(taskmgrExe)
                };
            }
        }

        private static void CollectFromDirectory(
            string rootDir,
            bool recursive,
            bool isDesktop,
            Dictionary<string, LaunchpadAppItem> dedup,
            HashSet<string> seenTargetPaths,
            object wshShell)
        {
            if (string.IsNullOrEmpty(rootDir) || !Directory.Exists(rootDir)) return;

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(
                    rootDir,
                    "*.*",
                    recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);
            }
            catch
            {
                return;
            }

            foreach (string file in files)
            {
                try
                {
                    // Skip Windows built-in system Start Menu folders
                    if (!isDesktop && IsInExcludedSystemFolder(file))
                    {
                        continue;
                    }

                    // Only include .lnk shortcuts to real GUI executables (drop .url web/Steam white-page shortcuts, folders, PDFs, scripts, and broken links)
                    string ext = Path.GetExtension(file);
                    if (!string.Equals(ext, ".lnk", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string name = Path.GetFileNameWithoutExtension(file);
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    string lower = name.ToLowerInvariant();
                    bool skip = false;
                    for (int i = 0; i < ExcludedKeywords.Length; i++)
                    {
                        if (lower.IndexOf(ExcludedKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            skip = true;
                            break;
                        }
                    }
                    if (skip) continue;

                    // Resolve .lnk target path on STA via WScript.Shell: require an existing .exe!
                    string targetPath = ResolveShortcutTargetPath(file, wshShell);
                    if (string.IsNullOrEmpty(targetPath)) continue;
                    if (Directory.Exists(targetPath)) continue;
                    if (!File.Exists(targetPath)) continue;
                    if (!string.Equals(Path.GetExtension(targetPath), ".exe", StringComparison.OrdinalIgnoreCase)) continue;

                    string targetExe = Path.GetFileName(targetPath);
                    if (ExcludedTargetExes.Contains(targetExe)) continue;

                    string targetLower = targetPath.ToLowerInvariant();
                    // Exclude Steam & PC game library titles everywhere (both Start Menu and Desktop), while keeping Steam client itself
                    bool isGameTitle = false;
                    for (int g = 0; g < ExcludedGameLibrarySegments.Length; g++)
                    {
                        if (targetLower.IndexOf(ExcludedGameLibrarySegments[g], StringComparison.Ordinal) >= 0)
                        {
                            isGameTitle = true;
                            break;
                        }
                    }
                    if (isGameTitle)
                    {
                        continue;
                    }
                    // Exclude Windows system executables everywhere (3 curated system apps are added explicitly via AddBuiltInQuickApps)
                    if (targetLower.IndexOf("\\windows\\system32\\", StringComparison.Ordinal) >= 0 ||
                        targetLower.IndexOf("\\windows\\syswow64\\", StringComparison.Ordinal) >= 0)
                    {
                        continue;
                    }

                    // Deduplicate by BOTH resolved target .exe path AND normalized display name
                    string canonicalTarget = Path.GetFullPath(targetPath);
                    if (seenTargetPaths.Contains(canonicalTarget))
                    {
                        continue;
                    }
                    seenTargetPaths.Add(canonicalTarget);

                    string normalizedKey = NormalizeNameKey(name);
                    if (dedup.ContainsKey(normalizedKey))
                    {
                        if (isDesktop && !dedup[normalizedKey].IsDesktopApp)
                        {
                            dedup[normalizedKey].IsDesktopApp = true;
                            dedup[normalizedKey].LaunchPath = file;
                        }
                        continue;
                    }

                    dedup[normalizedKey] = new LaunchpadAppItem
                    {
                        DisplayName = name.Trim(),
                        LaunchPath = file,
                        SearchKey = lower,
                        IsDesktopApp = isDesktop
                    };
                }
                catch
                {
                }
            }
        }

        private static string ResolveShortcutTargetPath(string lnkPath, object wshShell)
        {
            if (wshShell != null)
            {
                object shortcut = null;
                try
                {
                    shortcut = wshShell.GetType().InvokeMember(
                        "CreateShortcut",
                        System.Reflection.BindingFlags.InvokeMethod,
                        null,
                        wshShell,
                        new object[] { lnkPath });
                    if (shortcut != null)
                    {
                        object tp = shortcut.GetType().InvokeMember(
                            "TargetPath",
                            System.Reflection.BindingFlags.GetProperty,
                            null,
                            shortcut,
                            null);
                        string s = tp as string;
                        if (!string.IsNullOrEmpty(s))
                        {
                            return Environment.ExpandEnvironmentVariables(s);
                        }
                    }
                }
                catch
                {
                }
                finally
                {
                    if (shortcut != null)
                    {
                        try { Marshal.FinalReleaseComObject(shortcut); } catch { }
                    }
                }
            }
            return null;
        }

        private static bool IsInExcludedSystemFolder(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return false;
            string lower = filePath.ToLowerInvariant();
            for (int i = 0; i < ExcludedDirectorySegments.Length; i++)
            {
                if (lower.IndexOf(ExcludedDirectorySegments[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool PointsToWindowsSystemBinary(string lnkPath)
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(lnkPath);
                string ascii = System.Text.Encoding.ASCII.GetString(bytes).ToLowerInvariant();
                if (ascii.IndexOf("\\windows\\system32\\", StringComparison.Ordinal) >= 0 ||
                    ascii.IndexOf("\\windows\\syswow64\\", StringComparison.Ordinal) >= 0 ||
                    ascii.IndexOf("%windir%\\system32", StringComparison.Ordinal) >= 0 ||
                    ascii.IndexOf("%systemroot%\\system32", StringComparison.Ordinal) >= 0)
                {
                    return true;
                }
                string unicode = System.Text.Encoding.Unicode.GetString(bytes).ToLowerInvariant();
                if (unicode.IndexOf("\\windows\\system32\\", StringComparison.Ordinal) >= 0 ||
                    unicode.IndexOf("\\windows\\syswow64\\", StringComparison.Ordinal) >= 0 ||
                    unicode.IndexOf("%windir%\\system32", StringComparison.Ordinal) >= 0 ||
                    unicode.IndexOf("%systemroot%\\system32", StringComparison.Ordinal) >= 0)
                {
                    return true;
                }
            }
            catch
            {
            }
            return false;
        }

        private static string NormalizeNameKey(string name)
        {
            string s = name.Trim().ToLowerInvariant();
            s = s.Replace(" - shortcut", "").Replace(" - 快捷方式", "").Trim();
            return s;
        }

        private static BitmapSource ExtractCrispShellIcon(string path)
        {
            try
            {
                SHFILEINFO shfi;
                IntPtr res = SHGetFileInfo(path, 0, out shfi, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), SHGFI_SYSICONINDEX);
                if (res != IntPtr.Zero)
                {
                    // Prefer 48x48 ExtraLarge (or Jumbo if available) for crisp macOS Launchpad icons
                    IntPtr hIcon = GetShellImageListIcon(shfi.iIcon, SHIL_JUMBO);
                    if (hIcon == IntPtr.Zero)
                    {
                        hIcon = GetShellImageListIcon(shfi.iIcon, SHIL_EXTRALARGE);
                    }
                    if (hIcon != IntPtr.Zero)
                    {
                        try
                        {
                            BitmapSource src = ConvertAndAutoCropIcon(hIcon);
                            if (src != null) return src;
                        }
                        finally
                        {
                            DestroyIcon(hIcon);
                        }
                    }
                }
            }
            catch
            {
            }

            try
            {
                SHFILEINFO shfi;
                IntPtr res = SHGetFileInfo(path, 0, out shfi, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), SHGFI_ICON | SHGFI_LARGEICON);
                if (res != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
                {
                    try
                    {
                        BitmapSource src = Imaging.CreateBitmapSourceFromHIcon(
                            shfi.hIcon,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromEmptyOptions());
                        src.Freeze();
                        return src;
                    }
                    finally
                    {
                        DestroyIcon(shfi.hIcon);
                    }
                }
            }
            catch
            {
            }

            try
            {
                using (Icon ic = Icon.ExtractAssociatedIcon(path))
                {
                    if (ic != null)
                    {
                        BitmapSource src = Imaging.CreateBitmapSourceFromHIcon(
                            ic.Handle,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromEmptyOptions());
                        src.Freeze();
                        return src;
                    }
                }
            }
            catch
            {
            }

            return null;
        }

        private static BitmapSource ConvertAndAutoCropIcon(IntPtr hIcon)
        {
            BitmapSource full = Imaging.CreateBitmapSourceFromHIcon(
                hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());

            int w = full.PixelWidth;
            int h = full.PixelHeight;
            if (w <= 0 || h <= 0) return null;

            // Detect Windows SHIL_JUMBO quirk where legacy 32x32/48x48 icons sit in the top-left corner of a 256x256 canvas
            if (w >= 128 && h >= 128)
            {
                FormatConvertedBitmap bgra = new FormatConvertedBitmap(full, System.Windows.Media.PixelFormats.Bgra32, null, 0);
                int stride = w * 4;
                byte[] pixels = new byte[stride * h];
                bgra.CopyPixels(pixels, stride, 0);

                int maxX = 0;
                int maxY = 0;
                for (int y = 0; y < h; y += 2)
                {
                    int rowOffset = y * stride;
                    for (int x = 0; x < w; x += 2)
                    {
                        byte alpha = pixels[rowOffset + x * 4 + 3];
                        if (alpha > 16)
                        {
                            if (x > maxX) maxX = x;
                            if (y > maxY) maxY = y;
                        }
                    }
                }

                // If all non-transparent pixels fit inside the top-left quadrant (<= 96px), crop tightly to that content!
                if (maxX > 8 && maxY > 8 && maxX < w / 2 && maxY < h / 2)
                {
                    int side = Math.Min(Math.Min(w, h), Math.Max(maxX, maxY) + 4);
                    CroppedBitmap cropped = new CroppedBitmap(bgra, new Int32Rect(0, 0, side, side));
                    cropped.Freeze();
                    return cropped;
                }
            }

            full.Freeze();
            return full;
        }

        private static IntPtr GetShellImageListIcon(int iconIndex, int shilSize)
        {
            try
            {
                Guid iidImageList = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
                IImageList imgList;
                int hr = SHGetImageList(shilSize, ref iidImageList, out imgList);
                if (hr == 0 && imgList != null)
                {
                    IntPtr hIcon = IntPtr.Zero;
                    if (imgList.GetIcon(iconIndex, ILD_TRANSPARENT, ref hIcon) == 0 && hIcon != IntPtr.Zero)
                    {
                        return hIcon;
                    }
                }
            }
            catch
            {
            }
            return IntPtr.Zero;
        }
    }
}
