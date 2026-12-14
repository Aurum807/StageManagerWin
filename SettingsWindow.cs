using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace StageManagerWin
{
    public class SettingsWindow : Window
    {
        private readonly AppSettings _settings;
        private readonly Action<bool> _onSettingsChanged; // bool = layout mode changed

        private readonly CheckBox _chkEnabled;
        private readonly RadioButton _rbLeftMode;
        private readonly RadioButton _rbTopMode;
        private readonly CheckBox _chkFullScreen;
        private readonly CheckBox _chkHideTaskbar;
        private readonly CheckBox _chkHideIcons;
        private readonly CheckBox _chkVirtualDesktop;
        private readonly CheckBox _chkAutoHide;
        private readonly CheckBox _chkAutoAvoid;
        private readonly CheckBox _chkClickDesktop;
        private readonly Slider _sliderTilt;
        private readonly TextBlock _lblTiltVal;
        private readonly Slider _sliderRadius;
        private readonly TextBlock _lblRadiusVal;
        private readonly Slider _sliderBlur;
        private readonly TextBlock _lblBlurVal;
        private readonly Slider _sliderMax;
        private readonly TextBlock _lblMaxVal;

        private bool _syncing;

        public event Action ExitRequested;

        public SettingsWindow(AppSettings settings, Action<bool> onSettingsChanged)
        {
            _settings = settings;
            _onSettingsChanged = onSettingsChanged;

            Title = "台前调度 设置";
            Width = 450;
            Height = 685;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;

            Border outer = new Border
            {
                CornerRadius = new CornerRadius(16),
                Background = new SolidColorBrush(Color.FromArgb(245, 24, 27, 36)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(75, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(12),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 24,
                    ShadowDepth = 6,
                    Opacity = 0.65
                }
            };

            DockPanel root = new DockPanel();

            Border titleBar = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(55, 255, 255, 255)),
                CornerRadius = new CornerRadius(15, 15, 0, 0),
                Padding = new Thickness(16, 12, 12, 12)
            };
            titleBar.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.LeftButton == MouseButtonState.Pressed) DragMove();
            };

            Grid titleGrid = new Grid();
            titleGrid.Children.Add(new TextBlock
            {
                Text = "台前调度 (Stage Manager) 设置",
                Foreground = Brushes.White,
                FontFamily = new FontFamily("Segoe UI Semibold"),
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center
            });

            Button closeBtn = new Button
            {
                Content = "✕",
                Width = 26,
                Height = 26,
                HorizontalAlignment = HorizontalAlignment.Right,
                Foreground = new SolidColorBrush(Color.FromArgb(215, 255, 255, 255)),
                Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            closeBtn.Click += delegate { Hide(); };
            titleGrid.Children.Add(closeBtn);

            titleBar.Child = titleGrid;
            DockPanel.SetDock(titleBar, Dock.Top);
            root.Children.Add(titleBar);

            StackPanel body = new StackPanel
            {
                Margin = new Thickness(20, 14, 20, 16)
            };

            _chkEnabled = CreateOptionCheck("启用台前调度 (快捷键 Ctrl + Alt + S)", _settings.Enabled);
            _chkEnabled.Checked += delegate { Apply(true); };
            _chkEnabled.Unchecked += delegate { Apply(true); };
            body.Children.Add(_chkEnabled);

            // Position mode selector (Left vs Top)
            Border modeCard = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(35, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(45, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 6, 0, 8)
            };
            StackPanel modePanel = new StackPanel();
            modePanel.Children.Add(new TextBlock
            {
                Text = "台前调度位置模式",
                Foreground = new SolidColorBrush(Color.FromArgb(220, 225, 232, 245)),
                FontFamily = new FontFamily("Segoe UI Semibold"),
                FontSize = 12.5,
                Margin = new Thickness(0, 0, 0, 6)
            });

            StackPanel radioRow = new StackPanel { Orientation = Orientation.Horizontal };
            _rbLeftMode = new RadioButton
            {
                Content = "左侧模式 (应用居右)",
                GroupName = "StripPos",
                IsChecked = !_settings.IsTopMode,
                Foreground = Brushes.White,
                FontSize = 12.5,
                Margin = new Thickness(0, 0, 22, 0),
                Cursor = Cursors.Hand
            };
            _rbLeftMode.Checked += delegate { Apply(true); };

            _rbTopMode = new RadioButton
            {
                Content = "顶部模式 (应用居下)",
                GroupName = "StripPos",
                IsChecked = _settings.IsTopMode,
                Foreground = Brushes.White,
                FontSize = 12.5,
                Cursor = Cursors.Hand
            };
            _rbTopMode.Checked += delegate { Apply(true); };

            radioRow.Children.Add(_rbLeftMode);
            radioRow.Children.Add(_rbTopMode);
            modePanel.Children.Add(radioRow);
            modeCard.Child = modePanel;
            body.Children.Add(modeCard);

            _chkFullScreen = CreateOptionCheck("全屏沉浸模式 (占满整个屏幕高度)", _settings.FullScreenMode);
            _chkFullScreen.Checked += delegate { Apply(true); };
            _chkFullScreen.Unchecked += delegate { Apply(true); };
            body.Children.Add(_chkFullScreen);

            _chkHideTaskbar = CreateOptionCheck("运行时隐藏底部任务栏 (暂停或退出自动恢复)", _settings.HideTaskbar);
            _chkHideTaskbar.Checked += delegate { Apply(true); };
            _chkHideTaskbar.Unchecked += delegate { Apply(true); };
            body.Children.Add(_chkHideTaskbar);

            _chkHideIcons = CreateOptionCheck("运行时隐藏桌面图标 (暂停或退出自动恢复)", _settings.HideDesktopIcons);
            _chkHideIcons.Checked += delegate { Apply(true); };
            _chkHideIcons.Unchecked += delegate { Apply(true); };
            body.Children.Add(_chkHideIcons);

            _chkVirtualDesktop = CreateOptionCheck("运行时启用独立虚拟桌面 (退出自动返回原桌面)", _settings.UseVirtualDesktop);
            _chkVirtualDesktop.Checked += delegate { Apply(true); };
            _chkVirtualDesktop.Unchecked += delegate { Apply(true); };
            body.Children.Add(_chkVirtualDesktop);

            _chkAutoHide = CreateOptionCheck("自动隐藏缩略图条 (鼠标贴边呼出)", _settings.AutoHideStrip);
            _chkAutoHide.Checked += delegate { Apply(true); };
            _chkAutoHide.Unchecked += delegate { Apply(true); };
            body.Children.Add(_chkAutoHide);

            _chkAutoAvoid = CreateOptionCheck("非全屏居中排布前台应用，避免被卡片遮挡", _settings.AutoAvoidStrip);
            _chkAutoAvoid.Checked += delegate { Apply(true); };
            _chkAutoAvoid.Unchecked += delegate { Apply(true); };
            body.Children.Add(_chkAutoAvoid);

            _chkClickDesktop = CreateOptionCheck("点击卡片区空白处显示/恢复桌面", _settings.ClickEmptyToShowDesktop);
            _chkClickDesktop.Checked += delegate { Apply(false); };
            _chkClickDesktop.Unchecked += delegate { Apply(false); };
            body.Children.Add(_chkClickDesktop);

            body.Children.Add(new Border
            {
                Height = 1,
                Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                Margin = new Thickness(0, 8, 0, 10)
            });

            body.Children.Add(CreateSliderRow("3D 透视倾斜角度", 0, 28, _settings.TiltAngle, "°", out _sliderTilt, out _lblTiltVal));
            _sliderTilt.ValueChanged += delegate { _lblTiltVal.Text = string.Format("{0:0}°", _sliderTilt.Value); Apply(false); };

            body.Children.Add(CreateSliderRow("卡片圆角大小", 8, 26, _settings.CardCornerRadius, " px", out _sliderRadius, out _lblRadiusVal));
            _sliderRadius.ValueChanged += delegate { _lblRadiusVal.Text = string.Format("{0:0} px", _sliderRadius.Value); Apply(false); };

            body.Children.Add(CreateSliderRow("壁纸背景模糊强度", 0, 44, _settings.WallpaperBlurRadius, " px", out _sliderBlur, out _lblBlurVal));
            _sliderBlur.ValueChanged += delegate { _lblBlurVal.Text = string.Format("{0:0} px", _sliderBlur.Value); Apply(false); };

            body.Children.Add(CreateSliderRow("最多显示后台组数", 3, 7, _settings.MaxRecentStages, " 组", out _sliderMax, out _lblMaxVal));
            _sliderMax.IsSnapToTickEnabled = true;
            _sliderMax.TickFrequency = 1;
            _sliderMax.ValueChanged += delegate { _lblMaxVal.Text = string.Format("{0:0} 组", _sliderMax.Value); Apply(false); };

            Button exitBtn = new Button
            {
                Content = "退出台前调度（恢复底栏、桌面图标与原桌面）",
                Height = 34,
                Margin = new Thickness(0, 8, 0, 0),
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(200, 195, 60, 68)),
                BorderThickness = new Thickness(0),
                FontFamily = new FontFamily("Segoe UI Semibold"),
                FontSize = 12.5,
                Cursor = Cursors.Hand
            };
            exitBtn.Click += delegate
            {
                Action h = ExitRequested;
                if (h != null) h();
            };
            body.Children.Add(exitBtn);

            root.Children.Add(body);
            outer.Child = root;
            Content = outer;

            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                e.Cancel = true;
                Hide();
            };
        }

        public void SyncFromSettings()
        {
            _syncing = true;
            try
            {
                _chkEnabled.IsChecked = _settings.Enabled;
                _rbLeftMode.IsChecked = !_settings.IsTopMode;
                _rbTopMode.IsChecked = _settings.IsTopMode;
                _chkFullScreen.IsChecked = _settings.FullScreenMode;
                _chkHideTaskbar.IsChecked = _settings.HideTaskbar;
                _chkHideIcons.IsChecked = _settings.HideDesktopIcons;
                _chkVirtualDesktop.IsChecked = _settings.UseVirtualDesktop;
                _chkAutoHide.IsChecked = _settings.AutoHideStrip;
                _chkAutoAvoid.IsChecked = _settings.AutoAvoidStrip;
                _chkClickDesktop.IsChecked = _settings.ClickEmptyToShowDesktop;
                _sliderTilt.Value = _settings.TiltAngle;
                _sliderRadius.Value = _settings.CardCornerRadius;
                _sliderBlur.Value = _settings.WallpaperBlurRadius;
                _sliderMax.Value = _settings.MaxRecentStages;
            }
            finally
            {
                _syncing = false;
            }
        }

        private void Apply(bool layoutChanged)
        {
            if (!IsLoaded || _syncing) return;

            _settings.Enabled = _chkEnabled.IsChecked == true;
            _settings.StripPosition = _rbTopMode.IsChecked == true ? "Top" : "Left";
            _settings.FullScreenMode = _chkFullScreen.IsChecked == true;
            _settings.HideTaskbar = _chkHideTaskbar.IsChecked == true;
            _settings.HideDesktopIcons = _chkHideIcons.IsChecked == true;
            _settings.UseVirtualDesktop = _chkVirtualDesktop.IsChecked == true;
            _settings.AutoHideStrip = _chkAutoHide.IsChecked == true;
            _settings.AutoAvoidStrip = _chkAutoAvoid.IsChecked == true;
            _settings.ClickEmptyToShowDesktop = _chkClickDesktop.IsChecked == true;
            _settings.TiltAngle = Math.Round(_sliderTilt.Value, 1);
            _settings.CardCornerRadius = Math.Round(_sliderRadius.Value);
            _settings.WallpaperBlurRadius = Math.Round(_sliderBlur.Value);
            _settings.MaxRecentStages = (int)Math.Round(_sliderMax.Value);
            _settings.Save();

            if (_onSettingsChanged != null)
            {
                _onSettingsChanged(layoutChanged);
            }
        }

        private static CheckBox CreateOptionCheck(string label, bool isChecked)
        {
            return new CheckBox
            {
                Content = label,
                IsChecked = isChecked,
                Foreground = new SolidColorBrush(Color.FromArgb(235, 240, 244, 252)),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12.8,
                Margin = new Thickness(0, 5, 0, 5),
                Cursor = Cursors.Hand
            };
        }

        private static StackPanel CreateSliderRow(
            string label, double min, double max, double val, string suffix,
            out Slider slider, out TextBlock valueLabel)
        {
            StackPanel sp = new StackPanel { Margin = new Thickness(0, 3, 0, 6) };

            Grid top = new Grid { Margin = new Thickness(0, 0, 0, 3) };
            top.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = new SolidColorBrush(Color.FromArgb(220, 225, 232, 245)),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12.2,
                HorizontalAlignment = HorizontalAlignment.Left
            });

            valueLabel = new TextBlock
            {
                Text = string.Format("{0:0}{1}", val, suffix),
                Foreground = new SolidColorBrush(Color.FromArgb(255, 110, 175, 255)),
                FontFamily = new FontFamily("Segoe UI Semibold"),
                FontSize = 12.2,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            top.Children.Add(valueLabel);

            slider = new Slider
            {
                Minimum = min,
                Maximum = max,
                Value = val,
                IsMoveToPointEnabled = true
            };

            sp.Children.Add(top);
            sp.Children.Add(slider);
            return sp;
        }
    }
}
