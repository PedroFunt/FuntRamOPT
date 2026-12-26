using System;
using System.Collections.Generic;
using System.IO;

namespace RamOPT
{
    public class ExceptionMatcher
    {
        private readonly HashSet<string> _names;
        private readonly HashSet<string> _fullPaths;

        public bool IsEmpty { get { return _names.Count == 0 && _fullPaths.Count == 0; } }
        public bool HasPathRules { get { return _fullPaths.Count > 0; } }

        public ExceptionMatcher(IEnumerable<string> rawItems)
        {
            _names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _fullPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (rawItems == null)
                return;

            foreach (string raw in rawItems)
            {
                if (string.IsNullOrEmpty(raw))
                    continue;

                string item = raw.Trim();
                if (item.Length == 0)
                    continue;

                bool looksLikePath = item.IndexOf('\\') >= 0 || item.IndexOf('/') >= 0;
                if (looksLikePath)
                {
                    // Full-path rules stay path-scoped so they don't over-match unrelated executables with the same filename!
                    _fullPaths.Add(item);
                }
                else
                {
                    AddNormalizedName(item);
                }
            }
        }

        private void AddNormalizedName(string item)
        {
            _names.Add(item);
            if (item.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && item.Length > 4)
            {
                _names.Add(item.Substring(0, item.Length - 4));
            }
            else if (!item.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                _names.Add(item + ".exe");
            }
        }

        public bool MatchesName(string processName)
        {
            if (string.IsNullOrEmpty(processName) || _names.Count == 0)
                return false;

            return _names.Contains(processName);
        }

        public bool MatchesPath(string filePath)
        {
            if (string.IsNullOrEmpty(filePath))
                return false;

            if (_fullPaths.Count > 0 && _fullPaths.Contains(filePath))
                return true;

            if (_names.Count > 0)
            {
                try
                {
                    string fileName = Path.GetFileName(filePath);
                    if (!string.IsNullOrEmpty(fileName) && _names.Contains(fileName))
                        return true;
                }
                catch { }
            }

            return false;
        }
    }

    public class AppSettings
    {
        public bool ProtectGames { get; set; }
        public bool AudioShieldEnabled { get; set; }
        public bool ShowDetectedGames { get; set; }
        public string CleanProfileName { get; set; } // "GAMER", "BALANCED", "DEEP"
        public bool AutoCleanEnabled { get; set; }
        public int AutoCleanThreshold { get; set; }
        public int StandbyTriggerFreeMB { get; set; }
        public int StandbyTriggerSizeMB { get; set; }
        public bool TimerCleanEnabled { get; set; }
        public int TimerCleanValue { get; set; }
        public string TimerCleanUnit { get; set; } // "MIN" or "SEG"
        public bool MinimizeToTray { get; set; }
        public bool StartWithWindows { get; set; }
        public bool StartMinimized { get; set; }
        public bool EnableGlobalHotkey { get; set; }
        public bool ShowNotificationOnClean { get; set; }
        public List<string> CustomExceptions { get; set; }
        public List<string> CustomNonGames { get; set; }

        public AppSettings()
        {
            ProtectGames = true;
            AudioShieldEnabled = true;
            ShowDetectedGames = false;
            CleanProfileName = "BALANCED";
            AutoCleanEnabled = true;
            AutoCleanThreshold = 80;

            // Auto-scale sensible ISLC-style Standby thresholds based on installed RAM
            int defaultFreeMb = 1536;
            int defaultStandbyMb = 1536;
            try
            {
                NativeMethods.MEMORYSTATUSEX mem = new NativeMethods.MEMORYSTATUSEX();
                mem.dwLength = NativeMethods.SizeOfMemoryStatusEx;
                if (NativeMethods.GlobalMemoryStatusEx(ref mem))
                {
                    double totalGB = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
                    if (totalGB <= 9.0) { defaultFreeMb = 1024; defaultStandbyMb = 1024; }
                    else if (totalGB >= 28.0) { defaultFreeMb = 3072; defaultStandbyMb = 3072; }
                }
            }
            catch { }

            StandbyTriggerFreeMB = defaultFreeMb;
            StandbyTriggerSizeMB = defaultStandbyMb;
            TimerCleanEnabled = false;
            TimerCleanValue = 5;
            TimerCleanUnit = "MIN";
            MinimizeToTray = true;
            StartWithWindows = false;
            StartMinimized = false;
            EnableGlobalHotkey = true;
            ShowNotificationOnClean = true;
            CustomExceptions = new List<string>();
            CustomNonGames = new List<string>();
        }

