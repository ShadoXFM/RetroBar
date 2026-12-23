using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;

namespace RetroBar.Utilities
{
    /// <summary>
    /// The logos of the makers of the parts the widgets show (the processor's, the graphics card's, the memory's), for the headers of their
    /// popups, and how to tell the maker from the part's name. The drawings are the open Simple Icons ones (CC0), in a 24 by 24 box.
    /// </summary>
    public static class BrandLogos
    {
        private static readonly Dictionary<string, string> Paths = new()
        {
            ["amd"] = "M18.324 9.137l1.559 1.56h2.556v2.557L24 14.814V9.137zM2 9.52l-2 4.96h1.309l.37-.982H3.9l.408.982h1.338L3.432 9.52zm4.209 0v4.955h1.238v-3.092l1.338 1.562h.188l1.338-1.556v3.091h1.238V9.52H10.47l-1.592 1.845L7.287 9.52zm6.283 0v4.96h2.057c1.979 0 2.88-1.046 2.88-2.472 0-1.36-.937-2.488-2.747-2.488zm1.237.91h.792c1.17 0 1.63.711 1.63 1.57 0 .728-.372 1.572-1.616 1.572h-.806zm-10.985.273l.791 1.932H2.008zm17.137.307l-1.604 1.603v2.25h2.246l1.604-1.607h-2.246z",
            ["nvidia"] = "M8.948 8.798v-1.43a6.7 6.7 0 0 1 .424-.018c3.922-.124 6.493 3.374 6.493 3.374s-2.774 3.851-5.75 3.851c-.398 0-.787-.062-1.158-.185v-4.346c1.528.185 1.837.857 2.747 2.385l2.04-1.714s-1.492-1.952-4-1.952a6.016 6.016 0 0 0-.796.035m0-4.735v2.138l.424-.027c5.45-.185 9.01 4.47 9.01 4.47s-4.08 4.964-8.33 4.964c-.37 0-.733-.035-1.095-.097v1.325c.3.035.61.062.91.062 3.957 0 6.82-2.023 9.593-4.408.459.371 2.34 1.263 2.73 1.652-2.633 2.208-8.772 3.984-12.253 3.984-.335 0-.653-.018-.971-.053v1.864H24V4.063zm0 10.326v1.131c-3.657-.654-4.673-4.46-4.673-4.46s1.758-1.944 4.673-2.262v1.237H8.94c-1.528-.186-2.73 1.245-2.73 1.245s.68 2.412 2.739 3.11M2.456 10.9s2.164-3.197 6.5-3.533V6.201C4.153 6.59 0 10.653 0 10.653s2.35 6.802 8.948 7.42v-1.237c-4.84-.6-6.492-5.936-6.492-5.936z",
            ["intel"] = "M20.42 7.345v9.18h1.651v-9.18zM0 7.475v1.737h1.737V7.474zm9.78.352v6.053c0 .513.044.945.13 1.292.087.34.235.618.44.828.203.21.475.359.803.451.334.093.754.136 1.255.136h.216v-1.533c-.24 0-.445-.012-.593-.037a.672.672 0 0 1-.39-.173.693.693 0 0 1-.173-.377 4.002 4.002 0 0 1-.037-.606v-2.182h1.193v-1.416h-1.193V7.827zm-3.505 2.312c-.396 0-.76.08-1.082.241-.327.161-.6.384-.822.668l-.087.117v-.902H2.658v6.256h1.639v-3.214c.018-.588.16-1.02.433-1.299.29-.297.642-.445 1.044-.445.476 0 .841.149 1.082.433.235.284.359.686.359 1.2v3.324h1.663V12.97c.006-.89-.229-1.595-.686-2.09-.458-.495-1.1-.742-1.917-.742zm10.065.006a3.252 3.252 0 0 0-2.306.946c-.29.29-.525.637-.692 1.033a3.145 3.145 0 0 0-.254 1.273c0 .452.08.878.241 1.274.161.395.39.742.674 1.032.284.29.637.526 1.045.693.408.173.86.26 1.342.26 1.397 0 2.262-.637 2.782-1.23l-1.187-.904c-.248.297-.841.699-1.583.699-.464 0-.847-.105-1.138-.321a1.588 1.588 0 0 1-.593-.872l-.019-.056h4.915v-.587c0-.451-.08-.872-.235-1.267a3.393 3.393 0 0 0-.661-1.033 3.013 3.013 0 0 0-1.02-.692 3.345 3.345 0 0 0-1.311-.248zm-16.297.118v6.256h1.651v-6.256zm16.278 1.286c1.132 0 1.664.797 1.664 1.255l-3.32.006c0-.458.525-1.255 1.656-1.261z",
            ["corsair"] = "M13.072.412s1.913 3.881 1.563 5.5c0 0 4.987 1.612 5.54 4.272 0 0 2.73-3.594-7.103-9.772zM7.908 4.067s1.678 2.625 1.417 4.35l2.818 1.067a17.56 17.56 0 0 0-.991-3.248zm3.784.691a14.162 14.162 0 0 1 .163 13.794 17.702 17.702 0 0 0 .594-6.585c-.017-.186-.031-.368-.053-.55L6.908 7.759a14.13 14.13 0 0 1 1.133 4.465 14.02 14.02 0 0 1-1.305 7.347 17.75 17.75 0 0 0 .442-5.988.92.92 0 0 1-.022-.243l-5.133-2.726a11.639 11.639 0 0 1 1.075 3.93A11.785 11.785 0 0 1 0 23.587c21.91-9.29 22.795-3.173 22.795-3.173s1.656-2.164 1.085-4.51C23.128 12.79 11.692 4.759 11.692 4.759zM3.04 7.245s1.629 2.09 1.363 3.815l2.567.637a20.357 20.357 0 0 0-.863-2.788z",
        };

