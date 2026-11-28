using NAudio.CoreAudioApi;
using System;
using System.Runtime.InteropServices;

namespace RetroBar.Utilities
{
    /// <summary>
    /// The volume and the mute of the default speakers (the device Windows plays on), for the quick settings. It is used from the UI thread only. The device
    /// is looked up each time (a few microseconds), so that a change of the default device (headphones plugged in) is followed without a notification.
    /// </summary>
    public static class SystemVolume
    {
        private static MMDeviceEnumerator _enumerator;
        private static MMDevice _device;
        private static string _deviceId;

        private static MMDevice Device()
        {
            try
            {
                _enumerator ??= new MMDeviceEnumerator();
                MMDevice current = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                if (_device == null || _deviceId != current.ID)
                {
                    _device?.Dispose();
                    _device = current;
                    _deviceId = current.ID;
                }
                else
                {
                    current.Dispose();
                }

                return _device;
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException)
            {
                // No audio device (or the audio service is restarting).
                _device = null;
                _deviceId = null;
                return null;
            }
        }

        /// <summary>The volume (0 to 1) and whether it is muted; false when there is no device.</summary>
        public static bool TryGet(out float level, out bool muted)
        {
            level = 0;
            muted = false;
            try
            {
                MMDevice device = Device();
                if (device == null)
                {
                    return false;
                }

                level = device.AudioEndpointVolume.MasterVolumeLevelScalar;
                muted = device.AudioEndpointVolume.Mute;
                return true;
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
                return false;
            }
        }

        private static readonly object PendingLock = new();
        private static float _pending = -1;
        private static bool _running;

        /// <summary>
        /// Sets the volume from another thread, the latest value asked for only: a device that is slow to answer (a virtual one) would hold the slider
        /// at each step of a drag if it were set on the UI thread.
        /// </summary>
        public static void SetLevelAsync(float level)
        {
            lock (PendingLock)
            {
                _pending = level;
                if (_running)
                {
                    return;
                }

                _running = true;
            }

            System.Threading.Tasks.Task.Run(() =>
            {
                while (true)
                {
                    float next;
                    lock (PendingLock)
                    {
                        if (_pending < 0)
                        {
                            _running = false;
                            return;
                        }

                        next = _pending;
                        _pending = -1;
                    }

                    try
                    {
                        using var enumerator = new MMDeviceEnumerator();
                        using MMDevice device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                        device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(next, 0f, 1f);
                        if (next > 0 && device.AudioEndpointVolume.Mute)
                        {
                            device.AudioEndpointVolume.Mute = false;
                        }
                    }
                    catch (Exception ex) when (ex is COMException or InvalidOperationException)
                    {
                    }
                }
            });
        }

        public static void SetLevel(float level)
        {
            try
            {
                MMDevice device = Device();
                if (device != null)
                {
                    device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(level, 0f, 1f);
                    // Raising the volume from the keyboard or a slider ends a mute, as Windows' own does.
                    if (level > 0 && device.AudioEndpointVolume.Mute)
                    {
                        device.AudioEndpointVolume.Mute = false;
                    }
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
            }
        }

        public static void SetMuted(bool muted)
        {
            try
            {
                MMDevice device = Device();
                if (device != null)
                {
                    device.AudioEndpointVolume.Mute = muted;
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
            }
        }
    }
}