        public CleanProfile GetCleanProfile()
        {
            if (string.Equals(CleanProfileName, "GAMER", StringComparison.OrdinalIgnoreCase))
                return CleanProfile.Gamer;
            if (string.Equals(CleanProfileName, "DEEP", StringComparison.OrdinalIgnoreCase))
                return CleanProfile.Deep;
            return CleanProfile.Balanced;
        }

        public string GetNormalizedProfileName()
        {
            CleanProfile p = GetCleanProfile();
            if (p == CleanProfile.Gamer) return "GAMER";
            if (p == CleanProfile.Deep) return "DEEP";
            return "BALANCED";
        }

        public int GetTimerIntervalSeconds()
        {
            bool isSec = string.Equals(TimerCleanUnit, "SEG", StringComparison.OrdinalIgnoreCase);
            if (isSec)
            {
                return Math.Max(10, Math.Min(86400, TimerCleanValue));
            }
            return Math.Max(1, Math.Min(999, TimerCleanValue)) * 60;
        }

        public string GetNormalizedTimerUnit()
        {
            return string.Equals(TimerCleanUnit, "SEG", StringComparison.OrdinalIgnoreCase) ? "SEG" : "MIN";
        }

        public ExceptionMatcher CreateMatcher()
        {
            List<string> snapshot = CustomExceptions != null
                ? new List<string>(CustomExceptions)
                : new List<string>();
            return new ExceptionMatcher(snapshot);
        }

        public bool IsProcessException(string processName, string filePath)
        {
            ExceptionMatcher matcher = CreateMatcher();
            return matcher.MatchesName(processName) || matcher.MatchesPath(filePath);
        }

        private static string GetConfigPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string dir = Path.Combine(appData, "RamOPT");
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            return Path.Combine(dir, "settings.ini");
        }

