using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace StageManagerWin
{
    public class StageStripWindow : Window
    {
        private readonly StageController _controller;
        private readonly AppSettings _settings;
        private readonly StackPanel _cardsPanel;
        private readonly ScrollViewer _scroller;
        private readonly DockPanel _dockPanel;
        private readonly Border _containerBorder;
        private readonly Image _wallpaperImage;
        private readonly Border _tintOverlay;
        private readonly StackPanel _headerPanel;
        private readonly StackPanel _clockRow;
        private readonly TextBlock[] _clockSlots = new TextBlock[8];
        private readonly TextBlock _dateText;
        private readonly TextBlock _lunarText;
        private readonly Border _topPill;
        private readonly TextBlock _statusBadge;
        private readonly Button _modeSwitchBtn;
        private readonly Button _settingsBtn;
        private readonly TranslateTransform _slideTransform;
        private readonly DispatcherTimer _edgePollTimer;
        private readonly DispatcherTimer _displayChangeDebounce;
        private readonly DispatcherTimer _clockTimer;
        private DateTime _lastDateDisplayed = DateTime.MinValue;

        private bool _isRevealed;
        private bool _isAppBarRegistered;
        private bool _isClosingAnimated;
        private bool _isExiting;
        private bool _isSwitchingMode;
        private bool _lastAppliedTopMode;
        private uint _appBarCallbackMsg;
        private HwndSource _hwndSource;
        private int _dockPxX;
        private int _dockPxY;
        private int _dockPxW;
        private int _dockPxH;
        private bool _dwmSlideActive;
        private bool _dwmSlideShowing;
        private int _dwmStartX;
        private int _dwmStartY;
        private int _dwmEndX;
        private int _dwmEndY;
        private double _dwmDurationMs;
        private System.Diagnostics.Stopwatch _dwmSlideSw;
        private Action _dwmSlideOnComplete;
        private readonly Dictionary<StageGroup, StageCardControl> _cardPool = new Dictionary<StageGroup, StageCardControl>();
        private readonly Dictionary<StageGroup, int> _cardPoolStackCount = new Dictionary<StageGroup, int>();
        private LaunchpadCardControl _launchpadCard;
        private bool _poolTopMode;
        private double _poolTiltAngle;
        private double _poolCornerRadius;
        private const int HOTKEY_ID = 0x4D53;
        private const int WM_WINDOWPOSCHANGING = 0x0046;
        private const uint SWP_HIDEWINDOW = 0x0080;
        private static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
        private const double FEATHER_TAIL_DIP = 64.0;

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct WINDOWPOS
        {
            public IntPtr hwnd;
            public IntPtr hwndInsertAfter;
            public int x;
            public int y;
            public int cx;
            public int cy;
            public uint flags;
        }

        public event Action ToggleHotkeyPressed;
        public event Action ModeToggleRequested;
        public event Action SettingsRequested;
        public event Action ExitRequested;
        public event Action DisplayLayoutChanged;
        public event Action LaunchpadRequested;

        public StageStripWindow(StageController controller, AppSettings settings)
        {
            _controller = controller;
            _settings = settings;
            _isRevealed = !settings.AutoHideStrip;
            _lastAppliedTopMode = settings.IsTopMode;

            Title = "StageManagerWin Strip";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            // Keep non-topmost when docked so the feathered gradient tail naturally sits BEHIND foreground maximized apps!
            Topmost = settings.AutoHideStrip;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            ShowActivated = false;

            _slideTransform = new TranslateTransform(0, 0);

            Grid rootGrid = new Grid
            {
                Background = Brushes.Transparent
            };

            _containerBorder = new Border
            {
                Background = Brushes.Transparent,
                RenderTransform = _slideTransform,
                ClipToBounds = true
            };

            Grid layeredContainer = new Grid();

            // Layer 1: Offline pre-blurred desktop wallpaper slice (ZERO live WPF BlurEffect shader instability!)
            _wallpaperImage = new Image
            {
                Stretch = Stretch.Fill,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(_wallpaperImage, BitmapScalingMode.Linear);
            layeredContainer.Children.Add(_wallpaperImage);

            // Layer 2: Frosted glass tint (NO hard divider line — smoothly feathered via OpacityMask!)
            _tintOverlay = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(40, 16, 20, 28)),
                BorderThickness = new Thickness(0),
                ContextMenu = BuildStripContextMenu()
            };
            _tintOverlay.MouseLeftButtonDown += OnEmptyAreaMouseDown;
            layeredContainer.Children.Add(_tintOverlay);

            // Layer 3: Foreground UI (clock + date/lunar + settings pill + cards)
            _dockPanel = new DockPanel
            {
                LastChildFill = true,
                Margin = new Thickness(6, 10, 6, 10)
            };

            FontFamily miSansFont = new FontFamily("MiSans, Segoe UI");
            DropShadowEffect textShadow = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 10,
                ShadowDepth = 2,
                Opacity = 0.55,
                RenderingBias = RenderingBias.Performance
            };
            textShadow.Freeze();

            _headerPanel = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            // Fixed-width 8-slot tabular clock (H H : M M : S S) so HH:mm and colons NEVER jitter when seconds tick!
            _clockRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Effect = textShadow
            };
            string initTime = "00:00:00";
            for (int i = 0; i < 8; i++)
            {
                bool isColon = (i == 2 || i == 5);
                TextBlock slot = new TextBlock
                {
                    Text = initTime[i].ToString(),
                    Foreground = Brushes.White,
                    FontFamily = miSansFont,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 31,
                    Width = isColon ? 10 : 19,
                    TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                System.Windows.Documents.Typography.SetNumeralAlignment(slot, FontNumeralAlignment.Tabular);
                if (isColon) slot.Margin = new Thickness(0, -2, 0, 0);
                _clockSlots[i] = slot;
                _clockRow.Children.Add(slot);
            }
            _headerPanel.Children.Add(_clockRow);

            _dateText = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(Color.FromArgb(240, 240, 245, 255)),
                FontFamily = miSansFont,
                FontWeight = FontWeights.Medium,
                FontSize = 12.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 2, 0, 0),
                Effect = textShadow
            };
            _headerPanel.Children.Add(_dateText);

            _lunarText = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(Color.FromArgb(210, 218, 228, 245)),
                FontFamily = miSansFont,
                FontWeight = FontWeights.Normal,
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 1, 0, 0),
                Effect = textShadow
            };
            _headerPanel.Children.Add(_lunarText);

            _topPill = new Border
            {
                CornerRadius = new CornerRadius(11),
                Background = new SolidColorBrush(Color.FromArgb(145, 22, 26, 36)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 4, 8, 4),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 8, 0, 8)
            };

            StackPanel pillRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            _statusBadge = new TextBlock
            {
                Text = "台前调度",
                Foreground = new SolidColorBrush(Color.FromArgb(235, 236, 242, 252)),
                FontFamily = miSansFont,
                FontWeight = FontWeights.SemiBold,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            pillRow.Children.Add(_statusBadge);

            _modeSwitchBtn = CreatePillButton(_settings.IsTopMode ? "⇄左" : "⇄顶", "切换左侧模式 / 顶部模式");
            _modeSwitchBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                e.Handled = true;
                Action handler = ModeToggleRequested;
                if (handler != null) handler();
            };
            pillRow.Children.Add(_modeSwitchBtn);

            _settingsBtn = CreatePillButton("⚙", "打开台前调度设置 (快捷键 " + _settings.GetHotkeyDisplayText() + " 暂停/恢复)");
            _settingsBtn.Margin = new Thickness(4, 0, 0, 0);
            _settingsBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                e.Handled = true;
                Action handler = SettingsRequested;
                if (handler != null) handler();
            };
            pillRow.Children.Add(_settingsBtn);

            _topPill.Child = pillRow;
            _headerPanel.Children.Add(_topPill);

            DockPanel.SetDock(_headerPanel, Dock.Top);
            _dockPanel.Children.Add(_headerPanel);

            _scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                Background = Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            _cardsPanel = new StackPanel
            {
                Orientation = Orientation.Vertical,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            _scroller.Content = _cardsPanel;
            _dockPanel.Children.Add(_scroller);

            layeredContainer.Children.Add(_dockPanel);
            _containerBorder.Child = layeredContainer;
            rootGrid.Children.Add(_containerBorder);
            Content = rootGrid;

            SourceInitialized += OnSourceInitialized;
            Loaded += delegate
            {
                UpdateGeometryAndBackdrop();
                RefreshCards(false);
                if (!_settings.AutoHideStrip && _settings.Enabled)
                {
                    PlayShowAnimation();
                }
                else
                {
                    ApplyStripRevealState(false, false);
                }
            };

            _edgePollTimer = new DispatcherTimer();
            _edgePollTimer.Interval = TimeSpan.FromMilliseconds(55);
            _edgePollTimer.Tick += OnEdgePollTick;
            _edgePollTimer.Start();

            UpdateClockAndDate();
            _clockTimer = new DispatcherTimer();
            _clockTimer.Interval = TimeSpan.FromMilliseconds(500);
            _clockTimer.Tick += delegate { UpdateClockAndDate(); };
            _clockTimer.Start();

            // Debounced live adaptation for remote desktop / tablet resolution, aspect ratio, and DPI switches
            _displayChangeDebounce = new DispatcherTimer();
            _displayChangeDebounce.Interval = TimeSpan.FromMilliseconds(320);
            _displayChangeDebounce.Tick += delegate
            {
                _displayChangeDebounce.Stop();
                if (!_settings.Enabled || _isExiting || _isClosingAnimated) return;
                UpdateGeometryAndBackdrop();
                RefreshCards(false);
                Action h = DisplayLayoutChanged;
                if (h != null) h();
            };

            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnSystemDisplaySettingsChanged;
            Microsoft.Win32.SystemEvents.SessionSwitch += OnSystemSessionSwitch;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemUserPreferenceChanged;

            _controller.StagesChanged += RefreshCards;
            _controller.CardThumbnailUpdated += OnCardThumbnailUpdated;
        }

        private void SetClockFontSize(double fontSize, double digitWidth, double colonWidth)
        {
            for (int i = 0; i < 8; i++)
            {
                bool isColon = (i == 2 || i == 5);
                _clockSlots[i].FontSize = fontSize;
                _clockSlots[i].Width = isColon ? colonWidth : digitWidth;
            }
        }

        private void UpdateClockAndDate()
        {
            DateTime now = DateTime.Now;
            string timeStr = now.ToString("HH:mm:ss");
            for (int i = 0; i < 8 && i < timeStr.Length; i++)
            {
                string ch = timeStr[i].ToString();
                if (_clockSlots[i].Text != ch)
                {
                    _clockSlots[i].Text = ch;
                }
            }

            if (now.Date != _lastDateDisplayed)
            {
                _lastDateDisplayed = now.Date;
                string[] weekNames = new string[] { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };
                _dateText.Text = string.Format("{0}月{1}日 {2}", now.Month, now.Day, weekNames[(int)now.DayOfWeek]);
                _lunarText.Text = FormatChineseLunarDate(now);
            }
        }

        private static string FormatChineseLunarDate(DateTime dt)
        {
            try
            {
                System.Globalization.ChineseLunisolarCalendar cal = new System.Globalization.ChineseLunisolarCalendar();
                int year = cal.GetYear(dt);
                int month = cal.GetMonth(dt);
                int day = cal.GetDayOfMonth(dt);
                int leapMonth = cal.GetLeapMonth(year);

                bool isLeap = false;
                if (leapMonth > 0)
                {
                    if (month == leapMonth)
                    {
                        isLeap = true;
                        month -= 1;
                    }
                    else if (month > leapMonth)
                    {
                        month -= 1;
                    }
                }

                string[] monthNames = new string[] { "", "正月", "二月", "三月", "四月", "五月", "六月", "七月", "八月", "九月", "十月", "冬月", "腊月" };
                string[] dayNames = new string[]
                {
                    "",
                    "初一", "初二", "初三", "初四", "初五", "初六", "初七", "初八", "初九", "初十",
                    "十一", "十二", "十三", "十四", "十五", "十六", "十七", "十八", "十九", "二十",
                    "廿一", "廿二", "廿三", "廿四", "廿五", "廿六", "廿七", "廿八", "廿九", "三十"
                };

                string mStr = (month >= 1 && month <= 12) ? monthNames[month] : (month.ToString() + "月");
                string dStr = (day >= 1 && day <= 30) ? dayNames[day] : day.ToString();
                return string.Format("农历{0}{1}{2}", isLeap ? "闰" : "", mStr, dStr);
            }
            catch
            {
                return "";
            }
        }

        private void OnSystemDisplaySettingsChanged(object sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(ScheduleDisplayReLayout));
        }

        private void OnSystemSessionSwitch(object sender, Microsoft.Win32.SessionSwitchEventArgs e)
        {
            if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock ||
                e.Reason == Microsoft.Win32.SessionSwitchReason.RemoteConnect ||
                e.Reason == Microsoft.Win32.SessionSwitchReason.ConsoleConnect)
            {
                Dispatcher.BeginInvoke(new Action(ScheduleDisplayReLayout));
            }
        }

        private void OnSystemUserPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
        {
            if (e.Category == Microsoft.Win32.UserPreferenceCategory.Desktop)
            {
                Dispatcher.BeginInvoke(new Action(ScheduleDisplayReLayout));
            }
        }

        public static double GetAdaptiveStripWidthDip(AppSettings settings, double screenWidthDip)
        {
            double maxByRatio = Math.Max(142.0, screenWidthDip * 0.145);
            return Math.Max(142.0, Math.Min(settings.StripWidth, maxByRatio));
        }

        public static double GetAdaptiveTopStripHeightDip(AppSettings settings, double screenHeightDip)
        {
            double maxByRatio = Math.Max(108.0, screenHeightDip * 0.165);
            return Math.Max(108.0, Math.Min(settings.TopStripHeight, maxByRatio));
        }

        private void ScheduleDisplayReLayout()
        {
            if (!_settings.Enabled || _isExiting || _isClosingAnimated) return;
            _displayChangeDebounce.Stop();
            _displayChangeDebounce.Start();
        }

        public void PrepareForExit()
        {
            _isExiting = true;
            _edgePollTimer.Stop();
            _displayChangeDebounce.Stop();
            _clockTimer.Stop();
        }

        private void OnCardThumbnailUpdated(StageGroup grp)
        {
            if (grp == null || grp.PrimaryWindow == null || grp.PrimaryWindow.Thumbnail == null) return;
            foreach (UIElement child in _cardsPanel.Children)
            {
                StageCardControl card = child as StageCardControl;
                if (card != null && card.Group == grp)
                {
                    card.UpdateThumbnail(grp.PrimaryWindow.Thumbnail);
                    break;
                }
            }
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            long exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));

            _hwndSource = HwndSource.FromHwnd(hwnd);
            if (_hwndSource != null)
            {
                _hwndSource.AddHook(WndProc);
                _appBarCallbackMsg = NativeMethods.RegisterWindowMessage("StageManagerWin_AppBarMsg");
                ReRegisterGlobalHotkey();
            }
        }

        public void SuspendGlobalHotkey()
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    NativeMethods.UnregisterHotKey(hwnd, HOTKEY_ID);
                }
            }
            catch
            {
            }
        }

        public bool ReRegisterGlobalHotkey()
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return false;
                NativeMethods.UnregisterHotKey(hwnd, HOTKEY_ID);
                uint mods, vk;
                string disp;
                AppSettings.GetHotkeySpec(_settings.ToggleHotkeyPreset, out mods, out vk, out disp);
                _settingsBtn.ToolTip = "打开台前调度设置 (快捷键 " + disp + " 暂停/恢复)";
                return NativeMethods.RegisterHotKey(hwnd, HOTKEY_ID, mods | NativeMethods.MOD_NOREPEAT, vk);
            }
            catch
            {
                return false;
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == (int)NativeMethods.WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
            {
                handled = true;
                Action handler = ToggleHotkeyPressed;
                if (handler != null) handler();
            }
            else if (msg == WM_WINDOWPOSCHANGING && !_settings.AutoHideStrip && lParam != IntPtr.Zero)
            {
                // Pin docked strip (and its feathered blur tail) strictly to HWND_BOTTOM
                // (above desktop wallpaper, ALWAYS behind every foreground/maximized app!)
                WINDOWPOS wp = (WINDOWPOS)System.Runtime.InteropServices.Marshal.PtrToStructure(lParam, typeof(WINDOWPOS));
                wp.hwndInsertAfter = HWND_BOTTOM;
                wp.flags &= ~NativeMethods.SWP_NOZORDER;
                System.Runtime.InteropServices.Marshal.StructureToPtr(wp, lParam, false);
            }
            else if (msg == (int)NativeMethods.WM_DISPLAYCHANGE || msg == (int)NativeMethods.WM_DPICHANGED)
            {
                ScheduleDisplayReLayout();
            }
            return IntPtr.Zero;
        }

        public void UnregisterGlobalHotkey()
        {
            try
            {
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnSystemDisplaySettingsChanged;
                Microsoft.Win32.SystemEvents.SessionSwitch -= OnSystemSessionSwitch;
                Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemUserPreferenceChanged;
            }
            catch { }
            UnregisterAppBar();
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    NativeMethods.UnregisterHotKey(hwnd, HOTKEY_ID);
                }
            }
            catch
            {
            }
        }

        public void UnregisterAppBar()
        {
            if (!_isAppBarRegistered) return;
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    NativeMethods.APPBARDATA abd = new NativeMethods.APPBARDATA();
                    abd.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(NativeMethods.APPBARDATA));
                    abd.hWnd = hwnd;
                    NativeMethods.SHAppBarMessage(NativeMethods.ABM_REMOVE, ref abd);
                }
            }
            catch
            {
            }
            finally
            {
                _isAppBarRegistered = false;
            }
        }

        private void SyncAppBarReservation()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            bool shouldReserve = _settings.Enabled && !_settings.AutoHideStrip && _settings.AutoAvoidStrip;
            if (!shouldReserve)
            {
                UnregisterAppBar();
                return;
            }

            try
            {
                NativeMethods.APPBARDATA abd = new NativeMethods.APPBARDATA();
                abd.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(NativeMethods.APPBARDATA));
                abd.hWnd = hwnd;
                abd.uCallbackMessage = _appBarCallbackMsg;

                if (!_isAppBarRegistered)
                {
                    NativeMethods.SHAppBarMessage(NativeMethods.ABM_NEW, ref abd);
                    _isAppBarRegistered = true;
                }

                System.Drawing.Rectangle bounds;
                if (_settings.FullScreenMode || _settings.HideTaskbar)
                {
                    int liveW, liveH;
                    WallpaperHelper.GetLivePrimaryScreenPx(out liveW, out liveH);
                    bounds = new System.Drawing.Rectangle(0, 0, liveW, liveH);
                }
                else
                {
                    bounds = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
                }

                double dpi = GetDpiScale();
                bool topMode = _settings.IsTopMode;
                double effThicknessDip = topMode
                    ? GetAdaptiveTopStripHeightDip(_settings, bounds.Height / dpi)
                    : GetAdaptiveStripWidthDip(_settings, bounds.Width / dpi);
                int thicknessPx = (int)Math.Round(effThicknessDip * dpi);

                abd.uEdge = topMode ? NativeMethods.ABE_TOP : NativeMethods.ABE_LEFT;
                abd.rc.Left = bounds.Left;
                abd.rc.Top = bounds.Top;
                abd.rc.Right = topMode ? bounds.Right : (bounds.Left + thicknessPx);
                abd.rc.Bottom = topMode ? (bounds.Top + thicknessPx) : bounds.Bottom;

                NativeMethods.SHAppBarMessage(NativeMethods.ABM_QUERYPOS, ref abd);

                if (topMode)
                {
                    abd.rc.Bottom = abd.rc.Top + thicknessPx;
                }
                else
                {
                    abd.rc.Right = abd.rc.Left + thicknessPx;
                }

                NativeMethods.SHAppBarMessage(NativeMethods.ABM_SETPOS, ref abd);

                // ABM_SETSTATE(ABS_AUTOHIDE) + ABM_SETPOS natively gives full screen height with zero Explorer fighting!
                if (_settings.FullScreenMode || _settings.HideTaskbar)
                {
                    Left = bounds.Left / dpi;
                    Top = bounds.Top / dpi;
                    Width = (topMode ? bounds.Width : thicknessPx) / dpi + (topMode ? 0 : FEATHER_TAIL_DIP);
                    Height = (topMode ? thicknessPx : bounds.Height) / dpi + (topMode ? FEATHER_TAIL_DIP : 0);
                }
                else
                {
                    Left = abd.rc.Left / dpi;
                    Top = abd.rc.Top / dpi;
                    Width = (abd.rc.Right - abd.rc.Left) / dpi + (topMode ? 0 : FEATHER_TAIL_DIP);
                    Height = (abd.rc.Bottom - abd.rc.Top) / dpi + (topMode ? FEATHER_TAIL_DIP : 0);
                }
            }
            catch
            {
            }
        }

        private Rect GetActiveScreenRectDip()
        {
            if (_settings.FullScreenMode || _settings.HideTaskbar)
            {
                return new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
            }
            return SystemParameters.WorkArea;
        }

        public void UpdateGeometryAndBackdrop()
        {
            Rect work = GetActiveScreenRectDip();
            bool topMode = _settings.IsTopMode;
            Topmost = _settings.AutoHideStrip;

            if (topMode)
            {
                double effTopH = GetAdaptiveTopStripHeightDip(_settings, work.Height);
                double scale = Math.Max(0.76, Math.Min(1.08, effTopH / 148.0));

                Left = work.Left;
                Top = work.Top;
                Width = work.Width;
                Height = effTopH + FEATHER_TAIL_DIP;

                DockPanel.SetDock(_headerPanel, Dock.Left);
                _headerPanel.Margin = new Thickness(Math.Round(10 * scale), 0, Math.Round(12 * scale), 0);
                SetClockFontSize(Math.Round(24 * scale, 1), Math.Round(14.5 * scale, 1), Math.Round(8 * scale, 1));
                _dateText.FontSize = Math.Round(11 * scale, 1);
                _lunarText.FontSize = Math.Round(10.5 * scale, 1);
                _topPill.Margin = new Thickness(0, Math.Round(5 * scale), 0, 0);
                _cardsPanel.Orientation = Orientation.Horizontal;
                _dockPanel.Margin = new Thickness(6, 8, 6, 8 + FEATHER_TAIL_DIP);
                _modeSwitchBtn.Content = "⇄左";
            }
            else
            {
                double effStripW = GetAdaptiveStripWidthDip(_settings, work.Width);
                double scale = Math.Max(0.72, Math.Min(1.12, effStripW / 204.0));

                Left = work.Left;
                Top = work.Top;
                Width = effStripW + FEATHER_TAIL_DIP;
                Height = work.Height;

                DockPanel.SetDock(_headerPanel, Dock.Top);
                _headerPanel.Margin = new Thickness(0, Math.Round(6 * scale), 0, Math.Round(4 * scale));
                SetClockFontSize(Math.Round(31 * scale, 1), Math.Round(19 * scale, 1), Math.Round(10 * scale, 1));
                _dateText.FontSize = Math.Round(12.5 * scale, 1);
                _lunarText.FontSize = Math.Round(11.5 * scale, 1);
                _topPill.Margin = new Thickness(0, Math.Round(10 * scale), 0, Math.Round(8 * scale));
                _cardsPanel.Orientation = Orientation.Vertical;
                _dockPanel.Margin = new Thickness(6, 10, 6 + FEATHER_TAIL_DIP, 10);
                _modeSwitchBtn.Content = "⇄顶";
            }

            // 9-stop cosine S-curve progressive opacity masks (eliminates Mach-band seam completely!)
            LinearGradientBrush blurFeatherMask = CreateSmoothFeatherMask(topMode, 0.66);
            LinearGradientBrush tintFeatherMask = CreateSmoothFeatherMask(topMode, 0.56);
            _wallpaperImage.OpacityMask = blurFeatherMask;
            _tintOverlay.OpacityMask = tintFeatherMask;
            _tintOverlay.BorderThickness = new Thickness(0);
            _tintOverlay.Background = new SolidColorBrush(Color.FromArgb(30, 14, 18, 26));

            // Reserve native Windows AppBar space so maximizing (□) any app automatically fits beside/below the strip!
            SyncAppBarReservation();

            // Capture exact matching OFFLINE pre-blurred wallpaper region (100% stable across DPI/RDP/sleep!)
            double dpi = GetDpiScale();
            int pxX = (int)Math.Round(Left * dpi);
            int pxY = (int)Math.Round(Top * dpi);
            int pxW = (int)Math.Round(Width * dpi);
            int pxH = (int)Math.Round(Height * dpi);

            StopDwmSlide();
            _dockPxX = pxX;
            _dockPxY = pxY;
            _dockPxW = pxW;
            _dockPxH = pxH;

            var bmp = WallpaperHelper.GetPreBlurredWallpaperRegionBitmap(pxX, pxY, pxW, pxH, Math.Max(24.0, _settings.WallpaperBlurRadius));
            if (bmp != null)
            {
                _wallpaperImage.Source = bmp;
                _tintOverlay.Background = new SolidColorBrush(Color.FromArgb(36, 16, 20, 30));
            }
            else
            {
                _wallpaperImage.Source = null;
                _tintOverlay.Background = new SolidColorBrush(Color.FromArgb(185, 22, 26, 36));
            }
        }

        private static LinearGradientBrush CreateSmoothFeatherMask(bool topMode, double fadeStart)
        {
            LinearGradientBrush brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = topMode ? new Point(0, 1) : new Point(1, 0)
            };
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 0.0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), fadeStart));

            // 8-step cosine ease-in-out curve from fadeStart -> 1.0 for ultra-creamy progressive blur edge
            int steps = 8;
            for (int i = 1; i <= steps; i++)
            {
                double t = (double)i / steps;
                double alpha = 0.5 * (1.0 + Math.Cos(Math.PI * t)); // 1.0 -> 0.0 smooth S-curve
                byte a = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(alpha * 255.0)));
                double pos = fadeStart + (1.0 - fadeStart) * t;
                brush.GradientStops.Add(new GradientStop(Color.FromArgb(a, 0, 0, 0), pos));
            }
            brush.Freeze();
            return brush;
        }

        private void StopDwmSlide()
        {
            if (_dwmSlideActive)
            {
                _dwmSlideActive = false;
                CompositionTarget.Rendering -= OnDwmSlideTick;
            }
        }

        private void OnDwmSlideTick(object sender, EventArgs e)
        {
            if (!_dwmSlideActive) return;

            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
            {
                StopDwmSlide();
                return;
            }

            double t = Math.Min(1.0, _dwmSlideSw.Elapsed.TotalMilliseconds / _dwmDurationMs);
            double inv = 1.0 - t;
            double eased = _dwmSlideShowing
                ? (1.0 - inv * inv * inv * inv) // Quartic EaseOut (silky macOS spring-like deceleration)
                : (t * t * t);                   // Cubic EaseIn (crisp retract)

            int x = _dwmStartX + (int)Math.Round((_dwmEndX - _dwmStartX) * eased);
            int y = _dwmStartY + (int)Math.Round((_dwmEndY - _dwmStartY) * eased);

            uint flags = NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE;
            if (t < 1.0)
            {
                flags |= NativeMethods.SWP_ASYNCWINDOWPOS;
                NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, flags);
                return;
            }

            bool wasShowing = _dwmSlideShowing;
            Action cb = _dwmSlideOnComplete;
            _dwmSlideOnComplete = null;
            StopDwmSlide();

            if (!wasShowing)
            {
                // Atomically park off-screen AND hide in one SetWindowPos call; NEVER snap back to (0,0) while hiding!
                NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, _dwmEndX, _dwmEndY, 0, 0, flags | SWP_HIDEWINDOW);
                _isClosingAnimated = false;
                Visibility = Visibility.Hidden;
            }
            else
            {
                NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, _dwmEndX, _dwmEndY, 0, 0, flags);
            }

            if (cb != null) cb();
        }

        public void PlayShowAnimation()
        {
            StopDwmSlide();
            _isClosingAnimated = false;
            _containerBorder.IsHitTestVisible = true;
            _isRevealed = true;

            // Keep WPF visual surface completely static so DWM slides the cached GPU texture with ZERO UpdateLayeredWindow readback!
            _slideTransform.BeginAnimation(TranslateTransform.XProperty, null);
            _slideTransform.BeginAnimation(TranslateTransform.YProperty, null);
            _slideTransform.X = 0.0;
            _slideTransform.Y = 0.0;
            _containerBorder.BeginAnimation(OpacityProperty, null);
            _containerBorder.Opacity = 1.0;

            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero || _dockPxW <= 0 || _dockPxH <= 0)
            {
                Visibility = Visibility.Visible;
                return;
            }

            bool topMode = _settings.IsTopMode;
            _dwmStartX = topMode ? _dockPxX : (_dockPxX - _dockPxW);
            _dwmStartY = topMode ? (_dockPxY - _dockPxH) : _dockPxY;
            _dwmEndX = _dockPxX;
            _dwmEndY = _dockPxY;

            // Position off-screen BEFORE showing to prevent any 1-frame flash
            NativeMethods.SetWindowPos(
                hwnd, IntPtr.Zero, _dwmStartX, _dwmStartY, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);

            Visibility = Visibility.Visible;

            if (!_settings.AutoHideStrip)
            {
                NativeMethods.SetWindowPos(
                    hwnd, HWND_BOTTOM, _dwmStartX, _dwmStartY, 0, 0,
                    NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            }

            _dwmSlideShowing = true;
            _dwmDurationMs = 215.0;
            _dwmSlideOnComplete = null;
            _dwmSlideSw = System.Diagnostics.Stopwatch.StartNew();
            _dwmSlideActive = true;
            CompositionTarget.Rendering += OnDwmSlideTick;
        }

        public void PlayHideAnimation(Action onCompleted)
        {
            if (_isClosingAnimated || Visibility != Visibility.Visible)
            {
                if (onCompleted != null) onCompleted();
                return;
            }

            StopDwmSlide();
            _displayChangeDebounce.Stop();
            _isClosingAnimated = true;
            _containerBorder.IsHitTestVisible = false;
            _isRevealed = false;

            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero || _dockPxW <= 0 || _dockPxH <= 0)
            {
                _isClosingAnimated = false;
                Visibility = Visibility.Hidden;
                if (onCompleted != null) onCompleted();
                return;
            }

            bool topMode = _settings.IsTopMode;
            _dwmStartX = _dockPxX;
            _dwmStartY = _dockPxY;
            _dwmEndX = topMode ? _dockPxX : (_dockPxX - _dockPxW);
            _dwmEndY = topMode ? (_dockPxY - _dockPxH) : _dockPxY;

            _dwmSlideShowing = false;
            _dwmDurationMs = 155.0;
            _dwmSlideOnComplete = onCompleted;
            _dwmSlideSw = System.Diagnostics.Stopwatch.StartNew();
            _dwmSlideActive = true;
            CompositionTarget.Rendering += OnDwmSlideTick;
        }

        public void SwitchModeSmooth(Action onModeFlipped, Action onLayoutUpdated)
        {
            if (_isExiting || _isSwitchingMode) return;
            _isSwitchingMode = true;

            try
            {
                // 1. Atomically hide old-edge strip immediately (no lingering old strip while workspace flips)
                StopDwmSlide();
                _displayChangeDebounce.Stop();
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    NativeMethods.SetWindowPos(
                        hwnd, IntPtr.Zero, 0, 0, 0, 0,
                        NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER |
                        NativeMethods.SWP_NOACTIVATE | SWP_HIDEWINDOW);
                }
                Visibility = Visibility.Hidden;

                // 2. Flip mode IMMEDIATELY on click (NEVER call UnregisterAppBar/ABM_REMOVE here —
                //    updating the existing AppBar directly via ABM_SETPOS moves ABE_LEFT <-> ABE_TOP
                //    in ONE atomic work-area transition so maximized apps NEVER twitch through full-screen!)
                if (onModeFlipped != null) onModeFlipped();
                _lastAppliedTopMode = _settings.IsTopMode;

                if (!_settings.Enabled)
                {
                    return;
                }

                // 3. Rebuild new-edge geometry, single-step atomic AppBar, offline blurred wallpaper, and cards while hidden
                UpdateGeometryAndBackdrop();
                RefreshCardsInternal(false, false);
                UpdateLayout();

                // 4. Immediately snap active app window directly to the target post-switch full-screen proportion
                if (onLayoutUpdated != null) onLayoutUpdated();

                // 5. Slide the new-edge strip smoothly into place
                if (!_settings.AutoHideStrip)
                {
                    PlayShowAnimation();
                }
                else
                {
                    Visibility = Visibility.Visible;
                    ApplyStripRevealState(false, false);
                }
            }
            finally
            {
                _isSwitchingMode = false;
            }
        }

        public void ApplySettingsUpdate(bool playEnterAnim)
        {
            if (!_settings.Enabled || _isExiting)
            {
                StopDwmSlide();
                _displayChangeDebounce.Stop();
                _isClosingAnimated = false;
                _isRevealed = false;
                Visibility = Visibility.Hidden;
                UnregisterAppBar();
                return;
            }

            bool modeChanged = (_lastAppliedTopMode != _settings.IsTopMode);
            if (modeChanged)
            {
                // Hide strip first WITHOUT calling UnregisterAppBar so AppBar switches edge in one atomic step!
                StopDwmSlide();
                Visibility = Visibility.Hidden;
                _lastAppliedTopMode = _settings.IsTopMode;
                playEnterAnim = true;
            }

            UpdateGeometryAndBackdrop();
            if (!_settings.AutoHideStrip && playEnterAnim)
            {
                RefreshCardsInternal(false, false);
                UpdateLayout();
                PlayShowAnimation();
            }
            else
            {
                Visibility = Visibility.Visible;
                RefreshCardsInternal(false, true);
                if (!_settings.AutoHideStrip)
                {
                    ApplyStripRevealState(true, false);
                }
            }
        }

        public void ApplySettingsUpdate()
        {
            ApplySettingsUpdate(false);
        }

        public void RefreshCards(bool animated)
        {
            RefreshCardsInternal(animated, true);
        }

        private void RefreshCardsInternal(bool animated, bool ensureVisible)
        {
            if (!_settings.Enabled || _isExiting || _isClosingAnimated)
            {
                if (!_isClosingAnimated && Visibility != Visibility.Hidden)
                {
                    Visibility = Visibility.Hidden;
                }
                return;
            }

            if (ensureVisible && !_isSwitchingMode && Visibility != Visibility.Visible)
            {
                Visibility = Visibility.Visible;
            }
            List<StageGroup> recent = _controller.GetRecentGroupsSnapshot();

            int maxCount = Math.Min(_settings.MaxRecentStages, recent.Count);
            bool topMode = _settings.IsTopMode;

            // Invalidate recycled 3D card pool ONLY when visual geometry parameters change
            if (_poolTopMode != topMode ||
                Math.Abs(_poolTiltAngle - _settings.TiltAngle) > 0.05 ||
                Math.Abs(_poolCornerRadius - _settings.CardCornerRadius) > 0.05)
            {
                _cardPool.Clear();
                _cardPoolStackCount.Clear();
                _launchpadCard = null;
                _poolTopMode = topMode;
                _poolTiltAngle = _settings.TiltAngle;
                _poolCornerRadius = _settings.CardCornerRadius;
            }

            // Launchpad card is an extra slot that NEVER reduces MaxRecentStages!
            int totalSlots = maxCount + 1;
            double cardWidth;
            double cardHeight;
            Rect activeScreen = GetActiveScreenRectDip();
            if (topMode)
            {
                double effTopH = GetAdaptiveTopStripHeightDip(_settings, activeScreen.Height);
                cardHeight = Math.Max(78, effTopH - 22);
                double idealW = cardHeight * 1.54;
                double availW = Math.Max(320, Width - Math.Max(160, Math.Min(220, Width * 0.14)));
                double maxPerCardW = totalSlots > 0 ? (availW / totalSlots) - 12 : idealW;
                cardWidth = Math.Max(96, Math.Min(idealW, maxPerCardW));
            }
            else
            {
                double effStripW = GetAdaptiveStripWidthDip(_settings, activeScreen.Width);
                cardWidth = Math.Max(118, effStripW - 16);
                double idealH = cardWidth * 0.65;
                double headerReserve = Math.Max(148, Math.Min(195, Height * 0.17));
                double availH = Math.Max(260, Height - headerReserve);
                double maxPerCardH = totalSlots > 0 ? (availH / totalSlots) - 10 : idealH;
                cardHeight = Math.Max(62, Math.Min(idealH, maxPerCardH));
            }

            StageGroup active = _controller.ActiveGroup;
            if (active != null && active.Windows.Count > 1)
            {
                _statusBadge.Text = string.Format("台前组 · {0}", active.Windows.Count);
            }
            else
            {
                _statusBadge.Text = recent.Count > 0
                    ? string.Format("台前 · {0}", recent.Count)
                    : "台前调度";
            }

            // Remember previous slot indices so we only animate cards that actually moved or newly entered
            Dictionary<StageGroup, int> prevIndex = new Dictionary<StageGroup, int>();
            for (int i = 0; i < _cardsPanel.Children.Count; i++)
            {
                StageCardControl existing = _cardsPanel.Children[i] as StageCardControl;
                if (existing != null) prevIndex[existing.Group] = i;
            }

            _cardsPanel.Children.Clear();

            for (int i = 0; i < maxCount; i++)
            {
                StageGroup grp = recent[i];
                int curStackCount = grp.NonCompanionCount;
                StageCardControl card;
                int cachedStackCount;

                bool canReuse = _cardPool.TryGetValue(grp, out card) &&
                                _cardPoolStackCount.TryGetValue(grp, out cachedStackCount) &&
                                (cachedStackCount > 1) == (curStackCount > 1) &&
                                cachedStackCount == curStackCount;

                if (canReuse)
                {
                    card.ResetHoverState();
                    card.RefreshContent(cardWidth, cardHeight);
                }
                else
                {
                    card = new StageCardControl(
                        grp,
                        cardWidth,
                        cardHeight,
                        _settings.TiltAngle,
                        _settings.CardCornerRadius,
                        topMode);

                    card.ActivateRequested += delegate(StageGroup g)
                    {
                        _controller.ActivateGroup(g);
                    };
                    card.MergeRequested += delegate(StageGroup g)
                    {
                        _controller.MergeGroupIntoActive(g);
                    };
                    card.UngroupRequested += delegate(StageGroup g)
                    {
                        _controller.UngroupStage(g);
                    };
                    card.CloseRequested += delegate(StageGroup g)
                    {
                        _controller.CloseGroup(g);
                    };

                    _cardPool[grp] = card;
                    _cardPoolStackCount[grp] = curStackCount;
                }

                _cardsPanel.Children.Add(card);

                if (animated)
                {
                    int oldIdx;
                    bool wasInStrip = prevIndex.TryGetValue(grp, out oldIdx);
                    if (!wasInStrip)
                    {
                        card.PlayEntranceAnimation(i == 0, 0);
                    }
                    else if (oldIdx != i)
                    {
                        card.PlayEntranceAnimation(false, 0);
                    }
                }
            }

            // Append dedicated Launchpad card at the end (does NOT count toward MaxRecentStages)
            if (_launchpadCard == null)
            {
                _launchpadCard = new LaunchpadCardControl(
                    cardWidth,
                    cardHeight,
                    _settings.TiltAngle,
                    _settings.CardCornerRadius,
                    topMode);
                _launchpadCard.LaunchpadRequested += delegate
                {
                    Action h = LaunchpadRequested;
                    if (h != null) h();
                };
            }
            else
            {
                _launchpadCard.ResetHoverState();
                _launchpadCard.UpdateSize(cardWidth, cardHeight);
            }
            _cardsPanel.Children.Add(_launchpadCard);

            // Periodically prune closed groups from _cardPool to keep memory bounded
            if (_cardPool.Count > 20)
            {
                HashSet<StageGroup> live = new HashSet<StageGroup>(recent);
                if (active != null) live.Add(active);
                List<StageGroup> stale = new List<StageGroup>();
                foreach (StageGroup g in _cardPool.Keys)
                {
                    if (!live.Contains(g)) stale.Add(g);
                }
                foreach (StageGroup g in stale)
                {
                    _cardPool.Remove(g);
                    _cardPoolStackCount.Remove(g);
                }
            }
        }

        private void OnEmptyAreaMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == _tintOverlay && _settings.ClickEmptyToShowDesktop)
            {
                _controller.ToggleShowDesktop();
            }
        }

        private void OnEdgePollTick(object sender, EventArgs e)
        {
            if (_isExiting || _isClosingAnimated || _isSwitchingMode) return;
            if (!_settings.Enabled || !_settings.AutoHideStrip)
            {
                if (!_isRevealed && _settings.Enabled)
                {
                    ApplyStripRevealState(true, true);
                }
                return;
            }

            NativeMethods.POINT pt;
            if (!NativeMethods.GetCursorPos(out pt)) return;

            double dpiScale = GetDpiScale();
            double cursorX = pt.X / dpiScale;
            double cursorY = pt.Y / dpiScale;
            Rect work = SystemParameters.WorkArea;

            if (_settings.IsTopMode)
            {
                if (!_isRevealed && cursorY <= work.Top + 8.0)
                {
                    ApplyStripRevealState(true, true);
                }
                else if (_isRevealed && cursorY > work.Top + Height + 24.0)
                {
                    ApplyStripRevealState(false, true);
                }
            }
            else
            {
                if (!_isRevealed && cursorX <= work.Left + 8.0)
                {
                    ApplyStripRevealState(true, true);
                }
                else if (_isRevealed && cursorX > work.Left + Width + 24.0)
                {
                    ApplyStripRevealState(false, true);
                }
            }
        }

        private void ApplyStripRevealState(bool reveal, bool animate)
        {
            _isRevealed = reveal;
            bool topMode = _settings.IsTopMode;
            double targetX = (!topMode && !reveal) ? -(Width + 12.0) : 0.0;
            double targetY = (topMode && !reveal) ? -(Height + 12.0) : 0.0;
            double targetOpacity = reveal ? 1.0 : 0.0;
            _containerBorder.IsHitTestVisible = reveal;

            if (!animate)
            {
                _slideTransform.BeginAnimation(TranslateTransform.XProperty, null);
                _slideTransform.BeginAnimation(TranslateTransform.YProperty, null);
                _slideTransform.X = targetX;
                _slideTransform.Y = targetY;
                _containerBorder.BeginAnimation(OpacityProperty, null);
                _containerBorder.Opacity = targetOpacity;
                return;
            }

            Duration dur = TimeSpan.FromMilliseconds(reveal ? 220 : 250);
            CubicEase ease = new CubicEase
            {
                EasingMode = reveal ? EasingMode.EaseOut : EasingMode.EaseIn
            };

            _slideTransform.BeginAnimation(
                TranslateTransform.XProperty,
                new DoubleAnimation(targetX, dur) { EasingFunction = ease });

            _slideTransform.BeginAnimation(
                TranslateTransform.YProperty,
                new DoubleAnimation(targetY, dur) { EasingFunction = ease });

            _containerBorder.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(targetOpacity, dur));
        }

        private static Button CreatePillButton(string text, string tooltip)
        {
            return new Button
            {
                Content = text,
                FontSize = 10,
                FontFamily = new FontFamily("Segoe UI"),
                Foreground = new SolidColorBrush(Color.FromArgb(235, 130, 195, 255)),
                Background = new SolidColorBrush(Color.FromArgb(48, 255, 255, 255)),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(5, 2, 5, 2),
                Cursor = Cursors.Hand,
                ToolTip = tooltip
            };
        }

        private ContextMenu BuildStripContextMenu()
        {
            ContextMenu menu = new ContextMenu();

            MenuItem settingsItem = new MenuItem { Header = "台前调度设置..." };
            settingsItem.Click += delegate { Action h = SettingsRequested; if (h != null) h(); };
            menu.Items.Add(settingsItem);

            MenuItem modeItem = new MenuItem { Header = "切换 左侧 / 顶部 模式" };
            modeItem.Click += delegate { Action h = ModeToggleRequested; if (h != null) h(); };
            menu.Items.Add(modeItem);

            menu.Items.Add(new Separator());

            MenuItem pauseItem = new MenuItem { Header = "暂停台前调度 (恢复底栏与桌面图标)" };
            pauseItem.Click += delegate { Action h = ToggleHotkeyPressed; if (h != null) h(); };
            menu.Items.Add(pauseItem);

            MenuItem exitItem = new MenuItem { Header = "退出台前调度" };
            exitItem.Click += delegate { Action h = ExitRequested; if (h != null) h(); };
            menu.Items.Add(exitItem);

            return menu;
        }

        private double GetDpiScale()
        {
            PresentationSource src = PresentationSource.FromVisual(this);
            if (src != null && src.CompositionTarget != null)
            {
                return src.CompositionTarget.TransformToDevice.M11;
            }
            return StageController.GetPrimaryDpiScale();
        }
    }
}
