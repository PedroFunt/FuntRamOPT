using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RamOPT
{
    public class DetectedGameInfo
    {
        public int Pid { get; set; }
        public string Name { get; set; }
        public string Reason { get; set; }
        public DateTime DetectedAt { get; set; }
    }

    /// <summary>
    /// Behavioral + Sticky-PID Game Detector.
    /// Detects running games via:
    ///   1. DirectX Exclusive Fullscreen (SHQueryUserNotificationState)
    ///   2. Borderless Fullscreen foreground window
    ///   3. Native GPU 3D utilization & GPU memory via D3DKMTQueryStatistics (gdi32.dll)
    ///   4. Sustained CPU + RAM profile (for 2D/Java/emulated games)
    ///   5. Known game folders / engine naming (reinforced)
    /// Once detected, a PID stays shielded until the game process terminates (survives Alt+Tab / pauses).
    /// </summary>
    public static class GameDetector
    {
        private static readonly object _lock = new object();
        private static readonly Dictionary<int, DetectedGameInfo> _stickyGames = new Dictionary<int, DetectedGameInfo>();
        private static readonly Dictionary<int, ProcSample> _lastSamples = new Dictionary<int, ProcSample>();
        private static List<NativeMethods.LUID> _gpuAdapters = null;
        private static IntPtr _d3dBuffer = IntPtr.Zero;
        private const int D3DBufSize = 2048;

        private struct ProcSample
        {
            public ulong CpuTicks;
            public long GpuNode0Ticks;
            public long TimestampMs;
        }

        // Known non-game apps that often use fullscreen, GPU acceleration or lots of RAM/CPU
        // (These can still be protected manually via Lista de Excecoes, or while actively in foreground)
        private static readonly HashSet<string> NonGameProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // Browsers
            "chrome", "brave", "msedge", "firefox", "opera", "opera_gx", "vivaldi", "arc", "waterfox", "tor", "iexplore",
            // Communication & Media
            "discord", "discordptb", "discordcanary", "spotify", "slack", "teams", "ms-teams", "telegram", "whatsapp",
            "vlc", "mpv", "mpc-hc", "mpc-hc64", "mpc-be64", "potplayermini64", "wmplayer", "music.ui", "video.ui",
            // IDEs, Editors & Shells
            "code", "devenv", "antigravity ide", "antigravity", "agy", "rider64", "idea64", "pycharm64",
            "notepad", "notepad++", "sublime_text", "windowsterminal", "cmd", "powershell", "pwsh", "conhost",
            // OS & Utility
            "explorer", "dwm", "taskmgr", "perfmon", "mmc", "regedit", "msiexec", "tiworker", "trustedinstaller",
            "msmpeng", "bdagent", "bdservicehost", "bdntwrk", "bdredline", "nissrv",
            "ramopt", "obs64", "obs32", "streamlabs obs", "nvidia share", "nvcontainer", "nvdisplay.container",
            "radeonsoftware", "steam", "steamwebhelper", "epicgameslauncher", "epicwebhelper",
            "riotclientservices", "riotclientux", "battle.net", "eadesktop", "upc", "galaxyclient", "xboxpcapp",
            "onedrive", "dropbox", "googledrivefs", "anydesk", "teamviewer", "parsec", "parsecd",
            "snippingtool", "screenclippinghost", "lockapp", "shellexperiencehost", "startmenuexperiencehost",
            "searchhost", "applicationframehost", "systemsettings", "photos", "ms-photos"
        };

        private static readonly Stopwatch _clock = Stopwatch.StartNew();
        private static readonly int _cpuCount = Math.Max(1, Environment.ProcessorCount);

        private static void EnsureGpuAdapters()
        {
            if (_gpuAdapters != null)
                return;

            _gpuAdapters = new List<NativeMethods.LUID>();
            try
            {
                if (IntPtr.Size != 8)
                    return; // Verified x64 D3DKMT struct offsets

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
                        ulong key = ((ulong)(uint)info.AdapterLuid.HighPart << 32) | info.AdapterLuid.LowPart;
                        if (seen.Add(key))
                        {
                            _gpuAdapters.Add(info.AdapterLuid);
                        }
                        try
                        {
                            var close = new NativeMethods.D3DKMT_CLOSEADAPTER { hAdapter = info.hAdapter };
                            NativeMethods.D3DKMTCloseAdapter(ref close);
                        }
                        catch { }
                    }
                }

                if (_gpuAdapters.Count > 0 && _d3dBuffer == IntPtr.Zero)
                {
                    _d3dBuffer = Marshal.AllocHGlobal(D3DBufSize);
                }
            }
            catch
            {
            }
        }

        /// <summary>
        /// Lightweight periodic behavioral scan (~1ms). Returns any newly detected games in this cycle.
        /// </summary>
        public static List<DetectedGameInfo> SampleAndDetect(ulong totalSystemRamBytes)
        {
            List<DetectedGameInfo> newlyDetected = new List<DetectedGameInfo>();
            long nowMs = _clock.ElapsedMilliseconds;

            lock (_lock)
            {
                EnsureGpuAdapters();

                // 1. Check foreground window for DirectX Exclusive Fullscreen or Borderless Fullscreen
                IntPtr fgHwnd = NativeMethods.GetForegroundWindow();
                uint fgPid = 0;
                bool isD3DFullscreen = false;
                bool isBorderlessFullscreen = false;

                if (fgHwnd != IntPtr.Zero && !NativeMethods.IsIconic(fgHwnd))
                {
                    NativeMethods.GetWindowThreadProcessId(fgHwnd, out fgPid);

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
                        isBorderlessFullscreen = IsWindowCoveringMonitor(fgHwnd);
                    }
                }

                HashSet<int> alivePids = new HashSet<int>();
                Process[] procs = null;
                try
                {
                    procs = Process.GetProcesses();
                }
                catch
                {
                    return newlyDetected;
                }

                ulong highRamBytes = totalSystemRamBytes > 0
                    ? Math.Max(350UL * 1024UL * 1024UL, (ulong)(totalSystemRamBytes * 0.14))
                    : 1500UL * 1024UL * 1024UL;

                for (int i = 0; i < procs.Length; i++)
                {
                    Process p = procs[i];
                    try
                    {
                        int pid = p.Id;
                        if (pid <= 4) continue;
                        alivePids.Add(pid);

                        string name = p.ProcessName;
                        if (string.IsNullOrEmpty(name))
                            continue;

                        // Already shielded in sticky table? Verify process name (protects against Windows PID reuse!)
                        DetectedGameInfo existingSticky;
                        if (_stickyGames.TryGetValue(pid, out existingSticky))
                        {
                            if (string.Equals(existingSticky.Name, name, StringComparison.OrdinalIgnoreCase))
                                continue;
                            _stickyGames.Remove(pid);
                        }

                        if (NonGameProcesses.Contains(name) || MemoryEngine.IsEssentialSystemProcess(name))
                            continue;

                        // Fast path: known game exe / Unreal shipping suffix
                        if (MemoryEngine.IsKnownGameName(name))
                        {
                            AddStickyGame(pid, name, "KNOWN_EXE", newlyDetected);
                            continue;
                        }

                        long wsBytes = p.WorkingSet64;
                        bool isFg = (fgPid != 0 && (uint)pid == fgPid);

                        // Signal A: DirectX Exclusive Fullscreen foreground process
                        if (isFg && isD3DFullscreen && wsBytes >= 80L * 1024L * 1024L)
                        {
                            AddStickyGame(pid, name, "D3D_FULLSCREEN", newlyDetected);
                            continue;
                        }

                        // Signal B: Borderless Fullscreen foreground process (with real memory footprint)
                        if (isFg && isBorderlessFullscreen && wsBytes >= 180L * 1024L * 1024L)
                        {
                            AddStickyGame(pid, name, "FULLSCREEN", newlyDetected);
                            continue;
                        }

                        // Only sample CPU/GPU on processes using meaningful RAM (>= 180 MB) to stay near 0% overhead
                        if (wsBytes < 180L * 1024L * 1024L)
                            continue;

                        bool hasWindow = isFg || (p.MainWindowHandle != IntPtr.Zero);

                        IntPtr hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_INFORMATION, false, pid);
                        if (hProc == IntPtr.Zero)
                        {
                            hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                        }
                        if (hProc == IntPtr.Zero)
                            continue;

                        try
                        {
                            // Query CPU ticks & GPU stats
                            ulong cpuTicks = QueryCpuTicks(hProc);
                            long gpuNode0Ticks = 0;
                            long gpuVramBytes = 0;
                            long gpuSysBytes = 0;
                            QueryGpuStats(hProc, out gpuNode0Ticks, out gpuVramBytes, out gpuSysBytes);

                            double cpuPct = 0.0;
                            double gpuPct = 0.0;

                            ProcSample prev;
                            if (_lastSamples.TryGetValue(pid, out prev))
                            {
                                long dtMs = nowMs - prev.TimestampMs;
                                if (dtMs >= 500)
                                {
                                    // FILETIME & D3DKMT RunningTime are both in 100ns ticks (10,000 ticks = 1 ms)
                                    double dtTicks = dtMs * 10000.0;
                                    if (cpuTicks >= prev.CpuTicks)
                                    {
                                        cpuPct = ((cpuTicks - prev.CpuTicks) / (dtTicks * _cpuCount)) * 100.0;
                                    }
                                    if (gpuNode0Ticks >= prev.GpuNode0Ticks)
                                    {
                                        gpuPct = ((gpuNode0Ticks - prev.GpuNode0Ticks) / dtTicks) * 100.0;
                                    }
                                }
                            }

                            _lastSamples[pid] = new ProcSample
                            {
                                CpuTicks = cpuTicks,
                                GpuNode0Ticks = gpuNode0Ticks,
                                TimestampMs = nowMs
                            };

                            // Signal C: Active 3D GPU usage (>= 8%) or significant Dedicated VRAM (>= 250 MB)
                            if (gpuPct >= 8.0)
                            {
                                AddStickyGame(pid, name, string.Format("GPU_3D:{0:0}%", gpuPct), newlyDetected);
                                continue;
                            }
                            if (gpuVramBytes >= 250L * 1024L * 1024L)
                            {
                                AddStickyGame(pid, name, string.Format("VRAM:{0:0}MB", gpuVramBytes / (1024.0 * 1024.0)), newlyDetected);
                                continue;
                            }
                            // High GPU system memory (shared/DX12) + visible window + active CPU
                            if (hasWindow && gpuSysBytes >= 300L * 1024L * 1024L && cpuPct >= 4.0)
                            {
                                AddStickyGame(pid, name, "GPU+CPU", newlyDetected);
                                continue;
                            }

                            // Signal D: Sustained CPU + RAM heuristic for visible windowed games (e.g. 2D/Java/emulators)
                            if (hasWindow && ((cpuPct >= 8.0 && wsBytes >= 350L * 1024L * 1024L) ||
                                              (cpuPct >= 4.0 && (ulong)wsBytes >= highRamBytes)))
                            {
                                AddStickyGame(pid, name, string.Format("CPU:{0:0}%+RAM", cpuPct), newlyDetected);
                                continue;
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
                        try { p.Dispose(); } catch { }
                    }
                }

                // Prune exited processes from sticky table and sample history
                PruneDeadEntries(alivePids);
            }

            return newlyDetected;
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
            List<int> deadSticky = null;
            foreach (int pid in _stickyGames.Keys)
            {
                if (!alivePids.Contains(pid))
                {
                    if (deadSticky == null) deadSticky = new List<int>();
                    deadSticky.Add(pid);
                }
            }
            if (deadSticky != null)
            {
                for (int i = 0; i < deadSticky.Count; i++)
                    _stickyGames.Remove(deadSticky[i]);
            }

            List<int> deadSamples = null;
            foreach (int pid in _lastSamples.Keys)
            {
                if (!alivePids.Contains(pid))
                {
                    if (deadSamples == null) deadSamples = new List<int>();
                    deadSamples.Add(pid);
                }
            }
            if (deadSamples != null)
            {
                for (int i = 0; i < deadSamples.Count; i++)
                    _lastSamples.Remove(deadSamples[i]);
            }
        }

        private static bool IsWindowCoveringMonitor(IntPtr hWnd)
        {
            try
            {
                NativeMethods.RECT winRect;
                if (!NativeMethods.GetWindowRect(hWnd, out winRect))
                    return false;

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

                return winW >= (int)(monW * 0.98) && winH >= (int)(monH * 0.98);
            }
            catch
            {
                return false;
            }
        }

        private static ulong QueryCpuTicks(IntPtr hProc)
        {
            NativeMethods.FILETIME c, e, k, u;
            if (NativeMethods.GetProcessTimes(hProc, out c, out e, out k, out u))
            {
                return k.ToUInt64() + u.ToUInt64();
            }
            return 0;
        }

        private static void QueryGpuStats(IntPtr hProc, out long maxNode0Ticks, out long maxVramBytes, out long maxSysBytes)
        {
            maxNode0Ticks = 0;
            maxVramBytes = 0;
            maxSysBytes = 0;

            if (_d3dBuffer == IntPtr.Zero || _gpuAdapters == null || _gpuAdapters.Count == 0)
                return;

            for (int a = 0; a < _gpuAdapters.Count; a++)
            {
                NativeMethods.LUID luid = _gpuAdapters[a];

                // 1. Type=1 (PROCESS) -> checks if process has GPU context + SystemMemory.BytesAllocated
                ZeroD3DBuffer();
                Marshal.WriteInt32(_d3dBuffer, 0, NativeMethods.D3DKMT_QUERYSTATISTICS_PROCESS);
                Marshal.WriteInt32(_d3dBuffer, 4, (int)luid.LowPart);
                Marshal.WriteInt32(_d3dBuffer, 8, luid.HighPart);
                Marshal.WriteIntPtr(_d3dBuffer, 16, hProc);

                if (NativeMethods.D3DKMTQueryStatistics(_d3dBuffer) != 0)
                    continue;

                long sysBytes = Marshal.ReadInt64(_d3dBuffer, 32);
                if (sysBytes > maxSysBytes)
                    maxSysBytes = sysBytes;

                // 2. Type=4 (PROCESS_SEGMENT, SegmentId=0) -> Dedicated VRAM BytesCommitted
                ZeroD3DBuffer();
                Marshal.WriteInt32(_d3dBuffer, 0, NativeMethods.D3DKMT_QUERYSTATISTICS_PROCESS_SEGMENT);
                Marshal.WriteInt32(_d3dBuffer, 4, (int)luid.LowPart);
                Marshal.WriteInt32(_d3dBuffer, 8, luid.HighPart);
                Marshal.WriteIntPtr(_d3dBuffer, 16, hProc);

                if (NativeMethods.D3DKMTQueryStatistics(_d3dBuffer) == 0)
                {
                    long segBytes = Marshal.ReadInt64(_d3dBuffer, 24);
                    if (segBytes > maxVramBytes)
                        maxVramBytes = segBytes;
                }

                // 3. Type=6 (PROCESS_NODE, NodeId=0 -> Primary 3D Engine) -> RunningTime (100ns ticks)
                ZeroD3DBuffer();
                Marshal.WriteInt32(_d3dBuffer, 0, NativeMethods.D3DKMT_QUERYSTATISTICS_PROCESS_NODE);
                Marshal.WriteInt32(_d3dBuffer, 4, (int)luid.LowPart);
                Marshal.WriteInt32(_d3dBuffer, 8, luid.HighPart);
                Marshal.WriteIntPtr(_d3dBuffer, 16, hProc);

                if (NativeMethods.D3DKMTQueryStatistics(_d3dBuffer) == 0)
                {
                    long runTime = Marshal.ReadInt64(_d3dBuffer, 24);
                    if (runTime > maxNode0Ticks)
                        maxNode0Ticks = runTime;
                }
            }
        }

        private static void ZeroD3DBuffer()
        {
            for (int i = 0; i < D3DBufSize; i += 8)
            {
                Marshal.WriteInt64(_d3dBuffer, i, 0);
            }
        }
    }
}
