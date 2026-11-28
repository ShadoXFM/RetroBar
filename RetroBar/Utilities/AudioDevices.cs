using NAudio.CoreAudioApi;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace RetroBar.Utilities
{
    /// <summary>The sound outputs of the computer, and which of them Windows plays on (for the quick settings' menu of outputs).</summary>
    public static class AudioDevices
    {
        public sealed record Output(string Id, string Name, bool IsDefault);

        public static List<Output> Outputs()
        {
            var list = new List<Output>();
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                string defaultId = null;
                try
                {
                    using MMDevice current = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    defaultId = current.ID;
                }
                catch (COMException)
                {
                }

                foreach (MMDevice device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                {
                    list.Add(new Output(device.ID, device.FriendlyName, device.ID == defaultId));
                    device.Dispose();
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
            }

            return list;
        }

        /// <summary>Makes a device the one Windows plays on (for the games and the music, and for calls).</summary>
        public static bool SetDefault(string id)
        {
            try
            {
                var policy = (IPolicyConfig)new PolicyConfigClient();
                foreach (int role in new[] { 0 /* console */, 1 /* multimedia */, 2 /* communications */ })
                {
                    if (policy.SetDefaultEndpoint(id, role) != 0)
                    {
                        return false;
                    }
                }

                return true;
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                return false;
            }
        }

        // The undocumented interface the sound settings use for it (the same in every program that switches the output). Only SetDefaultEndpoint is
        // used; the ones before it in the table have to be there, with their places.
        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string device, out IntPtr format);
            [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string device, [MarshalAs(UnmanagedType.Bool)] bool defaultFormat, out IntPtr format);
            [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string device);
            [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string device, IntPtr endpointFormat, IntPtr mixFormat);
            [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string device, [MarshalAs(UnmanagedType.Bool)] bool defaultPeriod, out long defaultPeriodValue, out long minimumPeriod);
            [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string device, ref long period);
            [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string device, out IntPtr mode);
            [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string device, IntPtr mode);
            [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string device, [MarshalAs(UnmanagedType.Bool)] bool fxStore, IntPtr key, out IntPtr value);
            [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string device, [MarshalAs(UnmanagedType.Bool)] bool fxStore, IntPtr key, IntPtr value);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string device, int role);
            [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string device, [MarshalAs(UnmanagedType.Bool)] bool visible);
        }

        [ComImport, Guid("294935CE-F637-4E7C-A41B-AB255460B862")]
        private class PolicyConfigClient
        {
        }
    }
}
