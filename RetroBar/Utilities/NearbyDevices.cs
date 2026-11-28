using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace RetroBar.Utilities
{
    /// <summary>The Wi-Fi networks in range and the paired Bluetooth devices, for the menus next to the quick settings' tiles.</summary>
    public static class NearbyDevices
    {
        // ---- Wi-Fi ----

        private static async Task<(int ExitCode, string Output)> NetshAsync(string arguments)
        {
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                var start = new ProcessStartInfo("netsh.exe", arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    // netsh writes in the console's (OEM) code page.
                    StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage),
                };
                using Process process = Process.Start(start);
                string output = await process.StandardOutput.ReadToEndAsync();
                await process.WaitForExitAsync();
                return (process.ExitCode, output);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException or NotSupportedException)
            {
                return (-1, "");
            }
        }

        /// <summary>The names of the networks in range, the strongest first (what the adapter knows of from its last scan).</summary>
        public static async Task<List<string>> WifiNetworksAsync()
        {
            (_, string output) = await NetshAsync("wlan show networks mode=bssid");
            var names = new List<string>();
            foreach (Match match in Regex.Matches(output, @"^\s*SSID\s+\d+\s*:\s*(.*?)\s*$", RegexOptions.Multiline))
            {
                string name = match.Groups[1].Value.Trim();
                if (name.Length > 0 && !names.Contains(name))
                {
                    names.Add(name);
                }
            }

            return names;
        }

        /// <summary>The networks the computer has been on (what Windows has a profile for): they are there when a scan shows nothing (a scan is not allowed
        /// without the location, in the recent versions of Windows), and each can be connected to.</summary>
        public static async Task<List<string>> KnownWifiProfilesAsync()
        {
            (_, string output) = await NetshAsync("wlan show profiles");
            var names = new List<string>();
            foreach (Match match in Regex.Matches(output, @"^[ \t]+[^:\r\n]+:[ \t]*(\S.*?)[ \t]*$", RegexOptions.Multiline))
            {
                string name = match.Groups[1].Value.Trim();
                if (!names.Contains(name))
                {
                    names.Add(name);
                }
            }

            return names;
        }

        /// <summary>Connects to a network Windows has a profile for (one the computer has been on); false when it has none.</summary>
        public static async Task<bool> ConnectWifiAsync(string ssid)
        {
            (int exitCode, _) = await NetshAsync($"wlan connect name=\"{ssid.Replace("\"", "")}\" ssid=\"{ssid.Replace("\"", "")}\"");
            return exitCode == 0;
        }

        // ---- Bluetooth ----

        public sealed record PairedDevice(string Name, bool Connected);

        public static async Task<List<PairedDevice>> PairedBluetoothAsync()
        {
            var result = new List<PairedDevice>();
            try
            {
                foreach (string selector in new[] { BluetoothDevice.GetDeviceSelectorFromPairingState(true), BluetoothLEDevice.GetDeviceSelectorFromPairingState(true) })
                {
                    DeviceInformationCollection found = await DeviceInformation.FindAllAsync(selector);
                    foreach (DeviceInformation info in found)
                    {
                        if (string.IsNullOrWhiteSpace(info.Name) || result.Any(d => d.Name == info.Name))
                        {
                            continue;
                        }

                        bool connected = false;
                        try
                        {
                            connected = selector == BluetoothDevice.GetDeviceSelectorFromPairingState(true)
                                ? (await BluetoothDevice.FromIdAsync(info.Id))?.ConnectionStatus == BluetoothConnectionStatus.Connected
                                : (await BluetoothLEDevice.FromIdAsync(info.Id))?.ConnectionStatus == BluetoothConnectionStatus.Connected;
                        }
                        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
                        {
                        }

                        result.Add(new PairedDevice(info.Name, connected));
                    }
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
            {
            }

            return result.OrderByDescending(d => d.Connected).ThenBy(d => d.Name).ToList();
        }
    }
}