        // The badge's colours: the maker's own (the square) and the colour of the mark on it.
        private static readonly Dictionary<string, (Brush Background, Brush Mark)> BadgeColors = new()
        {
            ["amd"] = (Frozen(0xED, 0x1C, 0x24), Frozen(0xFF, 0xFF, 0xFF)),
            ["nvidia"] = (Frozen(0x76, 0xB9, 0x00), Frozen(0x00, 0x00, 0x00)),
            ["intel"] = (Frozen(0x00, 0x71, 0xC5), Frozen(0xFF, 0xFF, 0xFF)),
            ["corsair"] = (Frozen(0xFF, 0xD2, 0x00), Frozen(0x00, 0x00, 0x00)),
        };

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        public static (Brush Background, Brush Mark) Colors(string brand) =>
            brand != null && BadgeColors.TryGetValue(brand, out var colors) ? colors : (Brushes.Gray, Brushes.White);

        private static readonly Dictionary<string, Geometry> Cache = new();

        /// <summary>The drawing of a maker's logo ("amd", "nvidia", "intel", "corsair"), or null for none.</summary>
        public static Geometry Get(string brand)
        {
            if (brand == null || !Paths.TryGetValue(brand, out string path))
            {
                return null;
            }

            lock (Cache)
            {
                if (!Cache.TryGetValue(brand, out Geometry geometry))
                {
                    try
                    {
                        // F1: the fill rule of the drawings (non-zero).
                        geometry = Geometry.Parse("F1 " + path);
                        geometry.Freeze();
                    }
                    catch (FormatException)
                    {
                        geometry = null;
                    }

                    Cache[brand] = geometry;
                }

                return geometry;
            }
        }

