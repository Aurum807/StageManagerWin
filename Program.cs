using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows;
using Forms = System.Windows.Forms;

namespace StageManagerWin
{
    public class Program
    {
        private static Mutex _singleInstanceMutex;
        private static Forms.NotifyIcon _trayIcon;
        private static DesktopEnvironmentManager _desktopEnv;
        private static StageController _controller;
        private static StageStripWindow _stripWindow;
        private static LaunchpadWindow _launchpadWindow;
        private static SettingsWindow _settingsWindow;
        private static AppSettings _settings;
        private static Application _app;
        private static Forms.ToolStripMenuItem _toggleMenuItem;
        private static Forms.ToolStripMenuItem _modeMenuItem;
        private static bool _isShuttingDown;

        private static void LogError(string context, Exception ex)
        {
            try
            {
                string dir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "StageManagerWin");
                if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);
                string logPath = System.IO.Path.Combine(dir, "error.log");
                System.IO.File.AppendAllText(logPath,
                    string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}: {2}\r\n\r\n", DateTime.Now, context, ex));
            }
            catch { }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            if (args != null && args.Length > 0)
            {
                if (string.Equals(args[0], "--restore", StringComparison.OrdinalIgnoreCase))
                {
                    DesktopEnvironmentManager.ForceRestoreDesktopNow();
                    return;
                }
                if (string.Equals(args[0], "--toggle-icons", StringComparison.OrdinalIgnoreCase))
                {
                    DesktopEnvironmentManager.ToggleDesktopIconsOnce();
                    return;
                }
            }

