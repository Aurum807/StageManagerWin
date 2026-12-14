using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace StageManagerWin
{
    public class StageController : IDisposable
    {
        private static readonly HashSet<string> ExcludedClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Progman",
            "WorkerW",
            "Shell_TrayWnd",
            "Shell_SecondaryTrayWnd",
            "DV2ControlHost",
            "MsgrIMEWindowClass",
            "SysShadow",
            "Button",
            "TaskListThumbnailWnd",
            "ForegroundStaging",
            "MultitaskingViewFrame",
            "EdgeUiInputTopWndClass",
            "Xaml_WindowedPopupClass",
            "Windows.UI.Core.CoreWindow",
            "NotifyIconOverflowWindow",
            "TopLevelWindowForOverflowXamlIsland"
        };

        private readonly uint _ownPid;
        private readonly AppSettings _settings;
        private readonly Dispatcher _dispatcher;
        private readonly Dictionary<IntPtr, ManagedWindow> _windowCache;
        private readonly List<StageGroup> _recentGroups;
        private StageGroup _activeGroup;

        private IntPtr _fgHook;
        private IntPtr _destroyHook;
        private NativeMethods.WinEventDelegate _winEventDelegate;
        private DispatcherTimer _reconcileTimer;

        private bool _isSwitching;
        private DateTime _suppressEventsUntil;
        private DateTime _expectLaunchMaximizeUntil = DateTime.MinValue;
        private int _captureInFlight;
        private static int _slideAnimGen;
        private bool _disposed;

        public void ExpectLaunchedAppFullscreen(int windowSeconds)
        {
            _expectLaunchMaximizeUntil = DateTime.UtcNow.AddSeconds(Math.Max(2, windowSeconds));
        }

        private const int THUMB_CAPTURE_WIDTH = 520;
        private static readonly IntPtr HWND_BOTTOM = new IntPtr(1);

        private static int GetSafeParkX()
        {
            return System.Windows.Forms.SystemInformation.VirtualScreen.Right + 240;
        }

        private static bool IsOffScreenX(int x)
        {
            Rectangle vs = System.Windows.Forms.SystemInformation.VirtualScreen;
            return x >= vs.Right - 40 || x < vs.Left - 300;
        }

        public event Action<bool> StagesChanged;
        public event Action<StageGroup> CardThumbnailUpdated;

        public StageGroup ActiveGroup { get { return _activeGroup; } }

        public List<StageGroup> GetRecentGroupsSnapshot()
        {
            return new List<StageGroup>(_recentGroups);
        }

        public StageController(AppSettings settings, Dispatcher dispatcher)
        {
            _settings = settings;
            _dispatcher = dispatcher;
            _ownPid = (uint)Process.GetCurrentProcess().Id;
            _windowCache = new Dictionary<IntPtr, ManagedWindow>();
            _recentGroups = new List<StageGroup>();
            _suppressEventsUntil = DateTime.MinValue;
        }

        public void Start()
        {
            _winEventDelegate = new NativeMethods.WinEventDelegate(OnWinEvent);
            _fgHook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_SYSTEM_FOREGROUND,
                NativeMethods.EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero,
                _winEventDelegate,
                0,
                0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

            _destroyHook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_OBJECT_DESTROY,
                NativeMethods.EVENT_OBJECT_DESTROY,
                IntPtr.Zero,
                _winEventDelegate,
                0,
                0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

            _reconcileTimer = new DispatcherTimer();
            _reconcileTimer.Interval = TimeSpan.FromMilliseconds(1600);
            _reconcileTimer.Tick += delegate { ReconcileWindows(); };
            _reconcileTimer.Start();

            InitializeStages();
        }

        public void InitializeStages()
        {
            List<IntPtr> handles = EnumerateManageableWindows();
            IntPtr fg = NativeMethods.GetForegroundWindow();

            _recentGroups.Clear();
            _activeGroup = null;

            // Group windows by ProcessName so multi-process apps (Antigravity, Edge, Chrome) never duplicate in the strip
            Dictionary<string, StageGroup> byProcess = new Dictionary<string, StageGroup>(StringComparer.OrdinalIgnoreCase);
            List<ManagedWindow> pendingCompanions = new List<ManagedWindow>();
            StageGroup fgGroup = null;

            foreach (IntPtr h in handles)
            {
                ManagedWindow mw = GetOrCreateManagedWindow(h);
                if (mw == null) continue;

                if (mw.IsFloatingCompanion)
                {
                    pendingCompanions.Add(mw);
                    continue;
                }

                // If a window was left off-screen from a previous crash/restart, recognize it and assign safe restore coords
                NativeMethods.RECT initRect;
                if (!NativeMethods.IsIconic(h) && NativeMethods.GetWindowRect(h, out initRect) && IsOffScreenX(initRect.Left))
                {
                    mw.IsParkedOffScreen = true;
                    Rectangle st = GetCenterStageBoundsPx();
                    mw.SavedX = st.Left;
                    mw.SavedY = st.Top;
                    mw.SavedW = initRect.Width;
                    mw.SavedH = initRect.Height;
                }

                // Initial snapshot capture before minimizing inactive windows; offload PNG disk cache to background
                if (!NativeMethods.IsIconic(h))
                {
                    BitmapSource thumb = NativeMethods.CaptureWindowThumbnail(h, THUMB_CAPTURE_WIDTH);
                    if (thumb != null)
                    {
                        mw.Thumbnail = thumb;
                        mw.LastCaptured = DateTime.UtcNow;
                        string procCopy = mw.ProcessName;
                        BitmapSource thumbCopy = thumb;
                        Task.Factory.StartNew(delegate { SaveCachedThumbnail(procCopy, thumbCopy); });
                    }
                }
                if (mw.Thumbnail == null)
                {
                    mw.Thumbnail = LoadCachedThumbnail(mw.ProcessName);
                }

                string groupKey = string.IsNullOrEmpty(mw.ProcessName) ? mw.ProcessId.ToString() : mw.ProcessName;
                StageGroup grp;
                if (!byProcess.TryGetValue(groupKey, out grp))
                {
                    grp = new StageGroup();
                    byProcess[groupKey] = grp;
                    _recentGroups.Add(grp);
                }
                grp.Windows.Add(mw);

                if (h == fg)
                {
                    fgGroup = grp;
                }
            }

            // Bind Antigravity floating companion widgets (e.g. Whale Quota Widget) to Antigravity's StageGroup
            foreach (ManagedWindow comp in pendingCompanions)
            {
                StageGroup agyGroup = FindAntigravityGroup();
                if (agyGroup != null)
                {
                    agyGroup.Windows.Add(comp);
                    if (comp.Handle == fg)
                    {
                        fgGroup = agyGroup;
                    }
                }
            }

            if (fgGroup == null && _recentGroups.Count > 0)
            {
                fgGroup = _recentGroups.FirstOrDefault(g => g.Windows.Any(w => !w.IsFloatingCompanion && !NativeMethods.IsIconic(w.Handle)));
                if (fgGroup == null) fgGroup = _recentGroups[0];
            }

            if (fgGroup != null)
            {
                _recentGroups.Remove(fgGroup);
                _activeGroup = fgGroup;
                _activeGroup.LastActivated = DateTime.UtcNow;
            }

            if (_settings.Enabled)
            {
                EnforceStageVisibility();
            }

            RaiseStagesChanged(false);
        }

        public void SetEnabled(bool enabled)
        {
            _settings.Enabled = enabled;
            _settings.Save();

            if (enabled)
            {
                InitializeStages();
            }
            else
            {
                MinimizeAllManagedWindows();
                RaiseStagesChanged(false);
            }
        }

        private const uint SWP_FRAMECHANGED = 0x0020;
        private const uint WM_SIZE = 0x0005;
        private static readonly IntPtr SIZE_RESTORED = IntPtr.Zero;
        private static readonly IntPtr SIZE_MAXIMIZED = new IntPtr(2);
        private int _blankCheckGen;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out NativeMethods.RECT lpRect);

        public void ReapplyActiveLayout()
        {
            if (_settings.Enabled && _activeGroup != null)
            {
                _suppressEventsUntil = DateTime.UtcNow.AddMilliseconds(400);
                // Cancel any in-flight slide animation so windows snap cleanly to the new target proportion in one step
                Interlocked.Increment(ref _slideAnimGen);
                SnapActiveGroupToTargetStage(_activeGroup);
                ScheduleBlankScreenDetectAndRepair(_activeGroup, 220);
            }
        }

        /// <summary>
        /// Immediately sets active windows to the post-switch target stage proportion in a single step
        /// (eliminating two-step resize twitching when toggling Left <-> Top mode).
        /// </summary>
        private void SnapActiveGroupToTargetStage(StageGroup grp)
        {
            Rectangle stage = GetCenterStageBoundsPx();
            int nonCompTotal = grp.NonCompanionCount;
            int idx = 0;

            for (int i = 0; i < grp.Windows.Count; i++)
            {
                ManagedWindow mw = grp.Windows[i];
                if (mw == null || mw.IsFloatingCompanion) continue;
                if (!NativeMethods.IsWindow(mw.Handle) || NativeMethods.IsIconic(mw.Handle)) continue;

                if (NativeMethods.IsZoomed(mw.Handle))
                {
                    // Account for invisible Windows 10/11 DWM resize border (~7px on maximized windows)
                    NativeMethods.RECT curW, curExt;
                    int padL = 0, padT = 0, padR = 0, padB = 0;
                    if (NativeMethods.GetWindowRect(mw.Handle, out curW) &&
                        NativeMethods.DwmGetWindowAttribute(
                            mw.Handle,
                            NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS,
                            out curExt,
                            System.Runtime.InteropServices.Marshal.SizeOf(typeof(NativeMethods.RECT))) == 0)
                    {
                        padL = Math.Max(0, curExt.Left - curW.Left);
                        padT = Math.Max(0, curExt.Top - curW.Top);
                        padR = Math.Max(0, curW.Right - curExt.Right);
                        padB = Math.Max(0, curW.Bottom - curExt.Bottom);
                    }
                    int targetX = stage.Left - padL;
                    int targetY = stage.Top - padT;
                    int targetW = stage.Width + padL + padR;
                    int targetH = stage.Height + padT + padB;

                    NativeMethods.SetWindowPos(
                        mw.Handle, IntPtr.Zero,
                        targetX, targetY, targetW, targetH,
                        NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
                }
                else
                {
                    Rectangle target = ComputeTargetRectForWindow(mw, stage, idx++, nonCompTotal, false);
                    NativeMethods.SetWindowPos(
                        mw.Handle, IntPtr.Zero,
                        target.Left, target.Top, target.Width, target.Height,
                        NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
                }
            }
        }

        private static bool IsQtOrGpuSwapChainWindow(ManagedWindow mw)
        {
            if (mw == null) return false;
            if (!string.IsNullOrEmpty(mw.ProcessName) &&
                (mw.ProcessName.IndexOf("Weixin", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 mw.ProcessName.IndexOf("WeChat", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return true;
            }
            System.Text.StringBuilder sb = new System.Text.StringBuilder(128);
            if (NativeMethods.GetClassName(mw.Handle, sb, sb.Capacity) > 0)
            {
                string cls = sb.ToString();
                if (cls.IndexOf("Qt5", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Samples a 6x6 grid across the central 60% of the window's rendered content.
        /// Returns true if all sampled pixels are virtually uniform (solid gray / white / black blank swap-chain).
        /// </summary>
        private static bool IsWindowContentSolidBlank(IntPtr hWnd)
        {
            try
            {
                NativeMethods.RECT wr;
                if (!NativeMethods.GetWindowRect(hWnd, out wr)) return false;
                if (wr.Width < 260 || wr.Height < 200) return false;

                int capW = Math.Min(wr.Width, 640);
                int capH = Math.Max(64, (int)Math.Round(wr.Height * ((double)capW / wr.Width)));

                using (Bitmap full = new Bitmap(wr.Width, wr.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    bool ok;
                    using (Graphics g = Graphics.FromImage(full))
                    {
                        IntPtr hdc = g.GetHdc();
                        try
                        {
                            ok = NativeMethods.PrintWindow(hWnd, hdc, NativeMethods.PW_RENDERFULLCONTENT);
                        }
                        finally
                        {
                            g.ReleaseHdc(hdc);
                        }
                    }
                    if (!ok) return false;

                    int minR = 255, minG = 255, minB = 255;
                    int maxR = 0, maxG = 0, maxB = 0;

                    // Sample 6x6 points across central 60% (X: 20%..80%, Y: 22%..82%) to skip title bar & borders
                    for (int gy = 0; gy < 6; gy++)
                    {
                        int py = (int)(wr.Height * (0.22 + 0.12 * gy));
                        if (py < 0) py = 0;
                        if (py >= wr.Height) py = wr.Height - 1;
                        for (int gx = 0; gx < 6; gx++)
                        {
                            int px = (int)(wr.Width * (0.20 + 0.12 * gx));
                            if (px < 0) px = 0;
                            if (px >= wr.Width) px = wr.Width - 1;
                            Color c = full.GetPixel(px, py);
                            if (c.R < minR) minR = c.R;
                            if (c.G < minG) minG = c.G;
                            if (c.B < minB) minB = c.B;
                            if (c.R > maxR) maxR = c.R;
                            if (c.G > maxG) maxG = c.G;
                            if (c.B > maxB) maxB = c.B;
                        }
                    }

                    int spread = Math.Max(maxR - minR, Math.Max(maxG - minG, maxB - minB));
                    return spread <= 6;
                }
            }
            catch
            {
                return false;
            }
        }

        private static void ApplySoftRedrawPulse(IntPtr h)
        {
            NativeMethods.SetWindowPos(
                h, IntPtr.Zero, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER |
                NativeMethods.SWP_NOACTIVATE | SWP_FRAMECHANGED | NativeMethods.SWP_ASYNCWINDOWPOS);

            NativeMethods.RECT cr;
            if (GetClientRect(h, out cr) && cr.Width > 32 && cr.Height > 32)
            {
                IntPtr sizeType = NativeMethods.IsZoomed(h) ? SIZE_MAXIMIZED : SIZE_RESTORED;
                int w = cr.Width;
                int hPx = cr.Height;
                IntPtr lpMinus = new IntPtr(((hPx & 0xFFFF) << 16) | ((w - 1) & 0xFFFF));
                IntPtr lpExact = new IntPtr(((hPx & 0xFFFF) << 16) | (w & 0xFFFF));
                NativeMethods.PostMessage(h, WM_SIZE, sizeType, lpMinus);
                Thread.Sleep(25);
                NativeMethods.PostMessage(h, WM_SIZE, sizeType, lpExact);
            }

            NativeMethods.RedrawWindow(
                h, IntPtr.Zero, IntPtr.Zero,
                NativeMethods.RDW_INVALIDATE | NativeMethods.RDW_ERASE | NativeMethods.RDW_FRAME | NativeMethods.RDW_ALLCHILDREN);
        }

        private void ApplyHardSwapChainRebuild(IntPtr h)
        {
            // Temporarily suppress StageController events while rebuilding the target window's swap chain
            _suppressEventsUntil = DateTime.UtcNow.AddMilliseconds(450);
            if (NativeMethods.IsZoomed(h))
            {
                // Forces Qt5 ANGLE / Direct3D11 / Electron to recreate its maximized swap chain cleanly
                NativeMethods.ShowWindow(h, NativeMethods.SW_RESTORE);
                Thread.Sleep(45);
                if (NativeMethods.IsWindow(h))
                {
                    NativeMethods.ShowWindow(h, NativeMethods.SW_SHOWMAXIMIZED);
                    NativeMethods.ForceForegroundWindow(h);
                }
            }
            else
            {
                NativeMethods.RECT wr;
                if (NativeMethods.GetWindowRect(h, out wr) && wr.Width > 64 && wr.Height > 64)
                {
                    NativeMethods.SetWindowPos(
                        h, IntPtr.Zero, 0, 0, wr.Width + 2, wr.Height + 2,
                        NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
                    Thread.Sleep(40);
                    NativeMethods.SetWindowPos(
                        h, IntPtr.Zero, 0, 0, wr.Width, wr.Height,
                        NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
                    NativeMethods.RedrawWindow(
                        h, IntPtr.Zero, IntPtr.Zero,
                        NativeMethods.RDW_INVALIDATE | NativeMethods.RDW_ERASE | NativeMethods.RDW_FRAME | NativeMethods.RDW_ALLCHILDREN);
                }
            }
        }

        private void ScheduleBlankScreenDetectAndRepair(StageGroup grp, int delayMs)
        {
            if (grp == null) return;
            List<IntPtr> handles = new List<IntPtr>();
            for (int i = 0; i < grp.Windows.Count; i++)
            {
                ManagedWindow mw = grp.Windows[i];
                if (mw != null && !mw.IsFloatingCompanion && NativeMethods.IsWindow(mw.Handle) && !NativeMethods.IsIconic(mw.Handle))
                {
                    handles.Add(mw.Handle);
                }
            }
            if (handles.Count == 0) return;

            int myGen = Interlocked.Increment(ref _blankCheckGen);
            Task.Factory.StartNew(delegate
            {
                try
                {
                    if (delayMs > 0) Thread.Sleep(delayMs);
                    if (_disposed || myGen != Volatile.Read(ref _blankCheckGen)) return;

                    for (int i = 0; i < handles.Count; i++)
                    {
                        if (_disposed || myGen != Volatile.Read(ref _blankCheckGen)) return;
                        IntPtr h = handles[i];
                        if (!NativeMethods.IsWindow(h) || NativeMethods.IsIconic(h)) continue;

                        // Step 1: Detect if the window client area is actually stuck on a solid blank/gray frame
                        if (!IsWindowContentSolidBlank(h))
                        {
                            continue;
                        }

                        // Step 2 (Tier-1 repair): Gentle zero-flicker WM_SIZE + RedrawWindow pulse
                        ApplySoftRedrawPulse(h);
                        Thread.Sleep(130);
                        if (_disposed || myGen != Volatile.Read(ref _blankCheckGen)) return;
                        if (!NativeMethods.IsWindow(h) || NativeMethods.IsIconic(h)) continue;

                        // Step 3 (Tier-2 repair): If STILL solid blank (e.g. WeChat 4.0 Qt5 ANGLE maximized),
                        // force a real geometry swap-chain rebuild (Restore -> ShowMaximized or +2px -> exact)
                        if (IsWindowContentSolidBlank(h))
                        {
                            ApplyHardSwapChainRebuild(h);
                        }
                    }
                }
                catch
                {
                }
            });
        }

        public void MinimizeAllManagedWindows()
        {
            _suppressEventsUntil = DateTime.UtcNow.AddMilliseconds(600);
            Rectangle stage = GetCenterStageBoundsPx();
            foreach (ManagedWindow mw in _windowCache.Values.ToList())
            {
                if (!NativeMethods.IsWindow(mw.Handle)) continue;

                // Always return off-screen parked windows to a valid on-screen position BEFORE minimizing
                NativeMethods.RECT curR;
                bool offScreenNow = mw.IsParkedOffScreen ||
                    (!NativeMethods.IsIconic(mw.Handle) && NativeMethods.GetWindowRect(mw.Handle, out curR) && IsOffScreenX(curR.Left));

                if (offScreenNow)
                {
                    int rx = !IsOffScreenX(mw.SavedX) && mw.SavedW > 0 ? mw.SavedX : stage.Left;
                    int ry = (mw.SavedY >= -100 && mw.SavedY < 4000 && mw.SavedH > 0) ? mw.SavedY : stage.Top;
                    NativeMethods.SetWindowPos(
                        mw.Handle, IntPtr.Zero, rx, ry, 0, 0,
                        NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
                    mw.IsParkedOffScreen = false;
                }

                if (!NativeMethods.IsIconic(mw.Handle))
                {
                    NativeMethods.ShowWindowAsync(mw.Handle, NativeMethods.SW_MINIMIZE);
                    mw.WasMinimizedByUs = true;
                }
            }
        }

        public void RestoreAllManagedWindows()
        {
            _suppressEventsUntil = DateTime.UtcNow.AddMilliseconds(600);
            Rectangle stage = GetCenterStageBoundsPx();
            foreach (ManagedWindow mw in _windowCache.Values.ToList())
            {
                if (!NativeMethods.IsWindow(mw.Handle)) continue;

                if (mw.IsParkedOffScreen)
                {
                    int rx = (mw.SavedX > -2000 && mw.SavedX < 10000) ? mw.SavedX : stage.Left;
                    int ry = (mw.SavedY > -2000 && mw.SavedY < 10000) ? mw.SavedY : stage.Top;
                    NativeMethods.SetWindowPos(
                        mw.Handle, IntPtr.Zero, rx, ry, 0, 0,
                        NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
                    mw.IsParkedOffScreen = false;
                    if (mw.SavedWasMaximized)
                    {
                        NativeMethods.ShowWindowAsync(mw.Handle, NativeMethods.SW_SHOWMAXIMIZED);
                    }
                    mw.WasMinimizedByUs = false;
                }
                else if (mw.WasMinimizedByUs && NativeMethods.IsIconic(mw.Handle))
                {
                    NativeMethods.ShowWindowAsync(mw.Handle, NativeMethods.SW_RESTORE);
                    mw.WasMinimizedByUs = false;
                }
            }
        }

        public void ActivateGroup(StageGroup targetGroup)
        {
            if (targetGroup == null) return;
            PruneDeadWindows();

            if (targetGroup.Windows.Count == 0)
            {
                _recentGroups.Remove(targetGroup);
                RaiseStagesChanged(false);
                return;
            }

            if (_activeGroup == targetGroup)
            {
                BringGroupToFront(targetGroup, true);
                return;
            }

            _isSwitching = true;
            _suppressEventsUntil = DateTime.UtcNow.AddMilliseconds(500);
            try
            {
                StageGroup outgoing = _activeGroup;

                // 1. Update stage pointers immediately (ZERO blocking PrintWindow on click!)
                _recentGroups.Remove(targetGroup);
                if (outgoing != null && outgoing.NonCompanionCount > 0)
                {
                    _recentGroups.Remove(outgoing);
                    _recentGroups.Insert(0, outgoing);
                }

                _activeGroup = targetGroup;
                _activeGroup.LastActivated = DateTime.UtcNow;

                // 2. Immediately minimize outgoing group async for zero-lag switching!
                if (_settings.Enabled && outgoing != null)
                {
                    MinimizeGroupImmediate(outgoing);
                }

                // 3. Pop incoming group smoothly from the left (or top) using SWP_NOSIZE (zero re-layout lag)
                BringGroupToFront(targetGroup, true);
            }
            finally
            {
                _isSwitching = false;
            }

            RaiseStagesChanged(true);

            // 4. Refresh active group's thumbnail asynchronously in background after animation settles
            ScheduleAsyncThumbnailCapture(targetGroup, 350);
        }

        public void MergeGroupIntoActive(StageGroup sourceGroup)
        {
            if (sourceGroup == null || sourceGroup == _activeGroup) return;
            PruneDeadWindows();

            if (sourceGroup.Windows.Count == 0)
            {
                _recentGroups.Remove(sourceGroup);
                RaiseStagesChanged(false);
                return;
            }

            if (_activeGroup == null)
            {
                ActivateGroup(sourceGroup);
                return;
            }

            _isSwitching = true;
            _suppressEventsUntil = DateTime.UtcNow.AddMilliseconds(500);
            try
            {
                _recentGroups.Remove(sourceGroup);
                foreach (ManagedWindow mw in sourceGroup.Windows)
                {
                    if (!_activeGroup.Windows.Any(w => w.Handle == mw.Handle))
                    {
                        _activeGroup.Windows.Add(mw);
                    }
                }

                BringGroupToFront(sourceGroup, true);
            }
            finally
            {
                _isSwitching = false;
            }

            RaiseStagesChanged(true);
        }

        public void UngroupStage(StageGroup group)
        {
            if (group == null || group.NonCompanionCount <= 1) return;

            ManagedWindow keep = group.PrimaryWindow;
            List<ManagedWindow> extras = group.Windows.Where(w => w != keep && !w.IsFloatingCompanion).ToList();
            foreach (ManagedWindow mw in extras)
            {
                group.Windows.Remove(mw);
            }

            int insertIdx = _recentGroups.IndexOf(group);
            if (insertIdx < 0) insertIdx = 0;
            else insertIdx += 1;

            foreach (ManagedWindow mw in extras)
            {
                StageGroup single = new StageGroup();
                single.Windows.Add(mw);
                _recentGroups.Insert(Math.Min(insertIdx, _recentGroups.Count), single);
                insertIdx++;

                if (group == _activeGroup && _settings.Enabled)
                {
                    if (NativeMethods.IsWindow(mw.Handle) && !NativeMethods.IsIconic(mw.Handle))
                    {
                        NativeMethods.ShowWindowAsync(mw.Handle, NativeMethods.SW_MINIMIZE);
                        mw.WasMinimizedByUs = true;
                    }
                }
            }

            RaiseStagesChanged(true);
        }

        public void CloseGroup(StageGroup group)
        {
            if (group == null) return;
            Rectangle stage = GetCenterStageBoundsPx();
            bool wasActive = (_activeGroup == group);

            foreach (ManagedWindow mw in group.Windows.ToList())
            {
                if (!mw.IsFloatingCompanion && NativeMethods.IsWindow(mw.Handle))
                {
                    // If parked off-screen, move back on-screen before WM_CLOSE so any "Save?" prompt is visible!
                    if (mw.IsParkedOffScreen)
                    {
                        int rx = (!IsOffScreenX(mw.SavedX) && mw.SavedW > 0) ? mw.SavedX : stage.Left + 24;
                        int ry = (mw.SavedY >= 0 && mw.SavedY < 3000 && mw.SavedH > 0) ? mw.SavedY : stage.Top + 24;
                        NativeMethods.SetWindowPos(
                            mw.Handle, IntPtr.Zero, rx, ry, 0, 0,
                            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
                        mw.IsParkedOffScreen = false;
                    }
                    NativeMethods.PostMessage(mw.Handle, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                }
            }
            _recentGroups.Remove(group);
            if (wasActive)
            {
                _activeGroup = null;
                if (_settings.Enabled && _recentGroups.Count > 0)
                {
                    ActivateGroup(_recentGroups[0]);
                    return;
                }
            }
            RaiseStagesChanged(true);
        }

        public void ToggleShowDesktop()
        {
            if (!_settings.Enabled) return;
            PruneDeadWindows();

            if (_activeGroup != null && _activeGroup.Windows.Any(w => !w.IsFloatingCompanion && !NativeMethods.IsIconic(w.Handle)))
            {
                _isSwitching = true;
                _suppressEventsUntil = DateTime.UtcNow.AddMilliseconds(450);
                try
                {
                    MinimizeGroupImmediate(_activeGroup);
                    _recentGroups.Remove(_activeGroup);
                    _recentGroups.Insert(0, _activeGroup);
                    _activeGroup = null;
                }
                finally
                {
                    _isSwitching = false;
                }
                RaiseStagesChanged(true);
            }
            else if (_recentGroups.Count > 0)
            {
                ActivateGroup(_recentGroups[0]);
            }
        }

        private void EnforceStageVisibility()
        {
            _suppressEventsUntil = DateTime.UtcNow.AddMilliseconds(500);
            foreach (StageGroup grp in _recentGroups)
            {
                MinimizeGroupImmediate(grp);
            }
            if (_activeGroup != null)
            {
                PositionGroupInCenterStage(_activeGroup, false);
            }
        }

        private Rectangle GetCenterStageBoundsPx()
        {
            Rectangle work;
            if (_settings.FullScreenMode || _settings.HideTaskbar)
            {
                int liveW, liveH;
                WallpaperHelper.GetLivePrimaryScreenPx(out liveW, out liveH);
                work = new Rectangle(0, 0, liveW, liveH);
            }
            else
            {
                work = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
            }
            double dpi = GetPrimaryDpiScale();
            int edgePad = 0;

            if (!_settings.AutoAvoidStrip || _settings.AutoHideStrip)
            {
                return new Rectangle(work.Left, work.Top, Math.Max(480, work.Width), Math.Max(360, work.Height));
            }

            if (_settings.IsTopMode)
            {
                double effTopDip = StageStripWindow.GetAdaptiveTopStripHeightDip(_settings, work.Height / dpi);
                int topPx = (int)Math.Round(effTopDip * dpi);
                int stageTop = work.Top + topPx + edgePad;
                return new Rectangle(
                    work.Left,
                    stageTop,
                    Math.Max(480, work.Width),
                    Math.Max(320, work.Bottom - stageTop));
            }
            else
            {
                double effLeftDip = StageStripWindow.GetAdaptiveStripWidthDip(_settings, work.Width / dpi);
                int leftPx = (int)Math.Round(effLeftDip * dpi);
                int stageLeft = work.Left + leftPx + edgePad;
                return new Rectangle(
                    stageLeft,
                    work.Top,
                    Math.Max(480, work.Right - stageLeft),
                    Math.Max(360, work.Height));
            }
        }

        private Rectangle ComputeTargetRectForWindow(ManagedWindow mw, Rectangle stage, int indexInGroup, int totalInGroup, bool wasZoomed)
        {
            IntPtr hwnd = mw.Handle;
            NativeMethods.RECT cur;
            bool hasCur = NativeMethods.GetWindowRect(hwnd, out cur);

            // Preserve the window's natural size so toggling small/maximized windows NEVER distorts size!
            int targetW = (hasCur && cur.Width >= 200) ? Math.Min(cur.Width, stage.Width) : (int)Math.Round(stage.Width * 0.88);
            int targetH = (hasCur && cur.Height >= 150) ? Math.Min(cur.Height, stage.Height) : (int)Math.Round(stage.Height * 0.88);

            int targetX = hasCur ? cur.Left : (stage.Left + (stage.Width - targetW) / 2);
            int targetY = hasCur ? cur.Top : (stage.Top + (stage.Height - targetH) / 2);

            // Clamp so normal windows never hide under the left/top strip or go off-screen
            if (targetX < stage.Left) targetX = stage.Left + 12;
            if (targetY < stage.Top) targetY = stage.Top + 12;
            if (targetX + targetW > stage.Right) targetX = Math.Max(stage.Left, stage.Right - targetW);
            if (targetY + targetH > stage.Bottom) targetY = Math.Max(stage.Top, stage.Bottom - targetH);

            return new Rectangle(targetX, targetY, targetW, targetH);
        }

        private void BringGroupToFront(StageGroup grp, bool animatePopOut)
        {
            Rectangle stage = GetCenterStageBoundsPx();
            double dpi = GetPrimaryDpiScale();
            int popOffsetX = _settings.IsTopMode ? 0 : (int)Math.Round(175.0 * dpi);
            int popOffsetY = _settings.IsTopMode ? (int)Math.Round(110.0 * dpi) : 0;

            List<Tuple<IntPtr, Point, Point>> slideItems = new List<Tuple<IntPtr, Point, Point>>();
            List<ManagedWindow> companions = new List<ManagedWindow>();

            int nonCompTotal = grp.NonCompanionCount;
            int nonCompIdx = nonCompTotal - 1;

            for (int i = grp.Windows.Count - 1; i >= 0; i--)
            {
                ManagedWindow mw = grp.Windows[i];
                if (!NativeMethods.IsWindow(mw.Handle)) continue;
                mw.WasMinimizedByUs = false;

                if (mw.IsFloatingCompanion)
                {
                    companions.Add(mw);
                    continue;
                }

                bool wasParked = mw.IsParkedOffScreen;
                bool wasIconic = NativeMethods.IsIconic(mw.Handle);

                // Also detect windows that are physically off-screen even if flag was cleared
                NativeMethods.RECT curCheck;
                if (!wasParked && !wasIconic && NativeMethods.GetWindowRect(mw.Handle, out curCheck) && IsOffScreenX(curCheck.Left))
                {
                    wasParked = true;
                }

                if (wasParked)
                {
                    mw.IsParkedOffScreen = false;
                    if (mw.SavedWasMaximized)
                    {
                        NativeMethods.SetWindowPos(
                            mw.Handle, IntPtr.Zero,
                            stage.Left, stage.Top, 0, 0,
                            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
                        NativeMethods.ShowWindow(mw.Handle, NativeMethods.SW_SHOWMAXIMIZED);
                        NativeMethods.ForceForegroundWindow(mw.Handle);
                        nonCompIdx--;
                        continue;
                    }
                    else
                    {
                        // Restore saved on-screen coordinates cleanly before pop-out slide
                        int rx = (!IsOffScreenX(mw.SavedX) && mw.SavedW > 0) ? mw.SavedX : stage.Left + 12;
                        int ry = (mw.SavedY >= -50 && mw.SavedY < 3000 && mw.SavedH > 0) ? mw.SavedY : stage.Top + 12;
                        if (rx < stage.Left) rx = stage.Left + 12;
                        if (ry < stage.Top) ry = stage.Top + 12;
                        if (animatePopOut)
                        {
                            int startX = _settings.IsTopMode ? rx : Math.Max(0, rx - popOffsetX);
                            int startY = _settings.IsTopMode ? Math.Max(0, ry - popOffsetY) : ry;
                            NativeMethods.SetWindowPos(
                                mw.Handle, IntPtr.Zero,
                                startX, startY, 0, 0,
                                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
                            NativeMethods.ForceForegroundWindow(mw.Handle);
                            slideItems.Add(Tuple.Create(mw.Handle, new Point(startX, startY), new Point(rx, ry)));
                        }
                        else
                        {
                            NativeMethods.SetWindowPos(
                                mw.Handle, IntPtr.Zero,
                                rx, ry, 0, 0,
                                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
                            NativeMethods.ForceForegroundWindow(mw.Handle);
                        }
                        nonCompIdx--;
                        continue;
                    }
                }

                if (wasIconic)
                {
                    // Fast non-blocking path for minimized windows that will restore to Maximized:
                    // avoids synchronous ShowWindow UI-thread stall while Windows AppBar fits it natively!
                    NativeMethods.WINDOWPLACEMENT wp = new NativeMethods.WINDOWPLACEMENT();
                    wp.length = System.Runtime.InteropServices.Marshal.SizeOf(typeof(NativeMethods.WINDOWPLACEMENT));
                    if (NativeMethods.GetWindowPlacement(mw.Handle, ref wp) &&
                        (wp.flags & NativeMethods.WPF_RESTORETOMAXIMIZED) != 0)
                    {
                        if (IsQtOrGpuSwapChainWindow(mw))
                        {
                            NativeMethods.ShowWindow(mw.Handle, NativeMethods.SW_SHOWMAXIMIZED);
                            NativeMethods.ForceForegroundWindow(mw.Handle);
                        }
                        else
                        {
                            NativeMethods.ShowWindowAsync(mw.Handle, NativeMethods.SW_SHOWMAXIMIZED);
                            NativeMethods.ForceForegroundWindow(mw.Handle);
                        }
                        nonCompIdx--;
                        continue;
                    }

                    NativeMethods.ShowWindow(mw.Handle, NativeMethods.SW_RESTORE);
                }

                // If maximized, let Windows AppBar natively fit it to the exact non-strip work area (no resize fighting!)
                if (NativeMethods.IsZoomed(mw.Handle))
                {
                    NativeMethods.ForceForegroundWindow(mw.Handle);
                    nonCompIdx--;
                    continue;
                }

                Rectangle target = ComputeTargetRectForWindow(mw, stage, Math.Max(0, nonCompIdx), nonCompTotal, false);
                nonCompIdx--;

                if (animatePopOut)
                {
                    int startX = _settings.IsTopMode ? target.Left : Math.Max(0, target.Left - popOffsetX);
                    int startY = _settings.IsTopMode ? Math.Max(0, target.Top - popOffsetY) : target.Top;

                    NativeMethods.SetWindowPos(
                        mw.Handle, IntPtr.Zero,
                        startX, startY, target.Width, target.Height,
                        NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);

                    NativeMethods.ForceForegroundWindow(mw.Handle);
                    slideItems.Add(Tuple.Create(mw.Handle, new Point(startX, startY), new Point(target.Left, target.Top)));
                }
                else
                {
                    NativeMethods.SetWindowPos(
                        mw.Handle, IntPtr.Zero,
                        target.Left, target.Top, target.Width, target.Height,
                        NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
                    NativeMethods.ForceForegroundWindow(mw.Handle);
                }
            }

            // Restore floating companions (like Antigravity Whale Quota Widget) in their own corner without resizing/moving!
            foreach (ManagedWindow comp in companions)
            {
                if (NativeMethods.IsIconic(comp.Handle))
                {
                    NativeMethods.ShowWindowAsync(comp.Handle, NativeMethods.SW_SHOWNOACTIVATE);
                    NativeMethods.ShowWindowAsync(comp.Handle, NativeMethods.SW_RESTORE);
                }
            }

            if (slideItems.Count > 0)
            {
                RunSmoothSlideAnimationAsync(slideItems, 175);
            }

            // Detect and auto-repair solid-gray/blank GPU swap-chain frames (e.g. WeChat 4.0 Qt5 ANGLE) after restore
            ScheduleBlankScreenDetectAndRepair(grp, 240);
        }

        private void PositionGroupInCenterStage(StageGroup grp, bool animate)
        {
            Rectangle stage = GetCenterStageBoundsPx();
            List<Tuple<IntPtr, Point, Point>> slideItems = new List<Tuple<IntPtr, Point, Point>>();

            int nonCompTotal = grp.NonCompanionCount;
            int idx = 0;
            for (int i = 0; i < grp.Windows.Count; i++)
            {
                ManagedWindow mw = grp.Windows[i];
                if (mw.IsFloatingCompanion) continue;
                if (!NativeMethods.IsWindow(mw.Handle) || NativeMethods.IsIconic(mw.Handle)) continue;

                // Maximized windows automatically adapt to the Windows AppBar work area!
                if (NativeMethods.IsZoomed(mw.Handle))
                {
                    continue;
                }

                NativeMethods.RECT cur;
                Rectangle target = ComputeTargetRectForWindow(mw, stage, idx++, nonCompTotal, false);

                if (animate && NativeMethods.GetWindowRect(mw.Handle, out cur))
                {
                    if (Math.Abs(cur.Width - target.Width) > 4 || Math.Abs(cur.Height - target.Height) > 4)
                    {
                        NativeMethods.SetWindowPos(
                            mw.Handle, IntPtr.Zero,
                            cur.Left, cur.Top, target.Width, target.Height,
                            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
                    }
                    slideItems.Add(Tuple.Create(mw.Handle, new Point(cur.Left, cur.Top), new Point(target.Left, target.Top)));
                }
                else
                {
                    NativeMethods.SetWindowPos(
                        mw.Handle, IntPtr.Zero,
                        target.Left, target.Top, target.Width, target.Height,
                        NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
                }
            }

            if (slideItems.Count > 0)
            {
                RunSmoothSlideAnimationAsync(slideItems, 165);
            }
        }

        private void MinimizeGroupImmediate(StageGroup grp)
        {
            foreach (ManagedWindow mw in grp.Windows)
            {
                if (NativeMethods.IsWindow(mw.Handle) && !NativeMethods.IsIconic(mw.Handle))
                {
                    NativeMethods.ShowWindowAsync(mw.Handle, NativeMethods.SW_MINIMIZE);
                    mw.WasMinimizedByUs = true;
                }
            }
        }

        /// <summary>
        /// Ultra-smooth high-refresh GPU-composited slide using SWP_NOSIZE | SWP_ASYNCWINDOWPOS
        /// (never blocks on target app message loop and never forces Chromium/Electron DOM re-layout).
        /// </summary>
        private static void RunSmoothSlideAnimationAsync(
            List<Tuple<IntPtr, Point, Point>> items,
            int durationMs)
        {
            int myGen = Interlocked.Increment(ref _slideAnimGen);
            Task.Factory.StartNew(delegate
            {
                bool timerBoosted = false;
                try
                {
                    timerBoosted = (NativeMethods.timeBeginPeriod(1) == 0);
                    Stopwatch sw = Stopwatch.StartNew();
                    while (myGen == Volatile.Read(ref _slideAnimGen))
                    {
                        double t = Math.Min(1.0, sw.Elapsed.TotalMilliseconds / durationMs);
                        double inv = 1.0 - t;
                        double eased = 1.0 - (inv * inv * inv * inv); // Quartic EaseOut (macOS-like crisp deceleration)

                        for (int i = 0; i < items.Count; i++)
                        {
                            IntPtr h = items[i].Item1;
                            if (!NativeMethods.IsWindow(h) || NativeMethods.IsIconic(h)) continue;
                            Point s = items[i].Item2;
                            Point e = items[i].Item3;

                            int x = s.X + (int)Math.Round((e.X - s.X) * eased);
                            int y = s.Y + (int)Math.Round((e.Y - s.Y) * eased);

                            uint flags = NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE;
                            if (t < 1.0) flags |= NativeMethods.SWP_ASYNCWINDOWPOS;

                            NativeMethods.SetWindowPos(h, IntPtr.Zero, x, y, 0, 0, flags);
                        }

                        if (t >= 1.0) break;
                        Thread.Sleep(7);
                    }
                }
                catch
                {
                }
                finally
                {
                    if (timerBoosted)
                    {
                        try { NativeMethods.timeEndPeriod(1); } catch { }
                    }
                }
            });
        }

        private void ScheduleAsyncThumbnailCapture(StageGroup grp, int delayMs)
        {
            if (grp == null) return;
            List<ManagedWindow> targets = grp.Windows.Where(w => !w.IsFloatingCompanion).ToList();
            if (targets.Count == 0) return;

            if (Interlocked.CompareExchange(ref _captureInFlight, 1, 0) != 0)
                return;

            Task.Factory.StartNew(delegate
            {
                try
                {
                    if (delayMs > 0) Thread.Sleep(delayMs);
                    bool updatedAny = false;
                    foreach (ManagedWindow mw in targets)
                    {
                        if (_disposed) break;
                        if (!NativeMethods.IsWindow(mw.Handle) || NativeMethods.IsIconic(mw.Handle))
                            continue;

                        BitmapSource thumb = NativeMethods.CaptureWindowThumbnail(mw.Handle, THUMB_CAPTURE_WIDTH);
                        if (thumb != null)
                        {
                            mw.Thumbnail = thumb;
                            mw.LastCaptured = DateTime.UtcNow;
                            SaveCachedThumbnail(mw.ProcessName, thumb);
                            updatedAny = true;
                        }
                    }

                    if (updatedAny && !_disposed)
                    {
                        StageGroup capturedGrp = grp;
                        _dispatcher.BeginInvoke(new Action(delegate
                        {
                            Action<StageGroup> h = CardThumbnailUpdated;
                            if (h != null) h(capturedGrp);
                        }), DispatcherPriority.Background);
                    }
                }
                catch
                {
                }
                finally
                {
                    Interlocked.Exchange(ref _captureInFlight, 0);
                }
            });
        }

        private StageGroup FindAntigravityGroup()
        {
            if (_activeGroup != null && IsAntigravityGroup(_activeGroup))
                return _activeGroup;
            return _recentGroups.FirstOrDefault(IsAntigravityGroup);
        }

        private static bool IsAntigravityGroup(StageGroup grp)
        {
            return grp.Windows.Any(w =>
                !w.IsFloatingCompanion &&
                (w.ProcessName.IndexOf("Antigravity", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 w.ExePath.IndexOf("Antigravity", StringComparison.OrdinalIgnoreCase) >= 0));
        }

        private static bool IsAntigravityCompanionWindow(string exePath, string title)
        {
            if (!string.IsNullOrEmpty(exePath) &&
                exePath.IndexOf("antigravity-whale-widget", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            if (!string.IsNullOrEmpty(title) &&
                (title.IndexOf("小鲸鱼", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 title.IndexOf("Antigravity Whale", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return true;
            }
            return false;
        }

        private void OnWinEvent(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint dwEventThread,
            uint dwmsEventTime)
        {
            if (_disposed || hwnd == IntPtr.Zero) return;

            if (eventType == NativeMethods.EVENT_SYSTEM_FOREGROUND)
            {
                _dispatcher.BeginInvoke(new Action(delegate
                {
                    HandleForegroundChanged(hwnd);
                }), DispatcherPriority.Background);
            }
            else if (eventType == NativeMethods.EVENT_OBJECT_DESTROY && idObject == 0 && idChild == 0)
            {
                if (_windowCache.ContainsKey(hwnd))
                {
                    _dispatcher.BeginInvoke(new Action(delegate
                    {
                        RemoveWindowHandle(hwnd);
                    }), DispatcherPriority.Background);
                }
            }
        }

        private void HandleForegroundChanged(IntPtr hwnd)
        {
            if (!_settings.Enabled || _isSwitching || DateTime.UtcNow < _suppressEventsUntil)
                return;

            if (!IsManageableWindow(hwnd))
                return;

            // Already in active group (including companion whale widget when Antigravity is active!)
            if (_activeGroup != null && _activeGroup.Windows.Any(w => w.Handle == hwnd))
            {
                ManagedWindow existing = _activeGroup.Windows.First(w => w.Handle == hwnd);
                string t = NativeMethods.GetWindowTitle(hwnd);
                if (!string.IsNullOrEmpty(t)) existing.Title = t;
                return;
            }

            StageGroup existingGroup = _recentGroups.FirstOrDefault(g => g.Windows.Any(w => w.Handle == hwnd));
            if (existingGroup != null)
            {
                bool shouldMaximize = DateTime.UtcNow <= _expectLaunchMaximizeUntil;
                if (shouldMaximize) _expectLaunchMaximizeUntil = DateTime.MinValue;
                ActivateGroup(existingGroup);
                if (shouldMaximize && NativeMethods.IsWindow(hwnd))
                {
                    NativeMethods.ShowWindowAsync(hwnd, NativeMethods.SW_SHOWMAXIMIZED);
                }
                return;
            }

            ManagedWindow mw = GetOrCreateManagedWindow(hwnd);
            if (mw == null) return;

            if (mw.IsFloatingCompanion)
            {
                StageGroup agy = FindAntigravityGroup();
                if (agy != null)
                {
                    agy.Windows.Add(mw);
                    if (agy != _activeGroup)
                    {
                        ActivateGroup(agy);
                    }
                }
                return;
            }

            if (_activeGroup != null && _activeGroup.Windows.Any(w =>
                !w.IsFloatingCompanion &&
                string.Equals(w.ProcessName, mw.ProcessName, StringComparison.OrdinalIgnoreCase)))
            {
                _activeGroup.Windows.Add(mw);
                PositionGroupInCenterStage(_activeGroup, true);
                RaiseStagesChanged(true);
                return;
            }

            StageGroup newGroup = new StageGroup();
            newGroup.Windows.Add(mw);

            _isSwitching = true;
            _suppressEventsUntil = DateTime.UtcNow.AddMilliseconds(500);
            try
            {
                StageGroup outgoing = _activeGroup;
                if (outgoing != null && outgoing.NonCompanionCount > 0)
                {
                    MinimizeGroupImmediate(outgoing);
                    _recentGroups.Remove(outgoing);
                    _recentGroups.Insert(0, outgoing);
                }

                _activeGroup = newGroup;
                _activeGroup.LastActivated = DateTime.UtcNow;

                bool shouldMaximizeNew = DateTime.UtcNow <= _expectLaunchMaximizeUntil;
                if (shouldMaximizeNew)
                {
                    _expectLaunchMaximizeUntil = DateTime.MinValue;
                    NativeMethods.ShowWindowAsync(hwnd, NativeMethods.SW_SHOWMAXIMIZED);
                    NativeMethods.ForceForegroundWindow(hwnd);
                }
                else
                {
                    PositionGroupInCenterStage(_activeGroup, true);
                }
            }
            finally
            {
                _isSwitching = false;
            }

            RaiseStagesChanged(true);
            ScheduleAsyncThumbnailCapture(newGroup, 350);
        }

        private void ReconcileWindows()
        {
            if (_disposed) return;

            bool changed = PruneDeadWindows();

            List<IntPtr> handles = EnumerateManageableWindows();
            foreach (IntPtr h in handles)
            {
                ManagedWindow mw;
                if (_windowCache.TryGetValue(h, out mw))
                {
                    string t = NativeMethods.GetWindowTitle(h);
                    if (!string.IsNullOrEmpty(t) && t != mw.Title)
                    {
                        mw.Title = t;
                        changed = true;
                    }
                }
                else
                {
                    mw = GetOrCreateManagedWindow(h);
                    if (mw != null)
                    {
                        if (mw.IsFloatingCompanion)
                        {
                            StageGroup agy = FindAntigravityGroup();
                            if (agy != null && !agy.Windows.Any(w => w.Handle == mw.Handle))
                            {
                                agy.Windows.Add(mw);
                            }
                            continue;
                        }

                        StageGroup sameProc = null;
                        if (_activeGroup != null && _activeGroup.Windows.Any(w =>
                            !w.IsFloatingCompanion &&
                            string.Equals(w.ProcessName, mw.ProcessName, StringComparison.OrdinalIgnoreCase)))
                        {
                            sameProc = _activeGroup;
                        }
                        else
                        {
                            sameProc = _recentGroups.FirstOrDefault(g => g.Windows.Any(w =>
                                !w.IsFloatingCompanion &&
                                string.Equals(w.ProcessName, mw.ProcessName, StringComparison.OrdinalIgnoreCase)));
                        }

                        if (sameProc != null)
                        {
                            sameProc.Windows.Add(mw);
                        }
                        else
                        {
                            StageGroup g = new StageGroup();
                            g.Windows.Add(mw);
                            _recentGroups.Add(g);
                        }
                        changed = true;
                    }
                }
            }

            // Refresh active group's thumbnail asynchronously in background (every ~4s)
            if (_activeGroup != null)
            {
                DateTime now = DateTime.UtcNow;
                bool needsRefresh = _activeGroup.Windows.Any(w =>
                    !w.IsFloatingCompanion &&
                    !NativeMethods.IsIconic(w.Handle) &&
                    (now - w.LastCaptured).TotalSeconds >= 4.0);
                if (needsRefresh)
                {
                    ScheduleAsyncThumbnailCapture(_activeGroup, 0);
                }
            }

            if (changed)
            {
                RaiseStagesChanged(false);
            }
        }

        private void RemoveWindowHandle(IntPtr hwnd)
        {
            _windowCache.Remove(hwnd);
            bool changed = false;

            if (_activeGroup != null)
            {
                int removed = _activeGroup.Windows.RemoveAll(w => w.Handle == hwnd);
                if (removed > 0)
                {
                    changed = true;
                    if (_activeGroup.NonCompanionCount == 0)
                    {
                        _activeGroup = null;
                        // Smoothly promote the next most-recent stage when the active app is closed
                        if (_settings.Enabled && !_isSwitching && _recentGroups.Count > 0)
                        {
                            ActivateGroup(_recentGroups[0]);
                            return;
                        }
                    }
                }
            }

            for (int i = _recentGroups.Count - 1; i >= 0; i--)
            {
                int removed = _recentGroups[i].Windows.RemoveAll(w => w.Handle == hwnd);
                if (removed > 0)
                {
                    changed = true;
                    if (_recentGroups[i].NonCompanionCount == 0)
                    {
                        _recentGroups.RemoveAt(i);
                    }
                }
            }

            if (changed)
            {
                RaiseStagesChanged(false);
            }
        }

        private bool PruneDeadWindows()
        {
            bool changed = false;
            List<IntPtr> dead = new List<IntPtr>();
            foreach (KeyValuePair<IntPtr, ManagedWindow> kv in _windowCache)
            {
                if (!NativeMethods.IsWindow(kv.Key) ||
                    !NativeMethods.IsWindowVisible(kv.Key) ||
                    (!kv.Value.IsFloatingCompanion && !NativeMethods.IsWindowOnCurrentVirtualDesktop(kv.Key)))
                {
                    dead.Add(kv.Key);
                }
            }

            foreach (IntPtr h in dead)
            {
                _windowCache.Remove(h);
                changed = true;
            }

            if (_activeGroup != null)
            {
                if (_activeGroup.Windows.RemoveAll(w => !_windowCache.ContainsKey(w.Handle)) > 0)
                {
                    changed = true;
                }
                if (_activeGroup.NonCompanionCount == 0)
                {
                    _activeGroup = null;
                    changed = true;
                }
            }

            for (int i = _recentGroups.Count - 1; i >= 0; i--)
            {
                if (_recentGroups[i].Windows.RemoveAll(w => !_windowCache.ContainsKey(w.Handle)) > 0)
                {
                    changed = true;
                }
                if (_recentGroups[i].NonCompanionCount == 0)
                {
                    _recentGroups.RemoveAt(i);
                    changed = true;
                }
            }

            return changed;
        }

        private ManagedWindow GetOrCreateManagedWindow(IntPtr hWnd)
        {
            ManagedWindow existing;
            if (_windowCache.TryGetValue(hWnd, out existing))
            {
                return existing;
            }

            uint pid;
            NativeMethods.GetWindowThreadProcessId(hWnd, out pid);
            if (pid == 0 || pid == _ownPid) return null;

            string title = NativeMethods.GetWindowTitle(hWnd);
            string exePath = NativeMethods.TryGetProcessPath(pid);
            string procName = NativeMethods.TryGetProcessName(pid);
            bool isCompanion = IsAntigravityCompanionWindow(exePath, title);

            ManagedWindow mw = new ManagedWindow
            {
                Handle = hWnd,
                ProcessId = pid,
                ProcessName = procName,
                ExePath = exePath,
                Title = title,
                IsFloatingCompanion = isCompanion,
                Icon = isCompanion ? null : NativeMethods.ExtractWindowIcon(hWnd, exePath)
            };

            _windowCache[hWnd] = mw;
            return mw;
        }

        private List<IntPtr> EnumerateManageableWindows()
        {
            List<IntPtr> result = new List<IntPtr>();
            NativeMethods.EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (IsManageableWindow(hWnd))
                {
                    result.Add(hWnd);
                }
                return true;
            }, IntPtr.Zero);
            return result;
        }

        public bool IsManageableWindow(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return false;
            if (!NativeMethods.IsWindowVisible(hWnd)) return false;
            if (hWnd == NativeMethods.GetShellWindow() || hWnd == NativeMethods.GetDesktopWindow()) return false;

            uint pid;
            NativeMethods.GetWindowThreadProcessId(hWnd, out pid);
            if (pid == 0 || pid == _ownPid) return false;
            if (!NativeMethods.CanControlProcess(pid)) return false;

            string cls = NativeMethods.GetWindowClass(hWnd);
            if (ExcludedClasses.Contains(cls)) return false;

            long style = NativeMethods.GetWindowLongPtr(hWnd, NativeMethods.GWL_STYLE).ToInt64();
            long exStyle = NativeMethods.GetWindowLongPtr(hWnd, NativeMethods.GWL_EXSTYLE).ToInt64();

            if ((style & NativeMethods.WS_CHILD) != 0) return false;
            if ((exStyle & NativeMethods.WS_EX_NOACTIVATE) != 0) return false;

            bool isAppWindow = (exStyle & NativeMethods.WS_EX_APPWINDOW) != 0;
            bool isToolWindow = (exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0;
            bool isTopmost = (exStyle & NativeMethods.WS_EX_TOPMOST) != 0;

            string title = NativeMethods.GetWindowTitle(hWnd);
            string exePath = NativeMethods.TryGetProcessPath(pid);
            bool isAgyCompanion = IsAntigravityCompanionWindow(exePath, title);

            if (!isAgyCompanion)
            {
                if (isToolWindow && !isAppWindow) return false;

                IntPtr owner = NativeMethods.GetWindow(hWnd, NativeMethods.GW_OWNER);
                if (owner != IntPtr.Zero && !isAppWindow) return false;

                if (NativeMethods.IsWindowCloaked(hWnd)) return false;
                if (!NativeMethods.IsWindowOnCurrentVirtualDesktop(hWnd)) return false;
                if (string.IsNullOrEmpty(title)) return false;

                if (!NativeMethods.IsIconic(hWnd))
                {
                    NativeMethods.RECT rect;
                    if (NativeMethods.GetWindowRect(hWnd, out rect))
                    {
                        if (rect.Width < 140 || rect.Height < 90) return false;

                        // Ignore small always-on-top desktop widgets/HUDs
                        if (isTopmost && rect.Width <= 440 && rect.Height <= 440) return false;

                        // Ignore borderless topmost overlays (e.g. WeChat Ctrl+Alt+A screenshot, Snipaste, Windows Snipping Tool)
                        bool isBorderless = (style & NativeMethods.WS_CAPTION) == 0 && (style & NativeMethods.WS_THICKFRAME) == 0;
                        if (isTopmost && isBorderless) return false;

                        // Also ignore fullscreen borderless capture overlays even if not marked topmost
                        Rectangle scr = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                        if (isBorderless && rect.Width >= scr.Width - 4 && rect.Height >= scr.Height - 4)
                        {
                            if (cls.IndexOf("Capture", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                cls.IndexOf("Snapshot", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                cls.IndexOf("Screen", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                title.IndexOf("截图", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                return false;
                            }
                        }
                    }
                }
            }

            return true;
        }

        private static string GetThumbCachePath(string processName)
        {
            if (string.IsNullOrEmpty(processName)) return null;
            string dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "StageManagerWin",
                "thumbs");
            if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);
            foreach (char c in System.IO.Path.GetInvalidFileNameChars())
            {
                processName = processName.Replace(c, '_');
            }
            return System.IO.Path.Combine(dir, processName.ToLowerInvariant() + ".png");
        }

        private static void SaveCachedThumbnail(string processName, BitmapSource bmp)
        {
            try
            {
                string path = GetThumbCachePath(processName);
                if (string.IsNullOrEmpty(path) || bmp == null) return;
                PngBitmapEncoder enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using (System.IO.FileStream fs = new System.IO.FileStream(path, System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.Read))
                {
                    enc.Save(fs);
                }
            }
            catch
            {
            }
        }

        private static BitmapSource LoadCachedThumbnail(string processName)
        {
            try
            {
                string path = GetThumbCachePath(processName);
                if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return null;
                BitmapImage bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.UriSource = new Uri(path, UriKind.Absolute);
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch
            {
                return null;
            }
        }

        public static double GetPrimaryDpiScale()
        {
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    return g.DpiX / 96.0;
                }
            }
            catch
            {
                return 1.0;
            }
        }

        private void RaiseStagesChanged(bool animated)
        {
            Action<bool> handler = StagesChanged;
            if (handler != null)
            {
                handler(animated);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_reconcileTimer != null)
            {
                _reconcileTimer.Stop();
            }
            if (_fgHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWinEvent(_fgHook);
                _fgHook = IntPtr.Zero;
            }
            if (_destroyHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWinEvent(_destroyHook);
                _destroyHook = IntPtr.Zero;
            }

            MinimizeAllManagedWindows();
        }
    }
}
