using System;
using System.Runtime.InteropServices;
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
                    _mutex.ReleaseMutex();
                    _mutex.Dispose();
                    _mutex = null;
                }
            }
            catch
            {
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

            // Silent CLI execution (Task Scheduler, scripts, shortcuts)
            if (silentClean)
            {
                AttachConsole(ATTACH_PARENT_PROCESS);
                AppSettings settings = AppSettings.Load();
                CleanResult res = MemoryEngine.PerformClean(settings.ProtectGames, settings);
                Console.WriteLine("\n[RAMOPT] PURGE_OK");
                Console.WriteLine(string.Format(">> FREED  : {0:0.00} GB ({1:0} MB)", res.FreedGB, res.FreedMB));
                Console.WriteLine(string.Format(">> RAM    : {0}% -> {1}%", res.Before.LoadPercent, res.After.LoadPercent));
                Console.WriteLine(string.Format(">> PROCS  : {0}/{1} cleaned in {2}ms", res.ProcessesCleaned, res.TotalProcesses, res.ElapsedMs));
                if (!string.IsNullOrEmpty(res.ProtectedProcessNames))
                {
                    Console.WriteLine(string.Format(">> SHIELD : {0} ({1})", res.ProtectedProcessesCount, res.ProtectedProcessNames));
                }
                return;
            }

            // Single instance lock (with brief wait when elevating/restarting)
            bool createdNew = false;
            int attempts = isRestart ? 25 : 1;
            for (int i = 0; i < attempts; i++)
            {
                _mutex = new Mutex(true, "RamOPT_SingleInstance_Mutex", out createdNew);
                if (createdNew)
                    break;

                _mutex.Dispose();
                _mutex = null;

                if (i < attempts - 1)
                {
                    Thread.Sleep(100);
                }
            }

            if (!createdNew)
            {
                // Wake up the existing window cleanly instead of showing a popup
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
                ReleaseSingleInstanceMutex();
            }
        }
    }
}
