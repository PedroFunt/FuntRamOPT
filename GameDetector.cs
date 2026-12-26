using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace RamOPT
{
    public class DetectedGameInfo
    {
        public int Pid { get; set; }
        public string Name { get; set; }
        public string Reason { get; set; }
        public DateTime DetectedAt { get; set; }
    }

    public struct ProcessSnapshotEntry
    {
        public int Pid;
        public int ParentPid;
        public string Name; // Without .exe extension, matching Process.ProcessName
        public long WorkingSetBytes;
        public ulong CpuTicks;
        public uint HandleCount;
    }

    /// <summary>
    /// RamOPT v1.1 Behavioral + Sticky-PID + Launcher-Tree Game Detector.
    /// - Zero Process.GetProcesses() allocations: uses reusable-buffer NtQuerySystemInformation(5).
    /// - Zero p.MainWindowHandle EnumWindows storms.
    /// - Fixed D3DKMT dedicated VRAM detection (dynamically discovers Aperture == 0 segments per adapter)
    ///   and multi-node GPU 3D engine utilization.
    /// - ParentPID launcher-child tracking (detects anti-cheat games without calling OpenProcess!).
    /// - Fixed 1440p/4K fullscreen check (DWMWA_EXTENDED_FRAME_BOUNDS + rejects WS_CAPTION & overlays + UWP CoreWindow).
    /// - Tracks per-process CPU idleness for Smart Idle-Only Working Set Trimming.
    /// </summary>
    public static class GameDetector
    {
        private static readonly object _lock = new object();
        private static readonly Dictionary<int, DetectedGameInfo> _stickyGames = new Dictionary<int, DetectedGameInfo>();
        private static readonly HashSet<int> _ignoredSessionPids = new HashSet<int>();
        private static readonly HashSet<string> _userNonGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<int, ProcSample> _lastSamples = new Dictionary<int, ProcSample>();

        private static List<GpuAdapterMeta> _gpuAdapters = null;
        private static IntPtr _d3dBuffer = IntPtr.Zero;
        private static IntPtr _procBuffer = IntPtr.Zero;
        private static int _procBufferCap = 0;
        private static bool _isShutdown = false;

        private const int D3DBufSize = 2048;
        private const int D3DQueryInputOffset = 800; // 24-byte header + 776-byte D3DKMT_QUERYSTATISTICS_RESULT on x64

        private class GpuAdapterMeta
        {
            public NativeMethods.LUID Luid;
            public int NodeCount;
            public List<int> DedicatedVramSegments = new List<int>();
        }

        private struct ProcSample
        {
            public string Name;
            public ulong CpuTicks;
            public long GpuTicks;
            public long TimestampMs;
            public long GpuTimestampMs;
            public long LastCpuActiveMs;
            public double LastCpuPct;
        }

        // Known game launchers whose spawned child processes (excluding web helpers/installers) are games
        private static readonly HashSet<string> KnownGameLaunchers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "steam", "epicgameslauncher", "riotclientservices", "riotclientux",
            "eadesktop", "origin", "battle.net", "upc", "ubisoftconnect",
            "galaxyclient", "xboxpcapp", "playnite.desktopapp", "playnite.fullscreenapp",
            "curseforge", "prismlauncher", "modrinth app", "atlauncher", "gdlauncher", "heroic"
        };

        // Known non-game apps (browsers, overlays, wallpaper engines, creative tools, IDEs, utilities)
        private static readonly HashSet<string> NonGameProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // Browsers
            "chrome", "brave", "msedge", "firefox", "opera", "opera_gx", "vivaldi", "arc", "waterfox", "tor", "iexplore", "zen", "floorp",
            // Communication & Media
            "discord", "discordptb", "discordcanary", "spotify", "slack", "teams", "ms-teams", "telegram", "whatsapp",
            "vlc", "mpv", "mpc-hc", "mpc-hc64", "mpc-be64", "potplayermini64", "wmplayer", "music.ui", "video.ui",
            "stremio", "kodi", "plex", "plex media player",
            // Wallpapers, Overlays & GPU Creative Apps
            "wallpaper64", "wallpaper32", "ui32", "lively", "nvidia overlay", "nvidia share", "nvcontainer", "nvdisplay.container",
            "gamebar", "gamebarftserver", "gameoverlayui", "rtss", "rtsshooksloader64", "msiafterburner", "fancontrol",
            "blender", "resolve", "premiere", "adobe premiere pro", "photoshop", "afterfx", "illustrator",
            "unity", "unrealeditor", "figma", "notion", "obsidian", "ollama", "vmmem", "vmmemwsl",
            // IDEs, Editors & Shells
            "code", "cursor", "windsurf", "devenv", "antigravity ide", "antigravity", "agy", "rider64", "idea64", "pycharm64",
            "notepad", "notepad++", "sublime_text", "windowsterminal", "cmd", "powershell", "pwsh", "conhost",
            // OS, Anti-Virus, Peripherals & Launchers
            "explorer", "dwm", "taskmgr", "perfmon", "mmc", "regedit", "msiexec", "tiworker", "trustedinstaller",
            "msmpeng", "mpdefendercoreservice", "bdagent", "bdservicehost", "bdntwrk", "bdredline", "nissrv",
            "ramopt", "obs64", "obs32", "streamlabs obs",
            "voicemeeter", "voicemeeterpro", "voicemeeterpro_x64", "voicemeeter8", "voicemeeter8x64",
            "bitwarden", "hwinfo64", "hwinfo32",
            "aula hub", "aulawatcher", "mchose hub", "mchose hub watcher", "processlasso", "bitsumsessionagent",
            "windscribe", "radeonsoftware",
            "steam", "steamwebhelper", "steamservice", "epicgameslauncher", "epicwebhelper",
            "riotclientservices", "riotclientux", "riotclientcrashhandler", "battle.net", "agent",
            "eadesktop", "eabackgroundservice", "upc", "ubisoftconnect", "galaxyclient", "xboxpcapp",
            "crashpad_handler", "unitycrashhandler64", "ue4prereqsetup_x64", "vc_redist.x64",
            "onedrive", "dropbox", "googledrivefs", "anydesk", "teamviewer", "parsec", "parsecd",
            "snippingtool", "screenclippinghost", "lockapp", "shellexperiencehost", "startmenuexperiencehost",
            "searchhost", "applicationframehost", "systemsettings", "photos", "ms-photos", "textinputhost", "translucenttb"
        };

        private static readonly Stopwatch _clock = Stopwatch.StartNew();
        private static readonly int _cpuCount = Math.Max(1, Environment.ProcessorCount);

        public static void LoadUserNonGames(IEnumerable<string> items)
        {
            lock (_lock)
            {
                _userNonGames.Clear();
                if (items == null) return;
                foreach (string s in items)
                {
                    if (string.IsNullOrEmpty(s)) continue;
                    string clean = s.Trim();
                    if (clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && clean.Length > 4)
                        clean = clean.Substring(0, clean.Length - 4);
                    if (clean.Length > 0)
                        _userNonGames.Add(clean);
                }
            }
        }

        public static bool IsNonGame(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            if (NonGameProcesses.Contains(name)) return true;
            lock (_lock)
            {
                return _userNonGames.Contains(name);
            }
        }

        public static void IgnorePidForSession(int pid)
        {
            lock (_lock)
            {
                _stickyGames.Remove(pid);
                _ignoredSessionPids.Add(pid);
            }
        }

        public static void AddPermanentNonGame(int pid, string name)
        {
            lock (_lock)
            {
                _stickyGames.Remove(pid);
                _ignoredSessionPids.Add(pid);
                if (!string.IsNullOrEmpty(name))
                {
                    string clean = name.Trim();
                    if (clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && clean.Length > 4)
                        clean = clean.Substring(0, clean.Length - 4);
                    if (clean.Length > 0)
                        _userNonGames.Add(clean);
                }
            }
        }

        /// <summary>
        /// Zero-OpenProcess, low-allocation native process table snapshot via NtQuerySystemInformation(5).
        /// </summary>
        public static List<ProcessSnapshotEntry> CaptureProcessSnapshot()
        {
            List<ProcessSnapshotEntry> list = new List<ProcessSnapshotEntry>(256);

            lock (_lock)
            {
                if (_isShutdown)
                    return list;

                if (IntPtr.Size != 8)
                {
                    // Safe fallback for 32-bit environments
                    try
                    {
                        Process[] procs = Process.GetProcesses();
                        for (int i = 0; i < procs.Length; i++)
                        {
                            try
                            {
                                list.Add(new ProcessSnapshotEntry
                                {
                                    Pid = procs[i].Id,
                                    ParentPid = 0,
                                    Name = procs[i].ProcessName,
                                    WorkingSetBytes = procs[i].WorkingSet64,
                                    CpuTicks = 0,
                                    HandleCount = (uint)procs[i].HandleCount
                                });
                            }
                            catch { }
                            finally { try { procs[i].Dispose(); } catch { } }
                        }
                    }
                    catch { }
                    return list;
                }

                if (_procBuffer == IntPtr.Zero)
                {
                    _procBufferCap = 768 * 1024;
                    _procBuffer = Marshal.AllocHGlobal(_procBufferCap);
                }

                int needed = 0;
                uint status = NativeMethods.STATUS_INFO_LENGTH_MISMATCH;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    status = NativeMethods.NtQuerySystemInformation(
                        NativeMethods.SystemProcessInformation, _procBuffer, _procBufferCap, out needed);

                    if (status == 0)
                        break;

                    if (status == NativeMethods.STATUS_INFO_LENGTH_MISMATCH && needed > 0)
                    {
                        Marshal.FreeHGlobal(_procBuffer);
                        _procBuffer = IntPtr.Zero;
                        _procBufferCap = 0;
                        int newCap = needed + 131072;
                        _procBuffer = Marshal.AllocHGlobal(newCap);
                        _procBufferCap = newCap;
                    }
                    else
                    {
                        return list;
                    }
                }

                if (status != 0)
                    return list;

                int off = 0;
                while (off + 192 <= _procBufferCap)
                {
                    int next = Marshal.ReadInt32(_procBuffer, off);
                    long userTime = Marshal.ReadInt64(_procBuffer, off + 40);
                    long kernelTime = Marshal.ReadInt64(_procBuffer, off + 48);
                    ushort nameLenBytes = (ushort)Marshal.ReadInt16(_procBuffer, off + 56);
                    IntPtr namePtr = Marshal.ReadIntPtr(_procBuffer, off + 64);
                    long pid = Marshal.ReadInt64(_procBuffer, off + 80);
                    long ppid = Marshal.ReadInt64(_procBuffer, off + 88);
                    uint handles = (uint)Marshal.ReadInt32(_procBuffer, off + 96);
                    long ws = Marshal.ReadInt64(_procBuffer, off + 144);

                    if (pid > 4 && nameLenBytes > 0 && namePtr != IntPtr.Zero)
                    {
                        string rawName = Marshal.PtrToStringUni(namePtr, nameLenBytes / 2);
                        if (!string.IsNullOrEmpty(rawName))
                        {
                            string procName = rawName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && rawName.Length > 4
                                ? rawName.Substring(0, rawName.Length - 4)
                                : rawName;

                            list.Add(new ProcessSnapshotEntry
                            {
                                Pid = (int)pid,
                                ParentPid = (int)ppid,
                                Name = procName,
                                WorkingSetBytes = ws,
                                CpuTicks = (ulong)(userTime + kernelTime),
                                HandleCount = handles
                            });
                        }
                    }

                    if (next <= 0)
                        break;
                    off += next;
                }
            }

            return list;
        }

        /// <summary>
        /// Resolves real foreground PID, unwrapping UWP ApplicationFrameHost -> CoreWindow child PID.
        /// </summary>
        public static uint ResolveRealForegroundPid(IntPtr fgHwnd)
        {
            if (fgHwnd == IntPtr.Zero)
                return 0;

            uint fgPid = 0;
            NativeMethods.GetWindowThreadProcessId(fgHwnd, out fgPid);
            if (fgPid == 0)
                return 0;

            try
            {
                StringBuilder cls = new StringBuilder(64);
                if (NativeMethods.GetClassName(fgHwnd, cls, cls.Capacity) > 0 &&
                    cls.ToString().Equals("ApplicationFrameWindow", StringComparison.OrdinalIgnoreCase))
                {
                    uint childRealPid = 0;
                    NativeMethods.EnumChildWindows(fgHwnd, (childHwnd, lParam) =>
                    {
                        uint cPid;
                        NativeMethods.GetWindowThreadProcessId(childHwnd, out cPid);
                        if (cPid != 0 && cPid != fgPid)
                        {
                            childRealPid = cPid;
                            return false;
                        }
                        return true;
                    }, IntPtr.Zero);

                    if (childRealPid != 0)
                        return childRealPid;
                }
            }
            catch { }

            return fgPid;
        }

        private static void EnsureGpuAdapters(bool forceRefresh = false)
        {
            if (_gpuAdapters != null && !forceRefresh)
                return;

            _gpuAdapters = new List<GpuAdapterMeta>();
            try
            {
                if (IntPtr.Size != 8 || _isShutdown)
                    return;

                if (_d3dBuffer == IntPtr.Zero)
                {
                    _d3dBuffer = Marshal.AllocHGlobal(D3DBufSize);
                }

                var en = new NativeMethods.D3DKMT_ENUMADAPTERS
                {
                    Adapters = new NativeMethods.D3DKMT_ADAPTERINFO[16]
                };

                if (NativeMethods.D3DKMTEnumAdapters(ref en) == 0 && en.NumAdapters > 0)
                {
                    HashSet<ulong> seen = new HashSet<ulong>();
                    for (int i = 0; i < en.NumAdapters && i < 16; i++)
                    {
                        var info = en.Adapters[i];
                        try
                        {
                            var close = new NativeMethods.D3DKMT_CLOSEADAPTER { hAdapter = info.hAdapter };
                            NativeMethods.D3DKMTCloseAdapter(ref close);
                        }
                        catch { }

                        ulong key = ((ulong)(uint)info.AdapterLuid.HighPart << 32) | info.AdapterLuid.LowPart;
                        if (!seen.Add(key))
                            continue;

                        // Query Adapter metadata: NbSegments and NodeCount
                        ZeroD3DHeader();
                        Marshal.WriteInt32(_d3dBuffer, 0, NativeMethods.D3DKMT_QUERYSTATISTICS_ADAPTER);
                        Marshal.WriteInt32(_d3dBuffer, 4, (int)info.AdapterLuid.LowPart);
                        Marshal.WriteInt32(_d3dBuffer, 8, info.AdapterLuid.HighPart);
                        if (NativeMethods.D3DKMTQueryStatistics(_d3dBuffer) != 0)
                            continue;

                        int nbSegs = Math.Min(16, Math.Max(0, Marshal.ReadInt32(_d3dBuffer, 24)));
                        int nbNodes = Math.Min(16, Math.Max(0, Marshal.ReadInt32(_d3dBuffer, 28)));

                        GpuAdapterMeta meta = new GpuAdapterMeta
                        {
                            Luid = info.AdapterLuid,
                            NodeCount = nbNodes
                        };

                        // Dynamically identify Dedicated VRAM segments (Aperture == 0 at Result+40 and CommitLimit > 64 MB)
                        for (int seg = 0; seg < nbSegs; seg++)
                        {
                            ZeroD3DHeader();
                            Marshal.WriteInt32(_d3dBuffer, 0, NativeMethods.D3DKMT_QUERYSTATISTICS_SEGMENT);
                            Marshal.WriteInt32(_d3dBuffer, 4, (int)info.AdapterLuid.LowPart);
                            Marshal.WriteInt32(_d3dBuffer, 8, info.AdapterLuid.HighPart);
                            Marshal.WriteInt32(_d3dBuffer, D3DQueryInputOffset, seg);

                            if (NativeMethods.D3DKMTQueryStatistics(_d3dBuffer) == 0)
                            {
                                long commitLimit = Marshal.ReadInt64(_d3dBuffer, 24);
                                int apertureFlag = Marshal.ReadInt32(_d3dBuffer, 24 + 40);
                                if (apertureFlag == 0 && commitLimit > 64L * 1024L * 1024L)
                                {
                                    meta.DedicatedVramSegments.Add(seg);
                                }
                            }
                        }

                        // Skip virtual display adapters with no dedicated VRAM and no compute/3D segments
                        if (meta.DedicatedVramSegments.Count > 0 || nbNodes > 0)
                        {
                            _gpuAdapters.Add(meta);
                        }
                    }
                }
            }
            catch
            {
            }
        }

        /// <summary>
        /// Checks whether a process has been genuinely idle (CPU < 1.5%) for at least minIdleSeconds.
        /// Used by Smart Idle-Only Trim to avoid re-inflation stutters on active background apps.
        /// </summary>
        public static bool IsProcessIdle(int pid, int minIdleSeconds)
        {
            long nowMs = _clock.ElapsedMilliseconds;
            lock (_lock)
            {
                ProcSample sample;
                if (!_lastSamples.TryGetValue(pid, out sample))
                    return false; // Unknown baseline -> be conservative

                if (sample.LastCpuPct >= 1.5)
                    return false;

                return (nowMs - sample.LastCpuActiveMs) >= (minIdleSeconds * 1000L);
            }
        }

        /// <summary>
        /// Ultra-fast behavioral scan (~1-2ms, zero Process.GetProcesses(), zero p.MainWindowHandle EnumWindows storm).
        /// Can optionally receive an already captured process snapshot to avoid duplicate syscalls.
        /// </summary>
        public static List<DetectedGameInfo> SampleAndDetect(ulong totalSystemRamBytes, List<ProcessSnapshotEntry> preCaptured = null, bool queryGpu = true)
        {
            List<DetectedGameInfo> newlyDetected = new List<DetectedGameInfo>();
            long nowMs = _clock.ElapsedMilliseconds;

            List<ProcessSnapshotEntry> snapshot = preCaptured ?? CaptureProcessSnapshot();
            if (snapshot.Count == 0)
                return newlyDetected;

            lock (_lock)
            {
                if (_isShutdown)
                    return newlyDetected;

                if (queryGpu)
                    EnsureGpuAdapters();

                // 1. Check foreground window (with UWP unwrapping + DWM borderless check excluding overlays/captions)
                IntPtr fgHwnd = NativeMethods.GetForegroundWindow();
                uint fgPid = 0;
                bool isD3DFullscreen = false;
                bool isBorderlessFullscreen = false;

                if (fgHwnd != IntPtr.Zero && !NativeMethods.IsIconic(fgHwnd))
                {
                    fgPid = ResolveRealForegroundPid(fgHwnd);

                    try
                    {
                        int quns;
                        if (NativeMethods.SHQueryUserNotificationState(out quns) == 0 &&
                            quns == NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN)
                        {
                            isD3DFullscreen = true;
                        }
                    }
                    catch { }

                    if (!isD3DFullscreen)
                    {
                        isBorderlessFullscreen = IsTrueBorderlessFullscreen(fgHwnd);
                    }
                }

                // 2. Build fast launcher PID set from this snapshot (for zero-OpenProcess Launcher -> Child detection!)
                HashSet<int> alivePids = new HashSet<int>();
                Dictionary<int, string> launcherPids = new Dictionary<int, string>();
                for (int i = 0; i < snapshot.Count; i++)
                {
                    ProcessSnapshotEntry e = snapshot[i];
                    alivePids.Add(e.Pid);
                    if (KnownGameLaunchers.Contains(e.Name))
                    {
                        launcherPids[e.Pid] = e.Name;
                    }
                }

                ulong highRamBytes = totalSystemRamBytes > 0
                    ? Math.Max(400UL * 1024UL * 1024UL, (ulong)(totalSystemRamBytes * 0.14))
                    : 1500UL * 1024UL * 1024UL;

                for (int i = 0; i < snapshot.Count; i++)
                {
                    ProcessSnapshotEntry proc = snapshot[i];
                    int pid = proc.Pid;
                    string name = proc.Name;

                    // Update CPU usage & idle tracking for ALL meaningful processes (zero OpenProcess!)
                    double cpuPct = UpdateCpuSample(pid, name, proc.CpuTicks, nowMs);

                    if (_ignoredSessionPids.Contains(pid))
                        continue;

                    // Already shielded in sticky table? Verify name matches (protects against Windows PID reuse!)
                    DetectedGameInfo existingSticky;
                    if (_stickyGames.TryGetValue(pid, out existingSticky))
                    {
                        if (string.Equals(existingSticky.Name, name, StringComparison.OrdinalIgnoreCase))
                            continue;
                        _stickyGames.Remove(pid);
                    }

                    if (IsNonGame(name) || MemoryEngine.IsEssentialSystemProcess(name))
                        continue;

                    // Signal 1 (Fast Name Path): Known game exe / Unreal -Shipping
                    if (MemoryEngine.IsKnownGameName(name))
                    {
                        AddStickyGame(pid, name, "KNOWN_EXE", newlyDetected);
                        continue;
                    }

                    // Signal 2 (Zero-OpenProcess Anti-Cheat Proof): Direct child of a known game launcher!
                    string parentLauncher;
                    if (proc.ParentPid > 4 && launcherPids.TryGetValue(proc.ParentPid, out parentLauncher) &&
                        proc.WorkingSetBytes >= 64L * 1024L * 1024L)
                    {
                        AddStickyGame(pid, name, "PPID:" + parentLauncher, newlyDetected);
                        continue;
                    }

                    bool isFg = (fgPid != 0 && (uint)pid == fgPid);

                    // Signal 3: DirectX Exclusive Fullscreen foreground process
                    if (isFg && isD3DFullscreen && proc.WorkingSetBytes >= 64L * 1024L * 1024L)
                    {
                        AddStickyGame(pid, name, "D3D_FULLSCREEN", newlyDetected);
                        continue;
                    }

                    // Signal 4: True Borderless Fullscreen foreground process (excludes maximized WS_CAPTION & overlays!)
                    if (isFg && isBorderlessFullscreen && proc.WorkingSetBytes >= 140L * 1024L * 1024L)
                    {
                        AddStickyGame(pid, name, "BORDERLESS_FS", newlyDetected);
                        continue;
                    }

                    // Signal 5: Sustained CPU + High RAM (foreground or large non-browser process; zero OpenProcess!)
                    // Normalized for high-core-count CPUs (single-core heavy game = ~100/cores %)
                    double oneCoreThreshold = Math.Max(4.0, Math.Min(8.0, 90.0 / _cpuCount));
                    if (isFg && ((cpuPct >= oneCoreThreshold && proc.WorkingSetBytes >= 300L * 1024L * 1024L) ||
                                 (cpuPct >= 3.0 && (ulong)proc.WorkingSetBytes >= highRamBytes)))
                    {
                        AddStickyGame(pid, name, string.Format("CPU:{0:0}%+RAM", cpuPct), newlyDetected);
                        continue;
                    }

                    // Signal 6 (GPU/VRAM via D3DKMT): Only inspect heavy candidates (>= 180 MB) when queryGpu is true
                    if (!queryGpu || proc.WorkingSetBytes < 180L * 1024L * 1024L || _gpuAdapters == null || _gpuAdapters.Count == 0)
                        continue;

                    IntPtr hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_INFORMATION, false, pid);
                    if (hProc == IntPtr.Zero)
                        continue; // Anti-cheat blocked -> gracefully skipped without retry spam!

                    try
                    {
                        long gpuVramBytes;
                        long gpuNodeTicks;
                        long gpuSysBytes;
                        QueryGpuStats(hProc, out gpuNodeTicks, out gpuVramBytes, out gpuSysBytes);

                        double gpuPct = UpdateGpuSample(pid, gpuNodeTicks, nowMs);

                        // Dedicated VRAM >= 250 MB on real non-aperture GPU segment (e.g. RTX 2060 Seg[1])
                        if (gpuVramBytes >= 250L * 1024L * 1024L)
                        {
                            AddStickyGame(pid, name, string.Format("VRAM:{0:0}MB", gpuVramBytes / (1024.0 * 1024.0)), newlyDetected);
                            continue;
                        }

                        // Active 3D/Compute GPU utilization >= 8%
                        if (gpuPct >= 8.0)
                        {
                            AddStickyGame(pid, name, string.Format("GPU_3D:{0:0}%", gpuPct), newlyDetected);
                            continue;
                        }

                        // Shared DX12 GPU memory + active CPU on foreground process
                        if (isFg && gpuSysBytes >= 300L * 1024L * 1024L && cpuPct >= 3.0)
                        {
                            AddStickyGame(pid, name, "GPU+CPU", newlyDetected);
                            continue;
                        }
                    }
                    finally
                    {
                        NativeMethods.CloseHandle(hProc);
                    }
                }

                PruneDeadEntries(alivePids);
            }

            return newlyDetected;
        }

        private static double UpdateCpuSample(int pid, string name, ulong cpuTicks, long nowMs)
        {
            double cpuPct = 0.0;
            ProcSample prev;
            if (_lastSamples.TryGetValue(pid, out prev) &&
                string.Equals(prev.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                long dtMs = nowMs - prev.TimestampMs;
                if (dtMs >= 500)
                {
                    double dtTicks = dtMs * 10000.0;
                    if (cpuTicks >= prev.CpuTicks)
                    {
                        cpuPct = ((cpuTicks - prev.CpuTicks) / (dtTicks * _cpuCount)) * 100.0;
                    }
                    prev.CpuTicks = cpuTicks;
                    prev.TimestampMs = nowMs;
                    prev.LastCpuPct = cpuPct;
                    if (cpuPct >= 1.5)
                        prev.LastCpuActiveMs = nowMs;
                    _lastSamples[pid] = prev;
                }
                else
                {
                    cpuPct = prev.LastCpuPct;
                }
            }
            else
            {
                _lastSamples[pid] = new ProcSample
                {
                    Name = name,
                    CpuTicks = cpuTicks,
                    GpuTicks = 0,
                    TimestampMs = nowMs,
                    GpuTimestampMs = 0,
                    LastCpuActiveMs = nowMs,
                    LastCpuPct = 0.0
                };
            }
            return cpuPct;
        }

        private static double UpdateGpuSample(int pid, long gpuTicks, long nowMs)
        {
            double gpuPct = 0.0;
            ProcSample sample;
            if (_lastSamples.TryGetValue(pid, out sample))
            {
                if (sample.GpuTimestampMs > 0 && gpuTicks >= sample.GpuTicks)
                {
                    long dtMs = nowMs - sample.GpuTimestampMs;
                    if (dtMs >= 500)
                    {
                        gpuPct = ((gpuTicks - sample.GpuTicks) / (dtMs * 10000.0)) * 100.0;
                        sample.GpuTicks = gpuTicks;
                        sample.GpuTimestampMs = nowMs;
                        _lastSamples[pid] = sample;
                    }
                }
                else
                {
                    sample.GpuTicks = gpuTicks;
                    sample.GpuTimestampMs = nowMs;
                    _lastSamples[pid] = sample;
                }
            }
            return gpuPct;
        }

        private static void AddStickyGame(int pid, string name, string reason, List<DetectedGameInfo> newlyDetected)
        {
            DetectedGameInfo info = new DetectedGameInfo
            {
                Pid = pid,
                Name = name,
                Reason = reason,
                DetectedAt = DateTime.Now
            };
            _stickyGames[pid] = info;
            if (newlyDetected != null)
            {
                newlyDetected.Add(info);
            }
        }

        public static void RegisterStickyGame(int pid, string name, string reason)
        {
            lock (_lock)
            {
                if (_ignoredSessionPids.Contains(pid))
                    return;

                if (!_stickyGames.ContainsKey(pid))
                {
                    _stickyGames[pid] = new DetectedGameInfo
                    {
                        Pid = pid,
                        Name = name,
                        Reason = reason,
                        DetectedAt = DateTime.Now
                    };
                }
            }
        }

        public static bool IsStickyGame(int pid)
        {
            lock (_lock)
            {
                return _stickyGames.ContainsKey(pid);
            }
        }

        public static int ActiveStickyGameCount
        {
            get
            {
                lock (_lock)
                {
                    return _stickyGames.Count;
                }
            }
        }

        public static List<DetectedGameInfo> GetActiveStickyGames()
        {
            lock (_lock)
            {
                return new List<DetectedGameInfo>(_stickyGames.Values);
            }
        }

        private static void PruneDeadEntries(HashSet<int> alivePids)
        {
            List<int> dead = null;
            foreach (int pid in _stickyGames.Keys)
            {
                if (!alivePids.Contains(pid))
                {
                    if (dead == null) dead = new List<int>();
                    dead.Add(pid);
                }
            }
            if (dead != null)
            {
                for (int i = 0; i < dead.Count; i++)
                    _stickyGames.Remove(dead[i]);
            }

            dead = null;
            foreach (int pid in _lastSamples.Keys)
            {
                if (!alivePids.Contains(pid))
                {
                    if (dead == null) dead = new List<int>();
                    dead.Add(pid);
                }
            }
            if (dead != null)
            {
                for (int i = 0; i < dead.Count; i++)
                    _lastSamples.Remove(dead[i]);
            }

            dead = null;
            foreach (int pid in _ignoredSessionPids)
            {
                if (!alivePids.Contains(pid))
                {
                    if (dead == null) dead = new List<int>();
                    dead.Add(pid);
                }
            }
            if (dead != null)
            {
                for (int i = 0; i < dead.Count; i++)
                    _ignoredSessionPids.Remove(dead[i]);
            }
        }

        /// <summary>
        /// Accurate borderless fullscreen check:
        /// - Excludes cloaked/invisible windows, transparent/tool/no-activate overlays (NVIDIA Overlay, TextInputHost)
        /// - Excludes normal maximized desktop windows with WS_CAPTION (fixes 1440p/4K false positives!)
        /// - Uses DWMWA_EXTENDED_FRAME_BOUNDS to avoid ~16px invisible DWM shadow border inflation.
        /// </summary>
        private static bool IsTrueBorderlessFullscreen(IntPtr hWnd)
        {
            try
            {
                if (!NativeMethods.IsWindowVisible(hWnd) || NativeMethods.IsIconic(hWnd))
                    return false;

                int cloaked = 0;
                if (NativeMethods.DwmGetWindowAttribute(hWnd, NativeMethods.DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0 && cloaked != 0)
                    return false;

                long exStyle = NativeMethods.GetWindowLongPtr(hWnd, NativeMethods.GWL_EXSTYLE).ToInt64();
                if ((exStyle & (NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE)) != 0)
                    return false;

                long style = NativeMethods.GetWindowLongPtr(hWnd, NativeMethods.GWL_STYLE).ToInt64();
                if ((style & NativeMethods.WS_CAPTION) == NativeMethods.WS_CAPTION)
                    return false; // Standard window with titlebar (e.g., maximized app on 1440p/4K)

                NativeMethods.RECT winRect;
                if (NativeMethods.DwmGetWindowAttribute(hWnd, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, out winRect, Marshal.SizeOf(typeof(NativeMethods.RECT))) != 0)
                {
                    if (!NativeMethods.GetWindowRect(hWnd, out winRect))
                        return false;
                }

                int winW = winRect.Right - winRect.Left;
                int winH = winRect.Bottom - winRect.Top;
                if (winW < 640 || winH < 480)
                    return false;

                IntPtr hMon = NativeMethods.MonitorFromWindow(hWnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
                if (hMon == IntPtr.Zero)
                    return false;

                NativeMethods.MONITORINFO mi = new NativeMethods.MONITORINFO();
                mi.cbSize = (uint)Marshal.SizeOf(typeof(NativeMethods.MONITORINFO));
                if (!NativeMethods.GetMonitorInfo(hMon, ref mi))
                    return false;

                int monW = mi.rcMonitor.Right - mi.rcMonitor.Left;
                int monH = mi.rcMonitor.Bottom - mi.rcMonitor.Top;

                return winW >= monW - 4 && winH >= monH - 4;
            }
            catch
            {
                return false;
            }
        }

        private static void QueryGpuStats(IntPtr hProc, out long maxNodeTicks, out long maxVramBytes, out long maxSysBytes)
        {
            maxNodeTicks = 0;
            maxVramBytes = 0;
            maxSysBytes = 0;

            if (_d3dBuffer == IntPtr.Zero || _gpuAdapters == null || _gpuAdapters.Count == 0)
                return;

            for (int a = 0; a < _gpuAdapters.Count; a++)
            {
                GpuAdapterMeta meta = _gpuAdapters[a];
                NativeMethods.LUID luid = meta.Luid;

                // 1. Type=1 (PROCESS): verify process has GPU context + read GPU SystemMemory
                ZeroD3DHeader();
                Marshal.WriteInt32(_d3dBuffer, 0, NativeMethods.D3DKMT_QUERYSTATISTICS_PROCESS);
                Marshal.WriteInt32(_d3dBuffer, 4, (int)luid.LowPart);
                Marshal.WriteInt32(_d3dBuffer, 8, luid.HighPart);
                Marshal.WriteIntPtr(_d3dBuffer, 16, hProc);

                if (NativeMethods.D3DKMTQueryStatistics(_d3dBuffer) != 0)
                    continue;

                long sysBytes = Marshal.ReadInt64(_d3dBuffer, 32);
                if (sysBytes > maxSysBytes)
                    maxSysBytes = sysBytes;

                // 2. Type=4 (PROCESS_SEGMENT): query ALL real dedicated VRAM segments (Aperture == 0, e.g. RTX 2060 Seg[1]!)
                long adapterVram = 0;
                for (int s = 0; s < meta.DedicatedVramSegments.Count; s++)
                {
                    ZeroD3DHeader();
                    Marshal.WriteInt32(_d3dBuffer, 0, NativeMethods.D3DKMT_QUERYSTATISTICS_PROCESS_SEGMENT);
                    Marshal.WriteInt32(_d3dBuffer, 4, (int)luid.LowPart);
                    Marshal.WriteInt32(_d3dBuffer, 8, luid.HighPart);
                    Marshal.WriteIntPtr(_d3dBuffer, 16, hProc);
                    Marshal.WriteInt32(_d3dBuffer, D3DQueryInputOffset, meta.DedicatedVramSegments[s]);

                    if (NativeMethods.D3DKMTQueryStatistics(_d3dBuffer) == 0)
                    {
                        long segBytes = Marshal.ReadInt64(_d3dBuffer, 24);
                        if (segBytes > 0)
                            adapterVram += segBytes;
                    }
                }
                if (adapterVram > maxVramBytes)
                    maxVramBytes = adapterVram;

                // 3. Type=6 (PROCESS_NODE): query primary 3D/Compute nodes (0..min(NodeCount, 6))
                int nodesToCheck = Math.Min(meta.NodeCount, 6);
                long adapterNodesTotal = 0;
                for (int n = 0; n < nodesToCheck; n++)
                {
                    ZeroD3DHeader();
                    Marshal.WriteInt32(_d3dBuffer, 0, NativeMethods.D3DKMT_QUERYSTATISTICS_PROCESS_NODE);
                    Marshal.WriteInt32(_d3dBuffer, 4, (int)luid.LowPart);
                    Marshal.WriteInt32(_d3dBuffer, 8, luid.HighPart);
                    Marshal.WriteIntPtr(_d3dBuffer, 16, hProc);
                    Marshal.WriteInt32(_d3dBuffer, D3DQueryInputOffset, n);

                    if (NativeMethods.D3DKMTQueryStatistics(_d3dBuffer) == 0)
                    {
                        long rt = Marshal.ReadInt64(_d3dBuffer, 24);
                        if (rt > 0)
                            adapterNodesTotal += rt;
                    }
                }
                if (adapterNodesTotal > maxNodeTicks)
                    maxNodeTicks = adapterNodesTotal;
            }
        }

        /// <summary>
        /// Zeroes only the 64-byte input/output header and the 16-byte query input tail at offset 800
        /// (eliminates 2,048 Marshal.WriteInt64 calls per query!).
        /// </summary>
        private static void ZeroD3DHeader()
        {
            for (int i = 0; i < 64; i += 8)
                Marshal.WriteInt64(_d3dBuffer, i, 0);
            Marshal.WriteInt64(_d3dBuffer, D3DQueryInputOffset, 0);
            Marshal.WriteInt64(_d3dBuffer, D3DQueryInputOffset + 8, 0);
        }

        public static void Cleanup()
        {
            lock (_lock)
            {
                _isShutdown = true;
                if (_d3dBuffer != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(_d3dBuffer);
                    _d3dBuffer = IntPtr.Zero;
                }
                if (_procBuffer != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(_procBuffer);
                    _procBuffer = IntPtr.Zero;
                    _procBufferCap = 0;
                }
                _gpuAdapters = null;
            }
        }
    }
}
