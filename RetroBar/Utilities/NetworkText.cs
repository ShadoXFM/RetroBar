using System.Globalization;

namespace RetroBar.Utilities
{
    /// <summary>The network widget's numbers as text: speeds in bits a second (Kb/s, Mb/s), amounts of data in bytes (KB, MB, GB).</summary>
    public static class NetworkText
    {
        public static string Rate(double bitsPerSecond)
        {
            double kilo = bitsPerSecond / 1000;
            if (kilo < 1000)
            {
                return string.Format(CultureInfo.CurrentCulture, "{0:0} Kb/s", kilo);
            }

            double mega = kilo / 1000;
            if (mega < 1000)
            {
                return string.Format(CultureInfo.CurrentCulture, mega < 10 ? "{0:0.0} Mb/s" : "{0:0} Mb/s", mega);
            }

            return string.Format(CultureInfo.CurrentCulture, "{0:0.0} Gb/s", mega / 1000);
        }

        /// <summary>The speed in Mb/s whatever it is, as a number (the unit is MegaUnit), so that the text on the bar keeps its width: 0.42, 12.3, 380: three digits and a comma up to 100, so that the text is as wide each time (the digits all have one width).</summary>
        public static string RateMega(double bitsPerSecond)
        {
            double mega = bitsPerSecond / 1_000_000;
            return string.Format(CultureInfo.CurrentCulture, mega < 9.995 ? "{0:0.00}" : mega < 99.95 ? "{0:0.0}" : "{0:0}", mega);
        }

        public const string MegaUnit = "Mb/s";

        /// <summary>What a link can carry: 866 Mbps, 1 Gbps.</summary>
        public static string LinkSpeed(long bitsPerSecond)
        {
            if (bitsPerSecond <= 0)
            {
                return "";
            }

            double mega = bitsPerSecond / 1_000_000.0;
            return mega >= 1000 ? string.Format(CultureInfo.CurrentCulture, "{0:0.#} Gbps", mega / 1000) : string.Format(CultureInfo.CurrentCulture, "{0:0} Mbps", mega);
        }

        public static string Bytes(long bytes)
        {
            double value = bytes;
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            int unit = 0;
            while (value >= 1024 && unit < units.Length - 1)
            {
                value /= 1024;
                unit++;
            }

            return string.Format(CultureInfo.CurrentCulture, unit == 0 ? "{0:0} {1}" : "{0:0.00} {1}", value, units[unit]);
        }

        public static string Count(long value) => value.ToString("N0", CultureInfo.CurrentCulture);

        /// <summary>The level (0 to 4 bars lit) of a signal of 0 to 100.</summary>
        public static int Bars(int? signal)
        {
            if (signal == null)
            {
                return 4;
            }

            return signal >= 75 ? 4 : signal >= 50 ? 3 : signal >= 25 ? 2 : signal > 0 ? 1 : 0;
        }
    }
}