            try
            {
                RunApp();
            }
            catch (Exception ex)
            {
                LogError("Main", ex);
                MessageBox.Show("台前调度启动失败:\n" + ex.Message, "StageManagerWin 错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static void RunApp()
        {
            bool createdNew;
            _singleInstanceMutex = new Mutex(true, "StageManagerWin_SingleInstance_Mutex", out createdNew);
            if (!createdNew)
            {
                MessageBox.Show("台前调度 (StageManagerWin) 已在后台运行，请查看系统托盘图标。", "台前调度", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _app = new Application();
            _app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            _app.DispatcherUnhandledException += delegate(object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
            {
                LogError("DispatcherUnhandledException", e.Exception);
                e.Handled = true;
            };

            _settings = AppSettings.Load();
            if (!_settings.HasCompletedOnboarding)
            {
                OnboardingWindow onboarding = new OnboardingWindow(_settings, false);
                onboarding.ShowDialog();
                if (!onboarding.ActivatedByUser)
                {
                    Cleanup();
                    return;
                }
            }

            _settings.Enabled = true; // Launching the exe always enters Stage Manager immediately
            _settings.Save();
            _desktopEnv = new DesktopEnvironmentManager();
            _desktopEnv.ApplyImmersiveState(_settings);

            _controller = new StageController(_settings, _app.Dispatcher);
            _stripWindow = new StageStripWindow(_controller, _settings);

            _stripWindow.ToggleHotkeyPressed += ToggleStageManager;
            _stripWindow.ModeToggleRequested += ToggleStripMode;
            _stripWindow.SettingsRequested += OpenSettings;
            _stripWindow.ExitRequested += GracefulAnimatedExit;
            _stripWindow.DisplayLayoutChanged += delegate
            {
                _controller.ReapplyActiveLayout();
                if (_launchpadWindow != null) _launchpadWindow.OnDisplayLayoutChanged();
            };
            _stripWindow.LaunchpadRequested += OpenLaunchpad;

            SetupTrayIcon(_app);

            _stripWindow.Show();
            _controller.Start();
            AppLauncherHelper.PrewarmAsync();
            EnsureLaunchpadPrewarmed();

            _app.SessionEnding += delegate
            {
                Cleanup();
            };

            _app.Exit += delegate
            {
                Cleanup();
            };

            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                LogError("UnhandledException", e.ExceptionObject as Exception);
                Cleanup();
            };

            _app.Run();
        }

        private static void SetupTrayIcon(Application app)
        {
            _trayIcon = new Forms.NotifyIcon();
            _trayIcon.Icon = CreateStageManagerIcon(_settings.Enabled);
            _trayIcon.Text = "台前调度 (Stage Manager)";
            _trayIcon.Visible = true;

            Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();

            _toggleMenuItem = new Forms.ToolStripMenuItem();
            _toggleMenuItem.Click += delegate
            {
                app.Dispatcher.BeginInvoke(new Action(ToggleStageManager));
            };
            menu.Items.Add(_toggleMenuItem);

            _modeMenuItem = new Forms.ToolStripMenuItem();
            _modeMenuItem.Click += delegate
            {
                app.Dispatcher.BeginInvoke(new Action(ToggleStripMode));
            };
            menu.Items.Add(_modeMenuItem);

            UpdateMenuTexts();

            Forms.ToolStripMenuItem restoreAllItem = new Forms.ToolStripMenuItem("恢复所有最小化窗口");
            restoreAllItem.Click += delegate
            {
                app.Dispatcher.BeginInvoke(new Action(delegate
                {
                    _controller.RestoreAllManagedWindows();
                }));
            };
            menu.Items.Add(restoreAllItem);

            Forms.ToolStripMenuItem settingsItem = new Forms.ToolStripMenuItem("台前调度设置...");
            settingsItem.Click += delegate
            {
                app.Dispatcher.BeginInvoke(new Action(OpenSettings));
            };
            menu.Items.Add(settingsItem);

            menu.Items.Add(new Forms.ToolStripSeparator());

            Forms.ToolStripMenuItem exitItem = new Forms.ToolStripMenuItem("退出台前调度");
            exitItem.Click += delegate
            {
                app.Dispatcher.BeginInvoke(new Action(GracefulAnimatedExit));
            };
            menu.Items.Add(exitItem);

            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.MouseClick += delegate(object s, Forms.MouseEventArgs e)
            {
                if (e.Button == Forms.MouseButtons.Left)
                {
                    app.Dispatcher.BeginInvoke(new Action(OpenSettings));
                }
            };
        }

        private static void EnsureLaunchpadPrewarmed()
        {
            if (_launchpadWindow != null) return;
            LaunchpadWindow lp = new LaunchpadWindow(_settings);
            lp.LaunchpadDismissed += delegate
            {
                // Live-screen blur fades out directly back to the untouched card strip & active app!
            };
            lp.AppSelected += delegate(LaunchpadAppItem item)
            {
                if (item != null)
                {
                    _controller.ExpectLaunchedAppFullscreen(10);
                    AppLauncherHelper.LaunchApp(item);
                }
            };
            lp.PrewarmAssetsAsync();
            _launchpadWindow = lp;
        }

        private static void OpenLaunchpad()
        {
            if (!_settings.Enabled) return;
            EnsureLaunchpadPrewarmed();
            if (_launchpadWindow.IsOpen) return;

            // Keep the Stage Manager card strip untouched — Launchpad blurs the live current screen directly!
            _launchpadWindow.OpenSmooth();
        }

        private static void GracefulAnimatedExit()
        {
            if (_isShuttingDown) return;
            _isShuttingDown = true;

            if (_launchpadWindow != null)
            {
                try { _launchpadWindow.Close(); } catch { }
                _launchpadWindow = null;
            }
            if (_stripWindow != null)
            {
                _stripWindow.PrepareForExit();
                if (_stripWindow.Visibility == Visibility.Visible)
                {
                    _stripWindow.PlayHideAnimation(delegate
                    {
                        _app.Shutdown();
                    });
                    return;
                }
            }
            _app.Shutdown();
        }

        private static void ToggleStageManager()
        {
            if (_launchpadWindow != null && _launchpadWindow.IsOpen)
            {
                _launchpadWindow.ForceHideImmediate();
            }
            bool next = !_settings.Enabled;
            _settings.Enabled = next;
            _settings.Save();

            if (!next)
            {
                // Play smooth exit slide animation BEFORE hiding strip and restoring desktop!
                _stripWindow.PlayHideAnimation(delegate
                {
                    _stripWindow.ApplySettingsUpdate(false);
                    _desktopEnv.ApplyImmersiveState(_settings);
                    _controller.SetEnabled(false);
                    UpdateMenuTexts();
                    if (_trayIcon != null) _trayIcon.Icon = CreateStageManagerIcon(false);
                    if (_settingsWindow != null && _settingsWindow.IsVisible) _settingsWindow.SyncFromSettings();
                });
            }
            else
            {
                _desktopEnv.ApplyImmersiveState(_settings);
                _controller.SetEnabled(true);
                _stripWindow.ApplySettingsUpdate(true);
                UpdateMenuTexts();
                if (_trayIcon != null) _trayIcon.Icon = CreateStageManagerIcon(true);
                if (_settingsWindow != null && _settingsWindow.IsVisible) _settingsWindow.SyncFromSettings();
            }
        }

        private static void ToggleStripMode()
        {
            if (_stripWindow == null) return;
            _stripWindow.SwitchModeSmooth(
                delegate
                {
                    _settings.StripPosition = _settings.IsTopMode ? "Left" : "Top";
                    _settings.Save();
                },
                delegate
                {
                    _controller.ReapplyActiveLayout();
                    UpdateMenuTexts();
                    if (_settingsWindow != null && _settingsWindow.IsVisible)
                    {
                        _settingsWindow.SyncFromSettings();
                    }
                });
        }

        private static void OpenSettings()
        {
            if (_settingsWindow == null)
            {
                bool lastEnabled = _settings.Enabled;
                _settingsWindow = new SettingsWindow(_settings, delegate(bool layoutChanged)
                {
                    if (_settings.Enabled != lastEnabled)
                    {
                        lastEnabled = _settings.Enabled;
                        _desktopEnv.ApplyImmersiveState(_settings);
                        _controller.SetEnabled(_settings.Enabled);
                    }
                    else if (layoutChanged)
                    {
                        _desktopEnv.ApplyImmersiveState(_settings);
                    }
                    _stripWindow.ApplySettingsUpdate();
                    if (layoutChanged)
                    {
                        _controller.ReapplyActiveLayout();
                    }
                    UpdateMenuTexts();
                    if (_trayIcon != null)
                    {
                        _trayIcon.Icon = CreateStageManagerIcon(_settings.Enabled);
                    }
                });
                _settingsWindow.ExitRequested += GracefulAnimatedExit;
                _settingsWindow.HotkeyChangeRequested += delegate
                {
                    bool ok = _stripWindow != null && _stripWindow.ReRegisterGlobalHotkey();
                    UpdateMenuTexts();
                    return ok;
                };
                _settingsWindow.OnboardingRequested += delegate
                {
                    if (_stripWindow != null) _stripWindow.SuspendGlobalHotkey();
                    try
                    {
                        OnboardingWindow guide = new OnboardingWindow(_settings, true);
                        guide.ShowDialog();
                    }
                    finally
                    {
                        if (_stripWindow != null) _stripWindow.ReRegisterGlobalHotkey();
                        UpdateMenuTexts();
                        if (_settingsWindow != null) _settingsWindow.SyncFromSettings();
                    }
                };
            }
            _settingsWindow.SyncFromSettings();
            _settingsWindow.Show();
            _settingsWindow.Activate();
        }

        private static void UpdateMenuTexts()
        {
            if (_toggleMenuItem != null)
            {
                string hk = _settings.GetHotkeyDisplayText();
                _toggleMenuItem.Text = _settings.Enabled
                    ? string.Format("✓ 台前调度已开启 ({0} 暂停)", hk)
                    : string.Format("○ 台前调度已暂停 ({0} 开启)", hk);
            }
            if (_modeMenuItem != null)
            {
                _modeMenuItem.Text = _settings.IsTopMode
                    ? "切换到 左侧模式 (当前: 顶部模式)"
                    : "切换到 顶部模式 (当前: 左侧模式)";
            }
        }

        private static Icon CreateStageManagerIcon(bool active)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                Color accent = active ? Color.FromArgb(255, 88, 166, 255) : Color.FromArgb(190, 150, 158, 170);
                using (SolidBrush br = new SolidBrush(accent))
                {
                    FillRoundedRect(g, br, 2, 4, 7, 6, 2);
                    FillRoundedRect(g, br, 2, 13, 7, 6, 2);
                    FillRoundedRect(g, br, 2, 22, 7, 6, 2);
                    FillRoundedRect(g, br, 12, 5, 18, 22, 4);
                }

                IntPtr hIcon = bmp.GetHicon();
                return Icon.FromHandle(hIcon);
            }
        }

        private static void FillRoundedRect(Graphics g, Brush brush, float x, float y, float w, float h, float r)
        {
            using (GraphicsPath path = new GraphicsPath())
            {
                float d = r * 2;
                path.AddArc(x, y, d, d, 180, 90);
                path.AddArc(x + w - d, y, d, d, 270, 90);
                path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
                path.AddArc(x, y + h - d, d, d, 90, 90);
                path.CloseFigure();
                g.FillPath(brush, path);
            }
        }

        private static void Cleanup()
        {
            try
            {
                if (_stripWindow != null) _stripWindow.UnregisterGlobalHotkey();
            }
            catch { }

            try
            {
                if (_desktopEnv != null) _desktopEnv.Dispose();
            }
            catch { }

            try
            {
                if (_controller != null) _controller.Dispose();
            }
            catch { }

            try
            {
                if (_trayIcon != null)
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                }
            }
            catch { }

            try
            {
                if (_singleInstanceMutex != null)
                {
                    _singleInstanceMutex.ReleaseMutex();
                    _singleInstanceMutex.Dispose();
                }
            }
            catch { }
        }
    }
}
