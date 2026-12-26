using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace RamOPT
{
    /// <summary>
    /// Audio Shield — Queries Windows Core Audio (IAudioSessionManager2) on-demand during clean
    /// to detect PIDs actively outputting audio (e.g., Discord voice calls, Spotify, YouTube playback).
    /// Zero external dependencies and zero background polling overhead.
    /// </summary>
    public static class AudioShield
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorCom { }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
        }

        // Exact vtable of IMMDevice (Activate, OpenPropertyStore, GetId, GetState)
        [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            [PreserveSig] int OpenPropertyStore(int stgmAccess, out IntPtr ppProperties);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
            [PreserveSig] int GetState(out int pdwState);
        }

        [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionManager2
        {
            [PreserveSig] int GetAudioSessionControl(IntPtr AudioSessionGuid, int StreamFlags, out IntPtr SessionControl);
            [PreserveSig] int GetSimpleAudioVolume(IntPtr AudioSessionGuid, int StreamFlags, out IntPtr AudioVolume);
            [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator SessionEnum);
        }

        [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int SessionCount);
            [PreserveSig] int GetSession(int SessionCount, out IAudioSessionControl Session);
        }

        // Exact 9-method vtable of IAudioSessionControl (derived from IUnknown)
        [Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl
        {
            [PreserveSig] int GetState(out int pRetVal);
            [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
            [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
            [PreserveSig] int GetGroupingParam(out Guid pRetVal);
            [PreserveSig] int SetGroupingParam(ref Guid Override, ref Guid EventContext);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr NewNotifications);
            [PreserveSig] int UnregisterAudioSessionNotification(IntPtr NewNotifications);
        }

        // Exact vtable of IAudioSessionControl2 (inherits all 9 methods of IAudioSessionControl, then adds 5)
        [Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl2
        {
            [PreserveSig] int GetState(out int pRetVal);
            [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
            [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
            [PreserveSig] int GetGroupingParam(out Guid pRetVal);
            [PreserveSig] int SetGroupingParam(ref Guid Override, ref Guid EventContext);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr NewNotifications);
            [PreserveSig] int UnregisterAudioSessionNotification(IntPtr NewNotifications);
            [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig] int GetProcessId(out uint pRetVal);
            [PreserveSig] int IsSystemSoundsSession();
            [PreserveSig] int SetDuckingPreference(bool optOut);
        }

        [Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioMeterInformation
        {
            [PreserveSig] int GetPeakValue(out float pfPeak);
        }

        private const int AudioSessionStateActive = 1;
        private const int eRender = 0;
        private const int eCapture = 1;
        private const int eConsole = 0;
        private const int eCommunications = 2;
        private const int CLSCTX_ALL = 23;

        /// <summary>
        /// Returns PIDs of processes actively outputting audio or using an active microphone (voice calls).
        /// - Deduplicates identical Console/Communications endpoints so silent browser tabs never bypass peak filtering.
        /// - Protects active microphone capture sessions (Discord/Teams/Zoom/OBS) even during brief pauses in speech.
        /// </summary>
        public static HashSet<int> GetActiveAudioPids()
        {
            HashSet<int> pids = new HashSet<int>();
            IMMDeviceEnumerator enumerator = null;

            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                HashSet<string> visitedDevices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // 1. Primary render output: require audible peak (>= 0.0005) to ignore muted/silent browser tabs
                CollectFromEndpoint(enumerator, eRender, eConsole, true, visitedDevices, pids);

                // 2. Dedicated communications render output (only if distinct physical device from Console)
                CollectFromEndpoint(enumerator, eRender, eCommunications, false, visitedDevices, pids);

                // 3. Active microphone capture sessions (voice calls in Discord/Teams/Zoom/OBS even between words!)
                CollectFromEndpoint(enumerator, eCapture, eCommunications, false, visitedDevices, pids);
                CollectFromEndpoint(enumerator, eCapture, eConsole, false, visitedDevices, pids);
            }
            catch
            {
            }
            finally
            {
                if (enumerator != null)
                {
                    try { Marshal.ReleaseComObject(enumerator); } catch { }
                }
            }

            return pids;
        }

        private static void CollectFromEndpoint(
            IMMDeviceEnumerator enumerator,
            int dataFlow,
            int role,
            bool requireAudiblePeak,
            HashSet<string> visitedDevices,
            HashSet<int> pids)
        {
            IMMDevice device = null;
            IAudioSessionManager2 mgr = null;
            IAudioSessionEnumerator sessEnum = null;

            try
            {
                if (enumerator.GetDefaultAudioEndpoint(dataFlow, role, out device) != 0 || device == null)
                    return;

                string devId;
                if (device.GetId(out devId) == 0 && !string.IsNullOrEmpty(devId))
                {
                    if (!visitedDevices.Add(devId))
                        return; // Same physical endpoint already scanned!
                }

                Guid iid = typeof(IAudioSessionManager2).GUID;
                object mgrObj;
                if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out mgrObj) != 0 || mgrObj == null)
                    return;

                mgr = (IAudioSessionManager2)mgrObj;
                if (mgr.GetSessionEnumerator(out sessEnum) != 0 || sessEnum == null)
                    return;

                int count;
                if (sessEnum.GetCount(out count) != 0 || count <= 0)
                    return;

                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl ctrl = null;
                    try
                    {
                        if (sessEnum.GetSession(i, out ctrl) != 0 || ctrl == null)
                            continue;

                        int state;
                        if (ctrl.GetState(out state) != 0 || state != AudioSessionStateActive)
                            continue;

                        IAudioSessionControl2 ctrl2 = ctrl as IAudioSessionControl2;
                        if (ctrl2 == null)
                            continue;

                        uint pid;
                        if (ctrl2.GetProcessId(out pid) != 0 || pid == 0)
                            continue;

                        bool hasAudibleSignal = true;
                        if (requireAudiblePeak)
                        {
                            try
                            {
                                IAudioMeterInformation meter = ctrl as IAudioMeterInformation;
                                if (meter != null)
                                {
                                    float peak;
                                    if (meter.GetPeakValue(out peak) == 0 && peak < 0.0005f)
                                    {
                                        hasAudibleSignal = false;
                                    }
                                }
                            }
                            catch { }
                        }

                        if (hasAudibleSignal)
                        {
                            pids.Add((int)pid);
                        }
                    }
                    catch { }
                    finally
                    {
                        if (ctrl != null)
                        {
                            try { Marshal.ReleaseComObject(ctrl); } catch { }
                        }
                    }
                }
            }
            catch { }
            finally
            {
                if (sessEnum != null) try { Marshal.ReleaseComObject(sessEnum); } catch { }
                if (mgr != null) try { Marshal.ReleaseComObject(mgr); } catch { }
                if (device != null) try { Marshal.ReleaseComObject(device); } catch { }
            }
        }
    }
}
