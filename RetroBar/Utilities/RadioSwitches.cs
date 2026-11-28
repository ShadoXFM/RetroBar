using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Devices.Radios;

namespace RetroBar.Utilities
{
    /// <summary>
    /// The radios of the computer (Wi-Fi, Bluetooth, and any other) and their switches, for the quick settings: what Windows' own quick settings
    /// flips. "Airplane mode" is all of them off (the ones that were on are kept to be turned on again), which is what it is to Windows too, but
    /// is not Windows' own flag for it.
    /// </summary>
    public sealed class RadioSwitches
    {
        public sealed class State
        {
            public bool HasWifi { get; init; }
            public bool WifiOn { get; init; }
            public bool HasBluetooth { get; init; }
            public bool BluetoothOn { get; init; }

            /// <summary>There are radios, and none is on.</summary>
            public bool AirplaneOn { get; init; }
            public bool HasAny { get; init; }
        }

        private static readonly HashSet<string> AirplaneRestore = new();

        /// <summary>Whether Windows lets the program read and set the radios (not asked again once it has said).</summary>
        private static async Task<bool> AllowedAsync()
        {
            try
            {
                return await Radio.RequestAccessAsync() == RadioAccessStatus.Allowed;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static async Task<IReadOnlyList<Radio>> RadiosAsync()
        {
            try
            {
                return await AllowedAsync() ? await Radio.GetRadiosAsync() : Array.Empty<Radio>();
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
            {
                return Array.Empty<Radio>();
            }
        }

        public static async Task<State> ReadAsync()
        {
            IReadOnlyList<Radio> radios = await RadiosAsync();
            var wifi = radios.Where(r => r.Kind == RadioKind.WiFi).ToList();
            var bluetooth = radios.Where(r => r.Kind == RadioKind.Bluetooth).ToList();
            return new State
            {
                HasWifi = wifi.Count > 0,
                WifiOn = wifi.Any(r => r.State == RadioState.On),
                HasBluetooth = bluetooth.Count > 0,
                BluetoothOn = bluetooth.Any(r => r.State == RadioState.On),
                HasAny = radios.Count > 0,
                AirplaneOn = radios.Count > 0 && radios.All(r => r.State != RadioState.On),
            };
        }

        private static async Task SetAsync(IEnumerable<Radio> radios, bool on)
        {
            foreach (Radio radio in radios)
            {
                try
                {
                    await radio.SetStateAsync(on ? RadioState.On : RadioState.Off);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
                {
                    // That radio cannot be switched (a switch on the device, or a policy).
                }
            }
        }

        public static async Task SetKindAsync(RadioKind kind, bool on) => await SetAsync((await RadiosAsync()).Where(r => r.Kind == kind), on);

        public static async Task ToggleAirplaneAsync()
        {
            IReadOnlyList<Radio> radios = await RadiosAsync();
            if (radios.Count == 0)
            {
                return;
            }

            if (radios.All(r => r.State != RadioState.On))
            {
                // Back: the ones that were on, or the Wi-Fi and the Bluetooth when it is not known (RetroBar was started with them off).
                var back = AirplaneRestore.Count > 0
                    ? radios.Where(r => AirplaneRestore.Contains(r.Name + "|" + r.Kind))
                    : radios.Where(r => r.Kind is RadioKind.WiFi or RadioKind.Bluetooth);
                await SetAsync(back.ToList(), true);
                AirplaneRestore.Clear();
            }
            else
            {
                AirplaneRestore.Clear();
                foreach (Radio radio in radios.Where(r => r.State == RadioState.On))
                {
                    AirplaneRestore.Add(radio.Name + "|" + radio.Kind);
                }

                await SetAsync(radios, false);
            }
        }
    }
}
