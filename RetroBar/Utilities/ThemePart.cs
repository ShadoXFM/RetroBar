using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RetroBar.Utilities
{
    /// <summary>
    /// A part of the visual style (msstyles) in use, drawn by Windows itself at the element's size in device pixels - no copy of
    /// its pictures - and drawn again when the style changes. Fallback fills the element when there is no visual style (classic).
    /// </summary>
    public class ThemePart : FrameworkElement
    {
        public static readonly DependencyProperty ClassNameProperty = DependencyProperty.Register(nameof(ClassName), typeof(string), typeof(ThemePart),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty PartProperty = DependencyProperty.Register(nameof(Part), typeof(int), typeof(ThemePart),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty StateProperty = DependencyProperty.Register(nameof(State), typeof(int), typeof(ThemePart),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty FallbackProperty = DependencyProperty.Register(nameof(Fallback), typeof(Brush), typeof(ThemePart),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public string ClassName
        {
            get => (string)GetValue(ClassNameProperty);
            set => SetValue(ClassNameProperty, value);
        }

        public int Part
        {
            get => (int)GetValue(PartProperty);
            set => SetValue(PartProperty, value);
        }

        public int State
        {
            get => (int)GetValue(StateProperty);
            set => SetValue(StateProperty, value);
        }

        public Brush Fallback
        {
            get => (Brush)GetValue(FallbackProperty);
            set => SetValue(FallbackProperty, value);
        }

        // The parts drawn so far (null: the style has none), dropped when the style changes.
        private static readonly Dictionary<(string, int, int, int, int, uint), BitmapSource> Drawn = new Dictionary<(string, int, int, int, int, uint), BitmapSource>();

        public ThemePart()
        {
            Loaded += (s, e) =>
            {
                SystemEvents.UserPreferenceChanged -= OnStyleChanged;
                SystemEvents.UserPreferenceChanged += OnStyleChanged;
                InvalidateVisual();
            };
            Unloaded += (s, e) => SystemEvents.UserPreferenceChanged -= OnStyleChanged;
        }

        private void OnStyleChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category is UserPreferenceCategory.VisualStyle or UserPreferenceCategory.Color or UserPreferenceCategory.General)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    Drawn.Clear();
                    InvalidateVisual();
                }));
            }
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            int width = (int)Math.Round(ActualWidth * dpi.DpiScaleX);
            int height = (int)Math.Round(ActualHeight * dpi.DpiScaleY);
            if (width <= 0 || height <= 0 || string.IsNullOrEmpty(ClassName))
            {
                return;
            }

            var key = (ClassName, Part, State, width, height, (uint)Math.Round(dpi.PixelsPerInchX));
            if (!Drawn.TryGetValue(key, out BitmapSource picture))
            {
                // (The popup's width changes with the cover's: not every size it has had need be kept.)
                if (Drawn.Count >= 64)
                {
                    Drawn.Clear();
                }

                picture = Draw(ClassName, Part, State, width, height, key.Item6);
                Drawn[key] = picture;
            }

            var area = new Rect(0, 0, width / dpi.DpiScaleX, height / dpi.DpiScaleY);
            if (picture != null)
            {
                drawingContext.DrawImage(picture, area);
            }
            else if (Fallback != null)
            {
                drawingContext.DrawRectangle(Fallback, null, area);
            }
        }

        // The part over black and over white: what they differ by is how much shows through, which also holds for what a style draws
        // without an alpha channel.
        private static BitmapSource Draw(string className, int part, int state, int width, int height, uint dpi)
        {
            IntPtr theme = OpenThemeDataForDpi(IntPtr.Zero, className, dpi);
            if (theme == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                byte[] onBlack = DrawOver(theme, part, state, width, height, 0x00);
                byte[] onWhite = DrawOver(theme, part, state, width, height, 0xFF);
                if (onBlack == null || onWhite == null)
                {
                    return null;
                }

                for (int i = 0; i < onBlack.Length; i += 4)
                {
                    int alpha = Math.Clamp(255 - (onWhite[i + 1] - onBlack[i + 1]), 0, 255);
                    for (int channel = 0; channel < 3; channel++)
                    {
                        onBlack[i + channel] = (byte)Math.Min(onBlack[i + channel], alpha);
                    }
                    onBlack[i + 3] = (byte)alpha;
                }

                var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, onBlack, width * 4);
                bitmap.Freeze();
                return bitmap;
            }
            finally
            {
                CloseThemeData(theme);
            }
        }

        private static byte[] DrawOver(IntPtr theme, int part, int state, int width, int height, byte background)
        {
            IntPtr dc = CreateCompatibleDC(IntPtr.Zero);
            if (dc == IntPtr.Zero)
            {
                return null;
            }

            var info = new BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = width,
                biHeight = -height,
                biPlanes = 1,
                biBitCount = 32
            };
            IntPtr section = CreateDIBSection(dc, ref info, 0, out IntPtr bits, IntPtr.Zero, 0);

            try
            {
                if (section == IntPtr.Zero)
                {
                    return null;
                }

                var pixels = new byte[width * height * 4];
                Array.Fill(pixels, background);
                Marshal.Copy(pixels, 0, bits, pixels.Length);

                IntPtr previous = SelectObject(dc, section);
                var area = new RECT { Right = width, Bottom = height };
                int result = DrawThemeBackground(theme, dc, part, state, ref area, IntPtr.Zero);
                GdiFlush();
                SelectObject(dc, previous);

                if (result != 0)
                {
                    return null;
                }

                Marshal.Copy(bits, pixels, 0, pixels.Length);
                return pixels;
            }
            finally
            {
                if (section != IntPtr.Zero)
                {
                    DeleteObject(section);
                }
                DeleteDC(dc);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr OpenThemeDataForDpi(IntPtr hwnd, string classList, uint dpi);

        [DllImport("uxtheme.dll")]
        private static extern int CloseThemeData(IntPtr theme);

        [DllImport("uxtheme.dll")]
        private static extern int DrawThemeBackground(IntPtr theme, IntPtr hdc, int part, int state, ref RECT rect, IntPtr clip);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER info, uint usage, out IntPtr bits, IntPtr mapping, uint offset);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr handle);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr handle);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern bool GdiFlush();
    }
}