        // Which sticker for a part, from its name: "key" or "key:detail" (see BrandBadge): Ryzen with its series, Core with its series, the GeForce
        // cards by RTX or GTX, Radeon.
        public static string ForProcessor(string name)
        {
            if (name == null)
            {
                return null;
            }

            if (name.Contains("Ryzen", StringComparison.OrdinalIgnoreCase))
            {
                System.Text.RegularExpressions.Match series = System.Text.RegularExpressions.Regex.Match(name, @"Ryzen\s+(?:AI\s+)?(Threadripper|\d)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                return series.Success ? "ryzen:" + (series.Groups[1].Value.StartsWith("T", StringComparison.OrdinalIgnoreCase) ? "TR" : series.Groups[1].Value) : "ryzen";
            }

            if (name.Contains("Intel", StringComparison.OrdinalIgnoreCase))
            {
                System.Text.RegularExpressions.Match series = System.Text.RegularExpressions.Regex.Match(name, @"\b(i[3579]|Ultra\s+[3579])\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                return series.Success ? "intel:" + series.Groups[1].Value.Replace("Ultra ", "U", StringComparison.OrdinalIgnoreCase) : "intel";
            }

            return name.Contains("AMD", StringComparison.OrdinalIgnoreCase) ? "ryzen" : null;
        }

        public static string ForGpu(string name)
        {
            if (name == null)
            {
                return null;
            }

            if (name.Contains("RTX", StringComparison.OrdinalIgnoreCase))
            {
                return "rtx";
            }

            if (name.Contains("GTX", StringComparison.OrdinalIgnoreCase))
            {
                return "gtx";
            }

            if (name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || name.Contains("GeForce", StringComparison.OrdinalIgnoreCase) || name.Contains("Quadro", StringComparison.OrdinalIgnoreCase))
            {
                return "geforce";
            }

            if (name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase))
            {
                return "radeon";
            }

            return name.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? "intel" : null;
        }

        private static string _memoryBrand, _memoryName;
        private static bool _memoryRead;

        // Corsair's lines by the first three letters of the part number (CMW16GX4M2C3200C16 is a Vengeance RGB Pro kit).
        private static readonly Dictionary<string, string> CorsairLines = new(StringComparer.OrdinalIgnoreCase)
        {
            ["CMK"] = "Vengeance LPX",
            ["CMW"] = "Vengeance RGB Pro",
            ["CMR"] = "Vengeance RGB",
            ["CMH"] = "Vengeance RGB Pro SL",
            ["CMT"] = "Dominator Platinum RGB",
            ["CMD"] = "Dominator Platinum",
            ["CMV"] = "Value Select",
        };

        private static void ReadMemory()
        {
            if (_memoryRead)
            {
                return;
            }

            _memoryRead = true;
            try
            {
                foreach ((string maker, string part) in MemoryDevices())
                {
                    bool corsair = maker.Contains("Corsair", StringComparison.OrdinalIgnoreCase) || part.StartsWith("CM", StringComparison.OrdinalIgnoreCase);
                    if (corsair)
                    {
                        _memoryBrand = "corsair";
                    }

                    // The name of the module: the line it is of when the maker's part numbers are known, or else the part number itself.
                    if (corsair && part.Length >= 3 && CorsairLines.TryGetValue(part[..3], out string line))
                    {
                        _memoryName = "Corsair " + line;
                    }
                    else if (!string.IsNullOrWhiteSpace(part) && !part.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
                    {
                        _memoryName = corsair ? "Corsair " + part : part;
                    }

                    if (_memoryBrand != null || _memoryName != null)
                    {
                        break;
                    }
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // No logo, no name.
            }
        }

        /// <summary>The maker of the memory modules, from what the firmware says of them (the maker's name, or the part number, which starts with CM for Corsair's).</summary>
        public static string ForMemory()
        {
            ReadMemory();
            return _memoryBrand;
        }

        /// <summary>The full name of the memory modules ("Corsair Vengeance RGB Pro"), or their part number when the line is not known; null if the firmware does not say.</summary>
        public static string MemoryName()
        {
            ReadMemory();
            return _memoryName;
        }

        // The memory devices of the firmware's tables (SMBIOS type 17): the maker's name and the part number of each one that is in a slot.
        private static List<(string Maker, string Part)> MemoryDevices()
        {
            var devices = new List<(string, string)>();
            const uint Signature = 0x52534D42; // 'RSMB'
            uint size = GetSystemFirmwareTable(Signature, 0, IntPtr.Zero, 0);
            if (size < 8)
            {
                return devices;
            }

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (GetSystemFirmwareTable(Signature, 0, buffer, size) == 0)
                {
                    return devices;
                }

                var data = new byte[size];
                Marshal.Copy(buffer, data, 0, (int)size);
                int tableLength = BitConverter.ToInt32(data, 4);
                int at = 8;
                int end = Math.Min((int)size, 8 + tableLength);
                while (at + 4 <= end)
                {
                    byte type = data[at];
                    int length = data[at + 1];
                    if (length < 4)
                    {
                        break;
                    }

                    // The strings come after the structure, each ended by a zero, the last by two.
                    int stringsAt = at + length;
                    var strings = new List<string>();
                    int cursor = stringsAt;
                    while (cursor < end && data[cursor] != 0)
                    {
                        int stringEnd = cursor;
                        while (stringEnd < end && data[stringEnd] != 0)
                        {
                            stringEnd++;
                        }

                        strings.Add(Encoding.ASCII.GetString(data, cursor, stringEnd - cursor));
                        cursor = stringEnd + 1;
                    }

                    string Text(int index) => index >= 1 && index <= strings.Count ? strings[index - 1].Trim() : "";

                    if (type == 17 && length >= 0x1B && BitConverter.ToUInt16(data, at + 0x0C) != 0)
                    {
                        devices.Add((Text(data[at + 0x17]), Text(data[at + 0x1A])));
                    }

                    if (type == 127)
                    {
                        break;
                    }

                    // With strings the loop stops on the last zero (the second of the two that end them); with none, the two zeros follow the structure.
                    at = strings.Count == 0 ? stringsAt + 2 : cursor + 1;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }

            return devices;
        }

        [DllImport("kernel32.dll")]
        private static extern uint GetSystemFirmwareTable(uint signature, uint tableId, IntPtr buffer, uint size);
    }
}
