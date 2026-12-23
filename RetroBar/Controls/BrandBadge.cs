using RetroBar.Utilities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RetroBar.Controls
{
    /// <summary>
    /// The stickers of the makers' parts, as they are on the front of a PC (Ryzen 5, GeForce RTX, Core i7, Radeon, Corsair), drawn small and
    /// square for the headers of the popups. A brand is "key" or "key:detail" (ryzen:5, intel:i7). A picture of the badge in
    /// %LOCALAPPDATA%\RetroBar\brands\ named after the key and the detail (ryzen5.png, inteli7.png), or after the key alone (ryzen.png, rtx.png,
    /// corsair.png), is shown in place of the drawn one.
    /// </summary>
    public static class BrandBadge
    {
        // The side of the square stickers; the Corsair sail's badge is a little smaller.
        public const double Sticker = 16;
        private const double SmallSticker = 16;

        private static string Key(string brand) => brand?.Split(':')[0];

        private static string Detail(string brand) => brand != null && brand.Contains(':') ? brand[(brand.IndexOf(':') + 1)..] : null;

        private static readonly Dictionary<string, BitmapSource> Pictures = new();

        // The picture of a badge the user has put in the folder, or null.
        private static BitmapSource Picture(string key)
        {
            lock (Pictures)
            {
                if (!Pictures.TryGetValue(key, out BitmapSource picture))
                {
                    picture = null;
                    try
                    {
                        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RetroBar", "brands", key + ".png");
                        if (File.Exists(path))
                        {
                            var image = new BitmapImage();
                            image.BeginInit();
                            image.CacheOption = BitmapCacheOption.OnLoad;
                            image.UriSource = new Uri(path);
                            image.EndInit();
                            image.Freeze();
                            picture = image;
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
                    {
                        picture = null;
                    }

                    Pictures[key] = picture;
                }

                return picture;
            }
        }

        // The picture for a brand: of the key with its detail (ryzen5), or else of the key.
        private static BitmapSource PictureOf(string brand)
        {
            string key = Key(brand);
            string detail = Detail(brand);
            if (key == null)
            {
                return null;
            }

            return (!string.IsNullOrEmpty(detail) ? Picture(key + detail.ToLowerInvariant()) : null) ?? Picture(key);
        }

        /// <summary>The size of the badge in units, (0, 0) for none.</summary>
        public static Size SizeOf(string brand)
        {
            string key = Key(brand);
            if (key == null)
            {
                return new Size(0, 0);
            }

            if (PictureOf(brand) is BitmapSource picture)
            {
                double height = key == "corsair" ? SmallSticker : Sticker;
                return new Size(Math.Min(48, Math.Round(height * picture.PixelWidth / picture.PixelHeight)), height);
            }

            return key switch
            {
                "ryzen" or "rtx" or "gtx" or "geforce" or "radeon" or "intel" => new Size(Sticker, Sticker),
                "corsair" => new Size(SmallSticker, SmallSticker),
                _ => new Size(0, 0),
            };
        }

        private static Brush Solid(string hex)
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            brush.Freeze();
            return brush;
        }

        private static Brush Vertical(string top, string bottom)
        {
            var brush = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(top), (Color)ColorConverter.ConvertFromString(bottom), 90);
            brush.Freeze();
            return brush;
        }

        private static FormattedText Text(string text, double size, Brush brush, double dpi, bool italic = false)
        {
            return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), italic ? FontStyles.Italic : FontStyles.Normal, FontWeights.Black, FontStretches.Normal), size, brush, dpi);
        }

        // The text as large as it can be (up to maxSize) while it fits in the width.
        private static FormattedText FitText(string text, double maxWidth, double maxSize, Brush brush, double dpi, bool italic = false)
        {
            FormattedText formatted = Text(text, maxSize, brush, dpi, italic);
            if (formatted.Width > maxWidth)
            {
                formatted = Text(text, maxSize * maxWidth / formatted.Width, brush, dpi, italic);
            }

            return formatted;
        }

        // The text in the middle of the width, its capitals standing on the line given (the baseline).
        private static void OnLine(DrawingContext dc, FormattedText text, double centerX, double baselineY)
        {
            dc.DrawText(text, new Point(centerX - text.Width / 2, baselineY - text.Baseline));
        }

        // The scale of the picture being drawn (set by Draw): the marks are placed on its pixels.
        [ThreadStatic]
        private static double _dpi;

        // A geometry of BrandLogos, as large as fits in the box, in the middle of it. Its size and its place are whole device pixels (a small
        // mark, a few pixels high, on fractions of pixels is blurred at one edge more than the other, and looks to be off the middle).
        private static void DrawMark(DrawingContext dc, string markKey, Rect box, Brush brush)
        {
            Geometry geometry = BrandLogos.Get(markKey);
            if (geometry == null)
            {
                return;
            }

            double dpi = _dpi > 0 ? _dpi : 1;
            Rect bounds = geometry.Bounds;
            double fit = Math.Min(box.Width / bounds.Width, box.Height / bounds.Height);
            double widthPixels = Math.Max(1, Math.Round(bounds.Width * fit * dpi));
            double heightPixels = Math.Max(1, Math.Round(bounds.Height * fit * dpi));
            double scaleX = widthPixels / dpi / bounds.Width;
            double scaleY = heightPixels / dpi / bounds.Height;
            double leftPixels = Math.Round((box.X * dpi) + (box.Width * dpi - widthPixels) / 2);
            double topPixels = Math.Round((box.Y * dpi) + (box.Height * dpi - heightPixels) / 2);
            dc.PushTransform(new TranslateTransform(leftPixels / dpi - bounds.X * scaleX, topPixels / dpi - bounds.Y * scaleY));
            dc.PushTransform(new ScaleTransform(scaleX, scaleY));
            dc.DrawGeometry(brush, null, geometry);
            dc.Pop();
            dc.Pop();
        }

        /// <summary>Draws the badge in a box of SizeOf(brand) units at 0,0. dpi is the scale of the picture it is drawn to.</summary>
        public static void Draw(DrawingContext dc, string brand, double dpi)
        {
            _dpi = dpi;
            string key = Key(brand);
            string detail = Detail(brand);
            Size size = SizeOf(brand);
            var all = new Rect(0, 0, size.Width, size.Height);
            Brush white = Brushes.White;

            if (PictureOf(brand) is BitmapSource picture)
            {
                dc.PushClip(new RectangleGeometry(all, 2.5, 2.5));
                dc.DrawImage(picture, all);
                dc.Pop();
                return;
            }

            switch (key)
            {
                case "ryzen":
                case "radeon":
                {
                    // AMD: all red, with its name and arrow in white.
                    dc.DrawRoundedRectangle(Solid("#ED1C24"), null, all, 2.5, 2.5);
                    DrawMark(dc, "amd", new Rect(2.5, 2.5, size.Width - 5, size.Height - 5), white);
                    break;
                }

                case "rtx":
                case "gtx":
                case "geforce":
                    // NVIDIA: all green, with the eye in black.
                    dc.DrawRoundedRectangle(Solid("#76B900"), null, all, 2.5, 2.5);
                    DrawMark(dc, "nvidia", new Rect(2.5, 2.5, size.Width - 5, size.Height - 5), Brushes.Black);
                    break;

                case "intel":
                    // Intel: all blue, with its name in white.
                    dc.DrawRoundedRectangle(Solid("#0071C5"), null, all, 2.5, 2.5);
                    DrawMark(dc, "intel", new Rect(2.5, 2.5, size.Width - 5, size.Height - 5), white);
                    break;

                case "corsair":
                    // Black, with the yellow sail.
                    dc.DrawRoundedRectangle(Solid("#0B0B0B"), null, all, 3, 3);
                    DrawMark(dc, "corsair", new Rect(2.5, 2.5, size.Width - 5, size.Height - 5), Solid("#FFD200"));
                    break;
            }
        }
    }
}
