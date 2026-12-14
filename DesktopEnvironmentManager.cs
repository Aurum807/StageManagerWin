using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace StageManagerWin
{
    public class DesktopEnvironmentManager : IDisposable
    {
        private const byte VK_LWIN = 0x5B;
        private const byte VK_LCONTROL = 0xA2;
        private const byte VK_D = 0x44;
        private const byte VK_F4 = 0x73;
        private const byte VK_LEFT = 0x25;
        private const byte VK_RIGHT = 0x27;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        private const uint KEYEVENTF_KEYUP = 0x0002;

        private const uint WM_COMMAND = 0x0111;
        private const uint LVM_GETITEMCOUNT = 0x1004;
        private static readonly IntPtr CMD_TOGGLE_DESKTOP_ICONS = new IntPtr(0x7402);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string lpszWindow);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        private bool _taskbarHiddenByUs;
        private bool _savedTaskbarState;
        private int _originalTaskbarState;
        private bool _iconsHiddenByUs;
        private bool _switchedToDesktop2;
        private bool _currentlyOnDesktop1;
        private bool _savedOriginalWorkArea;
        private NativeMethods.RECT _originalWorkArea;
        private Timer _taskbarGuardTimer;
        private bool _disposed;

        public void ApplyImmersiveState(AppSettings settings)
        {
            if (!settings.Enabled)
            {
                RestoreAll();
                return;
            }

            if (!_savedOriginalWorkArea)
            {
                if (NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETWORKAREA, 0, ref _originalWorkArea, 0))
                {
                    _savedOriginalWorkArea = true;
                }
            }

            // Always ensure only Desktop 1 and Desktop 2 exist (clean up any extra desktops)
            if (settings.UseVirtualDesktop)
            {
                EnsureDesktop1And2Only();
                if (!_switchedToDesktop2)
                {
                    // Switch to Desktop 2 (index 1) without creating a 3rd desktop
                    int curIdx = GetCurrentVirtualDesktopIndex();
                    if (curIdx == 0)
                    {
                        SendWinCtrlKey(VK_RIGHT, true);
                        Thread.Sleep(110);
                    }
                    _switchedToDesktop2 = true;
                    _currentlyOnDesktop1 = false;
                }
            }
            else if (_switchedToDesktop2)
            {
                ReturnToDesktop1();
            }

            if (settings.HideTaskbar)
            {
                SetTaskbarVisible(false);
            }
            else if (_taskbarHiddenByUs)
            {
                SetTaskbarVisible(true);
            }

            if (settings.HideDesktopIcons)
            {
                SetDesktopIconsVisible(false);
            }
            else if (_iconsHiddenByUs)
            {
                SetDesktopIconsVisible(true);
            }
        }

        public void RestoreAll()
        {
            StopTaskbarGuard();

            // Always force-restore taskbar (normal non-autohide visible state) and desktop icons on exit/pause
            SetTaskbarVisible(true);
            SetDesktopIconsVisible(true);

            if (_switchedToDesktop2)
            {
                ReturnToDesktop1();
            }
        }

        public void ToggleVirtualDesktopView()
        {
            if (GetVirtualDesktopCount() < 2)
            {
                EnsureDesktop1And2Only();
            }

            int curIdx = GetCurrentVirtualDesktopIndex();
            if (curIdx == 0 || _currentlyOnDesktop1)
            {
                SendWinCtrlKey(VK_RIGHT, true);
                _currentlyOnDesktop1 = false;
            }
            else
            {
                SendWinCtrlKey(VK_LEFT, true);
                _currentlyOnDesktop1 = true;
            }
        }

        private void EnsureDesktop1And2Only()
        {
            try
            {
                int count = GetVirtualDesktopCount();
                if (count > 2)
                {
                    // Move to rightmost desktop and close extras until only Desktop 1 & 2 remain
                    for (int i = 0; i < count; i++)
                    {
                        SendWinCtrlKey(VK_RIGHT, true);
                        Thread.Sleep(110);
                    }

                    int guard = 0;
                    while (GetVirtualDesktopCount() > 2 && guard < 12)
                    {
                        SendWinCtrlKey(VK_F4, false);
                        Thread.Sleep(220);
                        guard++;
                    }
                }
                else if (count < 2)
                {
                    SendWinCtrlKey(VK_D, false);
                    Thread.Sleep(300);
                }
            }
            catch
            {
            }
        }

        private void ReturnToDesktop1()
        {
            try
            {
                int curIdx = GetCurrentVirtualDesktopIndex();
                if (curIdx > 0)
                {
                    for (int i = 0; i < curIdx; i++)
                    {
                        SendWinCtrlKey(VK_LEFT, true);
                        Thread.Sleep(140);
                    }
                }
            }
            catch
            {
            }
            finally
            {
                _switchedToDesktop2 = false;
                _currentlyOnDesktop1 = true;
            }
        }

        private static int GetVirtualDesktopCount()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops"))
                {
                    if (key != null)
                    {
                        byte[] ids = key.GetValue("VirtualDesktopIDs") as byte[];
                        if (ids != null && ids.Length >= 16)
                        {
                            return ids.Length / 16;
                        }
                    }
                }
            }
            catch
            {
            }
            return 1;
        }

        private static int GetCurrentVirtualDesktopIndex()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops"))
                {
                    if (key != null)
                    {
                        byte[] ids = key.GetValue("VirtualDesktopIDs") as byte[];
                        byte[] cur = key.GetValue("CurrentVirtualDesktop") as byte[];
                        if (ids != null && cur != null && cur.Length == 16)
                        {
                            int count = ids.Length / 16;
                            for (int i = 0; i < count; i++)
                            {
                                bool match = true;
                                for (int b = 0; b < 16; b++)
                                {
                                    if (ids[i * 16 + b] != cur[b]) { match = false; break; }
                                }
                                if (match) return i;
                            }
                        }
                    }
                }
            }
            catch
            {
            }
            return 0;
        }

        private void SetTaskbarVisible(bool visible)
        {
            try
            {
                IntPtr primary = FindWindow("Shell_TrayWnd", null);
                if (primary != IntPtr.Zero)
                {
                    NativeMethods.APPBARDATA abd = new NativeMethods.APPBARDATA();
                    abd.cbSize = Marshal.SizeOf(typeof(NativeMethods.APPBARDATA));
                    abd.hWnd = primary;

                    if (!visible)
                    {
                        if (!_savedTaskbarState)
                        {
                            _originalTaskbarState = (int)NativeMethods.SHAppBarMessage(NativeMethods.ABM_GETSTATE, ref abd);
                            _savedTaskbarState = true;
                        }

                        // Switch taskbar to Auto-Hide so Explorer natively releases the 48px bottom work area
                        // with ZERO Explorer fighting or window twitching, then hide Shell_TrayWnd cleanly!
                        abd.lParam = NativeMethods.ABS_AUTOHIDE;
                        NativeMethods.SHAppBarMessage(NativeMethods.ABM_SETSTATE, ref abd);
                        Thread.Sleep(60);
                        NativeMethods.ShowWindowAsync(primary, NativeMethods.SW_HIDE);
                        StartTaskbarGuard();
                    }
                    else
                    {
                        StopTaskbarGuard();
                        // Always restore taskbar to normal visible (non-autohide) state so it never gets stuck hidden
                        abd.lParam = 0;
                        NativeMethods.SHAppBarMessage(NativeMethods.ABM_SETSTATE, ref abd);
                        NativeMethods.ShowWindow(primary, NativeMethods.SW_SHOW);
                        _savedTaskbarState = false;
                    }
                }

                int cmd = visible ? NativeMethods.SW_SHOW : NativeMethods.SW_HIDE;
                IntPtr sec = IntPtr.Zero;
                while (true)
                {
                    sec = FindWindowEx(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null);
                    if (sec == IntPtr.Zero) break;
                    NativeMethods.ShowWindow(sec, cmd);
                }

                _taskbarHiddenByUs = !visible;
            }
            catch
            {
            }
        }

        private void SetDesktopIconsVisible(bool visible)
        {
            try
            {
                IntPtr defView = FindDesktopShellDefView();
                if (defView == IntPtr.Zero) return;

                _iconsHiddenByUs = !visible;

                // CRITICAL for Windows 11 24H2:
                // 1. NEVER modify GWL_EXSTYLE / WS_EX_LAYERED on SHELLDLL_DefView (stripping it breaks
                //    DWM transparency permanently and paints an opaque #141414 rectangle over the wallpaper).
                // 2. NEVER call ShowWindow(defView, SW_HIDE) (on Win11 24H2 hiding SHELLDLL_DefView also
                //    hides the wallpaper layer, turning the desktop #141414).
                // 3. Instead, keep SHELLDLL_DefView visible and send Explorer's native "Show desktop icons"
                //    command (WM_COMMAND 0x7402), which hides ONLY the icons while keeping the wallpaper 100% intact!
                if (!NativeMethods.IsWindowVisible(defView))
                {
                    NativeMethods.ShowWindow(defView, NativeMethods.SW_SHOW);
                }

                IntPtr listView = FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
                if (listView != IntPtr.Zero)
                {
                    int itemCount = SendMessage(listView, LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32();
                    bool iconsCurrentlyShown = NativeMethods.IsWindowVisible(listView) && itemCount > 0;
                    if (iconsCurrentlyShown != visible)
                    {
                        SendMessage(defView, WM_COMMAND, CMD_TOGGLE_DESKTOP_ICONS, IntPtr.Zero);
                    }
                }
            }
            catch
            {
            }
        }

        public static void ToggleDesktopIconsOnce()
        {
            try
            {
                IntPtr defView = FindDesktopShellDefView();
                if (defView != IntPtr.Zero)
                {
                    if (!NativeMethods.IsWindowVisible(defView))
                    {
                        NativeMethods.ShowWindow(defView, NativeMethods.SW_SHOW);
                    }
                    SendMessage(defView, WM_COMMAND, CMD_TOGGLE_DESKTOP_ICONS, IntPtr.Zero);
                }
            }
            catch
            {
            }
        }

        public static void ForceRestoreDesktopNow()
        {
            try
            {
                // Restore taskbar to normal non-autohide visible state
                IntPtr tb = FindWindow("Shell_TrayWnd", null);
                if (tb != IntPtr.Zero)
                {
                    NativeMethods.APPBARDATA abd = new NativeMethods.APPBARDATA();
                    abd.cbSize = Marshal.SizeOf(typeof(NativeMethods.APPBARDATA));
                    abd.hWnd = tb;
                    abd.lParam = 0;
                    NativeMethods.SHAppBarMessage(NativeMethods.ABM_SETSTATE, ref abd);
                    NativeMethods.ShowWindow(tb, NativeMethods.SW_SHOW);
                }
                IntPtr sec = IntPtr.Zero;
                while ((sec = FindWindowEx(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
                {
                    NativeMethods.ShowWindow(sec, NativeMethods.SW_SHOW);
                }

                // Restore desktop icons cleanly via native Explorer command
                IntPtr defView = FindDesktopShellDefView();
                if (defView != IntPtr.Zero)
                {
                    EnsureDesktopIconsFullyVisibleAndRepainted(defView);
                }
            }
            catch
            {
            }
        }

        private static void EnsureDesktopIconsFullyVisibleAndRepainted(IntPtr defView)
        {
            try
            {
                if (defView == IntPtr.Zero) return;

                // Keep SHELLDLL_DefView visible and NEVER touch WS_EX_LAYERED or RDW_ERASE
                if (!NativeMethods.IsWindowVisible(defView))
                {
                    NativeMethods.ShowWindow(defView, NativeMethods.SW_SHOW);
                }

                IntPtr listView = FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
                if (listView != IntPtr.Zero)
                {
                    int itemCount = SendMessage(listView, LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32();
                    if (!NativeMethods.IsWindowVisible(listView) || itemCount == 0)
                    {
                        SendMessage(defView, WM_COMMAND, CMD_TOGGLE_DESKTOP_ICONS, IntPtr.Zero);
                    }
                }
            }
            catch
            {
            }
        }

        private static IntPtr FindDesktopShellDefView()
        {
            IntPtr progman = FindWindow("Progman", null);
            if (progman != IntPtr.Zero)
            {
                IntPtr defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (defView != IntPtr.Zero) return defView;
            }

            IntPtr found = IntPtr.Zero;
            NativeMethods.EnumWindows(delegate(IntPtr hwnd, IntPtr lParam)
            {
                IntPtr def = FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (def != IntPtr.Zero)
                {
                    found = def;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            return found;
        }

        private static void SendWinCtrlKey(byte vk, bool isExtended)
        {
            uint f = isExtended ? KEYEVENTF_EXTENDEDKEY : 0u;
            keybd_event(VK_LWIN, 0, KEYEVENTF_EXTENDEDKEY, UIntPtr.Zero);
            keybd_event(VK_LCONTROL, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, f, UIntPtr.Zero);
            Thread.Sleep(40);
            keybd_event(vk, 0, f | KEYEVENTF_KEYUP, UIntPtr.Zero);
            keybd_event(VK_LCONTROL, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            keybd_event(VK_LWIN, 0, KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP, UIntPtr.Zero);
        }

        private void StartTaskbarGuard()
        {
            if (_taskbarGuardTimer == null)
            {
                _taskbarGuardTimer = new Timer(delegate
                {
                    if (_disposed || !_taskbarHiddenByUs) return;
                    try
                    {
                        IntPtr primary = FindWindow("Shell_TrayWnd", null);
                        if (primary != IntPtr.Zero && NativeMethods.IsWindowVisible(primary))
                        {
                            NativeMethods.ShowWindowAsync(primary, NativeMethods.SW_HIDE);
                        }
                        IntPtr sec = IntPtr.Zero;
                        while (true)
                        {
                            sec = FindWindowEx(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null);
                            if (sec == IntPtr.Zero) break;
                            if (NativeMethods.IsWindowVisible(sec))
                            {
                                NativeMethods.ShowWindowAsync(sec, NativeMethods.SW_HIDE);
                            }
                        }
                    }
                    catch
                    {
                    }
                }, null, 100, 120);
            }
        }

        private void StopTaskbarGuard()
        {
            if (_taskbarGuardTimer != null)
            {
                _taskbarGuardTimer.Dispose();
                _taskbarGuardTimer = null;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            StopTaskbarGuard();
            RestoreAll();
        }
    }
}
