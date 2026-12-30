using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace RetroBar.Utilities
{
    /// <summary>
    /// Reads how busy the graphics card and the disks are, once every two seconds, for the GPU and disk widgets: from Windows' performance
    /// counters, by their English names (PdhAddEnglishCounter - the names in the other languages of Windows differ), so it works the same on
    /// any Windows. One reader for all the taskbars; it runs while a widget has asked for it (Acquire) and keeps the readings of the last five
    /// minutes (see UsageHistory). The counters take two readings to tell a rate, so the first value comes after the second tick.
    /// </summary>
    public static class SystemLoadMonitor
    {
        public static readonly UsageHistory Gpu = new();
        public static readonly UsageHistory Disk = new();

        /// <summary>The busiest engine of the graphics card, in percent; null while there is no reading (no card that tells, or not yet).</summary>
        public static double? GpuPercent { get; private set; }

        /// <summary>How busy the processor is, in percent (as Task Manager has it); null while there is no reading.</summary>
        public static double? CpuPercent { get; private set; }

        /// <summary>The dedicated memory of the graphics card in use, in bytes.</summary>
        public static double? GpuMemoryBytes { get; private set; }

        /// <summary>The dedicated memory the graphics card has, in bytes, and its temperature (see GpuSensors).</summary>
        public static double? GpuMemoryTotalBytes => GpuSensors.TotalBytes;

        /// <summary>The processor's load over the last five minutes.</summary>
        public static UsageHistory Cpu { get; } = new();

        /// <summary>The share of the graphics memory in use over the last five minutes.</summary>
        public static UsageHistory GpuMemory { get; } = new();
        public static double? GpuCelsius { get; private set; }

        /// <summary>How busy the busiest disk is (the time it was not idle), in percent.</summary>
        public static double? DiskPercent { get; private set; }

        /// <summary>How busy each drive is (C:, D:...), by its letter: the readings of the last five minutes, and the last.</summary>
        public static readonly ConcurrentDictionary<string, UsageHistory> Drives = new();
        public static readonly ConcurrentDictionary<string, double> DrivePercent = new();

        public static double DiskReadBytesPerSecond { get; private set; }
        public static double DiskWriteBytesPerSecond { get; private set; }

        private static string _gpuName;

        /// <summary>The name of the graphics card as the driver gives it ("NVIDIA GeForce RTX 3060"), without the marks that say nothing; the first real adapter (not the basic or the remote display) if there are several.</summary>
        public static string GpuName
        {
            get
            {
                if (_gpuName != null)
                {
                    return _gpuName;
                }

                string best = null;
                var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
                for (uint i = 0; EnumDisplayDevices(null, i, ref device, 0); i++)
                {
                    string name = device.DeviceString;
                    if (!string.IsNullOrWhiteSpace(name) && !name.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) && !name.Contains("Remote", StringComparison.OrdinalIgnoreCase))
                    {
                        best = name;
                        break;
                    }
                }

                best = System.Text.RegularExpressions.Regex.Replace(best ?? "GPU", @"\((R|TM)\)", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                return _gpuName = System.Text.RegularExpressions.Regex.Replace(best, @"\s+", " ").Trim();
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DisplayDevice
        {
            public int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplayDevices(string device, uint index, ref DisplayDevice displayDevice, uint flags);

        /// <summary>Raised on the reader's own thread after each reading.</summary>
        public static event Action Updated;

        private static readonly object Lock = new();
        private static int _users;
        private static Timer _timer;
        private static Query _gpuEngine, _gpuMemory, _diskIdle, _diskRead, _diskWrite, _driveIdle, _cpuLoad;

        public static void Acquire()
        {
            lock (Lock)
            {
                if (_users++ > 0)
                {
                    return;
                }

                _gpuEngine = Query.Open(@"\GPU Engine(*)\Utilization Percentage");
                _gpuMemory = Query.Open(@"\GPU Adapter Memory(*)\Dedicated Usage");
                _diskIdle = Query.Open(@"\PhysicalDisk(*)\% Idle Time");
                _diskRead = Query.Open(@"\PhysicalDisk(_Total)\Disk Read Bytes/sec");
                _diskWrite = Query.Open(@"\PhysicalDisk(_Total)\Disk Write Bytes/sec");
                _driveIdle = Query.Open(@"\LogicalDisk(*)\% Idle Time");
                _cpuLoad = Query.Open(@"\Processor Information(_Total)\% Processor Utility");
                _timer = new Timer(_ => Tick(), null, TimeSpan.Zero, TimeSpan.FromSeconds(2));
            }
        }

        public static void Release()
        {
            lock (Lock)
            {
                if (_users == 0 || --_users > 0)
                {
                    return;
                }

                _timer?.Dispose();
                _timer = null;
                foreach (Query query in new[] { _gpuEngine, _gpuMemory, _diskIdle, _diskRead, _diskWrite, _driveIdle, _cpuLoad })
                {
                    query?.Dispose();
                }

                _gpuEngine = _gpuMemory = _diskIdle = _diskRead = _diskWrite = _driveIdle = _cpuLoad = null;
                GpuPercent = GpuMemoryBytes = DiskPercent = CpuPercent = GpuCelsius = null;
                GpuSensors.Close();
            }
        }

        private static void Tick()
        {
            try
            {
                lock (Lock)
                {
                    if (_users == 0)
                    {
                        return;
                    }

                    DateTime now = DateTime.UtcNow;

                    // The busiest engine of a card: for each engine (its luid, physical adapter and engine number) the sum of what the programs
                    // ask of it, then the highest of the engines - the number Task Manager has for the card.
                    var engines = new Dictionary<string, double>();
                    foreach ((string name, double value) in _gpuEngine.Read())
                    {
                        int at = name.IndexOf("_luid_", StringComparison.Ordinal);
                        string engine = at >= 0 ? name[at..] : name;
                        engines[engine] = engines.GetValueOrDefault(engine) + value;
                    }

                    double? gpu = engines.Count > 0 ? Math.Min(100, Math.Max(0, Max(engines.Values))) : null;
                    double? memory = null;
                    foreach ((_, double value) in _gpuMemory.Read())
                    {
                        memory = Math.Max(memory ?? 0, value);
                    }

                    double? disk = null;
                    foreach ((string name, double idle) in _diskIdle.Read())
                    {
                        if (name != "_Total")
                        {
                            disk = Math.Max(disk ?? 0, 100 - Math.Min(100, Math.Max(0, idle)));
                        }
                    }

                    // Each drive with a letter (the volumes without one, and the total, are left out).
                    foreach ((string name, double idle) in _driveIdle.Read())
                    {
                        if (name.Length == 2 && name[1] == ':' && char.IsLetter(name[0]))
                        {
                            double busy = 100 - Math.Min(100, Math.Max(0, idle));
                            string letter = name.ToUpperInvariant();
                            Drives.GetOrAdd(letter, _ => new UsageHistory()).Record(busy, now);
                            DrivePercent[letter] = busy;
                        }
                    }

                    double? cpu = null;
                    foreach ((string name, double value) in _cpuLoad.Read())
                    {
                        if (name == "_Total")
                        {
                            cpu = Math.Min(100, Math.Max(0, value));
                        }
                    }

                    CpuPercent = cpu;
                    GpuCelsius = GpuSensors.ReadCelsius();

                    double read = 0, write = 0;
                    foreach ((_, double value) in _diskRead.Read())
                    {
                        read = value;
                    }

                    foreach ((_, double value) in _diskWrite.Read())
                    {
                        write = value;
                    }

                    GpuPercent = gpu;
                    if (cpu.HasValue)
                    {
                        Cpu.Record(cpu.Value, now);
                    }

                    GpuMemoryBytes = memory;
                    if (memory.HasValue && GpuMemoryTotalBytes is double total && total > 0)
                    {
                        GpuMemory.Record(Math.Min(100, memory.Value * 100 / total), now);
                    }
                    DiskPercent = disk;
                    DiskReadBytesPerSecond = read;
                    DiskWriteBytesPerSecond = write;
                    if (gpu.HasValue)
                    {
                        Gpu.Record(gpu.Value, now);
                    }

                    if (disk.HasValue)
                    {
                        Disk.Record(disk.Value, now);
                    }
                }

                Updated?.Invoke();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A reading that failed is no reading: the widgets keep the last.
            }
        }

        private static double Max(IEnumerable<double> values)
        {
            double max = 0;
            foreach (double value in values)
            {
                max = Math.Max(max, value);
            }

            return max;
        }

        // One counter (with a * in its path: every instance of it) of the performance data helper.
        private sealed class Query : IDisposable
        {
            private IntPtr _query, _counter;

            public static Query Open(string path)
            {
                var result = new Query();
                if (PdhOpenQueryW(null, IntPtr.Zero, out result._query) != 0)
                {
                    return result;
                }

                if (PdhAddEnglishCounterW(result._query, path, IntPtr.Zero, out result._counter) != 0)
                {
                    result._counter = IntPtr.Zero;
                }
                else
                {
                    PdhCollectQueryData(result._query);
                }

                return result;
            }

            /// <summary>Takes a reading and gives the value of every instance (empty when the machine has no such counter, or this is the first reading).</summary>
            public IEnumerable<(string Name, double Value)> Read()
            {
                var values = new List<(string, double)>();
                if (_counter == IntPtr.Zero || PdhCollectQueryData(_query) != 0)
                {
                    return values;
                }

                uint size = 0, count = 0;
                const uint MoreData = 0x800007D2;
                if (PdhGetFormattedCounterArrayW(_counter, PdhFmtDouble, ref size, ref count, IntPtr.Zero) != MoreData || size == 0)
                {
                    return values;
                }

                IntPtr buffer = Marshal.AllocHGlobal((int)size);
                try
                {
                    if (PdhGetFormattedCounterArrayW(_counter, PdhFmtDouble, ref size, ref count, buffer) != 0)
                    {
                        return values;
                    }

                    // Each item: the name (a pointer), then the value (a status, 4 bytes of padding, and the double).
                    int itemSize = IntPtr.Size + 16;
                    for (int i = 0; i < count; i++)
                    {
                        IntPtr item = buffer + i * itemSize;
                        uint status = (uint)Marshal.ReadInt32(item, IntPtr.Size);
                        if (status != 0 && status != 1)
                        {
                            continue;
                        }

                        string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)) ?? "";
                        double value = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, IntPtr.Size + 8));
                        values.Add((name, value));
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }

                return values;
            }

            public void Dispose()
            {
                if (_query != IntPtr.Zero)
                {
                    PdhCloseQuery(_query);
                    _query = _counter = IntPtr.Zero;
                }
            }
        }

        private const uint PdhFmtDouble = 0x200;

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhOpenQueryW(string dataSource, IntPtr userData, out IntPtr query);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);

        [DllImport("pdh.dll")]
        private static extern uint PdhCollectQueryData(IntPtr query);

        [DllImport("pdh.dll")]
        private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, ref uint itemCount, IntPtr buffer);

        [DllImport("pdh.dll")]
        private static extern uint PdhCloseQuery(IntPtr query);
    }
}
