using System;
using System.Reflection;
using System.Security.Principal;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RamOPT
{
    /// <summary>
    /// Manages launching RamOPT automatically at Windows login (minimized in the system tray).
    /// - When elevated (Admin): registers a Scheduled Task directly via native COM (Schedule.Service)
    ///   with HighestAvailable privileges, current UserId, no battery restrictions, Normal priority,
    ///   and no 72-hour timeout — avoiding schtasks.exe process spawning and AV/EDR false positives.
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
                bool taskExists = TaskExistsViaCom();
                bool taskRemoved = !taskExists || DeleteTaskViaCom();
                bool regRemoved = DeleteRegistryEntry();
                if (taskExists && !taskRemoved)
                {
                    modeUsed = "ADMIN_REQUIRED";
                    return false;
                }
                modeUsed = "REMOVED";
                return taskRemoved || regRemoved;
            }

            // Avoid duplicate boot launches if an elevated task already exists
            if (NativeMethods.IsAdministrator())
            {
                DeleteRegistryEntry();
                if (CreateElevatedTaskViaCom(exePath))
                {
                    modeUsed = "TASK_ROOT";
                    return true;
                }
            }
            else if (TaskExistsViaCom())
            {
                // Already scheduled with highest privileges; don't add duplicate HKCU entry
                modeUsed = "TASK_ROOT";
                return true;
            }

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
                    if (key != null)
                    {
                        object val = key.GetValue(RegValueName);
                        if (val != null && !string.IsNullOrEmpty(val.ToString()))
                            return true;
                    }
                }
            }
            catch { }

            return TaskExistsViaCom();
        }

        private static bool TaskExistsViaCom()
        {
            object svc = null;
            object rootFolder = null;
            object task = null;
            try
            {
                Type t = Type.GetTypeFromProgID("Schedule.Service");
                if (t == null) return false;

                svc = Activator.CreateInstance(t);
                Invoke(svc, "Connect");
                rootFolder = Invoke(svc, "GetFolder", "\\");
                task = Invoke(rootFolder, "GetTask", TaskName);
                return task != null;
            }
            catch
            {
                return false;
            }
            finally
            {
                ReleaseCom(task);
                ReleaseCom(rootFolder);
                ReleaseCom(svc);
            }
        }

        private static bool CreateElevatedTaskViaCom(string exePath)
        {
            object svc = null;
            object rootFolder = null;
            object taskDef = null;
            object regInfo = null;
            object principal = null;
            object settings = null;
            object triggers = null;
            object trigger = null;
            object actions = null;
            object action = null;

            try
            {
                Type t = Type.GetTypeFromProgID("Schedule.Service");
                if (t == null) return false;

                svc = Activator.CreateInstance(t);
                Invoke(svc, "Connect");
                rootFolder = Invoke(svc, "GetFolder", "\\");
                taskDef = Invoke(svc, "NewTask", 0);

                regInfo = GetProp(taskDef, "RegistrationInfo");
                SetProp(regInfo, "Description", "Inicia o RamOPT automaticamente na bandeja do sistema.");

                string currentUser = null;
                try
                {
                    using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    {
                        currentUser = id.Name;
                    }
                }
                catch { }

                principal = GetProp(taskDef, "Principal");
                if (!string.IsNullOrEmpty(currentUser))
                {
                    SetProp(principal, "UserId", currentUser);
                }
                SetProp(principal, "LogonType", 3); // TASK_LOGON_INTERACTIVE_TOKEN
                SetProp(principal, "RunLevel", 1);  // TASK_RUNLEVEL_HIGHEST

                settings = GetProp(taskDef, "Settings");
                SetProp(settings, "Enabled", true);
                SetProp(settings, "DisallowStartIfOnBatteries", false);
                SetProp(settings, "StopIfGoingOnBatteries", false);
                SetProp(settings, "AllowHardTerminate", true);
                SetProp(settings, "StartWhenAvailable", true);
                SetProp(settings, "RunOnlyIfNetworkAvailable", false);
                SetProp(settings, "ExecutionTimeLimit", "PT0S"); // No 72h kill limit!
                SetProp(settings, "MultipleInstances", 2);       // TASK_INSTANCES_IGNORE_NEW
                SetProp(settings, "Priority", 5);                // Normal priority (not Below Normal 7)

                triggers = GetProp(taskDef, "Triggers");
                trigger = Invoke(triggers, "Create", 9); // TASK_TRIGGER_LOGON = 9
                if (!string.IsNullOrEmpty(currentUser))
                {
                    SetProp(trigger, "UserId", currentUser);
                }
                SetProp(trigger, "Enabled", true);

                actions = GetProp(taskDef, "Actions");
                action = Invoke(actions, "Create", 0); // TASK_ACTION_EXEC = 0
                SetProp(action, "Path", exePath);
                SetProp(action, "Arguments", "--minimized");

                // TASK_CREATE_OR_UPDATE = 6, TASK_LOGON_INTERACTIVE_TOKEN = 3
                object registered = Invoke(rootFolder, "RegisterTaskDefinition",
                    TaskName, taskDef, 6, null, null, 3, null);
                ReleaseCom(registered);
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                ReleaseCom(action);
                ReleaseCom(actions);
                ReleaseCom(trigger);
                ReleaseCom(triggers);
                ReleaseCom(settings);
                ReleaseCom(principal);
                ReleaseCom(regInfo);
                ReleaseCom(taskDef);
                ReleaseCom(rootFolder);
                ReleaseCom(svc);
            }
        }

        private static bool DeleteTaskViaCom()
        {
            object svc = null;
            object rootFolder = null;
            try
            {
                Type t = Type.GetTypeFromProgID("Schedule.Service");
                if (t == null) return false;

                svc = Activator.CreateInstance(t);
                Invoke(svc, "Connect");
                rootFolder = Invoke(svc, "GetFolder", "\\");
                Invoke(rootFolder, "DeleteTask", TaskName, 0);
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                ReleaseCom(rootFolder);
                ReleaseCom(svc);
            }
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

        private static object Invoke(object target, string method, params object[] args)
        {
            return target.GetType().InvokeMember(method, BindingFlags.InvokeMethod, null, target, args);
        }

        private static object GetProp(object target, string prop)
        {
            return target.GetType().InvokeMember(prop, BindingFlags.GetProperty, null, target, null);
        }

        private static void SetProp(object target, string prop, object val)
        {
            target.GetType().InvokeMember(prop, BindingFlags.SetProperty, null, target, new object[] { val });
        }

        private static void ReleaseCom(object obj)
        {
            if (obj != null)
            {
                try { System.Runtime.InteropServices.Marshal.ReleaseComObject(obj); } catch { }
            }
        }
    }
}
