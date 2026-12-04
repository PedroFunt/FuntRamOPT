using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace RamOPT
{
    public class RamSnapshot
    {
        public ulong TotalBytes { get; set; }
        public ulong AvailBytes { get; set; }
        public ulong UsedBytes { get; set; }
        public ulong SystemCacheBytes { get; set; }
        public uint LoadPercent { get; set; }
        public int ProcessCount { get; set; }

        public double TotalGB { get { return TotalBytes / (1024.0 * 1024.0 * 1024.0); } }
        public double AvailGB { get { return AvailBytes / (1024.0 * 1024.0 * 1024.0); } }
        public double UsedGB { get { return UsedBytes / (1024.0 * 1024.0 * 1024.0); } }
        public double SystemCacheGB { get { return SystemCacheBytes / (1024.0 * 1024.0 * 1024.0); } }
    }

    public class CleanResult
    {
        public RamSnapshot Before { get; set; }
        public RamSnapshot After { get; set; }
        public double FreedMB { get; set; }
        public double FreedGB { get; set; }
        public int ProcessesCleaned { get; set; }
        public int TotalProcesses { get; set; }
        public int ProtectedProcessesCount { get; set; }
        public int ProtectedGamesCount { get; set; }
        public int SystemProtectedCount { get; set; }
        public string ProtectedProcessNames { get; set; }
        public string ProtectedGameNames { get; set; }
        public bool KernelCleaned { get; set; }
        public bool UsedGameSafeStandbyPurge { get; set; }
        public long ElapsedMs { get; set; }
    }

    public static class MemoryEngine
    {
        private static bool _privilegesInitialized = false;
        private static readonly object _privLock = new object();

        // Minimum working set (12 MB) before trimming to avoid thrashing tiny idle OS helpers
        private const long MinTrimWorkingSetBytes = 12L * 1024L * 1024L;

        private static readonly string[] GamePathKeywords = new string[]
        {
            "\\steamapps\\common\\",
            "\\steamlibrary\\",
            "\\epic games\\",
            "\\riot games\\",
            "\\ubisoft\\",
            "\\gog galaxy\\games\\",
            "\\battle.net\\",
            "\\xboxgames\\",
            "\\ea games\\",
            "\\ea desktop\\",
            "\\origin games\\",
            "\\curseforge\\",
            "\\modrinth\\",
            "\\prism launcher\\",
            "\\games\\",
            "\\jogos\\"
        };

        private static readonly HashSet<string> KnownGameExeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "cs2", "csgo", "dota2", "valorant", "valorant-win64-shipping", "vgc",
            "league of legends", "leagueclient", "leagueclientux",
            "gta5", "gtav", "rdr2", "fortniteclient-win64-shipping", "fortnite",
            "minecraft", "javaw", "robloxplayerbeta", "roblox",
            "overwatch", "cod", "warzone", "cyberpunk2077", "witcher3", "eldenring",
            "sekiro", "darksoulsiii", "armoredcore6",
            "fifa23", "fc24", "fc25", "rocketleague", "apex", "r5apex", "pubg", "tslgame",
            "genshinimpact", "starrail", "honkai", "fallguys_client", "destiny2",
            "deadbydaylight", "rainbowsix", "rainbowsix_vulkan", "forzahorizon5", "forzahorizon4",
            "helldivers2", "palworld-win64-shipping", "palworld", "baldursgate3", "bg3", "bg3_dx11",
            "eurotrucks2", "amtrucks", "terraria", "rust", "rustclient", "ark", "shootergame",
            "starfield", "hogwartslegacy", "escapefromtarkov", "pathofexile", "pathofexilex64",
            "diablo iv", "wow", "ffxiv_dx11", "marvelrivals-win64-shipping", "b1-win64-shipping"
        };

        private static readonly HashSet<string> EssentialSystemProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "system", "idle", "registry", "memory compression",
            "explorer", "dwm", "csrss", "smss", "services", "lsass",
            "sihost", "ctfmon", "fontdrvhost", "taskhostw",
            "shellexperiencehost", "startmenuexperiencehost",
            "searchhost", "searchapp", "textinputhost",
            "systemsettings", "securityhealthservice", "securityhealthsystray",
            "taskmgr", "conhost", "runtimebroker", "applicationframehost",
            "audiodg", "audiosrv",
            "wininit", "winlogon", "spoolsv", "dashost", "wlanext",
            "nvcontainer", "nvdisplay.container", "nvcplui",
            "radeonsoftware", "amdfendrsr", "amdrsserv",
            "igfxem", "igfxcuiservice", "rtkauduservice"
        };

        public static bool IsEssentialSystemProcess(string procName)
        {
            return !string.IsNullOrEmpty(procName) && EssentialSystemProcesses.Contains(procName);
        }

        private static void EnsurePrivileges()
        {
            if (_privilegesInitialized)
                return;

            lock (_privLock)
            {
                if (_privilegesInitialized)
                    return;

                NativeMethods.EnablePrivilege("SeProfileSingleProcessPrivilege");
                NativeMethods.EnablePrivilege("SeIncreaseQuotaPrivilege");
                NativeMethods.EnablePrivilege("SeDebugPrivilege");
                _privilegesInitialized = true;
            }
        }

        public static bool IsKnownGameName(string procName)
        {
            if (string.IsNullOrEmpty(procName))
                return false;

            if (KnownGameExeNames.Contains(procName))
                return true;

            if (procName.EndsWith("-shipping", StringComparison.OrdinalIgnoreCase) ||
                procName.EndsWith("_shipping", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        public static bool IsGamePath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return false;

            for (int i = 0; i < GamePathKeywords.Length; i++)
            {
                if (path.IndexOf(GamePathKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        public static string QueryProcessPathFast(int pid, StringBuilder reusableBuffer)
        {
            IntPtr hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero)
                return null;

            try
            {
                return QueryProcessPathFromHandle(hProc, reusableBuffer);
            }
            finally
            {
                NativeMethods.CloseHandle(hProc);
            }
        }

        private static string QueryProcessPathFromHandle(IntPtr hProc, StringBuilder buffer)
        {
            if (hProc == IntPtr.Zero)
                return null;

            buffer.Clear();
            uint capacity = (uint)buffer.Capacity;
            if (NativeMethods.QueryFullProcessImageName(hProc, 0, buffer, ref capacity) && capacity > 0)
            {
                return buffer.ToString();
            }
            return null;
        }

        public static RamSnapshot GetSnapshot()
        {
            RamSnapshot snap = new RamSnapshot();

            var mem = new NativeMethods.MEMORYSTATUSEX();
            if (NativeMethods.GlobalMemoryStatusEx(mem))
            {
                ulong total = mem.ullTotalPhys;
                ulong avail = mem.ullAvailPhys;
                ulong used = total > avail ? total - avail : 0;
                snap.TotalBytes = total;
                snap.AvailBytes = avail;
                snap.UsedBytes = used;
                snap.LoadPercent = mem.dwMemoryLoad;
            }

            try
            {
                NativeMethods.PERFORMANCE_INFORMATION perf;
                uint cb = (uint)Marshal.SizeOf(typeof(NativeMethods.PERFORMANCE_INFORMATION));
                if (NativeMethods.GetPerformanceInfo(out perf, cb))
                {
                    snap.ProcessCount = (int)perf.ProcessCount;
                    ulong pageSize = (ulong)perf.PageSize.ToInt64();
                    ulong cachePages = (ulong)perf.SystemCache.ToInt64();
                    snap.SystemCacheBytes = cachePages * pageSize;
                }
            }
            catch
            {
            }

            return snap;
        }

        public static CleanResult PerformClean(bool protectGames, AppSettings settings)
        {
            ExceptionMatcher matcher = settings != null ? settings.CreateMatcher() : new ExceptionMatcher(null);
            return PerformClean(protectGames, matcher);
        }

        public static CleanResult PerformClean(bool protectGames, ExceptionMatcher exceptionMatcher)
        {
            Stopwatch sw = Stopwatch.StartNew();
            RamSnapshot before = GetSnapshot();

            // 1. Enable OS privileges once per process lifetime
            EnsurePrivileges();

            // 1.5 Refresh behavioral detector right before cleaning if Gamer Mode is active
            if (protectGames)
            {
                try { GameDetector.SampleAndDetect(before.TotalBytes); } catch { }
            }

            // 2. Identify active foreground window so active app/game never stutters
            IntPtr fgHwnd = NativeMethods.GetForegroundWindow();
            uint fgPid = 0;
            if (fgHwnd != IntPtr.Zero)
            {
                NativeMethods.GetWindowThreadProcessId(fgHwnd, out fgPid);
            }
            uint currentPid = (uint)Process.GetCurrentProcess().Id;

            if (exceptionMatcher == null)
            {
                exceptionMatcher = new ExceptionMatcher(null);
            }

            int totalProcs = 0;
            int cleanedProcs = 0;
            int userProtectedCount = 0;
            int gameProtectedCount = 0;
            int systemProtectedCount = 0;

            HashSet<string> protectedUnique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> protectedDisplay = new List<string>(4);
            HashSet<string> gameUnique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> gameDisplay = new List<string>(4);
            StringBuilder pathBuffer = new StringBuilder(520);

            // 3. Trim non-protected process working sets using fast Win32 handles
            Process[] processes = Process.GetProcesses();
            totalProcs = processes.Length;

            bool needPathCheck = protectGames || exceptionMatcher.HasPathRules;

            for (int i = 0; i < processes.Length; i++)
            {
                Process proc = processes[i];
                try
                {
                    int rawPid = proc.Id;
                    if (rawPid <= 4)
                        continue;

                    uint pId = (uint)rawPid;
                    if (pId == currentPid)
                        continue;

                    string procName = proc.ProcessName;

                    // RULE 0: Sticky behavioral game shield (even if Alt-Tabbed / paused!)
                    if (protectGames && GameDetector.IsStickyGame(rawPid))
                    {
                        gameProtectedCount++;
                        userProtectedCount++;
                        if (gameUnique.Add(procName) && gameDisplay.Count < 4)
                            gameDisplay.Add(procName);
                        if (protectedUnique.Add(procName) && protectedDisplay.Count < 4)
                            protectedDisplay.Add(procName);
                        continue;
                    }

                    // RULE 1: Never touch the active foreground window
                    if (fgPid != 0 && pId == fgPid)
                    {
                        systemProtectedCount++;
                        continue;
                    }

                    // RULE 2: Essential Windows Shell, DWM, Audio & GPU Drivers
                    if (EssentialSystemProcesses.Contains(procName))
                    {
                        systemProtectedCount++;
                        continue;
                    }

                    // RULE 3 (Fast Name Path): Gamer Mode known games / engine suffix
                    if (protectGames && IsKnownGameName(procName))
                    {
                        GameDetector.RegisterStickyGame(rawPid, procName, "KNOWN_EXE");
                        gameProtectedCount++;
                        userProtectedCount++;
                        if (gameUnique.Add(procName) && gameDisplay.Count < 4)
                            gameDisplay.Add(procName);
                        if (protectedUnique.Add(procName) && protectedDisplay.Count < 4)
                            protectedDisplay.Add(procName);
                        continue;
                    }

                    // RULE 4 (Fast Name Path): Custom user exceptions
                    if (exceptionMatcher.MatchesName(procName))
                    {
                        userProtectedCount++;
                        if (protectedUnique.Add(procName) && protectedDisplay.Count < 4)
                            protectedDisplay.Add(procName);
                        continue;
                    }

                    // Skip tiny idle background workers (< 12 MB) before opening any handle
                    if (proc.WorkingSet64 < MinTrimWorkingSetBytes)
                        continue;

                    IntPtr hProc = NativeMethods.OpenProcess(
                        NativeMethods.PROCESS_SET_QUOTA | NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION,
                        false,
                        rawPid
                    );

                    if (hProc == IntPtr.Zero)
                        continue;

                    try
                    {
                        if (needPathCheck)
                        {
                            string procPath = QueryProcessPathFromHandle(hProc, pathBuffer);
                            if (!string.IsNullOrEmpty(procPath))
                            {
                                if (protectGames && IsGamePath(procPath))
                                {
                                    GameDetector.RegisterStickyGame(rawPid, procName, "GAME_PATH");
                                    gameProtectedCount++;
                                    userProtectedCount++;
                                    if (gameUnique.Add(procName) && gameDisplay.Count < 4)
                                        gameDisplay.Add(procName);
                                    if (protectedUnique.Add(procName) && protectedDisplay.Count < 4)
                                        protectedDisplay.Add(procName);
                                    continue;
                                }
                                if (exceptionMatcher.MatchesPath(procPath))
                                {
                                    userProtectedCount++;
                                    if (protectedUnique.Add(procName) && protectedDisplay.Count < 4)
                                        protectedDisplay.Add(procName);
                                    continue;
                                }
                            }
                        }

                        if (NativeMethods.EmptyWorkingSet(hProc) != 0)
                        {
                            cleanedProcs++;
                        }
                    }
                    finally
                    {
                        NativeMethods.CloseHandle(hProc);
                    }
                }
                catch
                {
                }
                finally
                {
                    try { proc.Dispose(); } catch { }
                }
            }

            // 4. Kernel NT Standby List Purge
            // When Gamer Mode detects an active game, purge only Low-Priority Standby List so the game's
            // hot cached maps/assets in Windows Standby RAM stay warm (zero map-streaming stutters!).
            bool kernelSuccess = false;
            bool gameSafePurge = protectGames && (gameProtectedCount > 0 || GameDetector.ActiveStickyGameCount > 0);
            try
            {
                if (gameSafePurge)
                {
                    uint rLow = CallMemoryListCommand(NativeMethods.SYSTEM_MEMORY_LIST_COMMAND.MemoryPurgeLowPriorityStandbyList);
                    if (rLow == 0)
                    {
                        kernelSuccess = true;
                    }
                }
                else
                {
                    uint rPurge = CallMemoryListCommand(NativeMethods.SYSTEM_MEMORY_LIST_COMMAND.MemoryPurgeStandbyList);
                    if (rPurge == 0)
                    {
                        kernelSuccess = true;
                    }
                    else
                    {
                        uint rLow = CallMemoryListCommand(NativeMethods.SYSTEM_MEMORY_LIST_COMMAND.MemoryPurgeLowPriorityStandbyList);
                        if (rLow == 0)
                            kernelSuccess = true;
                    }
                }
            }
            catch
            {
            }

            // 5. Physical memory page combining (Windows 10/11 deduplication)
            try
            {
                NativeMethods.MEMORY_COMBINE_INFORMATION_EX combineInfo = new NativeMethods.MEMORY_COMBINE_INFORMATION_EX();
                GCHandle hCombine = GCHandle.Alloc(combineInfo, GCHandleType.Pinned);
                try
                {
                    NativeMethods.NtSetSystemInformation(
                        NativeMethods.SystemCombinePhysicalMemoryInformation,
                        hCombine.AddrOfPinnedObject(),
                        Marshal.SizeOf(typeof(NativeMethods.MEMORY_COMBINE_INFORMATION_EX)));
                }
                finally
                {
                    hCombine.Free();
                }
            }
            catch
            {
            }

            // 6. Trim our own process footprint
            try
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, false);
                NativeMethods.EmptyWorkingSet(NativeMethods.GetCurrentProcess());
            }
            catch
            {
            }

            Thread.Sleep(35);

            RamSnapshot after = GetSnapshot();
            sw.Stop();

            double freedBytes = 0;
            if (after.AvailBytes > before.AvailBytes)
            {
                freedBytes = (double)(after.AvailBytes - before.AvailBytes);
            }
            else if (before.UsedBytes > after.UsedBytes)
            {
                freedBytes = (double)(before.UsedBytes - after.UsedBytes);
            }

            double freedMB = freedBytes / (1024.0 * 1024.0);
            double freedGB = freedBytes / (1024.0 * 1024.0 * 1024.0);

            string protSummary = string.Join(", ", protectedDisplay.ToArray());
            if (protectedUnique.Count > protectedDisplay.Count)
            {
                protSummary += string.Format(" (+{0})", protectedUnique.Count - protectedDisplay.Count);
            }

            string gameSummary = string.Join(", ", gameDisplay.ToArray());
            if (gameUnique.Count > gameDisplay.Count)
            {
                gameSummary += string.Format(" (+{0})", gameUnique.Count - gameDisplay.Count);
            }

            return new CleanResult
            {
                Before = before,
                After = after,
                FreedMB = Math.Max(0, freedMB),
                FreedGB = Math.Max(0, freedGB),
                ProcessesCleaned = cleanedProcs,
                TotalProcesses = totalProcs,
                ProtectedProcessesCount = userProtectedCount,
                ProtectedGamesCount = gameProtectedCount,
                SystemProtectedCount = systemProtectedCount,
                ProtectedProcessNames = protSummary,
                ProtectedGameNames = gameSummary,
                KernelCleaned = kernelSuccess,
                UsedGameSafeStandbyPurge = gameSafePurge,
                ElapsedMs = sw.ElapsedMilliseconds
            };
        }

        private static uint CallMemoryListCommand(NativeMethods.SYSTEM_MEMORY_LIST_COMMAND command)
        {
            GCHandle handle = GCHandle.Alloc((int)command, GCHandleType.Pinned);
            try
            {
                return NativeMethods.NtSetSystemInformation(
                    NativeMethods.SystemMemoryListInformation,
                    handle.AddrOfPinnedObject(),
                    Marshal.SizeOf(typeof(int)));
            }
            finally
            {
                handle.Free();
            }
        }
    }
}
