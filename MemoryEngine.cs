using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace RamOPT
{
    public enum CleanProfile
    {
        Gamer = 0,
        Balanced = 1,
        Deep = 2
    }

    public class RamSnapshot
    {
        public ulong TotalBytes { get; set; }
        public ulong AvailBytes { get; set; }
        public ulong UsedBytes { get; set; }
        public ulong SystemCacheBytes { get; set; }
        public ulong StandbyTotalBytes { get; set; }
        public ulong StandbyLowPrioBytes { get; set; }
        public ulong ModifiedBytes { get; set; }
        public ulong FreeAndZeroBytes { get; set; }
        public uint LoadPercent { get; set; }
        public int ProcessCount { get; set; }

        public double TotalGB { get { return TotalBytes / (1024.0 * 1024.0 * 1024.0); } }
        public double AvailGB { get { return AvailBytes / (1024.0 * 1024.0 * 1024.0); } }
        public double UsedGB { get { return UsedBytes / (1024.0 * 1024.0 * 1024.0); } }
        public double SystemCacheGB { get { return SystemCacheBytes / (1024.0 * 1024.0 * 1024.0); } }
        public double StandbyTotalGB { get { return StandbyTotalBytes / (1024.0 * 1024.0 * 1024.0); } }
        public double StandbyTotalMB { get { return StandbyTotalBytes / (1024.0 * 1024.0); } }
        public double FreeAndZeroMB { get { return FreeAndZeroBytes / (1024.0 * 1024.0); } }
        public double ModifiedMB { get { return ModifiedBytes / (1024.0 * 1024.0); } }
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
        public int AudioProtectedCount { get; set; }
        public int IdleSkippedCount { get; set; }
        public int SystemProtectedCount { get; set; }
        public string ProtectedProcessNames { get; set; }
        public string ProtectedGameNames { get; set; }
        public bool KernelCleaned { get; set; }
        public string StandbyAction { get; set; } // "LOW_PRIO", "FULL_NT", "ISLC_PRESSURE", "NONE"
        public bool UsedIdleOnlyTrim { get; set; }
        public long ElapsedMs { get; set; }
    }

    public static class MemoryEngine
    {
        private static bool _privilegesInitialized = false;
        private static readonly object _privLock = new object();
        private static readonly object _memListLock = new object();
        private static IntPtr _memListBuffer = IntPtr.Zero;

        private const long MinTrimWorkingSetBytes = 32L * 1024L * 1024L;
        private const long DeepMinTrimWorkingSetBytes = 16L * 1024L * 1024L;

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
            "\\modifiablewindowsapps\\",
            "\\wpsystem\\",
            "\\ea games\\",
            "\\ea desktop\\",
            "\\origin games\\",
            "\\rockstar games\\",
            "\\curseforge\\",
            "\\modrinth\\",
            "\\prism launcher\\",
            "\\games\\",
            "\\jogos\\"
        };

        private static readonly HashSet<string> KnownGameExeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "cs2", "csgo", "dota2", "valorant", "valorant-win64-shipping",
            "league of legends",
            "gta5", "gtav", "rdr2", "fortniteclient-win64-shipping", "fortnite",
            "minecraft", "robloxplayerbeta", "roblox",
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

        // Anti-cheat processes — NEVER touch with OpenProcess(PROCESS_SET_QUOTA)
        private static readonly HashSet<string> AntiCheatProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "vgc", "vgtray", "easyanticheat", "easyanticheat_eos", "beservice", "bedaisy",
            "faceitclient", "faceitservice", "eaaanticheat.gameservice", "eaaanticheat.gameservicelauncher",
            "pnbstrA", "pnbstrB", "xhunter1", "mhyprot2"
        };

        private static readonly HashSet<string> EssentialSystemProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // Core Windows OS & Shell
            "system", "idle", "registry", "memory compression",
            "explorer", "dwm", "csrss", "smss", "services", "lsass", "svchost",
            "sihost", "ctfmon", "fontdrvhost", "taskhostw",
            "shellexperiencehost", "startmenuexperiencehost",
            "searchhost", "searchapp", "textinputhost",
            "systemsettings", "securityhealthservice", "securityhealthsystray",
            "taskmgr", "conhost", "runtimebroker", "applicationframehost",
            "wininit", "winlogon", "spoolsv", "dashost", "wlanext",

            // Audio & Voice Routing
            "audiodg", "audiosrv",
            "voicemeeter", "voicemeeterpro", "voicemeeterpro_x64", "voicemeeter8", "voicemeeter8x64",
            "vbcable_controlpanel", "krisp", "nvidia broadcast", "steelseriessonar", "nahimicservice",

            // Security / AV / Anti-Cheat
            "msmpeng", "mpdefendercoreservice", "nissrv", "smartscreen",
            "bdagent", "bdservicehost", "bdntwrk", "bdredline", "bdvpnservice", "productagentservice",
            "vgtray", "vgc",

            // GPU, Peripherals, Monitoring & Gaming Overlays
            "nvcontainer", "nvdisplay.container", "nvcplui", "nvidia overlay", "nvidia share",
            "radeonsoftware", "amdfendrsr", "amdrsserv",
            "igfxem", "igfxcuiservice", "rtkauduservice", "rtkauduservice64", "ravbg64",
            "gamebar", "gameoverlayui", "rtss", "rtsshooksloader64", "hwinfo64", "hwinfo32", "msiafterburner", "fancontrol",
            "lghub", "lghub_agent", "razercentral", "razersynapse", "icue",
            "bitwarden", "aula hub", "aulawatcher", "cmxearservice", "headsetservice",
            "mchose hub", "mchose hub watcher", "mchose hub agent", "mchose hub notifier", "atk-hub-service",
            "bitsumsessionagent", "processlasso", "parsecd", "pservice",
            "windscribe", "windscribeservice", "wireguardservice"
        };

        public static bool IsEssentialSystemProcess(string procName)
        {
            return !string.IsNullOrEmpty(procName) &&
                   (EssentialSystemProcesses.Contains(procName) || AntiCheatProcesses.Contains(procName));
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

        /// <summary>
        /// Ultra-fast telemetry snapshot (~0.05ms):
        /// - GlobalMemoryStatusEx (stack struct, zero heap alloc)
        /// - NtQuerySystemInformation(80) for TRUE Windows Standby List (P0..P7), Modified, Free+Zero
        /// - Optional GetPerformanceInfo for ProcessCount & SystemCache (skipped when hidden in tray!).
        /// </summary>
        public static RamSnapshot GetSnapshot(bool includePerformanceInfo = true)
        {
            RamSnapshot snap = new RamSnapshot();

            NativeMethods.MEMORYSTATUSEX mem = new NativeMethods.MEMORYSTATUSEX();
            mem.dwLength = NativeMethods.SizeOfMemoryStatusEx;
            if (NativeMethods.GlobalMemoryStatusEx(ref mem))
            {
                ulong total = mem.ullTotalPhys;
                ulong avail = mem.ullAvailPhys;
                ulong used = total > avail ? total - avail : 0;
                snap.TotalBytes = total;
                snap.AvailBytes = avail;
                snap.UsedBytes = used;
                snap.LoadPercent = mem.dwMemoryLoad;
            }

            // Read TRUE Standby List breakdown (P0..P7), Modified, Free & Zero directly from NT Kernel!
            try
            {
                lock (_memListLock)
                {
                    if (_memListBuffer == IntPtr.Zero)
                    {
                        _memListBuffer = Marshal.AllocHGlobal(NativeMethods.SizeOfSystemMemoryListInfo);
                    }
                    int retLen;
                    uint st = NativeMethods.NtQuerySystemInformation(
                        NativeMethods.SystemMemoryListInformation,
                        _memListBuffer,
                        NativeMethods.SizeOfSystemMemoryListInfo,
                        out retLen);

                    if (st == 0)
                    {
                        var info = (NativeMethods.SYSTEM_MEMORY_LIST_INFORMATION)Marshal.PtrToStructure(
                            _memListBuffer, typeof(NativeMethods.SYSTEM_MEMORY_LIST_INFORMATION));

                        const ulong pageSize = 4096UL;
                        ulong standbyPages = 0;
                        if (info.PageCountByPriority != null)
                        {
                            for (int i = 0; i < info.PageCountByPriority.Length; i++)
                            {
                                standbyPages += info.PageCountByPriority[i].ToUInt64();
                            }
                            snap.StandbyLowPrioBytes = info.PageCountByPriority[0].ToUInt64() * pageSize;
                        }
                        snap.StandbyTotalBytes = standbyPages * pageSize;
                        snap.ModifiedBytes = info.ModifiedPageCount.ToUInt64() * pageSize;
                        snap.FreeAndZeroBytes = (info.FreePageCount.ToUInt64() + info.ZeroPageCount.ToUInt64()) * pageSize;
                    }
                }
            }
            catch { }

            if (includePerformanceInfo)
            {
                try
                {
                    NativeMethods.PERFORMANCE_INFORMATION perf;
                    if (NativeMethods.GetPerformanceInfo(out perf, NativeMethods.SizeOfPerformanceInfo))
                    {
                        snap.ProcessCount = (int)perf.ProcessCount;
                        ulong pageSize = (ulong)perf.PageSize.ToInt64();
                        ulong cachePages = (ulong)perf.SystemCache.ToInt64();
                        snap.SystemCacheBytes = cachePages * pageSize;
                    }
                }
                catch { }
            }

            return snap;
        }

        public static CleanResult PerformClean(bool protectGames, AppSettings settings)
        {
            ExceptionMatcher matcher = settings != null ? settings.CreateMatcher() : new ExceptionMatcher(null);
            CleanProfile profile = settings != null ? settings.GetCleanProfile() : CleanProfile.Balanced;
            bool audioShield = settings != null ? settings.AudioShieldEnabled : true;
            int freeMb = settings != null ? settings.StandbyTriggerFreeMB : 1536;
            int standbyMb = settings != null ? settings.StandbyTriggerSizeMB : 1536;
            return PerformClean(protectGames, matcher, profile, audioShield, freeMb, standbyMb);
        }

        public static CleanResult PerformClean(
            bool protectGames,
            ExceptionMatcher exceptionMatcher,
            CleanProfile profile = CleanProfile.Balanced,
            bool enableAudioShield = true,
            int islcFreeThresholdMB = 1536,
            int islcStandbyThresholdMB = 1536)
        {
            Stopwatch sw = Stopwatch.StartNew();
            RamSnapshot before = GetSnapshot(true);

            EnsurePrivileges();

            // Single zero-allocation native process snapshot shared by GameDetector & MemoryEngine!
            List<ProcessSnapshotEntry> snapshot = GameDetector.CaptureProcessSnapshot();

            if (protectGames)
            {
                try { GameDetector.SampleAndDetect(before.TotalBytes, snapshot, true); } catch { }
            }

            // Active foreground PID (properly unwraps UWP ApplicationFrameHost -> CoreWindow!)
            IntPtr fgHwnd = NativeMethods.GetForegroundWindow();
            uint fgPid = GameDetector.ResolveRealForegroundPid(fgHwnd);
            uint currentPid = (uint)Process.GetCurrentProcess().Id;

            // Active Audio Shield PIDs (queried on-demand ONLY at clean time -> zero idle polling!)
            HashSet<int> activeAudioPids = enableAudioShield ? AudioShield.GetActiveAudioPids() : null;

            if (exceptionMatcher == null)
            {
                exceptionMatcher = new ExceptionMatcher(null);
            }

            bool hasActiveGame = protectGames && GameDetector.ActiveStickyGameCount > 0;
            bool useIdleOnlyTrim = (profile == CleanProfile.Gamer) || (profile == CleanProfile.Balanced && hasActiveGame);
            long minWsBytes = (profile == CleanProfile.Deep) ? DeepMinTrimWorkingSetBytes : MinTrimWorkingSetBytes;

            int totalProcs = snapshot.Count;
            int cleanedProcs = 0;
            int userProtectedCount = 0;
            int gameProtectedCount = 0;
            int audioProtectedCount = 0;
            int idleSkippedCount = 0;
            int systemProtectedCount = 0;

            HashSet<string> protectedUnique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> protectedDisplay = new List<string>(4);
            HashSet<string> gameUnique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> gameDisplay = new List<string>(4);
            HashSet<int> protectedParentPids = new HashSet<int>();
            StringBuilder pathBuffer = new StringBuilder(520);

            bool needPathCheck = protectGames || exceptionMatcher.HasPathRules;

            // Pre-collect PIDs of known protected apps/games so their child helpers are also shielded!
            for (int i = 0; i < snapshot.Count; i++)
            {
                ProcessSnapshotEntry e = snapshot[i];
                if ((protectGames && (GameDetector.IsStickyGame(e.Pid) || IsKnownGameName(e.Name))) ||
                    exceptionMatcher.MatchesName(e.Name))
                {
                    protectedParentPids.Add(e.Pid);
                }
            }

            for (int i = 0; i < snapshot.Count; i++)
            {
                ProcessSnapshotEntry proc = snapshot[i];
                int rawPid = proc.Pid;
                if (rawPid <= 4 || (uint)rawPid == currentPid)
                    continue;

                string procName = proc.Name;

                // RULE 0: Sticky behavioral game shield (even if Alt-Tabbed / paused!)
                if (protectGames && GameDetector.IsStickyGame(rawPid))
                {
                    gameProtectedCount++;
                    userProtectedCount++;
                    if (gameUnique.Add(procName) && gameDisplay.Count < 4) gameDisplay.Add(procName);
                    if (protectedUnique.Add(procName) && protectedDisplay.Count < 4) protectedDisplay.Add(procName);
                    continue;
                }

                // RULE 1: Active foreground window (including unwrapped UWP apps)
                if (fgPid != 0 && (uint)rawPid == fgPid)
                {
                    systemProtectedCount++;
                    continue;
                }

                // RULE 2: Essential OS, Drivers, Security & Anti-Cheat (zero OpenProcess!)
                if (IsEssentialSystemProcess(procName))
                {
                    systemProtectedCount++;
                    continue;
                }

                // RULE 3: Audio Shield (actively playing sound / voice call in Discord/Spotify/etc.)
                if (activeAudioPids != null && activeAudioPids.Contains(rawPid))
                {
                    audioProtectedCount++;
                    continue;
                }

                // RULE 4: Known Game Name or Child of a protected game/exception process
                if (protectGames && IsKnownGameName(procName))
                {
                    GameDetector.RegisterStickyGame(rawPid, procName, "KNOWN_EXE");
                    gameProtectedCount++;
                    userProtectedCount++;
                    if (gameUnique.Add(procName) && gameDisplay.Count < 4) gameDisplay.Add(procName);
                    if (protectedUnique.Add(procName) && protectedDisplay.Count < 4) protectedDisplay.Add(procName);
                    continue;
                }

                if (proc.ParentPid > 4 && protectedParentPids.Contains(proc.ParentPid))
                {
                    userProtectedCount++;
                    continue;
                }

                // RULE 5: Custom user exception by name
                if (exceptionMatcher.MatchesName(procName))
                {
                    userProtectedCount++;
                    if (protectedUnique.Add(procName) && protectedDisplay.Count < 4) protectedDisplay.Add(procName);
                    continue;
                }

                // Skip lean background workers before opening any handle
                if (proc.WorkingSetBytes < minWsBytes)
                    continue;

                // RULE 6 (Anti-Cheat Safe Path Verification): Query image path with LIMITED_INFORMATION ONLY first!
                if (needPathCheck)
                {
                    string procPath = QueryProcessPathFast(rawPid, pathBuffer);
                    if (!string.IsNullOrEmpty(procPath))
                    {
                        if (protectGames && !GameDetector.IsNonGame(procName) && IsGamePath(procPath))
                        {
                            GameDetector.RegisterStickyGame(rawPid, procName, "GAME_PATH");
                            gameProtectedCount++;
                            userProtectedCount++;
                            if (gameUnique.Add(procName) && gameDisplay.Count < 4) gameDisplay.Add(procName);
                            if (protectedUnique.Add(procName) && protectedDisplay.Count < 4) protectedDisplay.Add(procName);
                            continue;
                        }
                        if (exceptionMatcher.MatchesPath(procPath))
                        {
                            userProtectedCount++;
                            if (protectedUnique.Add(procName) && protectedDisplay.Count < 4) protectedDisplay.Add(procName);
                            continue;
                        }
                    }
                }

                // RULE 7 (Smart Idle-Only Trim): In Gamer mode (or Balanced while gaming), skip actively working apps!
                if (useIdleOnlyTrim && !GameDetector.IsProcessIdle(rawPid, 45))
                {
                    idleSkippedCount++;
                    continue;
                }

                // ONLY NOW open PROCESS_SET_QUOTA for confirmed trimmable non-game background process
                IntPtr hProc = NativeMethods.OpenProcess(
                    NativeMethods.PROCESS_SET_QUOTA | NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION,
                    false,
                    rawPid);

                if (hProc == IntPtr.Zero)
                    continue;

                try
                {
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

            // 4. Kernel NT Standby List Purge — Smart ISLC-Style Pressure Handling!
            bool kernelSuccess = false;
            string standbyAction = "NONE";
            bool gameActiveNow = protectGames && (gameProtectedCount > 0 || GameDetector.ActiveStickyGameCount > 0);

            try
            {
                if (gameActiveNow && profile != CleanProfile.Deep)
                {
                    // Re-read real Standby & Free after trimming idle background apps
                    RamSnapshot mid = GetSnapshot(false);
                    bool underStandbyPressure =
                        (mid.FreeAndZeroMB < islcFreeThresholdMB && mid.StandbyTotalMB >= islcStandbyThresholdMB) ||
                        mid.LoadPercent >= 85;

                    if (underStandbyPressure)
                    {
                        // Real ISLC stutter condition: Free RAM low + Standby bloated (P4/P5) -> full Standby purge!
                        // (Game's active Working Set was NEVER touched and remains 100% resident!)
                        if (CallMemoryListCommand(NativeMethods.SYSTEM_MEMORY_LIST_COMMAND.MemoryPurgeStandbyList) == 0)
                        {
                            kernelSuccess = true;
                            standbyAction = "ISLC_PRESSURE";
                        }
                    }
                    else
                    {
                        // Healthy Free RAM while gaming -> gentle low-priority standby purge (P0)
                        if (CallMemoryListCommand(NativeMethods.SYSTEM_MEMORY_LIST_COMMAND.MemoryPurgeLowPriorityStandbyList) == 0)
                        {
                            kernelSuccess = true;
                            standbyAction = "LOW_PRIO";
                        }
                    }
                }
                else
                {
                    if (CallMemoryListCommand(NativeMethods.SYSTEM_MEMORY_LIST_COMMAND.MemoryPurgeStandbyList) == 0)
                    {
                        kernelSuccess = true;
                        standbyAction = "FULL_NT";
                    }
                    else if (CallMemoryListCommand(NativeMethods.SYSTEM_MEMORY_LIST_COMMAND.MemoryPurgeLowPriorityStandbyList) == 0)
                    {
                        kernelSuccess = true;
                        standbyAction = "LOW_PRIO";
                    }
                }
            }
            catch { }

            // 5. Optional System File Cache Trim (Deep profile only, never while gaming!)
            if (profile == CleanProfile.Deep && !gameActiveNow)
            {
                try
                {
                    TrimSystemFileCache();
                }
                catch { }
            }

            // 6. Physical memory page combining (skip while gaming to avoid bus micro-stall)
            if (!gameActiveNow)
            {
                try
                {
                    NativeMethods.MEMORY_COMBINE_INFORMATION_EX combineInfo = new NativeMethods.MEMORY_COMBINE_INFORMATION_EX();
                    int sz = Marshal.SizeOf(typeof(NativeMethods.MEMORY_COMBINE_INFORMATION_EX));
                    IntPtr ptr = Marshal.AllocHGlobal(sz);
                    try
                    {
                        Marshal.StructureToPtr(combineInfo, ptr, false);
                        NativeMethods.NtSetSystemInformation(NativeMethods.SystemCombinePhysicalMemoryInformation, ptr, sz);
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(ptr);
                    }
                }
                catch { }
            }

            // 7. Trim our own footprint lightly
            try
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, false);
                NativeMethods.EmptyWorkingSet(NativeMethods.GetCurrentProcess());
            }
            catch { }

            Thread.Sleep(30);

            RamSnapshot after = GetSnapshot(true);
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

            // Include reclaimed Standby bytes when Kernel Standby purge moved pages into Free+Zero
            if (after.FreeAndZeroBytes > before.FreeAndZeroBytes)
            {
                double freeDelta = (double)(after.FreeAndZeroBytes - before.FreeAndZeroBytes);
                if (kernelSuccess && freeDelta > freedBytes)
                {
                    freedBytes = freeDelta;
                }
                else if (freedBytes < 1024 * 1024)
                {
                    freedBytes = freeDelta;
                }
            }

            double freedMB = freedBytes / (1024.0 * 1024.0);
            double freedGB = freedBytes / (1024.0 * 1024.0 * 1024.0);

            string protSummary = string.Join(", ", protectedDisplay.ToArray());
            if (protectedUnique.Count > protectedDisplay.Count)
                protSummary += string.Format(" (+{0})", protectedUnique.Count - protectedDisplay.Count);

            string gameSummary = string.Join(", ", gameDisplay.ToArray());
            if (gameUnique.Count > gameDisplay.Count)
                gameSummary += string.Format(" (+{0})", gameUnique.Count - gameDisplay.Count);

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
                AudioProtectedCount = audioProtectedCount,
                IdleSkippedCount = idleSkippedCount,
                SystemProtectedCount = systemProtectedCount,
                ProtectedProcessNames = protSummary,
                ProtectedGameNames = gameSummary,
                KernelCleaned = kernelSuccess,
                StandbyAction = standbyAction,
                UsedIdleOnlyTrim = useIdleOnlyTrim,
                ElapsedMs = sw.ElapsedMilliseconds
            };
        }

        public static void SelfTrimWorkingSet()
        {
            try
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, false);
                NativeMethods.EmptyWorkingSet(NativeMethods.GetCurrentProcess());
            }
            catch { }
        }

        private static void TrimSystemFileCache()
        {
            NativeMethods.SYSTEM_FILECACHE_INFORMATION sfci = new NativeMethods.SYSTEM_FILECACHE_INFORMATION();
            sfci.MinimumWorkingSet = (IntPtr)(-1);
            sfci.MaximumWorkingSet = (IntPtr)(-1);
            int sz = Marshal.SizeOf(typeof(NativeMethods.SYSTEM_FILECACHE_INFORMATION));
            IntPtr ptr = Marshal.AllocHGlobal(sz);
            try
            {
                Marshal.StructureToPtr(sfci, ptr, false);
                NativeMethods.NtSetSystemInformation(NativeMethods.SystemFileCacheInformation, ptr, sz);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }

        private static uint CallMemoryListCommand(NativeMethods.SYSTEM_MEMORY_LIST_COMMAND command)
        {
            IntPtr ptr = Marshal.AllocHGlobal(sizeof(int));
            try
            {
                Marshal.WriteInt32(ptr, (int)command);
                return NativeMethods.NtSetSystemInformation(
                    NativeMethods.SystemMemoryListInformation,
                    ptr,
                    sizeof(int));
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }

        public static void Cleanup()
        {
            lock (_memListLock)
            {
                if (_memListBuffer != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(_memListBuffer);
                    _memListBuffer = IntPtr.Zero;
                }
            }
        }
    }
}
