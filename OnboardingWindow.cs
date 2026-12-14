using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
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
            Width = 576;
            Height = Math.Min(690, SystemParameters.WorkArea.Height * 0.92);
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
                Background = new SolidColorBrush(Color.FromArgb(248, 22, 25, 34)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(12),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 26,
                    ShadowDepth = 6,
                    Opacity = 0.68
                }
            };

            DockPanel root = new DockPanel();

            // Title bar
            Border titleBar = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(42, 255, 255, 255)),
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
                Foreground = Brushes.White,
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
                Foreground = new SolidColorBrush(Color.FromArgb(210, 255, 255, 255)),
                Background = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255)),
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
                Background = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)),
                CornerRadius = new CornerRadius(0, 0, 17, 17),
                Padding = new Thickness(18, 10, 18, 12)
            };
            Grid footerGrid = new Grid();

            _chkSkipNextTime = new CheckBox
            {
                Content = "下次启动不再显示此引导（可在设置中随时重开）",
                IsChecked = true,
                Foreground = new SolidColorBrush(Color.FromArgb(205, 218, 226, 240)),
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

            // Section 1: Bug Feedback & Contact Card
            Border feedbackCard = CreateSectionCard();
            StackPanel fbPanel = new StackPanel();
            fbPanel.Children.Add(CreateSectionTitle("1. Bug 反馈与联系支持", uiFont));
            fbPanel.Children.Add(new TextBlock
            {
                Text = "如在使用过程中遇到任何 Bug、界面异常或功能建议，欢迎发送邮件至下方邮箱，或直接前往 GitHub 提交 Issue（设置面板内也可随时访问）：",
                Foreground = new SolidColorBrush(Color.FromArgb(215, 218, 226, 240)),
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
                Background = new SolidColorBrush(Color.FromArgb(48, 88, 166, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, 120, 185, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 5, 10, 5),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "✉  " + AppSettings.FeedbackEmail,
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 168, 214, 255)),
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

            // Section 2: Shortcut Tutorial Card
            Border tutorialCard = CreateSectionCard();
            StackPanel tutPanel = new StackPanel();
            tutPanel.Children.Add(CreateSectionTitle("2. 快捷键与手势教学", uiFont));

            tutPanel.Children.Add(CreateTutorialRow(_settings.GetHotkeyDisplayText(), "暂停 / 恢复台前调度（暂停时自动恢复底栏与桌面图标）", uiFont, out _tutorialHotkeyChip));
            TextBlock dummy;
            tutPanel.Children.Add(CreateTutorialRow("单击卡片 / Shift+单击", "丝滑切换应用 / 将该应用合并到当前前台组", uiFont, out dummy));
            tutPanel.Children.Add(CreateTutorialRow("末尾「启动台」卡片", "打开全屏启动台（滚轮/← → 翻页，Esc 退出，右键置顶/隐藏）", uiFont, out dummy));
            tutPanel.Children.Add(CreateTutorialRow("卡片栏顶部 ⇄顶 / ⚙", "一键切换左侧或顶部模式、打开设置面板", uiFont, out dummy));

            tutorialCard.Child = tutPanel;
            body.Children.Add(tutorialCard);

            // Section 3: Hotkey Conflict Detection
            Border detectCard = CreateSectionCard();
            StackPanel detPanel = new StackPanel();
            detPanel.Children.Add(CreateSectionTitle("3. 全局快捷键冲突检测", uiFont));

            Grid pickerRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            StackPanel pickerLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            pickerLeft.Children.Add(new TextBlock
            {
                Text = "启动 / 暂停快捷键：",
                Foreground = new SolidColorBrush(Color.FromArgb(225, 232, 238, 248)),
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
                Background = new SolidColorBrush(Color.FromArgb(40, 70, 200, 120)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(110, 70, 215, 130)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 8, 12, 8)
            };
            Grid bannerGrid = new Grid();
            _conflictStatusText = new TextBlock
            {
                Text = "正在检测全局快捷键占用状态...",
                Foreground = Brushes.White,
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
                Background = new SolidColorBrush(Color.FromArgb(55, 58, 132, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(160, 105, 178, 255)),
                BorderThickness = new Thickness(1.5),
                Padding = new Thickness(16, 14, 16, 14),
                Margin = new Thickness(0, 2, 0, 2)
            };
            StackPanel promptPanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            _actionPromptTitle = new TextBlock
            {
                Text = "请手动按下 " + _settings.GetHotkeyDisplayText() + " 启动台前调度",
                Foreground = Brushes.White,
                FontFamily = uiFont,
                FontWeight = FontWeights.Bold,
                FontSize = 15,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center
            };
            _actionPromptSub = new TextBlock
            {
                Text = "手动触发一次快捷键以验证可用性并立即进入台前调度（后续按同一快捷键可随时暂停/恢复）",
                Foreground = new SolidColorBrush(Color.FromArgb(220, 215, 232, 255)),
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
                _conflictStatusBanner.Background = new SolidColorBrush(Color.FromArgb(44, 52, 199, 89));
                _conflictStatusBanner.BorderBrush = new SolidColorBrush(Color.FromArgb(130, 72, 218, 112));
                _conflictStatusText.Text = string.Format("✓ 检测通过：快捷键 {0} 未被占用，可以正常使用！", disp);

                _actionPromptBox.Background = new SolidColorBrush(Color.FromArgb(58, 58, 132, 255));
                _actionPromptBox.BorderBrush = new SolidColorBrush(Color.FromArgb(170, 108, 182, 255));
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

                _conflictStatusBanner.Background = new SolidColorBrush(Color.FromArgb(52, 235, 78, 66));
                _conflictStatusBanner.BorderBrush = new SolidColorBrush(Color.FromArgb(155, 255, 112, 98));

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

                _actionPromptBox.Background = new SolidColorBrush(Color.FromArgb(40, 235, 145, 52));
                _actionPromptBox.BorderBrush = new SolidColorBrush(Color.FromArgb(145, 255, 178, 86));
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

                    _actionPromptBox.Background = new SolidColorBrush(Color.FromArgb(72, 46, 204, 113));
                    _actionPromptBox.BorderBrush = new SolidColorBrush(Color.FromArgb(190, 96, 235, 152));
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
                Background = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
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
                Foreground = Brushes.White,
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
                Foreground = new SolidColorBrush(Color.FromArgb(255, 166, 214, 255)),
                FontFamily = font,
                FontWeight = FontWeights.SemiBold,
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            Border chip = new Border
            {
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(55, 255, 255, 255)),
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
                Foreground = new SolidColorBrush(Color.FromArgb(220, 224, 232, 245)),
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
                Foreground = new SolidColorBrush(Color.FromArgb(235, 235, 242, 252)),
                Background = new SolidColorBrush(Color.FromArgb(42, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(55, 255, 255, 255)),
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
                Background = new SolidColorBrush(Color.FromArgb(220, 48, 128, 245)),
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
    }
}
