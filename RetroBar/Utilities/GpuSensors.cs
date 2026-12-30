using System;
using System.Runtime.InteropServices;

namespace RetroBar.Utilities
{
    /// <summary>
    /// The temperature and dedicated memory of the graphics card, as Windows' display kernel has them (what Task Manager reads): no
    /// administrator rights and no vendor's library. The card is the one with the most dedicated memory. A driver that does not tell a value
    /// leaves it null. Used from the load reader's thread only (see SystemLoadMonitor).
    /// </summary>
    internal static class GpuSensors
    {
        private const int SegmentSize = 3;
        private const int AdapterPerfData = 62;
        private const int BufferSize = 64;

        private static uint _adapter;
        private static bool _looked;

        public static double? TotalBytes { get; private set; }

        public static double? ReadCelsius()
        {
            if (!_looked)
            {
                _looked = true;
                Find();
            }

            if (_adapter == 0)
            {
                return null;
            }

            IntPtr data = Marshal.AllocHGlobal(BufferSize);
            try
            {
                // D3DKMT_ADAPTER_PERFDATA: the temperature, in tenths of a degree, is 56 bytes in.
                if (Ask(_adapter, AdapterPerfData, data, 64))
                {
                    int tenths = Marshal.ReadInt32(data, 56);
                    return tenths > 0 ? tenths / 10.0 : null;
                }

                // The adapter is gone (the driver was started again): looked for again next time.
                Close();
                return null;
            }
            finally
            {
                Marshal.FreeHGlobal(data);
            }
        }

        public static void Close()
        {
            if (_adapter != 0)
            {
                var close = new CloseAdapter { Handle = _adapter };
                D3DKMTCloseAdapter(ref close);
                _adapter = 0;
            }

            _looked = false;
        }

        private static void Find()
        {
            const int Room = 16;
            var list = new EnumAdapters { Count = Room, Adapters = Marshal.AllocHGlobal(Room * Marshal.SizeOf<AdapterInfo>()) };
            IntPtr data = Marshal.AllocHGlobal(BufferSize);
            try
            {
                if (D3DKMTEnumAdapters2(ref list) != 0)
                {
                    return;
                }

                long most = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    uint handle = Marshal.PtrToStructure<AdapterInfo>(list.Adapters + i * Marshal.SizeOf<AdapterInfo>()).Handle;
                    long dedicated = Ask(handle, SegmentSize, data, 24) ? Marshal.ReadInt64(data) : 0;
                    uint unused = handle;
                    if (dedicated > most)
                    {
                        most = dedicated;
                        unused = _adapter;
                        _adapter = handle;
                    }

                    if (unused != 0)
                    {
                        var close = new CloseAdapter { Handle = unused };
                        D3DKMTCloseAdapter(ref close);
                    }
                }

                TotalBytes = most > 0 ? most : null;
            }
            finally
            {
                Marshal.FreeHGlobal(list.Adapters);
                Marshal.FreeHGlobal(data);
            }
        }

        private static bool Ask(uint adapter, int type, IntPtr data, int size)
        {
            // The first field of each of these says which adapter of the card: the first.
            for (int i = 0; i < BufferSize; i += 4)
            {
                Marshal.WriteInt32(data, i, 0);
            }

            var query = new QueryAdapterInfo { Handle = adapter, Type = type, Data = data, Size = (uint)size };
            return D3DKMTQueryAdapterInfo(ref query) == 0;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AdapterInfo
        {
            public uint Handle;
            public uint LuidLow;
            public int LuidHigh;
            public uint Sources;
            public int PrecisePresentRegions;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EnumAdapters
        {
            public uint Count;
            public IntPtr Adapters;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct QueryAdapterInfo
        {
            public uint Handle;
            public int Type;
            public IntPtr Data;
            public uint Size;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CloseAdapter
        {
            public uint Handle;
        }

        [DllImport("gdi32.dll")]
        private static extern int D3DKMTEnumAdapters2(ref EnumAdapters adapters);

        [DllImport("gdi32.dll")]
        private static extern int D3DKMTQueryAdapterInfo(ref QueryAdapterInfo query);

        [DllImport("gdi32.dll")]
        private static extern int D3DKMTCloseAdapter(ref CloseAdapter adapter);
    }
}
