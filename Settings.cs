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
                    _fullPaths.Add(item);
                    try
                    {
                        string fileName = Path.GetFileName(item);
                        if (!string.IsNullOrEmpty(fileName))
                        {
                            AddNormalizedName(fileName);
                        }
                    }
                    catch { }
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
        public bool ShowDetectedGames { get; set; }
        public bool AutoCleanEnabled { get; set; }
        public int AutoCleanThreshold { get; set; }
        public bool TimerCleanEnabled { get; set; }
        public int TimerCleanValue { get; set; }
        public string TimerCleanUnit { get; set; } // "MIN" or "SEG"
        public bool MinimizeToTray { get; set; }
        public bool StartWithWindows { get; set; }
        public bool StartMinimized { get; set; }
        public bool EnableGlobalHotkey { get; set; }
        public bool ShowNotificationOnClean { get; set; }
        public List<string> CustomExceptions { get; set; }

        public AppSettings()
        {
            ProtectGames = true;
            ShowDetectedGames = false;
            AutoCleanEnabled = true;
            AutoCleanThreshold = 80;
            TimerCleanEnabled = false;
            TimerCleanValue = 5;
            TimerCleanUnit = "MIN";
            MinimizeToTray = true;
            StartWithWindows = false;
            StartMinimized = false;
            EnableGlobalHotkey = true;
            ShowNotificationOnClean = true;
            CustomExceptions = new List<string>();
        }

        public int GetTimerIntervalSeconds()
        {
            bool isSec = string.Equals(TimerCleanUnit, "SEG", StringComparison.OrdinalIgnoreCase);
            if (isSec)
            {
                return Math.Max(10, Math.Min(86400, TimerCleanValue));
            }
            return Math.Max(1, Math.Min(1440, TimerCleanValue)) * 60;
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
                    {
                        path = legacy;
                    }
                }
                if (File.Exists(path))
                {
                    string[] lines = File.ReadAllLines(path);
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
                        else if (key.Equals("ShowDetectedGames", StringComparison.OrdinalIgnoreCase) && bool.TryParse(val, out bVal))
                            settings.ShowDetectedGames = bVal;
                        else if (key.Equals("AutoCleanEnabled", StringComparison.OrdinalIgnoreCase) && bool.TryParse(val, out bVal))
                            settings.AutoCleanEnabled = bVal;
                        else if (key.Equals("AutoCleanThreshold", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out iVal))
                            settings.AutoCleanThreshold = Math.Max(50, Math.Min(98, iVal));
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
                            List<string> list = new List<string>();
                            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            string[] items = val.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                            foreach (string it in items)
                            {
                                string trimmed = it.Trim();
                                if (!string.IsNullOrEmpty(trimmed) && seen.Add(trimmed))
                                {
                                    list.Add(trimmed);
                                }
                            }
                            settings.CustomExceptions = list;
                        }
                    }

                    // Enforce safe floor for seconds mode
                    if (settings.GetNormalizedTimerUnit() == "SEG" && settings.TimerCleanValue < 10)
                    {
                        settings.TimerCleanValue = 10;
                    }
                }
            }
            catch
            {
            }
            return settings;
        }

        public void Save()
        {
            try
            {
                string path = GetConfigPath();
                string[] items = CustomExceptions != null ? CustomExceptions.ToArray() : new string[0];
                using (StreamWriter sw = new StreamWriter(path, false))
                {
                    sw.WriteLine("# RamOPT Settings");
                    sw.WriteLine("ProtectGames=" + ProtectGames);
                    sw.WriteLine("ShowDetectedGames=" + ShowDetectedGames);
                    sw.WriteLine("AutoCleanEnabled=" + AutoCleanEnabled);
                    sw.WriteLine("AutoCleanThreshold=" + AutoCleanThreshold);
                    sw.WriteLine("TimerCleanEnabled=" + TimerCleanEnabled);
                    sw.WriteLine("TimerCleanValue=" + TimerCleanValue);
                    sw.WriteLine("TimerCleanUnit=" + GetNormalizedTimerUnit());
                    sw.WriteLine("MinimizeToTray=" + MinimizeToTray);
                    sw.WriteLine("StartWithWindows=" + StartWithWindows);
                    sw.WriteLine("StartMinimized=" + StartMinimized);
                    sw.WriteLine("EnableGlobalHotkey=" + EnableGlobalHotkey);
                    sw.WriteLine("ShowNotificationOnClean=" + ShowNotificationOnClean);
                    sw.WriteLine("CustomExceptions=" + string.Join(";", items));
                }
            }
            catch
            {
            }
        }
    }
}
