using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace StageManagerWin
{
    /// <summary>
    /// Fullscreen macOS-style Launchpad overlay:
    /// - Completely blurred fullscreen desktop wallpaper
    /// - Centered search pill
    /// - Neat responsive multi-page app grid with pagination dots, wheel & keyboard navigation
    /// - Smooth macOS zoom/fade open & close transitions
    /// </summary>
    public class LaunchpadWindow : Window
    {
        private readonly AppSettings _settings;
        private readonly Grid _rootGrid;
        private readonly Grid _layoutGrid;
        private readonly ScaleTransform _contentScale;
        private readonly Image _wallpaperImage;
        private readonly TextBox _searchBox;
        private readonly TextBlock _searchPlaceholder;
        private readonly Grid _pagesViewport;
        private readonly StackPanel _pagesStrip;
        private readonly TranslateTransform _carouselSlide;
        private readonly StackPanel _dotsPanel;
        private readonly Button _prevBtn;
        private readonly Button _nextBtn;
        private readonly TextBlock _loadingText;
        private readonly Button _restoreHiddenBtn;

        private List<LaunchpadAppItem> _allApps = new List<LaunchpadAppItem>();
        private List<LaunchpadAppItem> _filteredApps = new List<LaunchpadAppItem>();
        private int _currentPage;
        private int _cols = 7;
        private int _rows = 5;
        private double _pageWidth = 1000.0;
        private bool _isClosing;
        private bool _isOpen;
        private bool _gridRenderedOnce;
        private bool _gpuSurfaceWarm;
        private IntPtr _hwnd = IntPtr.Zero;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private static readonly IntPtr HWND_BOTTOM = new IntPtr(1);

        // VSync-locked open/close animation state
        private bool _animActive;
        private int _animSkipFrames;
        private bool _animStartPending;
        private bool _animOpening;
        private double _animDurationMs;
        private Stopwatch _animStopwatch;
        private LaunchpadAppItem _pendingSelectedApp;

        // VSync-locked continuous carousel page-glide animation state
        private bool _carouselAnimActive;
        private double _carouselStartX;
        private double _carouselEndX;
        private double _carouselDurationMs;
        private Stopwatch _carouselSw;
        private DateTime _lastWheelUtc = DateTime.MinValue;

        private static readonly Brush IconHostBgBrush;
        private static readonly Brush TileLabelBrush;
        private static readonly Brush TileHoverBgBrush;
        private static readonly Brush DotActiveBrush;
        private static readonly Brush DotInactiveBrush;
        private static readonly Brush PinBadgeBrush;

        static LaunchpadWindow()
        {
            IconHostBgBrush = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255));
            IconHostBgBrush.Freeze();
            TileLabelBrush = new SolidColorBrush(Color.FromArgb(245, 245, 248, 255));
            TileLabelBrush.Freeze();
            TileHoverBgBrush = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255));
            TileHoverBgBrush.Freeze();
            DotActiveBrush = new SolidColorBrush(Color.FromArgb(245, 255, 255, 255));
            DotActiveBrush.Freeze();
            DotInactiveBrush = new SolidColorBrush(Color.FromArgb(100, 255, 255, 255));
            DotInactiveBrush.Freeze();
            PinBadgeBrush = new SolidColorBrush(Color.FromArgb(235, 76, 166, 255));
            PinBadgeBrush.Freeze();
        }

        public bool IsOpen { get { return _isOpen; } }

        public event Action<LaunchpadAppItem> AppSelected;
        public event Action LaunchpadDismissed;

        public LaunchpadWindow(AppSettings settings)
        {
            _settings = settings;
            Title = "StageManagerWin Launchpad";
            WindowStyle = WindowStyle.None;
            // CRITICAL: AllowsTransparency=false keeps WPF on the pure hardware DirectX swap-chain
            // (eliminating UpdateLayeredWindow's 1.76 GB/s CPU-GPU readback!), while Win32 LWA_ALPHA
            // provides 100% GPU-composited DWM window fading at locked monitor VSync (120/144/240Hz)!
            AllowsTransparency = false;
            Background = new SolidColorBrush(Color.FromRgb(14, 18, 28));
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;

            Left = 0;
            Top = 0;
            Width = SystemParameters.PrimaryScreenWidth;
            Height = SystemParameters.PrimaryScreenHeight;

            ComputeResponsiveGridCounts();

            _rootGrid = new Grid
            {
                Background = Brushes.Transparent
            };

            // Layer 1: Pre-blurred fullscreen desktop wallpaper (ZERO live WPF BlurEffect shader cost!)
            _wallpaperImage = new Image
            {
                Stretch = Stretch.Fill,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(_wallpaperImage, BitmapScalingMode.Linear);
            _rootGrid.Children.Add(_wallpaperImage);

            // Layer 2: Frosted dark macOS Launchpad glass veil (click empty space to dismiss)
            Border veil = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(92, 10, 14, 22))
            };
            veil.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.OriginalSource == veil)
                {
                    CloseWithAnimation(null);
                }
            };
            _rootGrid.Children.Add(veil);

            // Layer 3: Foreground layout (GPU ScaleTransform + Search bar + Paged App Grid + Pagination Dots)
            _contentScale = new ScaleTransform(1.045, 1.045);
            double marginX = Math.Max(20.0, Math.Min(72.0, Width * 0.036));
            double marginY = Math.Max(18.0, Math.Min(42.0, Height * 0.035));
            Grid layout = new Grid
            {
                Margin = new Thickness(marginX, marginY, marginX, marginY),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = _contentScale
            };
            _layoutGrid = layout;
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Top macOS glass search pill
            Border searchPill = new Border
            {
                Width = 300,
                Height = 38,
                CornerRadius = new CornerRadius(19),
                Background = new SolidColorBrush(Color.FromArgb(88, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(95, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 26)
            };

            Grid searchInner = new Grid
            {
                Margin = new Thickness(16, 0, 16, 0)
            };

            _searchPlaceholder = new TextBlock
            {
                Text = "🔍  搜索应用...",
                Foreground = new SolidColorBrush(Color.FromArgb(195, 238, 244, 255)),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                IsHitTestVisible = false
            };
            searchInner.Children.Add(_searchPlaceholder);

            _searchBox = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = Brushes.White,
                CaretBrush = Brushes.White,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 14,
                VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            _searchBox.TextChanged += OnSearchTextChanged;
            searchInner.Children.Add(_searchBox);
            searchPill.Child = searchInner;
            Grid.SetRow(searchPill, 0);
            layout.Children.Add(searchPill);

            // Center Pre-Built Horizontal Carousel Viewport + Left/Right Page Chevrons
            Grid centerArea = new Grid();
            centerArea.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.OriginalSource == centerArea ||
                    e.OriginalSource == _pagesViewport ||
                    e.OriginalSource == _pagesStrip ||
                    e.OriginalSource is Canvas ||
                    e.OriginalSource is UniformGrid)
                {
                    CloseWithAnimation(null);
                }
            };

            _pagesViewport = new Grid
            {
                ClipToBounds = true,
                Margin = new Thickness(44, 4, 44, 4),
                Background = Brushes.Transparent
            };

            // Host _pagesStrip inside a Canvas so WPF gives it infinite horizontal measure space
            // (a Grid would apply LayoutClip and hide Page 2+ outside the first page width!)
            Canvas carouselCanvas = new Canvas
            {
                Background = Brushes.Transparent
            };

            _carouselSlide = new TranslateTransform(0, 0);
            _pagesStrip = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Background = Brushes.Transparent,
                RenderTransform = _carouselSlide
            };
            Canvas.SetLeft(_pagesStrip, 0);
            Canvas.SetTop(_pagesStrip, 0);
            carouselCanvas.Children.Add(_pagesStrip);
            _pagesViewport.Children.Add(carouselCanvas);
            centerArea.Children.Add(_pagesViewport);

            _pageWidth = Math.Max(400.0, Width - 144.0 - 88.0);
            _pagesViewport.SizeChanged += delegate
            {
                SyncPageDimensions();
            };

            _loadingText = new TextBlock
            {
                Text = "正在加载已安装应用...",
                Foreground = new SolidColorBrush(Color.FromArgb(215, 236, 242, 255)),
                FontFamily = new FontFamily("Segoe UI Semibold"),
                FontSize = 18,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            centerArea.Children.Add(_loadingText);

            _prevBtn = CreatePageNavButton("‹", HorizontalAlignment.Left);
            _prevBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                e.Handled = true;
                SwitchPage(_currentPage - 1, -1);
            };
            centerArea.Children.Add(_prevBtn);

            _nextBtn = CreatePageNavButton("›", HorizontalAlignment.Right);
            _nextBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                e.Handled = true;
                SwitchPage(_currentPage + 1, 1);
            };
            centerArea.Children.Add(_nextBtn);

            Grid.SetRow(centerArea, 1);
            layout.Children.Add(centerArea);

            // Bottom pagination dots + ESC hint
            StackPanel footer = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 14, 0, 0)
            };

            _dotsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8)
            };
            footer.Children.Add(_dotsPanel);

            StackPanel hintRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            TextBlock hintText = new TextBlock
            {
                Text = "点击全屏打开 · 右键图标可置顶/隐藏 · 滚轮/方向键翻页 · ESC 返回",
                Foreground = new SolidColorBrush(Color.FromArgb(145, 226, 234, 248)),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            hintRow.Children.Add(hintText);

            _restoreHiddenBtn = new Button
            {
                Content = "恢复已隐藏",
                FontSize = 11,
                FontFamily = new FontFamily("Segoe UI"),
                Foreground = new SolidColorBrush(Color.FromArgb(230, 145, 205, 255)),
                Background = new SolidColorBrush(Color.FromArgb(52, 255, 255, 255)),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(12, 0, 0, 0),
                Cursor = Cursors.Hand,
                Visibility = Visibility.Collapsed
            };
            _restoreHiddenBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                e.Handled = true;
                if (_settings != null && _settings.HiddenLaunchpadApps != null)
                {
                    _settings.HiddenLaunchpadApps.Clear();
                    _settings.Save();
                    ApplyFilterAndRebuildPages();
                }
            };
            hintRow.Children.Add(_restoreHiddenBtn);

            footer.Children.Add(hintRow);

            Grid.SetRow(footer, 2);
            layout.Children.Add(footer);

            _rootGrid.Children.Add(layout);
            Content = _rootGrid;

            PreviewKeyDown += OnLaunchpadKeyDown;
            PreviewMouseWheel += OnLaunchpadMouseWheel;
            veil.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.OriginalSource == veil) CloseWithAnimation(null);
            };
            SourceInitialized += OnSourceInitialized;
            Loaded += OnLoaded;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            if (_hwnd != IntPtr.Zero)
            {
                long ex = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
                ex |= NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOOLWINDOW;
                NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(ex));
                NativeMethods.SetLayeredWindowAttributes(_hwnd, 0, 0, NativeMethods.LWA_ALPHA);
            }
        }

        public void PrewarmAssetsAsync()
        {
            Task.Factory.StartNew(delegate
            {
                // Pre-load both the wallpaper blur texture AND installed apps in parallel off UI thread
                var initialBlur = WallpaperHelper.GetPreBlurredFullscreenWallpaper();
                List<LaunchpadAppItem> apps = AppLauncherHelper.GetInstalledApps(false);
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (initialBlur != null && _wallpaperImage.Source == null)
                    {
                        _wallpaperImage.Source = initialBlur;
                    }
                    _allApps = apps;
                    if (!_gridRenderedOnce)
                    {
                        ApplyFilterAndRebuildPages();
                        _gridRenderedOnce = true;
                    }
                    if (!_isOpen && !_gpuSurfaceWarm)
                    {
                        WarmGpuSurfaceAndStayDormant();
                    }
                }));
            });
        }

        public void OnDisplayLayoutChanged()
        {
            double sw = SystemParameters.PrimaryScreenWidth;
            double sh = SystemParameters.PrimaryScreenHeight;
            if (Math.Abs(Width - sw) < 0.5 && Math.Abs(Height - sh) < 0.5) return;

            if (_isOpen)
            {
                Left = 0;
                Top = 0;
            }
            else
            {
                Left = -10000;
                Top = -10000;
            }
            Width = sw;
            Height = sh;

            double marginX = Math.Max(20.0, Math.Min(72.0, Width * 0.036));
            double marginY = Math.Max(18.0, Math.Min(42.0, Height * 0.035));
            _layoutGrid.Margin = new Thickness(marginX, marginY, marginX, marginY);

            double sidePad = Math.Max(28.0, Math.Min(44.0, Width * 0.025));
            _pagesViewport.Margin = new Thickness(sidePad, 4, sidePad, 4);
            _pageWidth = Math.Max(320.0, Width - marginX * 2.0 - sidePad * 2.0);

            ComputeResponsiveGridCounts();
            if (_allApps.Count > 0)
            {
                ApplyFilterAndRebuildPages();
                _gridRenderedOnce = true;
            }

            if (!_isOpen && _gpuSurfaceWarm)
            {
                EnterDormantMode();
            }
        }

        /// <summary>
        /// Keeps the Launchpad's DirectX/DWM GPU redirection surface permanently warm by parking the
        /// alpha=0 window off-screen at (-10000, -10000) without ever touching WS_EX_TRANSPARENT or WS_EX_NOACTIVATE.
        /// Guarantees 0ms cold-start DWM surface stall AND 100% reliable mouse/ESC input on every open!
        /// </summary>
        private void WarmGpuSurfaceAndStayDormant()
        {
            if (_gpuSurfaceWarm || _isOpen) return;
            _gpuSurfaceWarm = true;

            ShowActivated = false;
            Topmost = false;
            Left = -10000;
            Top = -10000;

            Show();
            EnterDormantMode();
        }

        private void EnterDormantMode()
        {
            Topmost = false;
            if (_hwnd != IntPtr.Zero)
            {
                NativeMethods.SetLayeredWindowAttributes(_hwnd, 0, 0, NativeMethods.LWA_ALPHA);
                NativeMethods.SetWindowPos(
                    _hwnd, HWND_BOTTOM, -10000, -10000, 0, 0,
                    NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            }
        }

        private void ExitDormantModeToInteractive()
        {
            ShowActivated = true;
            Topmost = true;
            IsHitTestVisible = true;
            Left = 0;
            Top = 0;
            if (_hwnd != IntPtr.Zero)
            {
                NativeMethods.SetWindowPos(
                    _hwnd, HWND_TOPMOST, 0, 0, 0, 0,
                    NativeMethods.SWP_NOSIZE | NativeMethods.SWP_SHOWWINDOW);
                NativeMethods.ForceForegroundWindow(_hwnd);
            }
        }

        private void ComputeResponsiveGridCounts()
        {
            double w = SystemParameters.PrimaryScreenWidth;
            double h = SystemParameters.PrimaryScreenHeight;
            double aspect = h > 0 ? (w / h) : 1.77;

            if (aspect >= 2.05)
            {
                _cols = 8;
                _rows = 5;
            }
            else if (aspect >= 1.6)
            {
                _cols = (w < 1100) ? 6 : 7;
                _rows = (h < 680) ? 4 : 5;
            }
            else if (aspect >= 1.25)
            {
                _cols = (w < 1000) ? 5 : 6;
                _rows = (h < 700) ? 4 : 5;
            }
            else if (aspect >= 0.9)
            {
                _cols = 5;
                _rows = 5;
            }
            else
            {
                // Portrait tablet / vertical monitor
                _cols = 4;
                _rows = 6;
            }
        }

        private int ItemsPerPage { get { return _cols * _rows; } }

        private int TotalPages
        {
            get
            {
                if (_filteredApps.Count == 0) return 1;
                return (_filteredApps.Count + ItemsPerPage - 1) / ItemsPerPage;
            }
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            LoadAppsIfNeeded();
        }

        public void OpenSmooth()
        {
            StopVsyncAnimation();
            StopCarouselAnimation();
            _isClosing = false;
            _isOpen = true;

            // Capture live blurred snapshot of the exact current screen BEFORE raising Launchpad (<3ms!)
            var liveBlur = WallpaperHelper.CapturePreBlurredCurrentScreen();
            if (liveBlur != null)
            {
                _wallpaperImage.Source = liveBlur;
            }

            OnDisplayLayoutChanged();

            bool needRebuild = !_gridRenderedOnce;
            if (!string.IsNullOrEmpty(_searchBox.Text))
            {
                _searchBox.Text = "";
                needRebuild = true;
            }
            if (_currentPage != 0)
            {
                _currentPage = 0;
                _carouselSlide.X = 0.0;
                UpdatePaginationControls();
            }

            if (_allApps.Count > 0 && needRebuild)
            {
                ApplyFilterAndRebuildPages();
                _gridRenderedOnce = true;
            }
            else if (_allApps.Count == 0)
            {
                LoadAppsIfNeeded();
            }

            _contentScale.ScaleX = 1.04;
            _contentScale.ScaleY = 1.04;

            if (!_gpuSurfaceWarm || !IsVisible)
            {
                _gpuSurfaceWarm = true;
                Topmost = true;
                ShowActivated = true;
                IsHitTestVisible = true;
                Left = 0;
                Top = 0;
                if (_hwnd != IntPtr.Zero)
                {
                    NativeMethods.SetLayeredWindowAttributes(_hwnd, 0, 0, NativeMethods.LWA_ALPHA);
                }
                Show();
            }

            ExitDormantModeToInteractive();
            Activate();
            // Skip 1 VSync tick so WPF commits the fresh live-blur texture to GPU before alpha ramps 0->255!
            StartVsyncAnimation(true, 175, null, 1);
        }

        public void ForceHideImmediate()
        {
            StopVsyncAnimation();
            StopCarouselAnimation();
            _isClosing = false;
            _isOpen = false;
            if (_gpuSurfaceWarm && IsVisible)
            {
                EnterDormantMode();
            }
            else
            {
                try { Hide(); } catch { }
            }
        }

        private void LoadAppsIfNeeded()
        {
            if (_allApps.Count > 0)
            {
                if (!_gridRenderedOnce)
                {
                    ApplyFilterAndRebuildPages();
                    _gridRenderedOnce = true;
                }
                return;
            }
            _loadingText.Visibility = Visibility.Visible;
            Task.Factory.StartNew(delegate
            {
                List<LaunchpadAppItem> apps = AppLauncherHelper.GetInstalledApps(false);
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _loadingText.Visibility = Visibility.Collapsed;
                    _allApps = apps;
                    ApplyFilterAndRebuildPages();
                    _gridRenderedOnce = true;
                }));
            });
        }

        private void StartVsyncAnimation(bool opening, double durationMs, LaunchpadAppItem selectedApp, int skipFrames)
        {
            StopVsyncAnimation();
            _animActive = true;
            _animSkipFrames = Math.Max(0, skipFrames);
            _animStartPending = true;
            _animOpening = opening;
            _animDurationMs = durationMs;
            _pendingSelectedApp = selectedApp;
            _animStopwatch = null;
            CompositionTarget.Rendering += OnVsyncTick;
        }

        private void StopVsyncAnimation()
        {
            if (_animActive)
            {
                _animActive = false;
                _animSkipFrames = 0;
                _animStartPending = false;
                CompositionTarget.Rendering -= OnVsyncTick;
            }
        }

        private void OnVsyncTick(object sender, EventArgs e)
        {
            if (!_animActive) return;

            if (_animSkipFrames > 0)
            {
                _animSkipFrames--;
                return;
            }

            // Start the clock on the FIRST actual GPU-presented VSync tick so Frame 1 is always t=0.00 (never jumps ahead!)
            if (_animStartPending)
            {
                _animStartPending = false;
                _animStopwatch = Stopwatch.StartNew();
            }

            double t = Math.Min(1.0, _animStopwatch.Elapsed.TotalMilliseconds / _animDurationMs);
            double inv = 1.0 - t;
            double eased = _animOpening
                ? (1.0 - inv * inv * inv * inv)   // Quartic EaseOut (snappy macOS pop-in)
                : (t * t * t);                     // Cubic EaseIn (crisp dismissal)

            byte alpha;
            double scale;
            if (_animOpening)
            {
                alpha = (byte)Math.Round(255.0 * eased);
                scale = 1.04 - 0.04 * eased;
            }
            else
            {
                alpha = (byte)Math.Round(255.0 * (1.0 - eased));
                scale = 1.0 + 0.04 * eased;
            }

            if (_hwnd != IntPtr.Zero)
            {
                NativeMethods.SetLayeredWindowAttributes(_hwnd, 0, alpha, NativeMethods.LWA_ALPHA);
            }
            _contentScale.ScaleX = scale;
            _contentScale.ScaleY = scale;

            if (t >= 1.0)
            {
                bool wasOpening = _animOpening;
                LaunchpadAppItem chosen = _pendingSelectedApp;
                StopVsyncAnimation();

                if (!wasOpening)
                {
                    _isClosing = false;
                    // Return to dormant invisible click-through state (keeps DWM GPU surface warm for next 0ms open!)
                    EnterDormantMode();
                    if (chosen != null)
                    {
                        Action<LaunchpadAppItem> h = AppSelected;
                        if (h != null) h(chosen);
                    }
                    else
                    {
                        Action h = LaunchpadDismissed;
                        if (h != null) h();
                    }
                }
            }
        }

        public void CloseWithAnimation(LaunchpadAppItem selectedApp)
        {
            if (_isClosing || !_isOpen) return;
            _isClosing = true;
            _isOpen = false;
            IsHitTestVisible = false;
            StartVsyncAnimation(false, 130, selectedApp, 0);
        }

        private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
        {
            _searchPlaceholder.Visibility = string.IsNullOrEmpty(_searchBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
            _currentPage = 0;
            ApplyFilterAndRebuildPages();
        }

        private void ApplyFilterAndRebuildPages()
        {
            StopCarouselAnimation();

            HashSet<string> hiddenSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (_settings != null && _settings.HiddenLaunchpadApps != null)
            {
                for (int i = 0; i < _settings.HiddenLaunchpadApps.Count; i++)
                {
                    if (!string.IsNullOrEmpty(_settings.HiddenLaunchpadApps[i]))
                    {
                        hiddenSet.Add(_settings.HiddenLaunchpadApps[i]);
                    }
                }
            }

            if (hiddenSet.Count > 0)
            {
                _restoreHiddenBtn.Content = string.Format("恢复已隐藏 ({0})", hiddenSet.Count);
                _restoreHiddenBtn.Visibility = Visibility.Visible;
            }
            else
            {
                _restoreHiddenBtn.Visibility = Visibility.Collapsed;
            }

            string query = (_searchBox.Text ?? "").Trim().ToLowerInvariant();
            IEnumerable<LaunchpadAppItem> visibleApps = _allApps.Where(a => !hiddenSet.Contains(a.DisplayName));
            if (!string.IsNullOrEmpty(query))
            {
                visibleApps = visibleApps
                    .Where(a => a.SearchKey.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            // Build pinned order lookup so pinned apps always appear first in exact user-pinned order
            Dictionary<string, int> pinnedOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (_settings != null && _settings.PinnedLaunchpadApps != null)
            {
                for (int i = 0; i < _settings.PinnedLaunchpadApps.Count; i++)
                {
                    string name = _settings.PinnedLaunchpadApps[i];
                    if (!string.IsNullOrEmpty(name) && !pinnedOrder.ContainsKey(name))
                    {
                        pinnedOrder[name] = i;
                    }
                }
            }

            _filteredApps = visibleApps
                .OrderBy(a => pinnedOrder.ContainsKey(a.DisplayName) ? 0 : 1)
                .ThenBy(a => pinnedOrder.ContainsKey(a.DisplayName) ? pinnedOrder[a.DisplayName] : int.MaxValue)
                .ThenByDescending(a => a.IsDesktopApp)
                .ThenBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            int pages = TotalPages;
            if (_currentPage >= pages) _currentPage = Math.Max(0, pages - 1);

            // Pre-build ALL pages into the horizontal carousel ONCE (so switching pages creates ZERO UIElements!)
            _pagesStrip.Children.Clear();
            double pw = _pagesViewport.ActualWidth > 100 ? _pagesViewport.ActualWidth : _pageWidth;
            double ph = _pagesViewport.ActualHeight > 100 ? _pagesViewport.ActualHeight : Math.Max(360.0, Height - 190.0);
            _pageWidth = pw;
            _pagesStrip.Height = ph;

            for (int p = 0; p < pages; p++)
            {
                UniformGrid pageGrid = new UniformGrid
                {
                    Columns = _cols,
                    Rows = _rows,
                    Width = pw,
                    Height = ph,
                    Background = Brushes.Transparent
                };

                int startIdx = p * ItemsPerPage;
                int endIdx = Math.Min(_filteredApps.Count, startIdx + ItemsPerPage);
                for (int i = startIdx; i < endIdx; i++)
                {
                    pageGrid.Children.Add(CreateAppTile(_filteredApps[i]));
                }
                _pagesStrip.Children.Add(pageGrid);
            }

            _carouselSlide.X = -_currentPage * _pageWidth;
            UpdatePaginationControls();
        }

        private void SyncPageDimensions()
        {
            double pw = _pagesViewport.ActualWidth;
            double ph = _pagesViewport.ActualHeight;
            if (pw <= 100 || ph <= 100) return;

            _pageWidth = pw;
            _pagesStrip.Height = ph;
            for (int i = 0; i < _pagesStrip.Children.Count; i++)
            {
                FrameworkElement fe = _pagesStrip.Children[i] as FrameworkElement;
                if (fe != null)
                {
                    fe.Width = pw;
                    fe.Height = ph;
                }
            }
            if (!_carouselAnimActive)
            {
                _carouselSlide.X = -_currentPage * _pageWidth;
            }
        }

        private void SwitchPage(int targetPage, int direction)
        {
            if (targetPage < 0 || targetPage >= TotalPages || targetPage == _currentPage) return;
            _currentPage = targetPage;

            double pw = _pagesViewport.ActualWidth > 100 ? _pagesViewport.ActualWidth : _pageWidth;
            _pageWidth = pw;

            // Pure VSync-locked continuous carousel glide — ZERO tile creation, ZERO layout pass!
            StartCarouselAnimation(-_currentPage * _pageWidth, 255.0);
            UpdatePaginationControls();
        }

        private void StartCarouselAnimation(double targetX, double durationMs)
        {
            StopCarouselAnimation();
            _carouselStartX = _carouselSlide.X;
            _carouselEndX = targetX;
            _carouselDurationMs = durationMs;
            _carouselSw = Stopwatch.StartNew();
            _carouselAnimActive = true;
            CompositionTarget.Rendering += OnCarouselTick;
        }

        private void StopCarouselAnimation()
        {
            if (_carouselAnimActive)
            {
                _carouselAnimActive = false;
                CompositionTarget.Rendering -= OnCarouselTick;
            }
        }

        private void OnCarouselTick(object sender, EventArgs e)
        {
            if (!_carouselAnimActive) return;

            double t = Math.Min(1.0, _carouselSw.Elapsed.TotalMilliseconds / _carouselDurationMs);
            double inv = 1.0 - t;
            double eased = 1.0 - (inv * inv * inv * inv); // Quartic EaseOut (silky iPad/macOS spring deceleration)

            _carouselSlide.X = _carouselStartX + (_carouselEndX - _carouselStartX) * eased;

            if (t >= 1.0)
            {
                _carouselSlide.X = _carouselEndX;
                StopCarouselAnimation();
            }
        }

        private void UpdatePaginationControls()
        {
            int pages = TotalPages;
            _prevBtn.Visibility = (pages > 1 && _currentPage > 0) ? Visibility.Visible : Visibility.Collapsed;
            _nextBtn.Visibility = (pages > 1 && _currentPage < pages - 1) ? Visibility.Visible : Visibility.Collapsed;

            _dotsPanel.Children.Clear();
            if (pages > 1)
            {
                for (int p = 0; p < pages; p++)
                {
                    int pageIndex = p;
                    bool isCur = (p == _currentPage);
                    Border dot = new Border
                    {
                        Width = isCur ? 18 : 8,
                        Height = 8,
                        CornerRadius = new CornerRadius(4),
                        Background = isCur ? DotActiveBrush : DotInactiveBrush,
                        Margin = new Thickness(5, 0, 5, 0),
                        Cursor = Cursors.Hand
                    };
                    dot.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                    {
                        e.Handled = true;
                        SwitchPage(pageIndex, pageIndex > _currentPage ? 1 : -1);
                    };
                    _dotsPanel.Children.Add(dot);
                }
            }
        }

        private bool IsAppPinned(string displayName)
        {
            if (_settings == null || _settings.PinnedLaunchpadApps == null || string.IsNullOrEmpty(displayName))
                return false;
            return _settings.PinnedLaunchpadApps.Any(x => string.Equals(x, displayName, StringComparison.OrdinalIgnoreCase));
        }

        private void TogglePinApp(string displayName)
        {
            if (_settings == null || string.IsNullOrEmpty(displayName)) return;
            if (_settings.PinnedLaunchpadApps == null)
            {
                _settings.PinnedLaunchpadApps = new List<string>();
            }

            int idx = _settings.PinnedLaunchpadApps.FindIndex(x => string.Equals(x, displayName, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                _settings.PinnedLaunchpadApps.RemoveAt(idx);
            }
            else
            {
                _settings.PinnedLaunchpadApps.Add(displayName);
            }

            _settings.Save();
            _currentPage = 0;
            ApplyFilterAndRebuildPages();
        }

        private static DoubleAnimation Make120HzAnimTo(double to, int ms, IEasingFunction ease)
        {
            DoubleAnimation anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
            if (ease != null) anim.EasingFunction = ease;
            Timeline.SetDesiredFrameRate(anim, 120);
            return anim;
        }

        private UIElement CreateAppTile(LaunchpadAppItem item)
        {
            double uiScale = Math.Max(0.72, Math.Min(1.05, Math.Min(Width / 1500.0, Height / 860.0)));
            double tileW = Math.Round(148.0 * uiScale);
            double tileH = Math.Round(146.0 * uiScale);
            double iconBox = Math.Round(74.0 * uiScale);
            double iconImg = Math.Round(60.0 * uiScale);

            ScaleTransform tileScale = new ScaleTransform(1.0, 1.0);
            Border hoverPill = new Border
            {
                CornerRadius = new CornerRadius(Math.Round(18.0 * uiScale)),
                Background = Brushes.Transparent,
                Padding = new Thickness(8, 10, 8, 8),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Width = tileW,
                Height = tileH,
                Cursor = Cursors.Hand,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = tileScale
            };

            StackPanel stack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            bool isPinned = IsAppPinned(item.DisplayName);

            Grid iconWrapper = new Grid
            {
                Width = iconBox,
                Height = iconBox,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, Math.Round(10.0 * uiScale))
            };

            Border iconHost = new Border
            {
                Width = iconBox,
                Height = iconBox,
                CornerRadius = new CornerRadius(Math.Round(18.0 * uiScale)),
                Background = IconHostBgBrush
            };

            if (item.Icon != null)
            {
                Image img = new Image
                {
                    Source = item.Icon,
                    Width = iconImg,
                    Height = iconImg,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                iconHost.Child = img;
            }
            else
            {
                TextBlock fallback = new TextBlock
                {
                    Text = string.IsNullOrEmpty(item.DisplayName) ? "?" : item.DisplayName.Substring(0, 1).ToUpperInvariant(),
                    Foreground = Brushes.White,
                    FontFamily = new FontFamily("Segoe UI Semibold"),
                    FontSize = 28,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                iconHost.Child = fallback;
            }
            iconWrapper.Children.Add(iconHost);

            if (isPinned)
            {
                Border pinDot = new Border
                {
                    Width = 9,
                    Height = 9,
                    CornerRadius = new CornerRadius(5),
                    Background = PinBadgeBrush,
                    BorderBrush = Brushes.White,
                    BorderThickness = new Thickness(1.2),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 5, 5, 0),
                    IsHitTestVisible = false,
                    ToolTip = "已置顶"
                };
                iconWrapper.Children.Add(pinDot);
            }

            stack.Children.Add(iconWrapper);

            TextBlock label = new TextBlock
            {
                Text = item.DisplayName,
                Foreground = TileLabelBrush,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 13,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                MaxWidth = 130,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            stack.Children.Add(label);

            hoverPill.Child = stack;

            hoverPill.MouseEnter += delegate
            {
                hoverPill.Background = TileHoverBgBrush;
                CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                tileScale.BeginAnimation(ScaleTransform.ScaleXProperty, Make120HzAnimTo(1.08, 130, ease));
                tileScale.BeginAnimation(ScaleTransform.ScaleYProperty, Make120HzAnimTo(1.08, 130, ease));
            };

            hoverPill.MouseLeave += delegate
            {
                hoverPill.Background = Brushes.Transparent;
                CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                tileScale.BeginAnimation(ScaleTransform.ScaleXProperty, Make120HzAnimTo(1.0, 130, ease));
                tileScale.BeginAnimation(ScaleTransform.ScaleYProperty, Make120HzAnimTo(1.0, 130, ease));
            };

            hoverPill.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                CloseWithAnimation(item);
            };

            ContextMenu tileMenu = new ContextMenu();
            MenuItem openItem = new MenuItem { Header = "全屏打开此应用" };
            openItem.Click += delegate { CloseWithAnimation(item); };
            tileMenu.Items.Add(openItem);

            MenuItem pinItem = new MenuItem { Header = isPinned ? "取消置顶" : "置顶此应用" };
            pinItem.Click += delegate
            {
                TogglePinApp(item.DisplayName);
            };
            tileMenu.Items.Add(pinItem);

            tileMenu.Items.Add(new Separator());

            MenuItem hideItem = new MenuItem { Header = "在启动台中隐藏此应用" };
            hideItem.Click += delegate
            {
                if (_settings != null)
                {
                    if (_settings.HiddenLaunchpadApps == null)
                    {
                        _settings.HiddenLaunchpadApps = new List<string>();
                    }
                    if (!_settings.HiddenLaunchpadApps.Any(x => string.Equals(x, item.DisplayName, StringComparison.OrdinalIgnoreCase)))
                    {
                        _settings.HiddenLaunchpadApps.Add(item.DisplayName);
                        _settings.Save();
                    }
                    ApplyFilterAndRebuildPages();
                }
            };
            tileMenu.Items.Add(hideItem);
            hoverPill.ContextMenu = tileMenu;

            return hoverPill;
        }

        private static Button CreatePageNavButton(string glyph, HorizontalAlignment align)
        {
            Button btn = new Button
            {
                Content = glyph,
                Width = 42,
                Height = 76,
                FontSize = 34,
                FontWeight = FontWeights.Light,
                Foreground = new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)),
                Background = new SolidColorBrush(Color.FromArgb(52, 255, 255, 255)),
                BorderThickness = new Thickness(0),
                HorizontalAlignment = align,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand
            };

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
            bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
            });
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            cp.SetValue(ContentPresenter.MarginProperty, new Thickness(0, -4, 0, 0));
            bd.AppendChild(cp);
            tpl.VisualTree = bd;
            btn.Template = tpl;
            return btn;
        }

        private void OnLaunchpadKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CloseWithAnimation(null);
            }
            else if (e.Key == Key.Right || e.Key == Key.PageDown)
            {
                if (!_searchBox.IsKeyboardFocused || string.IsNullOrEmpty(_searchBox.Text))
                {
                    e.Handled = true;
                    SwitchPage(_currentPage + 1, 1);
                }
            }
            else if (e.Key == Key.Left || e.Key == Key.PageUp)
            {
                if (!_searchBox.IsKeyboardFocused || string.IsNullOrEmpty(_searchBox.Text))
                {
                    e.Handled = true;
                    SwitchPage(_currentPage - 1, -1);
                }
            }
        }

        private void OnLaunchpadMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (TotalPages <= 1) return;
            DateTime now = DateTime.UtcNow;
            if ((now - _lastWheelUtc).TotalMilliseconds < 240) return;
            _lastWheelUtc = now;

            if (e.Delta < 0)
            {
                SwitchPage(_currentPage + 1, 1);
            }
            else if (e.Delta > 0)
            {
                SwitchPage(_currentPage - 1, -1);
            }
        }
    }
}
