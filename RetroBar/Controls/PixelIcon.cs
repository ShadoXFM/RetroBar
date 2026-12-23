using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace RetroBar.Controls
{
    /// <summary>
    /// A small drawing made of squares (the widgets' symbols), each square exactly one device pixel whatever the DPI, so that it is sharp at 100%
    /// and at 125% alike. The path is in squares (11 by 8 for the GPU's card), the colour the clock's own, so it follows the theme. On a screen
    /// that is scaled (125% and more) the symbol is drawn larger, in more squares, as the pixels there are smaller.
    /// </summary>
    public class PixelIcon : FrameworkElement
    {
        private readonly Geometry _small, _large;
        private readonly Size _smallCells, _largeCells;

        // From this scale of the screen on, the larger drawing.
        private const double LargeFromScale = 1.2;


        public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(
            nameof(Foreground), typeof(Brush), typeof(PixelIcon), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

        public Brush Foreground
        {
            get => (Brush)GetValue(ForegroundProperty);
            set => SetValue(ForegroundProperty, value);
        }

        // The symbols of the GPU's and the disk's widgets, in squares: a card (a fan in a case) on its connector, and a drive (the case, its
        // platter's lines and the light). The second drawing of each is the larger one.
        private static readonly Dictionary<string, ((string Path, int Wide, int High) Small, (string Path, int Wide, int High) Large)> Icons = new()
        {
            // The card: its bracket at the left, the case, two squares, the fan (a cross) and the teeth of its connector.
            ["GPU"] = (
                ("F1 M0,0 H1 V9 H0 Z M1,0 H11 V1 H1 Z M1,6 H11 V7 H1 Z M10,1 H11 V6 H10 Z M3,2 H4 V3 H3 Z M3,4 H4 V5 H3 Z M7,2 H8 V3 H7 Z M6,3 H9 V4 H6 Z M7,4 H8 V5 H7 Z M2,7 H3 V8 H2 Z M4,7 H5 V8 H4 Z M6,7 H7 V8 H6 Z M8,7 H9 V8 H8 Z", 11, 9),
                ("F1 M0,0 H1 V11 H0 Z M1,0 H14 V1 H1 Z M1,8 H14 V9 H1 Z M13,1 H14 V8 H13 Z M3,2 H5 V4 H3 Z M3,5 H5 V7 H3 Z M8,2 H10 V7 H8 Z M7,3 H11 V6 H7 Z M2,9 H4 V10 H2 Z M5,9 H7 V10 H5 Z M8,9 H10 V10 H8 Z M11,9 H13 V10 H11 Z", 14, 11)),
            // The disk: an upright hard drive - the case, the platter (a ring) with its spindle at the top, the light and a dot at the foot.
            ["DSK"] = (
                ("F1 M1,0 H8 V1 H1 Z M1,11 H8 V12 H1 Z M0,1 H1 V11 H0 Z M8,1 H9 V11 H8 Z M3,2 H6 V3 H3 Z M3,6 H6 V7 H3 Z M2,3 H3 V6 H2 Z M6,3 H7 V6 H6 Z M4,4 H5 V5 H4 Z M2,9 H4 V10 H2 Z M6,9 H7 V10 H6 Z", 9, 12),
                ("F1 M1,0 H10 V1 H1 Z M1,14 H10 V15 H1 Z M0,1 H1 V14 H0 Z M10,1 H11 V14 H10 Z M4,2 H7 V3 H4 Z M4,8 H7 V9 H4 Z M2,4 H3 V7 H2 Z M8,4 H9 V7 H8 Z M3,3 H4 V4 H3 Z M7,3 H8 V4 H7 Z M3,7 H4 V8 H3 Z M7,7 H8 V8 H7 Z M5,5 H6 V6 H5 Z M2,12 H5 V13 H2 Z M7,12 H9 V13 H7 Z", 11, 15)),
        };

        public static PixelIcon Create(string name)
        {
            var icon = Icons[name];
            return new PixelIcon(icon.Small, icon.Large);
        }

        private PixelIcon((string Path, int Wide, int High) small, (string Path, int Wide, int High) large)
        {
            _small = Geometry.Parse(small.Path);
            _small.Freeze();
            _smallCells = new Size(small.Wide, small.High);
            _large = Geometry.Parse(large.Path);
            _large.Freeze();
            _largeCells = new Size(large.Wide, large.High);
            SnapsToDevicePixels = true;
            RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
            SetResourceReference(ForegroundProperty, "ClockForeground");
        }

        private bool Large => VisualTreeHelper.GetDpi(this).PixelsPerDip >= LargeFromScale;

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            InvalidateMeasure();
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            Size cells = Large ? _largeCells : _smallCells;
            return new Size(cells.Width / dpi, cells.Height / dpi);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            Geometry geometry = Large ? _large : _small;
            dc.PushTransform(new ScaleTransform(1 / dpi, 1 / dpi));

            dc.DrawGeometry(Foreground, null, geometry);
            dc.Pop();
        }
    }
}
