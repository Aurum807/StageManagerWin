using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace StageManagerWin
{
    public class AppSettings
    {
        public const string FeedbackEmail = "jinchuanjin7@gmail.com";
        public const string GitHubRepoUrl = "https://github.com/Aurum807/StageManagerWin";
        public const string GitHubIssuesUrl = "https://github.com/Aurum807/StageManagerWin/issues";

        public static readonly string[] HotkeyPresets = new string[]
        {
            "Ctrl+Alt+S",
            "Ctrl+Alt+D",
            "Ctrl+Alt+Q",
            "Ctrl+Shift+S",
            "Ctrl+Shift+M"
        };

        public int ConfigVersion { get; set; }
        public bool Enabled { get; set; }
        public bool HasCompletedOnboarding { get; set; }
        public string ToggleHotkeyPreset { get; set; }
        public string StripPosition { get; set; } // "Left" or "Top"
        public bool AutoHideStrip { get; set; }
        public bool AutoAvoidStrip { get; set; }
        public bool ClickEmptyToShowDesktop { get; set; }
        public bool FullScreenMode { get; set; }
        public bool HideTaskbar { get; set; }
        public bool HideDesktopIcons { get; set; }
        public bool UseVirtualDesktop { get; set; }
        public int MaxRecentStages { get; set; }
        public double TiltAngle { get; set; }
        public double StripWidth { get; set; }
        public double TopStripHeight { get; set; }
        public double CardCornerRadius { get; set; }
        public double WallpaperBlurRadius { get; set; }
        public List<string> HiddenLaunchpadApps { get; set; }
        public List<string> PinnedLaunchpadApps { get; set; }

        public bool IsTopMode
        {
            get { return string.Equals(StripPosition, "Top", StringComparison.OrdinalIgnoreCase); }
        }

        public AppSettings()
        {
            ConfigVersion = 3;
            Enabled = true;
            HasCompletedOnboarding = false;
            ToggleHotkeyPreset = "Ctrl+Alt+S";
            StripPosition = "Left";
            AutoHideStrip = false;
            AutoAvoidStrip = true;
            ClickEmptyToShowDesktop = true;
            FullScreenMode = true;
            HideTaskbar = true;
            HideDesktopIcons = true;
            UseVirtualDesktop = false;
            MaxRecentStages = 5;
            TiltAngle = 15.0;
            StripWidth = 204.0;
            TopStripHeight = 148.0;
            CardCornerRadius = 18.0;
            WallpaperBlurRadius = 26.0;
            HiddenLaunchpadApps = new List<string>();
            PinnedLaunchpadApps = CreateDefaultPinnedApps();
        }

        public static void GetHotkeySpec(string preset, out uint modifiers, out uint vk, out string displayText)
        {
            string p = string.IsNullOrEmpty(preset) ? "Ctrl+Alt+S" : preset.Trim();
            if (string.Equals(p, "Ctrl+Alt+D", StringComparison.OrdinalIgnoreCase))
            {
                modifiers = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT;
                vk = 0x44; // 'D'
                displayText = "Ctrl + Alt + D";
            }
            else if (string.Equals(p, "Ctrl+Alt+Q", StringComparison.OrdinalIgnoreCase))
            {
                modifiers = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT;
                vk = 0x51; // 'Q'
                displayText = "Ctrl + Alt + Q";
            }
            else if (string.Equals(p, "Ctrl+Shift+S", StringComparison.OrdinalIgnoreCase))
            {
                modifiers = NativeMethods.MOD_CONTROL | 0x0004; // MOD_SHIFT
                vk = 0x53; // 'S'
                displayText = "Ctrl + Shift + S";
            }
            else if (string.Equals(p, "Ctrl+Shift+M", StringComparison.OrdinalIgnoreCase))
            {
                modifiers = NativeMethods.MOD_CONTROL | 0x0004; // MOD_SHIFT
                vk = 0x4D; // 'M'
                displayText = "Ctrl + Shift + M";
            }
            else
            {
                modifiers = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT;
                vk = 0x53; // 'S'
                displayText = "Ctrl + Alt + S";
            }
        }

        public string GetHotkeyDisplayText()
        {
            uint mods, vk;
            string text;
            GetHotkeySpec(ToggleHotkeyPreset, out mods, out vk, out text);
            return text;
        }

        public static List<string> CreateDefaultPinnedApps()
        {
            return new List<string>
            {
                "系统设置",
                "文件资源管理器",
                "任务管理器"
            };
        }

        private static string GetSettingsPath()
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "StageManagerWin");
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            return Path.Combine(dir, "settings.json");
        }

        public static AppSettings Load()
        {
            try
            {
                string path = GetSettingsPath();
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    AppSettings loaded = ser.Deserialize<AppSettings>(json);
                    if (loaded != null)
                    {
                        if (loaded.ConfigVersion < 3)
                        {
                            loaded.ConfigVersion = 3;
                            loaded.FullScreenMode = true;
                            loaded.HideTaskbar = true;
                            loaded.HideDesktopIcons = true;
                            loaded.UseVirtualDesktop = false;
                            loaded.Save();
                        }

                        if (string.IsNullOrEmpty(loaded.StripPosition)) loaded.StripPosition = "Left";
                        if (string.IsNullOrEmpty(loaded.ToggleHotkeyPreset)) loaded.ToggleHotkeyPreset = "Ctrl+Alt+S";
                        if (loaded.MaxRecentStages < 3) loaded.MaxRecentStages = 3;
                        if (loaded.MaxRecentStages > 8) loaded.MaxRecentStages = 8;
                        if (loaded.TiltAngle < 0) loaded.TiltAngle = 0;
                        if (loaded.TiltAngle > 30) loaded.TiltAngle = 30;
                        if (loaded.StripWidth < 160) loaded.StripWidth = 160;
                        if (loaded.StripWidth > 260) loaded.StripWidth = 260;
                        if (loaded.TopStripHeight < 120) loaded.TopStripHeight = 120;
                        if (loaded.TopStripHeight > 200) loaded.TopStripHeight = 200;
                        if (loaded.CardCornerRadius < 6) loaded.CardCornerRadius = 6;
                        if (loaded.CardCornerRadius > 28) loaded.CardCornerRadius = 28;
                        if (loaded.WallpaperBlurRadius < 0) loaded.WallpaperBlurRadius = 0;
                        if (loaded.WallpaperBlurRadius > 48) loaded.WallpaperBlurRadius = 48;
                        if (loaded.HiddenLaunchpadApps == null) loaded.HiddenLaunchpadApps = new List<string>();
                        if (loaded.PinnedLaunchpadApps == null)
                        {
                            loaded.PinnedLaunchpadApps = CreateDefaultPinnedApps();
                            loaded.Save();
                        }
                        return loaded;
                    }
                }
            }
            catch
            {
            }
            return new AppSettings();
        }

        public void Save()
        {
            try
            {
                ConfigVersion = 3;
                string path = GetSettingsPath();
                JavaScriptSerializer ser = new JavaScriptSerializer();
                string json = ser.Serialize(this);
                File.WriteAllText(path, json);
            }
            catch
            {
            }
        }
    }
}
