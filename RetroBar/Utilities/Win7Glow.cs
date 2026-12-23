using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RetroBar.Utilities
{
    /// <summary>
    /// The light Windows 7's taskbar gives a button under the pointer, as explorer.exe (6.1.7601) draws it - read from its code
    /// (CTaskBtnGroup::_DrawHotTrackingLight, RadialGradient and DominantColorFromHICON), not made up from a picture of it:
    ///
    ///  - Two radial layers centred on the pointer's x, at the bottom edge of the button's glass. The first has the radii 7/4 of the button's
    ///    width and height (at least the size of an icon), the second 3/2 of those.
    ///  - Both take their colour and opacity from one table of 100 steps, from the middle (0) to the edge (99) of the layer: the opacity goes
    ///    from 255 at the middle down to 64 half way and to nothing at the edge (64 + 191 cos(pi i / 100) for the first half, 64 (1 + cos) for the
    ///    second), and the colour is the light colour at the middle, going over the first 30 steps to the icon's own colour; each step is the
    ///    colour times its opacity, laid over what is there.
    ///  - The light colour is the icon's colour moved 3/4 of the way to white.
    ///  - The icon's colour is the average of the pixels of its most common colour (the icon at 32 x 32 is cut in 3 x 3 x 3 parts of the colour
    ///    cube; only pixels with a spread of more than 48 between their channels count, the part must have 7 % of those), black when there is none.
    ///  - The whole is as opaque as the hover has come to (HoverAlpha of 255 here).
    /// </summary>
    internal static class Win7Glow
    {
        /// <summary>How opaque the light is when the pointer has been over the button a while (of 255).</summary>
        public const int HoverAlpha = 100;

        /// <summary>The first layer's radius, as a multiple of the button's size (7/4 in Windows 7).</summary>
        public const double RadiusScale = 0.75;

        private const int Steps = 100;
        private const int Threshold = 30;

        /// <summary>
        /// The light for a button of <paramref name="width"/> x <paramref name="height"/> device pixels (its glass inside the outline), the
        /// pointer at <paramref name="centerX"/>: premultiplied BGRA pixels, width * height * 4 bytes.
        /// </summary>
        public static byte[] Render(int width, int height, int centerX, Color icon, int alpha, double dpiScale)
        {
            var table = BuildTable(icon, alpha);
            var pixels = new byte[width * height * 4];

            // The radii: the size of the button or of an icon if that is more, and 7/4 of it; the second layer 3/2 of the first.
            int iconSize = (int)Math.Round(32 * dpiScale);
            // (Windows 7 has 7/4; a little less here, 0.75, so the colour covers less of the glass.)
            int rx1 = (int)(Math.Max(width, iconSize) * RadiusScale);
            int ry1 = (int)(Math.Max(height, iconSize) * RadiusScale);
            int rx2 = rx1 * 3 / 2;
            int ry2 = ry1 * 3 / 2;
            int centerY = height;

            var radii = new[] { (rx1, ry1), (rx2, ry2) };
            foreach ((int rx, int ry) in radii)
            {
                if (rx <= 0 || ry <= 0)
                {
                    continue;
                }

                int reach = Math.Max(rx, ry);
                for (int y = 0; y < height; y++)
                {
                    int dy = Math.Abs(y - centerY) * reach / ry;
                    for (int x = 0; x < width; x++)
                    {
                        int dx = Math.Abs(x - centerX) * reach / rx;
                        long squared = (long)dx * dx + (long)dy * dy;
                        if (squared > (long)reach * reach)
                        {
                            continue;
                        }

                        int step = (int)Math.Sqrt(squared) * Steps / reach;
                        if (step >= Steps)
                        {
                            continue;
                        }

                        int a = table[step, 3];
                        if (a == 0)
                        {
                            continue;
                        }

                        int i = (y * width + x) * 4;
                        int inverse = 255 - a;
                        // (Premultiplied over: the step's colour, and what is there as much as the step leaves of it.)
                        pixels[i] = (byte)Math.Min(255, table[step, 0] + pixels[i] * inverse / 255);
                        pixels[i + 1] = (byte)Math.Min(255, table[step, 1] + pixels[i + 1] * inverse / 255);
                        pixels[i + 2] = (byte)Math.Min(255, table[step, 2] + pixels[i + 2] * inverse / 255);
                        pixels[i + 3] = (byte)Math.Min(255, a + pixels[i + 3] * inverse / 255);
                    }
                }
            }

            // The inner outline: the row and the column along the edge of the light are in a pale form of the colour (Windows 7's hovered button has
            // a line of it just inside the white outline, lighter than the glass it encloses).
            int ringAlpha = 150;
            int[] pale = { icon.R + (255 - icon.R) * 7 / 10, icon.G + (255 - icon.G) * 7 / 10, icon.B + (255 - icon.B) * 7 / 10 };
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (x != 0 && y != 0 && x != width - 1 && y != height - 1)
                    {
                        continue;
                    }

                    int i = (y * width + x) * 4;
                    int inverse = 255 - ringAlpha;
                    int a = ringAlpha;
                    pixels[i] = (byte)Math.Min(255, pale[2] * a / 255 + pixels[i] * inverse / 255);
                    pixels[i + 1] = (byte)Math.Min(255, pale[1] * a / 255 + pixels[i + 1] * inverse / 255);
                    pixels[i + 2] = (byte)Math.Min(255, pale[0] * a / 255 + pixels[i + 2] * inverse / 255);
                    pixels[i + 3] = (byte)Math.Min(255, a + pixels[i + 3] * inverse / 255);
                }
            }

            return pixels;
        }

        // [step, B G R A], premultiplied.
        private static int[,] BuildTable(Color icon, int alpha)
        {
            var table = new int[Steps, 4];
            int[] edge = { icon.R, icon.G, icon.B };
            int[] middle = new int[3];
            for (int k = 0; k < 3; k++)
            {
                // A quarter of the way short of white, three times.
                middle[k] = edge[k] + (255 - edge[k]) * 3 / 4;
            }

            for (int i = 0; i < Steps; i++)
            {
                float cos = (float)Math.Cos((float)(i * Math.PI / 100));
                int a = i <= 50 ? (64 + (int)(191 * cos)) & 0xFF : (int)((cos + 1) * 64) & 0xFF;
                if (alpha < 255)
                {
                    a = alpha * a / 255;
                }

                if (a == 0)
                {
                    continue;
                }

                var color = new int[3];
                for (int k = 0; k < 3; k++)
                {
                    // (From the light colour at step 0 to the icon's colour at the 30th.)
                    color[k] = i < Threshold ? edge[k] + (middle[k] - edge[k]) * (Threshold - i) / Threshold : edge[k];
                    if (a != 255)
                    {
                        color[k] = color[k] * a / 255;
                    }
                }

                table[i, 0] = color[2];
                table[i, 1] = color[1];
                table[i, 2] = color[0];
                table[i, 3] = a;
            }

            return table;
        }

        /// <summary>The colour of an icon as Windows 7 takes it (see the summary); null when it has no colour that counts.</summary>
        public static Color? DominantColor(BitmapSource icon)
        {
            if (icon == null || icon.PixelWidth <= 0 || icon.PixelHeight <= 0)
            {
                return null;
            }

            try
            {
                // The icon drawn at 32 x 32 (SM_CXICON), premultiplied.
                BitmapSource source = icon;
                if (icon.PixelWidth != 32 || icon.PixelHeight != 32)
                {
                    source = new TransformedBitmap(icon, new ScaleTransform(32.0 / icon.PixelWidth, 32.0 / icon.PixelHeight));
                }

                var converted = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
                int width = converted.PixelWidth, height = converted.PixelHeight;
                var pixels = new byte[width * height * 4];
                converted.CopyPixels(pixels, width * 4, 0);

                var count = new int[27];
                var sum = new long[27, 3];
                int total = 0;
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    int alpha = pixels[i + 3];
                    if (alpha == 0)
                    {
                        continue;
                    }

                    int r = pixels[i + 2] * 255 / alpha, g = pixels[i + 1] * 255 / alpha, b = pixels[i] * 255 / alpha;
                    r = Math.Min(255, r);
                    g = Math.Min(255, g);
                    b = Math.Min(255, b);
                    if (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) <= 0x30)
                    {
                        continue;
                    }

                    int part = 9 * (r / 86) + 3 * (g / 86) + b / 86;
                    count[part]++;
                    sum[part, 0] += r;
                    sum[part, 1] += g;
                    sum[part, 2] += b;
                    total++;
                }

                int best = 0;
                for (int part = 1; part < 27; part++)
                {
                    if (count[part] > count[best])
                    {
                        best = part;
                    }
                }

                // At least 7 % of the pixels that count (MulDiv rounds to the nearest).
                if (total == 0 || (count[best] * 100L + total / 2) / total < 7)
                {
                    return null;
                }

                return Color.FromRgb((byte)(sum[best, 0] / count[best]), (byte)(sum[best, 1] / count[best]), (byte)(sum[best, 2] / count[best]));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
            {
                return null;
            }
        }
    }
}
