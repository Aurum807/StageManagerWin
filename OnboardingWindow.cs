using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace StageManagerWin
{
    public class OnboardingWindow : Window
    {
        private const int ONBOARD_HOTKEY_ID = 0x4D54;

        private readonly AppSettings _settings;
        private readonly bool _isReplayMode;
        private readonly ComboBox _hotkeyCombo;
        private readonly TextBlock _conflictStatusText;
        private readonly Border _conflictStatusBanner;
        private readonly Button _autoSwitchBtn;
        private readonly Border _actionPromptBox;
        private readonly TextBlock _actionPromptTitle;
        private readonly TextBlock _actionPromptSub;
        private readonly TextBlock _tutorialHotkeyChip;
        private readonly CheckBox _chkSkipNextTime;
        private readonly Button _copyEmailBtn;
        private readonly Border _leftPreviewCard;
        private readonly Border _topPreviewCard;
        private readonly TextBlock _leftPreviewBadge;
        private readonly TextBlock _topPreviewBadge;

        private HwndSource _hwndSource;
        private bool _hotkeyRegistered;
        private bool _hotkeyTriggered;
        private string _recommendedPreset;
        private bool _syncing;

        public bool ActivatedByUser { get; private set; }

        public OnboardingWindow(AppSettings settings, bool isReplayMode)
        {
            _settings = settings;
            _isReplayMode = isReplayMode;

            Title = "StageManagerWin 安装引导与快捷键检测";
            Width = 644;
            Height = Math.Min(790, SystemParameters.WorkArea.Height * 0.92);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;

            FontFamily uiFont = new FontFamily("MiSans, Segoe UI");

            Border outer = new Border
            {
                CornerRadius = new CornerRadius(18),
                Background = new SolidColorBrush(Color.FromArgb(250, 246, 248, 252)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 214, 222, 236)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(12),
                Effect = new DropShadowEffect
                {
                    Color = Color.FromArgb(255, 18, 28, 48),
                    BlurRadius = 26,
                    ShadowDepth = 6,
                    Opacity = 0.24
                }
            };

            DockPanel root = new DockPanel();

            // Title bar
            Border titleBar = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 228, 234, 244)),
                BorderThickness = new Thickness(0, 0, 0, 1),
                CornerRadius = new CornerRadius(17, 17, 0, 0),
                Padding = new Thickness(18, 13, 14, 13)
            };
            titleBar.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.LeftButton == MouseButtonState.Pressed) DragMove();
            };

            Grid titleGrid = new Grid();
            StackPanel titleLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Border badge = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(7),
                Background = new LinearGradientBrush(
                    Color.FromArgb(255, 68, 148, 255),
                    Color.FromArgb(255, 98, 92, 245),
                    45),
                Margin = new Thickness(0, 0, 10, 0),
                Child = new TextBlock
                {
                    Text = "台",
                    Foreground = Brushes.White,
                    FontFamily = uiFont,
                    FontWeight = FontWeights.Bold,
                    FontSize = 13,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            titleLeft.Children.Add(badge);
            titleLeft.Children.Add(new TextBlock
            {
                Text = "欢迎使用 StageManagerWin · 安装与快捷键引导",
                Foreground = new SolidColorBrush(Color.FromArgb(255, 24, 32, 48)),
                FontFamily = uiFont,
                FontWeight = FontWeights.SemiBold,
                FontSize = 14.5,
                VerticalAlignment = VerticalAlignment.Center
            });
            titleGrid.Children.Add(titleLeft);

            Button closeBtn = new Button
            {
                Content = "✕",
                Width = 26,
                Height = 26,
                HorizontalAlignment = HorizontalAlignment.Right,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 86, 98, 118)),
                Background = new SolidColorBrush(Color.FromArgb(255, 238, 242, 248)),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            closeBtn.Click += delegate
            {
                ActivatedByUser = false;
                Close();
            };
            titleGrid.Children.Add(closeBtn);
            titleBar.Child = titleGrid;
            DockPanel.SetDock(titleBar, Dock.Top);
            root.Children.Add(titleBar);

            // Bottom action bar
            Border footer = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 228, 234, 244)),
                BorderThickness = new Thickness(0, 1, 0, 0),
                CornerRadius = new CornerRadius(0, 0, 17, 17),
                Padding = new Thickness(18, 10, 18, 12)
            };
            Grid footerGrid = new Grid();

            _chkSkipNextTime = new CheckBox
            {
                Content = "下次启动不再显示此引导（可在设置中随时重开）",
                IsChecked = true,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 72, 84, 104)),
                FontFamily = uiFont,
                FontSize = 11.8,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                Cursor = Cursors.Hand
            };
            if (_isReplayMode)
            {
                _chkSkipNextTime.Visibility = Visibility.Collapsed;
            }
            footerGrid.Children.Add(_chkSkipNextTime);

            StackPanel footerBtns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };

            Button skipLaunchBtn = CreateSecondaryButton(_isReplayMode ? "完成并返回" : "跳过并直接启动", uiFont);
            skipLaunchBtn.Click += delegate
            {
                CompleteAndStart(false);
            };
            footerBtns.Children.Add(skipLaunchBtn);

            if (!_isReplayMode)
            {
                Button quitBtn = CreateSecondaryButton("退出", uiFont);
                quitBtn.Margin = new Thickness(8, 0, 0, 0);
                quitBtn.Click += delegate
                {
                    ActivatedByUser = false;
                    Close();
                };
                footerBtns.Children.Add(quitBtn);
            }

            footerGrid.Children.Add(footerBtns);
            footer.Child = footerGrid;
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            // Main scrollable body
            ScrollViewer scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            StackPanel body = new StackPanel
            {
                Margin = new Thickness(20, 14, 20, 14)
            };

            // Section 1: Visual Mode Illustrations (Left Mode vs Top Mode on Win11 Default Wallpaper)
            Border previewSection = CreateSectionCard();
            StackPanel pvPanel = new StackPanel();
            pvPanel.Children.Add(CreateSectionTitle("1. 两种台前调度模式示意（点击可直接切换默认模式）", uiFont));

            BitmapSource win11Sharp = LoadWin11DefaultWallpaper(false);
            BitmapSource win11Blurred = LoadWin11DefaultWallpaper(true);

            Grid previewGrid = new Grid();
            previewGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            previewGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            previewGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _leftPreviewCard = BuildModePreviewCard(false, win11Sharp, win11Blurred, uiFont, out _leftPreviewBadge);
            _leftPreviewCard.MouseLeftButtonDown += delegate
            {
                _settings.StripPosition = "Left";
                _settings.Save();
                UpdateModePreviewSelection();
            };
            Grid.SetColumn(_leftPreviewCard, 0);
            previewGrid.Children.Add(_leftPreviewCard);

            _topPreviewCard = BuildModePreviewCard(true, win11Sharp, win11Blurred, uiFont, out _topPreviewBadge);
            _topPreviewCard.MouseLeftButtonDown += delegate
            {
                _settings.StripPosition = "Top";
                _settings.Save();
                UpdateModePreviewSelection();
            };
            Grid.SetColumn(_topPreviewCard, 2);
            previewGrid.Children.Add(_topPreviewCard);

            UpdateModePreviewSelection();
            pvPanel.Children.Add(previewGrid);
            previewSection.Child = pvPanel;
            body.Children.Add(previewSection);

            // Section 2: Bug Feedback & Contact Card
            Border feedbackCard = CreateSectionCard();
            StackPanel fbPanel = new StackPanel();
            fbPanel.Children.Add(CreateSectionTitle("2. Bug 反馈与联系支持", uiFont));
            fbPanel.Children.Add(new TextBlock
            {
                Text = "如在使用过程中遇到任何 Bug、界面异常或功能建议，欢迎发送邮件至下方邮箱，或直接前往 GitHub 提交 Issue（设置面板内也可随时访问）：",
                Foreground = new SolidColorBrush(Color.FromArgb(255, 82, 94, 114)),
                FontFamily = uiFont,
                FontSize = 12.2,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 18,
                Margin = new Thickness(0, 0, 0, 8)
            });

            Grid emailRow = new Grid();
            Border emailBadge = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(255, 236, 244, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 186, 212, 252)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 5, 10, 5),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "✉  " + AppSettings.FeedbackEmail,
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 24, 104, 219)),
                    FontFamily = uiFont,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 12.5
                }
            };
            emailRow.Children.Add(emailBadge);

            StackPanel fbBtns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };

            _copyEmailBtn = CreateSecondaryButton("复制邮箱", uiFont);
            _copyEmailBtn.Click += delegate
            {
                try
                {
                    Clipboard.SetText(AppSettings.FeedbackEmail);
                    _copyEmailBtn.Content = "✓ 已复制";
                    DispatcherTimer reset = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.8) };
                    reset.Tick += delegate
                    {
                        reset.Stop();
                        _copyEmailBtn.Content = "复制邮箱";
                    };
                    reset.Start();
                }
                catch { }
            };
            fbBtns.Children.Add(_copyEmailBtn);

            Button mailBtn = CreateSecondaryButton("发邮件", uiFont);
            mailBtn.Margin = new Thickness(6, 0, 0, 0);
            mailBtn.Click += delegate { OpenUrlSafe("mailto:" + AppSettings.FeedbackEmail + "?subject=StageManagerWin%20Bug%20Feedback"); };
            fbBtns.Children.Add(mailBtn);

            Button ghBtn = CreateAccentButton("GitHub 反馈", uiFont);
            ghBtn.Margin = new Thickness(6, 0, 0, 0);
            ghBtn.Click += delegate { OpenUrlSafe(AppSettings.GitHubIssuesUrl); };
            fbBtns.Children.Add(ghBtn);

            emailRow.Children.Add(fbBtns);
            fbPanel.Children.Add(emailRow);
            feedbackCard.Child = fbPanel;
            body.Children.Add(feedbackCard);

            // Section 3: Shortcut Tutorial Card
            Border tutorialCard = CreateSectionCard();
            StackPanel tutPanel = new StackPanel();
            tutPanel.Children.Add(CreateSectionTitle("3. 快捷键与手势教学", uiFont));

            tutPanel.Children.Add(CreateTutorialRow(_settings.GetHotkeyDisplayText(), "暂停 / 恢复台前调度（暂停时自动恢复底栏与桌面图标）", uiFont, out _tutorialHotkeyChip));
            TextBlock dummy;
            tutPanel.Children.Add(CreateTutorialRow("单击卡片 / Shift+单击", "丝滑切换应用 / 将该应用合并到当前前台组", uiFont, out dummy));
            tutPanel.Children.Add(CreateTutorialRow("末尾「启动台」卡片", "打开全屏启动台（滚轮/← → 翻页，Esc 退出，右键置顶/隐藏）", uiFont, out dummy));
            tutPanel.Children.Add(CreateTutorialRow("卡片栏顶部 ⇄顶 / ⚙", "一键切换左侧或顶部模式、打开设置面板", uiFont, out dummy));

            tutorialCard.Child = tutPanel;
            body.Children.Add(tutorialCard);

            // Section 4: Hotkey Conflict Detection
            Border detectCard = CreateSectionCard();
            StackPanel detPanel = new StackPanel();
            detPanel.Children.Add(CreateSectionTitle("4. 全局快捷键冲突检测", uiFont));

            Grid pickerRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            StackPanel pickerLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            pickerLeft.Children.Add(new TextBlock
            {
                Text = "启动 / 暂停快捷键：",
                Foreground = new SolidColorBrush(Color.FromArgb(255, 42, 52, 68)),
                FontFamily = uiFont,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });

            _hotkeyCombo = new ComboBox
            {
                Width = 152,
                Height = 28,
                FontFamily = uiFont,
                FontSize = 12.5,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _syncing = true;
            for (int i = 0; i < AppSettings.HotkeyPresets.Length; i++)
            {
                uint m, v;
                string disp;
                AppSettings.GetHotkeySpec(AppSettings.HotkeyPresets[i], out m, out v, out disp);
                ComboBoxItem cbi = new ComboBoxItem
                {
                    Content = disp,
                    Tag = AppSettings.HotkeyPresets[i]
                };
                _hotkeyCombo.Items.Add(cbi);
                if (string.Equals(AppSettings.HotkeyPresets[i], _settings.ToggleHotkeyPreset, StringComparison.OrdinalIgnoreCase))
                {
                    _hotkeyCombo.SelectedIndex = i;
                }
            }
            if (_hotkeyCombo.SelectedIndex < 0) _hotkeyCombo.SelectedIndex = 0;
            _syncing = false;
            _hotkeyCombo.SelectionChanged += delegate
            {
                if (_syncing) return;
                ComboBoxItem sel = _hotkeyCombo.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag is string)
                {
                    _settings.ToggleHotkeyPreset = (string)sel.Tag;
                    _settings.Save();
                    RunHotkeyConflictCheck();
                }
            };
            pickerLeft.Children.Add(_hotkeyCombo);
            pickerRow.Children.Add(pickerLeft);

            Button recheckBtn = CreateSecondaryButton("重新检测", uiFont);
            recheckBtn.HorizontalAlignment = HorizontalAlignment.Right;
            recheckBtn.Click += delegate { RunHotkeyConflictCheck(); };
            pickerRow.Children.Add(recheckBtn);
            detPanel.Children.Add(pickerRow);

            _conflictStatusBanner = new Border
            {
                CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(Color.FromArgb(255, 234, 251, 240)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 134, 239, 172)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 8, 12, 8)
            };
            Grid bannerGrid = new Grid();
            _conflictStatusText = new TextBlock
            {
                Text = "正在检测全局快捷键占用状态...",
                Foreground = new SolidColorBrush(Color.FromArgb(255, 21, 106, 54)),
                FontFamily = uiFont,
                FontSize = 12.2,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            bannerGrid.Children.Add(_conflictStatusText);

            _autoSwitchBtn = CreateAccentButton("一键切换推荐键", uiFont);
            _autoSwitchBtn.HorizontalAlignment = HorizontalAlignment.Right;
            _autoSwitchBtn.VerticalAlignment = VerticalAlignment.Center;
            _autoSwitchBtn.Visibility = Visibility.Collapsed;
            _autoSwitchBtn.Click += delegate
            {
                if (!string.IsNullOrEmpty(_recommendedPreset))
                {
                    SelectPreset(_recommendedPreset);
                }
            };
            bannerGrid.Children.Add(_autoSwitchBtn);
            _conflictStatusBanner.Child = bannerGrid;
            detPanel.Children.Add(_conflictStatusBanner);

            detectCard.Child = detPanel;
            body.Children.Add(detectCard);

            // Section 4: Interactive Manual Hotkey Activation Prompt
            _actionPromptBox = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromArgb(255, 235, 243, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 96, 165, 250)),
                BorderThickness = new Thickness(1.5),
                Padding = new Thickness(16, 14, 16, 14),
                Margin = new Thickness(0, 2, 0, 2)
            };
            StackPanel promptPanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            _actionPromptTitle = new TextBlock
            {
                Text = "请手动按下 " + _settings.GetHotkeyDisplayText() + " 启动台前调度",
                Foreground = new SolidColorBrush(Color.FromArgb(255, 29, 78, 216)),
                FontFamily = uiFont,
                FontWeight = FontWeights.Bold,
                FontSize = 15,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center
            };
            _actionPromptSub = new TextBlock
            {
                Text = "手动触发一次快捷键以验证可用性并立即进入台前调度（后续按同一快捷键可随时暂停/恢复）",
                Foreground = new SolidColorBrush(Color.FromArgb(255, 64, 96, 152)),
                FontFamily = uiFont,
                FontSize = 11.8,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 5, 0, 0)
            };
            promptPanel.Children.Add(_actionPromptTitle);
            promptPanel.Children.Add(_actionPromptSub);
            _actionPromptBox.Child = promptPanel;
            body.Children.Add(_actionPromptBox);

            scroller.Content = body;
            root.Children.Add(scroller);

            outer.Child = root;
            Content = outer;

            SourceInitialized += OnSourceInitialized;
            Closed += OnWindowClosed;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            _hwndSource = HwndSource.FromHwnd(hwnd);
            if (_hwndSource != null)
            {
                _hwndSource.AddHook(WndProc);
            }
            RunHotkeyConflictCheck();
        }

        private void OnWindowClosed(object sender, EventArgs e)
        {
            UnregisterTestHotkey();
            if (_hwndSource != null)
            {
                _hwndSource.RemoveHook(WndProc);
                _hwndSource = null;
            }
        }

        private void SelectPreset(string preset)
        {
            _syncing = true;
            for (int i = 0; i < _hotkeyCombo.Items.Count; i++)
            {
                ComboBoxItem cbi = _hotkeyCombo.Items[i] as ComboBoxItem;
                if (cbi != null && string.Equals(cbi.Tag as string, preset, StringComparison.OrdinalIgnoreCase))
                {
                    _hotkeyCombo.SelectedIndex = i;
                    break;
                }
            }
            _syncing = false;
            _settings.ToggleHotkeyPreset = preset;
            _settings.Save();
            RunHotkeyConflictCheck();
        }

        private void UnregisterTestHotkey()
        {
            if (!_hotkeyRegistered) return;
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    NativeMethods.UnregisterHotKey(hwnd, ONBOARD_HOTKEY_ID);
                }
            }
            catch { }
            finally
            {
                _hotkeyRegistered = false;
            }
        }

        private void RunHotkeyConflictCheck()
        {
            if (_hotkeyTriggered) return;

            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            UnregisterTestHotkey();

            uint mods, vk;
            string disp;
            AppSettings.GetHotkeySpec(_settings.ToggleHotkeyPreset, out mods, out vk, out disp);
            _tutorialHotkeyChip.Text = disp;

            bool ok = NativeMethods.RegisterHotKey(hwnd, ONBOARD_HOTKEY_ID, mods | NativeMethods.MOD_NOREPEAT, vk);
            if (ok)
            {
                _hotkeyRegistered = true;
                _recommendedPreset = null;
                _autoSwitchBtn.Visibility = Visibility.Collapsed;
                _conflictStatusBanner.Background = new SolidColorBrush(Color.FromArgb(255, 234, 251, 240));
                _conflictStatusBanner.BorderBrush = new SolidColorBrush(Color.FromArgb(255, 134, 239, 172));
                _conflictStatusText.Foreground = new SolidColorBrush(Color.FromArgb(255, 21, 106, 54));
                _conflictStatusText.Text = string.Format("✓ 检测通过：快捷键 {0} 未被占用，可以正常使用！", disp);

                _actionPromptBox.Background = new SolidColorBrush(Color.FromArgb(255, 235, 243, 255));
                _actionPromptBox.BorderBrush = new SolidColorBrush(Color.FromArgb(255, 96, 165, 250));
                _actionPromptTitle.Foreground = new SolidColorBrush(Color.FromArgb(255, 29, 78, 216));
                _actionPromptSub.Foreground = new SolidColorBrush(Color.FromArgb(255, 64, 96, 152));
                _actionPromptTitle.Text = _isReplayMode
                    ? string.Format("请手动按下 {0} 测试快捷键响应", disp)
                    : string.Format("请现在手动按下 {0} 启动台前调度", disp);
                _actionPromptSub.Text = _isReplayMode
                    ? "按下后立即验证成功并返回设置界面"
                    : "检测到你手动按下该快捷键后，将自动进入台前调度主界面";
            }
            else
            {
                _hotkeyRegistered = false;
                _recommendedPreset = FindAvailablePreset(hwnd, _settings.ToggleHotkeyPreset);

                _conflictStatusBanner.Background = new SolidColorBrush(Color.FromArgb(255, 254, 242, 242));
                _conflictStatusBanner.BorderBrush = new SolidColorBrush(Color.FromArgb(255, 252, 165, 165));
                _conflictStatusText.Foreground = new SolidColorBrush(Color.FromArgb(255, 185, 28, 28));

                if (!string.IsNullOrEmpty(_recommendedPreset))
                {
                    uint rm, rv;
                    string rDisp;
                    AppSettings.GetHotkeySpec(_recommendedPreset, out rm, out rv, out rDisp);
                    _conflictStatusText.Text = string.Format("⚠ 检测到冲突：{0} 已被其他软件占用！", disp);
                    _autoSwitchBtn.Content = "改用 " + rDisp;
                    _autoSwitchBtn.Visibility = Visibility.Visible;
                }
                else
                {
                    _conflictStatusText.Text = string.Format("⚠ 检测到冲突：{0} 已被占用，请关闭冲突软件后点击「重新检测」。", disp);
                    _autoSwitchBtn.Visibility = Visibility.Collapsed;
                }

                _actionPromptBox.Background = new SolidColorBrush(Color.FromArgb(255, 255, 247, 237));
                _actionPromptBox.BorderBrush = new SolidColorBrush(Color.FromArgb(255, 253, 186, 116));
                _actionPromptTitle.Foreground = new SolidColorBrush(Color.FromArgb(255, 194, 65, 12));
                _actionPromptSub.Foreground = new SolidColorBrush(Color.FromArgb(255, 154, 82, 42));
                _actionPromptTitle.Text = "请先解决上方快捷键冲突";
                _actionPromptSub.Text = "切换至无冲突的快捷键后，再手动按下快捷键即可启动台前调度";
            }
        }

        public static string FindAvailablePreset(IntPtr hwnd, string excludePreset)
        {
            if (hwnd == IntPtr.Zero) return null;
            const int PROBE_ID = 0x4D59;
            for (int i = 0; i < AppSettings.HotkeyPresets.Length; i++)
            {
                string cand = AppSettings.HotkeyPresets[i];
                if (string.Equals(cand, excludePreset, StringComparison.OrdinalIgnoreCase)) continue;
                uint m, v;
                string d;
                AppSettings.GetHotkeySpec(cand, out m, out v, out d);
                if (NativeMethods.RegisterHotKey(hwnd, PROBE_ID, m | NativeMethods.MOD_NOREPEAT, v))
                {
                    NativeMethods.UnregisterHotKey(hwnd, PROBE_ID);
                    return cand;
                }
            }
            return null;
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == (int)NativeMethods.WM_HOTKEY && wParam.ToInt32() == ONBOARD_HOTKEY_ID)
            {
                handled = true;
                if (!_hotkeyTriggered)
                {
                    _hotkeyTriggered = true;
                    UnregisterTestHotkey();

                    _actionPromptBox.Background = new SolidColorBrush(Color.FromArgb(255, 230, 250, 238));
                    _actionPromptBox.BorderBrush = new SolidColorBrush(Color.FromArgb(255, 74, 222, 128));
                    _actionPromptTitle.Foreground = new SolidColorBrush(Color.FromArgb(255, 21, 128, 61));
                    _actionPromptSub.Foreground = new SolidColorBrush(Color.FromArgb(255, 34, 116, 68));
                    _actionPromptTitle.Text = _isReplayMode
                        ? "✓ 快捷键测试通过！"
                        : "✓ 快捷键触发成功！正在启动台前调度...";
                    _actionPromptSub.Text = "快捷键工作正常，即将进入体验";

                    DispatcherTimer launchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
                    launchTimer.Tick += delegate
                    {
                        launchTimer.Stop();
                        CompleteAndStart(true);
                    };
                    launchTimer.Start();
                }
            }
            return IntPtr.Zero;
        }

        private void CompleteAndStart(bool triggeredByHotkey)
        {
            UnregisterTestHotkey();
            if (!_isReplayMode && _chkSkipNextTime.IsChecked == true)
            {
                _settings.HasCompletedOnboarding = true;
                _settings.Save();
            }
            else if (!_isReplayMode)
            {
                _settings.HasCompletedOnboarding = false;
                _settings.Save();
            }
            ActivatedByUser = true;
            Close();
        }

        private static Border CreateSectionCard()
        {
            return new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 224, 231, 242)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14, 11, 14, 11),
                Margin = new Thickness(0, 0, 0, 10)
            };
        }

        private static TextBlock CreateSectionTitle(string text, FontFamily font)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 24, 32, 48)),
                FontFamily = font,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13.2,
                Margin = new Thickness(0, 0, 0, 7)
            };
        }

        private static Grid CreateTutorialRow(string keyLabel, string desc, FontFamily font, out TextBlock chipText)
        {
            Grid row = new Grid { Margin = new Thickness(0, 2.5, 0, 2.5) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            chipText = new TextBlock
            {
                Text = keyLabel,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 24, 104, 219)),
                FontFamily = font,
                FontWeight = FontWeights.SemiBold,
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            Border chip = new Border
            {
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromArgb(255, 236, 244, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 198, 218, 248)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 3, 7, 3),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Child = chipText
            };
            Grid.SetColumn(chip, 0);
            row.Children.Add(chip);

            TextBlock descBlock = new TextBlock
            {
                Text = desc,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 62, 74, 94)),
                FontFamily = font,
                FontSize = 11.8,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            Grid.SetColumn(descBlock, 1);
            row.Children.Add(descBlock);

            return row;
        }

        private static Button CreateSecondaryButton(string text, FontFamily font)
        {
            return new Button
            {
                Content = text,
                Padding = new Thickness(10, 5, 10, 5),
                Foreground = new SolidColorBrush(Color.FromArgb(255, 38, 50, 68)),
                Background = new SolidColorBrush(Color.FromArgb(255, 238, 242, 248)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 212, 220, 234)),
                BorderThickness = new Thickness(1),
                FontFamily = font,
                FontSize = 11.8,
                Cursor = Cursors.Hand
            };
        }

        private static Button CreateAccentButton(string text, FontFamily font)
        {
            return new Button
            {
                Content = text,
                Padding = new Thickness(10, 5, 10, 5),
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(255, 37, 99, 235)),
                BorderThickness = new Thickness(0),
                FontFamily = font,
                FontWeight = FontWeights.SemiBold,
                FontSize = 11.8,
                Cursor = Cursors.Hand
            };
        }

        public static void OpenUrlSafe(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });
            }
            catch
            {
            }
        }

        private void UpdateModePreviewSelection()
        {
            bool isTop = _settings.IsTopMode;
            _leftPreviewCard.BorderBrush = new SolidColorBrush(!isTop
                ? Color.FromArgb(255, 37, 99, 235)
                : Color.FromArgb(255, 218, 226, 238));
            _leftPreviewCard.BorderThickness = new Thickness(!isTop ? 1.8 : 1.0);
            _leftPreviewCard.Background = new SolidColorBrush(!isTop
                ? Color.FromArgb(255, 238, 245, 255)
                : Color.FromArgb(255, 248, 250, 253));
            _leftPreviewBadge.Text = !isTop ? "当前默认" : "点击切换";
            _leftPreviewBadge.Foreground = new SolidColorBrush(!isTop
                ? Color.FromArgb(255, 37, 99, 235)
                : Color.FromArgb(255, 118, 130, 150));

            _topPreviewCard.BorderBrush = new SolidColorBrush(isTop
                ? Color.FromArgb(255, 37, 99, 235)
                : Color.FromArgb(255, 218, 226, 238));
            _topPreviewCard.BorderThickness = new Thickness(isTop ? 1.8 : 1.0);
            _topPreviewCard.Background = new SolidColorBrush(isTop
                ? Color.FromArgb(255, 238, 245, 255)
                : Color.FromArgb(255, 248, 250, 253));
            _topPreviewBadge.Text = isTop ? "当前默认" : "点击切换";
            _topPreviewBadge.Foreground = new SolidColorBrush(isTop
                ? Color.FromArgb(255, 37, 99, 235)
                : Color.FromArgb(255, 118, 130, 150));
        }

        private static Border BuildModePreviewCard(
            bool topMode,
            BitmapSource sharpWp,
            BitmapSource blurredWp,
            FontFamily uiFont,
            out TextBlock badgeText)
        {
            Border card = new Border
            {
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(8),
                Cursor = Cursors.Hand
            };

            StackPanel container = new StackPanel();

            // 16:10 Mini Desktop Illustration
            Border screenFrame = new Border
            {
                Height = 148,
                CornerRadius = new CornerRadius(8),
                ClipToBounds = true,
                BorderBrush = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)),
                BorderThickness = new Thickness(1)
            };

            Grid screenCanvas = new Grid();
            screenCanvas.ClipToBounds = true;

            // Layer 1: Windows 11 Default Bloom Wallpaper (fallback to Bloom-style gradient if missing)
            if (sharpWp != null)
            {
                Image bgImg = new Image
                {
                    Source = sharpWp,
                    Stretch = Stretch.UniformToFill
                };
                RenderOptions.SetBitmapScalingMode(bgImg, BitmapScalingMode.HighQuality);
                screenCanvas.Children.Add(bgImg);
            }
            else
            {
                screenCanvas.Background = new LinearGradientBrush(
                    Color.FromArgb(255, 188, 224, 255),
                    Color.FromArgb(255, 42, 108, 218),
                    45);
            }

            // Layer 2: Feathered Blurred Strip Backdrop
            Grid blurLayer = new Grid();
            if (blurredWp != null)
            {
                Image blurImg = new Image
                {
                    Source = blurredWp,
                    Stretch = Stretch.UniformToFill
                };
                RenderOptions.SetBitmapScalingMode(blurImg, BitmapScalingMode.Linear);
                blurLayer.Children.Add(blurImg);
            }
            blurLayer.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(46, 18, 24, 36))
            });

            LinearGradientBrush featherMask = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = topMode ? new Point(0, 1) : new Point(1, 0)
            };
            if (topMode)
            {
                featherMask.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 0.0));
                featherMask.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 0.28));
                featherMask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.42));
            }
            else
            {
                featherMask.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 0.0));
                featherMask.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 0.23));
                featherMask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.35));
            }
            blurLayer.OpacityMask = featherMask;
            screenCanvas.Children.Add(blurLayer);

            // Layer 3: Strip Cards + Foreground Maximized App Window
            Color[] iconColors = new Color[]
            {
                Color.FromArgb(255, 45, 136, 255), // Blue app
                Color.FromArgb(255, 34, 197, 94),  // Green app
                Color.FromArgb(255, 249, 115, 22)  // Orange app
            };

            if (!topMode)
            {
                // Left Mode: Strip on left (24%), App on right (76%)
                Grid layout = new Grid();
                layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(66) });
                layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                StackPanel strip = new StackPanel
                {
                    Orientation = Orientation.Vertical,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                strip.Children.Add(new TextBlock
                {
                    Text = "21:11",
                    Foreground = Brushes.White,
                    FontFamily = uiFont,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 9.5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 4)
                });
                for (int i = 0; i < iconColors.Length; i++)
                {
                    strip.Children.Add(CreateMiniStageCard(44, 24, iconColors[i], false));
                }
                strip.Children.Add(CreateMiniStageCard(44, 22, Colors.Transparent, true));
                Grid.SetColumn(strip, 0);
                layout.Children.Add(strip);

                Border fgApp = CreateMiniForegroundWindow(Color.FromArgb(255, 139, 92, 246), new Thickness(4, 6, 6, 6));
                Grid.SetColumn(fgApp, 1);
                layout.Children.Add(fgApp);

                screenCanvas.Children.Add(layout);
            }
            else
            {
                // Top Mode: Strip on top (30%), App on bottom (70%)
                Grid layout = new Grid();
                layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
                layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

                StackPanel strip = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                strip.Children.Add(new TextBlock
                {
                    Text = "21:11",
                    Foreground = Brushes.White,
                    FontFamily = uiFont,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 9,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 7, 0)
                });
                for (int i = 0; i < iconColors.Length; i++)
                {
                    Border mini = CreateMiniStageCard(42, 26, iconColors[i], false);
                    mini.Margin = new Thickness(3, 0, 3, 0);
                    strip.Children.Add(mini);
                }
                Border lpMini = CreateMiniStageCard(40, 26, Colors.Transparent, true);
                lpMini.Margin = new Thickness(3, 0, 0, 0);
                strip.Children.Add(lpMini);
                Grid.SetRow(strip, 0);
                layout.Children.Add(strip);

                Border fgApp = CreateMiniForegroundWindow(Color.FromArgb(255, 139, 92, 246), new Thickness(6, 3, 6, 6));
                Grid.SetRow(fgApp, 1);
                layout.Children.Add(fgApp);

                screenCanvas.Children.Add(layout);
            }

            screenFrame.Child = screenCanvas;
            container.Children.Add(screenFrame);

            // Caption row below image
            Grid caption = new Grid { Margin = new Thickness(2, 7, 2, 0) };
            caption.Children.Add(new TextBlock
            {
                Text = topMode ? "顶部模式（卡片居上 · 应用居下）" : "左侧模式（卡片居左 · 应用居右）",
                Foreground = new SolidColorBrush(Color.FromArgb(255, 24, 32, 48)),
                FontFamily = uiFont,
                FontWeight = FontWeights.SemiBold,
                FontSize = 11.6,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            });
            badgeText = new TextBlock
            {
                Text = "",
                FontFamily = uiFont,
                FontWeight = FontWeights.SemiBold,
                FontSize = 10.6,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            caption.Children.Add(badgeText);
            container.Children.Add(caption);

            card.Child = container;
            return card;
        }

        private static Border CreateMiniStageCard(double width, double height, Color iconColor, bool isLaunchpad)
        {
            Border card = new Border
            {
                Width = width,
                Height = height,
                CornerRadius = new CornerRadius(5),
                Margin = new Thickness(0, 2.2, 0, 2.2),
                Background = new SolidColorBrush(isLaunchpad
                    ? Color.FromArgb(220, 36, 40, 52)
                    : Color.FromArgb(242, 248, 250, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)),
                BorderThickness = new Thickness(0.8)
            };

            if (isLaunchpad)
            {
                // 3x3 colorful launchpad icon dots centered in card
                System.Windows.Controls.Primitives.UniformGrid ug = new System.Windows.Controls.Primitives.UniformGrid
                {
                    Rows = 3,
                    Columns = 3,
                    Width = 12,
                    Height = 12,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Color[] dots = new Color[]
                {
                    Color.FromArgb(255, 255, 95, 87), Color.FromArgb(255, 255, 189, 46), Color.FromArgb(255, 40, 200, 64),
                    Color.FromArgb(255, 56, 189, 248), Color.FromArgb(255, 99, 102, 241), Color.FromArgb(255, 192, 132, 252),
                    Color.FromArgb(255, 251, 146, 60), Color.FromArgb(255, 52, 211, 153), Color.FromArgb(255, 244, 114, 182)
                };
                for (int i = 0; i < 9; i++)
                {
                    ug.Children.Add(new Border
                    {
                        Width = 2.8,
                        Height = 2.8,
                        CornerRadius = new CornerRadius(0.8),
                        Background = new SolidColorBrush(dots[i])
                    });
                }
                card.Child = ug;
            }
            else
            {
                // Solid-color rounded square block centered in the card as app icon placeholder
                card.Child = new Border
                {
                    Width = 12,
                    Height = 12,
                    CornerRadius = new CornerRadius(3.2),
                    Background = new SolidColorBrush(iconColor),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }
            return card;
        }

        private static Border CreateMiniForegroundWindow(Color appIconColor, Thickness margin)
        {
            Border win = new Border
            {
                Margin = margin,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromArgb(245, 248, 250, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)),
                BorderThickness = new Thickness(1)
            };

            DockPanel dp = new DockPanel();

            // Mini window title bar
            Border titleBar = new Border
            {
                Height = 14,
                CornerRadius = new CornerRadius(5, 5, 0, 0),
                Background = new SolidColorBrush(Color.FromArgb(255, 234, 238, 246)),
                Padding = new Thickness(6, 0, 6, 0)
            };
            StackPanel dots = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            dots.Children.Add(new Border { Width = 4, Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(255, 180, 188, 200)), Margin = new Thickness(2, 0, 0, 0) });
            dots.Children.Add(new Border { Width = 4, Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(255, 180, 188, 200)), Margin = new Thickness(2, 0, 0, 0) });
            dots.Children.Add(new Border { Width = 4, Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(255, 232, 90, 90)), Margin = new Thickness(2, 0, 0, 0) });
            titleBar.Child = dots;
            DockPanel.SetDock(titleBar, Dock.Top);
            dp.Children.Add(titleBar);

            // Centered solid-color app icon block in foreground window
            StackPanel center = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            center.Children.Add(new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(appIconColor),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            center.Children.Add(new Border
            {
                Width = 56,
                Height = 4,
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(Color.FromArgb(255, 212, 220, 234)),
                Margin = new Thickness(0, 7, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            dp.Children.Add(center);

            win.Child = dp;
            return win;
        }

        private static BitmapSource LoadWin11DefaultWallpaper(bool blurred)
        {
            string[] candidates = new string[]
            {
                @"C:\Windows\Web\Wallpaper\Windows\img0.jpg",
                @"C:\Windows\Web\Wallpaper\Windows\img19.jpg"
            };
            string path = null;
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i]))
                {
                    path = candidates[i];
                    break;
                }
            }
            if (string.IsNullOrEmpty(path)) return null;

            try
            {
                int outW = blurred ? 180 : 360;
                int outH = blurred ? 112 : 225;
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (System.Drawing.Image srcImg = System.Drawing.Image.FromStream(fs))
                using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(outW, outH, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    double scale = Math.Max((double)outW / srcImg.Width, (double)outH / srcImg.Height);
                    float srcW = (float)(outW / scale);
                    float srcH = (float)(outH / scale);
                    float srcX = (float)((srcImg.Width - srcW) * 0.5);
                    float srcY = (float)((srcImg.Height - srcH) * 0.5);

                    using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bmp))
                    using (System.Drawing.Imaging.ImageAttributes ia = new System.Drawing.Imaging.ImageAttributes())
                    {
                        ia.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY);
                        g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.DrawImage(
                            srcImg,
                            new System.Drawing.Rectangle(0, 0, outW, outH),
                            srcX, srcY, srcW, srcH,
                            System.Drawing.GraphicsUnit.Pixel,
                            ia);
                    }

                    if (blurred)
                    {
                        ApplyQuickBoxBlur(bmp, 7, 2);
                    }

                    IntPtr hBmp = bmp.GetHbitmap();
                    try
                    {
                        BitmapSource src = Imaging.CreateBitmapSourceFromHBitmap(
                            hBmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        src.Freeze();
                        return src;
                    }
                    finally
                    {
                        NativeMethods.DeleteObject(hBmp);
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        private static void ApplyQuickBoxBlur(System.Drawing.Bitmap bmp, int radius, int passes)
        {
            int w = bmp.Width;
            int h = bmp.Height;
            System.Drawing.Imaging.BitmapData data = bmp.LockBits(
                new System.Drawing.Rectangle(0, 0, w, h),
                System.Drawing.Imaging.ImageLockMode.ReadWrite,
                System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride;
                byte[] src = new byte[stride * h];
                byte[] tmp = new byte[stride * h];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, src, 0, src.Length);
                int div = radius * 2 + 1;
                for (int p = 0; p < passes; p++)
                {
                    for (int y = 0; y < h; y++)
                    {
                        int row = y * stride;
                        int rS = 0, gS = 0, bS = 0;
                        for (int k = -radius; k <= radius; k++)
                        {
                            int sx = k < 0 ? 0 : (k >= w ? w - 1 : k);
                            int idx = row + sx * 4;
                            bS += src[idx]; gS += src[idx + 1]; rS += src[idx + 2];
                        }
                        for (int x = 0; x < w; x++)
                        {
                            int d = row + x * 4;
                            tmp[d] = (byte)(bS / div); tmp[d + 1] = (byte)(gS / div); tmp[d + 2] = (byte)(rS / div); tmp[d + 3] = 255;
                            int rx = x - radius; if (rx < 0) rx = 0;
                            int ax = x + radius + 1; if (ax >= w) ax = w - 1;
                            bS += src[row + ax * 4] - src[row + rx * 4];
                            gS += src[row + ax * 4 + 1] - src[row + rx * 4 + 1];
                            rS += src[row + ax * 4 + 2] - src[row + rx * 4 + 2];
                        }
                    }
                    for (int x = 0; x < w; x++)
                    {
                        int col = x * 4;
                        int rS = 0, gS = 0, bS = 0;
                        for (int k = -radius; k <= radius; k++)
                        {
                            int sy = k < 0 ? 0 : (k >= h ? h - 1 : k);
                            int idx = sy * stride + col;
                            bS += tmp[idx]; gS += tmp[idx + 1]; rS += tmp[idx + 2];
                        }
                        for (int y = 0; y < h; y++)
                        {
                            int d = y * stride + col;
                            src[d] = (byte)(bS / div); src[d + 1] = (byte)(gS / div); src[d + 2] = (byte)(rS / div); src[d + 3] = 255;
                            int ry = y - radius; if (ry < 0) ry = 0;
                            int ay = y + radius + 1; if (ay >= h) ay = h - 1;
                            bS += tmp[ay * stride + col] - tmp[ry * stride + col];
                            gS += tmp[ay * stride + col + 1] - tmp[ry * stride + col + 1];
                            rS += tmp[ay * stride + col + 2] - tmp[ry * stride + col + 2];
                        }
                    }
                }
                System.Runtime.InteropServices.Marshal.Copy(src, 0, data.Scan0, src.Length);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }
    }
}
