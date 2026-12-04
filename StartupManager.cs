using System;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RamOPT
{
    /// <summary>
    /// Manages launching RamOPT automatically at Windows login (minimized in the system tray).
    /// - When elevated (Admin): registers a Scheduled Task via XML with HighestAvailable privileges,
    ///   no battery restrictions, and no 72-hour execution timeout (no UAC prompt on boot!).
    /// - When non-elevated (Standard): registers in HKCU\...\Run with --minimized.
    /// </summary>
    public static class StartupManager
    {
        private const string TaskName = "RamOPT_AutoStart";
        private const string RegRunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RegValueName = "RamOPT";

        public static bool SetEnabled(bool enable, out string modeUsed)
        {
            modeUsed = "NONE";
            string exePath = Application.ExecutablePath;

            if (!enable)
            {
                bool okTask = DeleteScheduledTask();
                bool okReg = DeleteRegistryEntry();
                modeUsed = "REMOVED";
                return okTask || okReg;
            }

            // Clean any stale registry entry first to avoid duplicate launches
            DeleteRegistryEntry();

            if (NativeMethods.IsAdministrator())
            {
                if (CreateElevatedScheduledTask(exePath))
                {
                    modeUsed = "TASK_ROOT";
                    return true;
                }
            }

            // Fallback (or standard user mode): HKCU\Run
            if (CreateRegistryEntry(exePath))
            {
                modeUsed = "HKCU_RUN";
                return true;
            }

            return false;
        }

        public static bool IsRegisteredInSystem()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegRunPath, false))
                {
                    if (key != null && key.GetValue(RegValueName) != null)
                        return true;
                }
            }
            catch { }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = string.Format("/Query /TN \"{0}\"", TaskName),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (p != null)
                    {
                        p.WaitForExit(2000);
                        if (p.ExitCode == 0)
                            return true;
                    }
                }
            }
            catch { }

            return false;
        }

        private static bool CreateElevatedScheduledTask(string exePath)
        {
            string xmlPath = null;
            try
            {
                string escapedExe = SecurityElement.Escape(exePath);
                string xml =
                    "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                    "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                    "  <RegistrationInfo>\r\n" +
                    "    <Description>Inicia o RamOPT automaticamente na bandeja do sistema.</Description>\r\n" +
                    "  </RegistrationInfo>\r\n" +
                    "  <Triggers>\r\n" +
                    "    <LogonTrigger>\r\n" +
                    "      <Enabled>true</Enabled>\r\n" +
                    "    </LogonTrigger>\r\n" +
                    "  </Triggers>\r\n" +
                    "  <Principals>\r\n" +
                    "    <Principal id=\"Author\">\r\n" +
                    "      <LogonType>InteractiveToken</LogonType>\r\n" +
                    "      <RunLevel>HighestAvailable</RunLevel>\r\n" +
                    "    </Principal>\r\n" +
                    "  </Principals>\r\n" +
                    "  <Settings>\r\n" +
                    "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
                    "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
                    "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
                    "    <AllowHardTerminate>true</AllowHardTerminate>\r\n" +
                    "    <StartWhenAvailable>true</StartWhenAvailable>\r\n" +
                    "    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\r\n" +
                    "    <AllowStartOnDemand>true</AllowStartOnDemand>\r\n" +
                    "    <Enabled>true</Enabled>\r\n" +
                    "    <Hidden>false</Hidden>\r\n" +
                    "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n" +
                    "    <Priority>7</Priority>\r\n" +
                    "  </Settings>\r\n" +
                    "  <Actions Context=\"Author\">\r\n" +
                    "    <Exec>\r\n" +
                    "      <Command>" + escapedExe + "</Command>\r\n" +
                    "      <Arguments>--minimized</Arguments>\r\n" +
                    "    </Exec>\r\n" +
                    "  </Actions>\r\n" +
                    "</Task>\r\n";

                xmlPath = Path.Combine(Path.GetTempPath(), "RamOPT_Task_" + Process.GetCurrentProcess().Id + ".xml");
                File.WriteAllText(xmlPath, xml, Encoding.Unicode);

                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = string.Format("/Create /TN \"{0}\" /XML \"{1}\" /F", TaskName, xmlPath),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (p != null)
                    {
                        p.WaitForExit(4000);
                        return p.ExitCode == 0;
                    }
                }
            }
            catch { }
            finally
            {
                if (!string.IsNullOrEmpty(xmlPath))
                {
                    try { File.Delete(xmlPath); } catch { }
                }
            }
            return false;
        }

        private static bool DeleteScheduledTask()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = string.Format("/Delete /TN \"{0}\" /F", TaskName),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (p != null)
                    {
                        p.WaitForExit(3000);
                        return p.ExitCode == 0;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool CreateRegistryEntry(string exePath)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegRunPath, true))
                {
                    if (key != null)
                    {
                        key.SetValue(RegValueName, string.Format("\"{0}\" --minimized", exePath), RegistryValueKind.String);
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool DeleteRegistryEntry()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegRunPath, true))
                {
                    if (key != null && key.GetValue(RegValueName) != null)
                    {
                        key.DeleteValue(RegValueName, false);
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }
    }
}
