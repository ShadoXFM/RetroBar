using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace RetroBar.Utilities
{
    /// <summary>
    /// What the network widget shows: the connection the machine uses (the up adapter that has a gateway), how fast it carries data now, and
    /// what it has carried since the adapter came up. Shared by the taskbars (each has a widget and asks for a reading every second): the
    /// adapter is read once for all of them, and the speeds of the last minute are kept for the graph (only in memory).
    /// </summary>
    public static class NetworkMonitor
    {
        public static readonly TimeSpan Span = TimeSpan.FromMinutes(1);

        public readonly record struct Sample(DateTime Utc, double DownBitsPerSecond, double UpBitsPerSecond);

        public sealed class Reading
        {
            public string Name { get; init; }
            public bool IsWireless { get; init; }

            /// <summary>The signal of a wireless connection, 0 to 100; null on a cable.</summary>
            public int? Signal { get; init; }

            /// <summary>The name of the wireless network (the SSID); null on a cable or when it is not known.</summary>
            public string Ssid { get; init; }

            /// <summary>What the link can carry, in bits a second.</summary>
            public long LinkSpeed { get; init; }

            public double DownBitsPerSecond { get; init; }
            public double UpBitsPerSecond { get; init; }
            public long PacketsSent { get; init; }
            public long PacketsReceived { get; init; }
            public long BytesSent { get; init; }
            public long BytesReceived { get; init; }
        }

        private static readonly object Lock = new();
        private static readonly List<Sample> Samples = new();
        private static Reading _current;
        private static DateTime _lastPoll = DateTime.MinValue;
        private static string _lastId;
        private static long _lastBytesSent, _lastBytesReceived;
        private static DateTime _lastCounted;

        /// <summary>The last reading, or null while there is no connection.</summary>
        public static Reading Current
        {
            get
            {
                lock (Lock)
                {
                    return _current;
                }
            }
        }

        /// <summary>The speeds of the last minute, oldest first.</summary>
        public static Sample[] Last()
        {
            DateTime from = DateTime.UtcNow - Span - TimeSpan.FromSeconds(1);
            lock (Lock)
            {
                return Samples.Where(sample => sample.Utc >= from).ToArray();
            }
        }

        /// <summary>Reads the connection again (a call within a second of the last one, from another taskbar, keeps what it read). What takes time
        /// (the list of adapters, the wireless connection) is read outside the lock, so that a call from another thread is the one that waits, and not
        /// the drawing of a graph that asks for the speeds.</summary>
        public static void Poll()
        {
            DateTime now = DateTime.UtcNow;
            lock (Lock)
            {
                if ((now - _lastPoll).TotalMilliseconds < 700)
                {
                    return;
                }

                _lastPoll = now;
            }

            try
            {
                NetworkInterface adapter = FindAdapter();
                if (adapter == null)
                {
                    lock (Lock)
                    {
                        _current = null;
                        _lastId = null;
                    }

                    return;
                }

                IPInterfaceStatistics statistics = adapter.GetIPStatistics();
                long sent = statistics.BytesSent;
                long received = statistics.BytesReceived;
                bool wireless = adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                (int? signal, string ssid) = wireless ? Wlan.Connection(adapter.Id) : (null, null);
                string id = adapter.Id;
                string name = adapter.Name;
                long linkSpeed = adapter.Speed;
                long packetsSent = statistics.UnicastPacketsSent + statistics.NonUnicastPacketsSent;
                long packetsReceived = statistics.UnicastPacketsReceived + statistics.NonUnicastPacketsReceived;

                lock (Lock)
                {
                    double down = 0, up = 0;
                    if (_lastId == id && now > _lastCounted && sent >= _lastBytesSent && received >= _lastBytesReceived)
                    {
                        double seconds = (now - _lastCounted).TotalSeconds;
                        down = (received - _lastBytesReceived) * 8 / seconds;
                        up = (sent - _lastBytesSent) * 8 / seconds;
                        Record(now, down, up);
                    }
                    else
                    {
                        // Another adapter, or the first reading: no speed to tell yet, and what was drawn before is of another connection.
                        Samples.Clear();
                    }

                    _lastId = id;
                    _lastBytesSent = sent;
                    _lastBytesReceived = received;
                    _lastCounted = now;

                    _current = new Reading
                    {
                        Name = name,
                        IsWireless = wireless,
                        Signal = signal,
                        Ssid = ssid,
                        LinkSpeed = linkSpeed,
                        DownBitsPerSecond = down,
                        UpBitsPerSecond = up,
                        PacketsSent = packetsSent,
                        PacketsReceived = packetsReceived,
                        BytesSent = sent,
                        BytesReceived = received,
                    };
                }
            }
            catch (Exception ex) when (ex is NetworkInformationException or InvalidOperationException or UnauthorizedAccessException)
            {
                lock (Lock)
                {
                    _current = null;
                }
            }
        }

        private static void Record(DateTime utc, double down, double up)
        {
            Samples.Add(new Sample(utc, down, up));
            DateTime oldest = utc - Span - TimeSpan.FromSeconds(10);
            int stale = Samples.FindLastIndex(sample => sample.Utc < oldest);
            if (stale >= 0)
            {
                Samples.RemoveRange(0, stale + 1);
            }
        }

        // The adapter that is up and has a gateway (the one the traffic goes out by), the quickest of them; a cable and a wireless one together: the cable.
        private static NetworkInterface FindAdapter()
        {
            NetworkInterface best = null;
            long bestSpeed = -1;
            foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up ||
                    adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                bool hasGateway;
                try
                {
                    hasGateway = adapter.GetIPProperties().GatewayAddresses.Any(g => g.Address != null && !g.Address.Equals(System.Net.IPAddress.Any) && !g.Address.Equals(System.Net.IPAddress.IPv6Any));
                }
                catch (NetworkInformationException)
                {
                    continue;
                }

                if (!hasGateway)
                {
                    continue;
                }

                long speed = adapter.Speed + (adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 0 : 1);
                if (speed > bestSpeed)
                {
                    best = adapter;
                    bestSpeed = speed;
                }
            }

            return best;
        }

        /// <summary>The signal of the wireless connection of an adapter, by the wireless API (a call that costs little).</summary>
        private static class Wlan
        {
            [DllImport("wlanapi.dll")]
            private static extern int WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr handle);

            [DllImport("wlanapi.dll")]
            private static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);

            [DllImport("wlanapi.dll")]
            private static extern int WlanQueryInterface(IntPtr handle, ref Guid interfaceGuid, int opCode, IntPtr reserved, out int dataSize, out IntPtr data, IntPtr opcodeValueType);

            [DllImport("wlanapi.dll")]
            private static extern void WlanFreeMemory(IntPtr memory);

            private const int CurrentConnection = 7;

            // WLAN_CONNECTION_ATTRIBUTES: the state and the mode (8 bytes), the profile's name (512), then the association: the SSID (36), the BSS type
            // (4), the BSSID (6, and 2 to align), the PHY type (4) and its index (4), and the signal quality (4).
            private const int SignalQualityOffset = 8 + 512 + 36 + 4 + 8 + 4 + 4;

            // The SSID: its length (4 bytes) and its 32 bytes, after the profile's name.
            private const int SsidOffset = 8 + 512;

            public static (int? Signal, string Ssid) Connection(string adapterId)
            {
                if (!Guid.TryParse(adapterId, out Guid guid))
                {
                    return (null, null);
                }

                IntPtr handle = IntPtr.Zero;
                try
                {
                    if (WlanOpenHandle(2, IntPtr.Zero, out _, out handle) != 0)
                    {
                        return (null, null);
                    }

                    if (WlanQueryInterface(handle, ref guid, CurrentConnection, IntPtr.Zero, out int size, out IntPtr data, IntPtr.Zero) != 0)
                    {
                        return (null, null);
                    }

                    try
                    {
                        if (size < SignalQualityOffset + 4)
                        {
                            return (null, null);
                        }

                        int length = Math.Clamp(Marshal.ReadInt32(data, SsidOffset), 0, 32);
                        var bytes = new byte[length];
                        Marshal.Copy(data + SsidOffset + 4, bytes, 0, length);
                        return (Marshal.ReadInt32(data, SignalQualityOffset), length > 0 ? System.Text.Encoding.UTF8.GetString(bytes) : null);
                    }
                    finally
                    {
                        WlanFreeMemory(data);
                    }
                }
                catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
                {
                    return (null, null);
                }
                finally
                {
                    if (handle != IntPtr.Zero)
                    {
                        WlanCloseHandle(handle, IntPtr.Zero);
                    }
                }
            }
        }
    }
}
