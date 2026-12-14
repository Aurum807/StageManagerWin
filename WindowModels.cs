using System;
using System.Collections.Generic;
using System.Windows.Media.Imaging;

namespace StageManagerWin
{
    public class ManagedWindow
    {
        public IntPtr Handle { get; set; }
        public uint ProcessId { get; set; }
        public string ProcessName { get; set; }
        public string ExePath { get; set; }
        public string Title { get; set; }
        public BitmapSource Thumbnail { get; set; }
        public BitmapSource Icon { get; set; }
        public DateTime LastCaptured { get; set; }
        public bool WasMinimizedByUs { get; set; }
        public bool IsFloatingCompanion { get; set; }
        public int PreferredWidth { get; set; }
        public int PreferredHeight { get; set; }
        public bool IsParkedOffScreen { get; set; }
        public int SavedX { get; set; }
        public int SavedY { get; set; }
        public int SavedW { get; set; }
        public int SavedH { get; set; }
        public bool SavedWasMaximized { get; set; }

        public ManagedWindow()
        {
            ProcessName = string.Empty;
            ExePath = string.Empty;
            Title = string.Empty;
            LastCaptured = DateTime.MinValue;
        }
    }

    public class StageGroup
    {
        public string Id { get; private set; }
        public List<ManagedWindow> Windows { get; private set; }
        public DateTime LastActivated { get; set; }

        public StageGroup()
        {
            Id = Guid.NewGuid().ToString("N");
            Windows = new List<ManagedWindow>();
            LastActivated = DateTime.UtcNow;
        }

        public ManagedWindow PrimaryWindow
        {
            get
            {
                for (int i = 0; i < Windows.Count; i++)
                {
                    if (!Windows[i].IsFloatingCompanion) return Windows[i];
                }
                return Windows.Count > 0 ? Windows[0] : null;
            }
        }

        public int NonCompanionCount
        {
            get
            {
                int c = 0;
                for (int i = 0; i < Windows.Count; i++)
                {
                    if (!Windows[i].IsFloatingCompanion) c++;
                }
                return c;
            }
        }

        public string DisplayTitle
        {
            get
            {
                ManagedWindow primary = PrimaryWindow;
                if (primary == null) return string.Empty;
                int count = NonCompanionCount;
                if (count <= 1)
                {
                    string t = primary.Title;
                    return string.IsNullOrEmpty(t) ? primary.ProcessName : t;
                }
                return string.Format("{0} (+{1})", primary.ProcessName, count - 1);
            }
        }
    }
}