        private static string GetLegacyConfigPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(Path.Combine(appData, "ResetRAM-Pro"), "settings.ini");
        }

        public static AppSettings Load()
        {
            AppSettings settings = new AppSettings();
            try
            {
                string path = GetConfigPath();
                if (!File.Exists(path))
                {
                    string legacy = GetLegacyConfigPath();
                    if (File.Exists(legacy))
                        path = legacy;
                }

                if (File.Exists(path))
                {
                    string[] lines = File.ReadAllLines(path);
                    bool isV11Format = lines.Length > 0 && lines[0].IndexOf("v1.1", StringComparison.OrdinalIgnoreCase) >= 0;
                    foreach (string line in lines)
                    {
                        if (string.IsNullOrEmpty(line) || line.StartsWith("#") || !line.Contains("="))
                            continue;

                        string[] parts = line.Split(new char[] { '=' }, 2);
                        string key = parts[0].Trim();
                        string val = parts[1].Trim();

                        bool bVal;
                        int iVal;

                        if (key.Equals("ProtectGames", StringComparison.OrdinalIgnoreCase) && bool.TryParse(val, out bVal))
                            settings.ProtectGames = bVal;
                        else if (key.Equals("AudioShieldEnabled", StringComparison.OrdinalIgnoreCase) && bool.TryParse(val, out bVal))
                            settings.AudioShieldEnabled = bVal;
                        else if (key.Equals("ShowDetectedGames", StringComparison.OrdinalIgnoreCase) && bool.TryParse(val, out bVal))
                            settings.ShowDetectedGames = bVal;
                        else if (key.Equals("CleanProfileName", StringComparison.OrdinalIgnoreCase))
                            settings.CleanProfileName = val.ToUpperInvariant();
                        else if (key.Equals("AutoCleanEnabled", StringComparison.OrdinalIgnoreCase) && bool.TryParse(val, out bVal))
                            settings.AutoCleanEnabled = bVal;
                        else if (key.Equals("AutoCleanThreshold", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out iVal))
                            settings.AutoCleanThreshold = Math.Max(55, Math.Min(95, iVal));
                        else if (key.Equals("StandbyTriggerFreeMB", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out iVal))
                            settings.StandbyTriggerFreeMB = Math.Max(256, Math.Min(16384, iVal));
                        else if (key.Equals("StandbyTriggerSizeMB", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out iVal))
                            settings.StandbyTriggerSizeMB = Math.Max(256, Math.Min(32768, iVal));
                        else if (key.Equals("TimerCleanEnabled", StringComparison.OrdinalIgnoreCase) && bool.TryParse(val, out bVal))
                            settings.TimerCleanEnabled = bVal;
                        else if (key.Equals("TimerCleanValue", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out iVal))
                            settings.TimerCleanValue = Math.Max(1, Math.Min(999, iVal));
                        else if (key.Equals("TimerCleanUnit", StringComparison.OrdinalIgnoreCase))
                            settings.TimerCleanUnit = val.Equals("SEG", StringComparison.OrdinalIgnoreCase) ? "SEG" : "MIN";
                        else if (key.Equals("MinimizeToTray", StringComparison.OrdinalIgnoreCase) && bool.TryParse(val, out bVal))
                            settings.MinimizeToTray = bVal;
                        else if (key.Equals("StartWithWindows", StringComparison.OrdinalIgnoreCase) && bool.TryParse(val, out bVal))
                            settings.StartWithWindows = bVal;
                        else if (key.Equals("StartMinimized", StringComparison.OrdinalIgnoreCase) && bool.TryParse(val, out bVal))
                            settings.StartMinimized = bVal;
                        else if (key.Equals("EnableGlobalHotkey", StringComparison.OrdinalIgnoreCase) && bool.TryParse(val, out bVal))
                            settings.EnableGlobalHotkey = bVal;
                        else if (key.Equals("ShowNotificationOnClean", StringComparison.OrdinalIgnoreCase) && bool.TryParse(val, out bVal))
                            settings.ShowNotificationOnClean = bVal;
                        else if (key.Equals("CustomExceptions", StringComparison.OrdinalIgnoreCase))
                        {
                            settings.CustomExceptions = ParseDelimitedList(val, isV11Format);
                        }
                        else if (key.Equals("CustomNonGames", StringComparison.OrdinalIgnoreCase))
                        {
                            settings.CustomNonGames = ParseDelimitedList(val, isV11Format);
                        }
                    }

                    settings.CleanProfileName = settings.GetNormalizedProfileName();
                    if (settings.GetNormalizedTimerUnit() == "SEG" && settings.TimerCleanValue < 10)
                    {
                        settings.TimerCleanValue = 10;
                    }
                }
            }
            catch { }
            return settings;
        }

        private static List<string> ParseDelimitedList(string val, bool isV11Format)
        {
            List<string> list = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            char sep = (isV11Format || val.IndexOf('|') >= 0) ? '|' : ';';
            string[] items = val.Split(new char[] { sep }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string it in items)
            {
                string trimmed = it.Trim();
                if (!string.IsNullOrEmpty(trimmed) && seen.Add(trimmed))
                {
                    list.Add(trimmed);
                }
            }
            return list;
        }

        public void Save()
        {
            try
            {
                string path = GetConfigPath();
                string tmpPath = path + ".tmp";
                string[] excItems = CustomExceptions != null ? CustomExceptions.ToArray() : new string[0];
                string[] nonGameItems = CustomNonGames != null ? CustomNonGames.ToArray() : new string[0];

                using (StreamWriter sw = new StreamWriter(tmpPath, false))
                {
                    sw.WriteLine("# RamOPT v1.1 Settings");
                    sw.WriteLine("ProtectGames=" + ProtectGames);
                    sw.WriteLine("AudioShieldEnabled=" + AudioShieldEnabled);
                    sw.WriteLine("ShowDetectedGames=" + ShowDetectedGames);
                    sw.WriteLine("CleanProfileName=" + GetNormalizedProfileName());
                    sw.WriteLine("AutoCleanEnabled=" + AutoCleanEnabled);
                    sw.WriteLine("AutoCleanThreshold=" + AutoCleanThreshold);
                    sw.WriteLine("StandbyTriggerFreeMB=" + StandbyTriggerFreeMB);
                    sw.WriteLine("StandbyTriggerSizeMB=" + StandbyTriggerSizeMB);
                    sw.WriteLine("TimerCleanEnabled=" + TimerCleanEnabled);
                    sw.WriteLine("TimerCleanValue=" + TimerCleanValue);
                    sw.WriteLine("TimerCleanUnit=" + GetNormalizedTimerUnit());
                    sw.WriteLine("MinimizeToTray=" + MinimizeToTray);
                    sw.WriteLine("StartWithWindows=" + StartWithWindows);
                    sw.WriteLine("StartMinimized=" + StartMinimized);
                    sw.WriteLine("EnableGlobalHotkey=" + EnableGlobalHotkey);
                    sw.WriteLine("ShowNotificationOnClean=" + ShowNotificationOnClean);
                    sw.WriteLine("CustomExceptions=" + string.Join("|", excItems));
                    sw.WriteLine("CustomNonGames=" + string.Join("|", nonGameItems));
                }

                // Atomic replace so a sudden crash/power loss never corrupts settings.ini
                if (File.Exists(path))
                    File.Delete(path);
                File.Move(tmpPath, path);
            }
            catch { }
        }
    }
}
