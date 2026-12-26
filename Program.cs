using System;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

namespace RamOPT
{
    static class Program
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int dwProcessId);
        private const int ATTACH_PARENT_PROCESS = -1;

        public static readonly int WM_SHOWME = NativeMethods.RegisterWindowMessage("RamOPT_ShowMe_Msg");
        private static Mutex _mutex = null;

        public static void ReleaseSingleInstanceMutex()
        {
            try
            {
                if (_mutex != null)
                {
                    try { _mutex.ReleaseMutex(); } catch { }
                    _mutex.Dispose();
                    _mutex = null;
                }
            }
            catch { }
        }

        private static bool TryAcquireMutex()
        {
            const string mutexName = "RamOPT_SingleInstance_Mutex";
            bool createdNew = false;

            try
            {
                // Allow standard-user secondary launches to inspect/detect an elevated Admin mutex cleanly!
                MutexSecurity security = new MutexSecurity();
                SecurityIdentifier worldSid = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
                security.AddAccessRule(new MutexAccessRule(
                    worldSid,
                    MutexRights.Synchronize | MutexRights.Modify,
                    AccessControlType.Allow));

                _mutex = new Mutex(true, mutexName, out createdNew, security);
                if (!createdNew)
                {
                    _mutex.Dispose();
                    _mutex = null;
                }
                return createdNew;
            }
            catch (UnauthorizedAccessException)
            {
                // An elevated instance already holds the mutex with restricted ACL -> treat as already running!
                _mutex = null;
                return false;
            }
            catch
            {
                // Fallback without custom ACL
                try
                {
                    _mutex = new Mutex(true, mutexName, out createdNew);
                    if (!createdNew)
                    {
                        _mutex.Dispose();
                        _mutex = null;
                    }
                    return createdNew;
                }
                catch
                {
                    _mutex = null;
                    return false;
                }
            }
        }

        [STAThread]
        static void Main(string[] args)
        {
            bool silentClean = false;
            bool startMinimized = false;
            bool isRestart = false;

            if (args != null && args.Length > 0)
            {
                foreach (string arg in args)
                {
                    if (arg.Equals("--clean", StringComparison.OrdinalIgnoreCase) ||
                        arg.Equals("-c", StringComparison.OrdinalIgnoreCase) ||
                        arg.Equals("--silent", StringComparison.OrdinalIgnoreCase) ||
                        arg.Equals("-s", StringComparison.OrdinalIgnoreCase))
                    {
                        silentClean = true;
                    }
                    else if (arg.Equals("--minimized", StringComparison.OrdinalIgnoreCase) ||
                             arg.Equals("-m", StringComparison.OrdinalIgnoreCase))
                    {
                        startMinimized = true;
                    }
                    else if (arg.Equals("--restart", StringComparison.OrdinalIgnoreCase))
                    {
                        isRestart = true;
                    }
                }
            }

            if (silentClean)
            {
                AttachConsole(ATTACH_PARENT_PROCESS);
                AppSettings settings = AppSettings.Load();
                GameDetector.LoadUserNonGames(settings.CustomNonGames);
                CleanResult res = MemoryEngine.PerformClean(settings.ProtectGames, settings);
                Console.WriteLine("\n[RAMOPT] PURGE_OK [" + res.StandbyAction + "]");
                Console.WriteLine(string.Format(">> FREED  : {0:0.00} GB ({1:0} MB)", res.FreedGB, res.FreedMB));
                Console.WriteLine(string.Format(">> RAM    : {0}% -> {1}% (Standby: {2:0.0} -> {3:0.0} MB)",
                    res.Before.LoadPercent, res.After.LoadPercent, res.Before.StandbyTotalMB, res.After.StandbyTotalMB));
                Console.WriteLine(string.Format(">> PROCS  : {0}/{1} cleaned in {2}ms", res.ProcessesCleaned, res.TotalProcesses, res.ElapsedMs));
                if (!string.IsNullOrEmpty(res.ProtectedProcessNames))
                {
                    Console.WriteLine(string.Format(">> SHIELD : {0} ({1})", res.ProtectedProcessesCount, res.ProtectedProcessNames));
                }
                GameDetector.Cleanup();
                MemoryEngine.Cleanup();
                return;
            }

            // Single-instance lock (retries up to 4s when elevating via --restart)
            bool acquired = false;
            int attempts = isRestart ? 40 : 1;
            for (int i = 0; i < attempts; i++)
            {
                acquired = TryAcquireMutex();
                if (acquired)
                    break;

                if (i < attempts - 1)
                    Thread.Sleep(100);
            }

            if (!acquired)
            {
                // Wake up existing instance (works even Medium->High integrity via ChangeWindowMessageFilterEx!)
                NativeMethods.PostMessage(NativeMethods.HWND_BROADCAST, WM_SHOWME, IntPtr.Zero, IntPtr.Zero);
                return;
            }

            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => { };
                AppDomain.CurrentDomain.UnhandledException += (s, e) => { };

                MainForm mainForm = new MainForm(startMinimized);
                Application.Run(mainForm);
            }
            finally
            {
                GameDetector.Cleanup();
                MemoryEngine.Cleanup();
                ReleaseSingleInstanceMutex();
            }
        }
    }
}
