using System;
using System.Runtime.InteropServices;

namespace RetroBar.Utilities
{
    /// <summary>
    /// The brightness of a monitor, by what the monitor itself offers on its cable (DDC/CI, the "high level monitor configuration" functions). A
    /// monitor that does not have it (or has it turned off in its own menu) has no brightness here: the quick settings show no slider for it. The calls
    /// talk to the monitor and take tens of milliseconds, so they are made off the UI thread.
    /// </summary>
    public static class MonitorBrightness
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PHYSICAL_MONITOR
        {
            public IntPtr Handle;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string Description;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

        [DllImport("dxva2.dll")]
        private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint count);

        [DllImport("dxva2.dll")]
        private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor, uint count, [Out] PHYSICAL_MONITOR[] monitors);

        [DllImport("dxva2.dll")]
        private static extern bool DestroyPhysicalMonitors(uint count, PHYSICAL_MONITOR[] monitors);

        [DllImport("dxva2.dll")]
        private static extern bool GetMonitorBrightness(IntPtr monitor, out uint minimum, out uint current, out uint maximum);

        [DllImport("dxva2.dll")]
        private static extern bool SetMonitorBrightness(IntPtr monitor, uint brightness);

        private const uint MONITOR_DEFAULTTONEAREST = 2;

        private static PHYSICAL_MONITOR[] Monitors(IntPtr window)
        {
            IntPtr monitor = MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST);
            if (monitor == IntPtr.Zero || !GetNumberOfPhysicalMonitorsFromHMONITOR(monitor, out uint count) || count == 0)
            {
                return Array.Empty<PHYSICAL_MONITOR>();
            }

            var monitors = new PHYSICAL_MONITOR[count];
            return GetPhysicalMonitorsFromHMONITOR(monitor, count, monitors) ? monitors : Array.Empty<PHYSICAL_MONITOR>();
        }

        /// <summary>The brightness (0 to 100) of the monitor the window is on, or null when the monitor has none.</summary>
        public static int? Get(IntPtr window)
        {
            PHYSICAL_MONITOR[] monitors = Monitors(window);
            try
            {
                foreach (PHYSICAL_MONITOR monitor in monitors)
                {
                    if (GetMonitorBrightness(monitor.Handle, out uint minimum, out uint current, out uint maximum) && maximum > minimum)
                    {
                        return (int)Math.Round((current - minimum) * 100.0 / (maximum - minimum));
                    }
                }

                return null;
            }
            finally
            {
                if (monitors.Length > 0)
                {
                    DestroyPhysicalMonitors((uint)monitors.Length, monitors);
                }
            }
        }

        public static void Set(IntPtr window, int percent)
        {
            PHYSICAL_MONITOR[] monitors = Monitors(window);
            try
            {
                foreach (PHYSICAL_MONITOR monitor in monitors)
                {
                    if (GetMonitorBrightness(monitor.Handle, out uint minimum, out _, out uint maximum) && maximum > minimum)
                    {
                        SetMonitorBrightness(monitor.Handle, (uint)Math.Round(minimum + Math.Clamp(percent, 0, 100) * (maximum - minimum) / 100.0));
                        return;
                    }
                }
            }
            finally
            {
                if (monitors.Length > 0)
                {
                    DestroyPhysicalMonitors((uint)monitors.Length, monitors);
                }
            }
        }
    }
}
