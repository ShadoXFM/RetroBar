using RetroBar.Utilities;
using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace RetroBar.Controls
{
    /// <summary>
    /// The speed of the connection over the last minute (see NetworkMonitor): what comes in as a blue line over a faint area, what goes out
    /// as a green one, on a grid; the speed at the top of the grid is named at its top left corner. The lines go to the layers that draw them
    /// anti-aliased (see SoftLineLayer); the grid and the label are drawn aliased, on whole pixels, as the other graphs' are.
    /// </summary>
    public class NetworkGraph : FrameworkElement
    {
        public static readonly Color DownloadColor = Color.FromRgb(0x1E, 0x90, 0xFF);
        public static readonly Color UploadColor = Color.FromRgb(0x9A, 0xCD, 0x32);

        private readonly SoftLineLayer _download = new();
        private readonly SoftLineLayer _upload = new();
        private NetworkMonitor.Sample[] _samples = Array.Empty<NetworkMonitor.Sample>();

        public NetworkGraph()
        {
            AddVisualChild(_download);
            AddVisualChild(_upload);
            RenderOptions.SetEdgeMode(this, EdgeMode.Unspecified);
        }

        public string CollectingText { get; set; } = "…";

        private const double FontSize = 10;
        private const int Columns = 10;
        private const int Rows = 5;

        public void Refresh()
        {
            _samples = NetworkMonitor.Last();
            InvalidateVisual();
        }

        protected override int VisualChildrenCount => 2;

        protected override Visual GetVisualChild(int index) => index == 0 ? _download : _upload;

        protected override Size MeasureOverride(Size availableSize)
        {
            _download.Measure(availableSize);
            _upload.Measure(availableSize);
            return base.MeasureOverride(availableSize);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            _download.Arrange(new Rect(finalSize));
            _upload.Arrange(new Rect(finalSize));
            return finalSize;
        }

        // The top of the grid: the next of 1, 2 and 5 times a power of ten above the fastest of the half minute (and not less than 10 Kb/s).
        private static double Ceiling(double bitsPerSecond)
        {
            double value = Math.Max(bitsPerSecond, 10_000);
            double power = Math.Pow(10, Math.Floor(Math.Log10(value)));
            foreach (double factor in new[] { 1.0, 2.0, 5.0, 10.0 })
            {
                if (value <= factor * power)
                {
                    return factor * power;
                }
            }

            return 10 * power;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double width = ActualWidth;
            double height = ActualHeight;
            if (width < 40 || height < 40)
            {
                return;
            }

            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            double Snap(double value) => Math.Round(value * dpi) / dpi;

            Brush foreground = TryFindResource("ButtonForeground") as Brush ?? Brushes.Black;
            var typeface = new Typeface(TryFindResource("WidgetBoldFontFamily") as FontFamily ?? new FontFamily("Tahoma"), FontStyles.Normal,
                TryFindResource("WidgetFontWeight") is FontWeight weight ? weight : FontWeights.Bold, FontStretches.Normal);

            Brush faint = foreground.Clone();
            faint.Opacity = 0.18;
            var gridPen = new Pen(faint, 1 / dpi);
            gridPen.Freeze();
            Brush edge = foreground.Clone();
            edge.Opacity = 0.35;
            var edgePen = new Pen(edge, 1 / dpi);
            edgePen.Freeze();

            // The grid: a frame, and lines across and down it at equal spaces whole pixels wide.
            double left = 0.5 / dpi, top = 0.5 / dpi;
            double plotWidth = Math.Floor((width - 1 / dpi) * dpi / Columns) * Columns / dpi;
            double plotHeight = Math.Floor((height - 1 / dpi) * dpi / Rows) * Rows / dpi;
            for (int column = 1; column < Columns; column++)
            {
                double x = left + column * plotWidth / Columns;
                dc.DrawLine(gridPen, new Point(x, top), new Point(x, top + plotHeight));
            }

            for (int row = 1; row < Rows; row++)
            {
                double y = top + row * plotHeight / Rows;
                dc.DrawLine(gridPen, new Point(left, y), new Point(left + plotWidth, y));
            }

            dc.DrawRectangle(null, edgePen, new Rect(left, top, plotWidth, plotHeight));

            if (_samples.Length < 2)
            {
                _download.Set(null, null, null, null);
                _upload.Set(null, null, null, null);
                var waiting = new FormattedText(CollectingText, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, FontSize, foreground,
                    new NumberSubstitution(), TextFormattingMode.Display, dpi);
                dc.DrawText(waiting, new Point(Snap((width - waiting.Width) / 2), Snap((height - waiting.Height) / 2)));
                return;
            }

            double ceiling = Ceiling(_samples.Max(s => Math.Max(s.DownBitsPerSecond, s.UpBitsPerSecond)));
            DateTime now = DateTime.UtcNow;
            double X(DateTime utc) => left + Math.Max(0, 1 - (now - utc).TotalSeconds / NetworkMonitor.Span.TotalSeconds) * plotWidth;
            double Y(double value) => top + plotHeight - Math.Min(1, value / ceiling) * (plotHeight - 1);

            Geometry Line(Func<NetworkMonitor.Sample, double> value)
            {
                var geometry = new StreamGeometry();
                using StreamGeometryContext context = geometry.Open();
                context.BeginFigure(new Point(X(_samples[0].Utc), Y(value(_samples[0]))), false, false);
                foreach (NetworkMonitor.Sample sample in _samples.Skip(1))
                {
                    context.LineTo(new Point(X(sample.Utc), Y(value(sample))), true, false);
                }

                geometry.Freeze();
                return geometry;
            }

            var area = new StreamGeometry();
            using (StreamGeometryContext context = area.Open())
            {
                context.BeginFigure(new Point(X(_samples[0].Utc), top + plotHeight), true, true);
                foreach (NetworkMonitor.Sample sample in _samples)
                {
                    context.LineTo(new Point(X(sample.Utc), Y(sample.DownBitsPerSecond)), false, false);
                }

                context.LineTo(new Point(X(_samples[^1].Utc), top + plotHeight), false, false);
            }

            area.Freeze();

            var downloadBrush = new SolidColorBrush(Color.FromArgb(70, DownloadColor.R, DownloadColor.G, DownloadColor.B));
            var downloadPen = new Pen(new SolidColorBrush(DownloadColor), 1.5) { LineJoin = PenLineJoin.Round };
            var uploadPen = new Pen(new SolidColorBrush(UploadColor), 1.5) { LineJoin = PenLineJoin.Round };
            _download.Set(area, downloadBrush, Line(s => s.DownBitsPerSecond), downloadPen);
            _upload.Set(null, null, Line(s => s.UpBitsPerSecond), uploadPen);

            var label = new FormattedText(NetworkText.Rate(ceiling), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, FontSize - 1, edge,
                new NumberSubstitution(), TextFormattingMode.Display, dpi);
            dc.DrawText(label, new Point(Snap(left + 3), Snap(top + 2)));
        }
    }
}
