using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace RetroBar.Controls
{
    /// <summary>
    /// A glyph (the media buttons', the tray's arrow) drawn smooth - its slanting edges anti-aliased - with its straight edges on whole device pixels.
    /// A plain Path anti-aliases every edge, and once a glyph is stretched to a size that is not a whole number of pixels (7 DIPs at 125%, a bar of
    /// 2.4) its straight edges land between two pixels, one column lit in full and the next half: uneven bars. Here the coordinates that belong to a
    /// straight edge (or are the glyph's own outer edge) are rounded to the device's pixels; the points that only make a slant (a triangle's tip) are
    /// left where they are, so only the slants are soft.
    /// </summary>
    public class SmoothPath : Shape
    {
        // (A Path cannot be derived from: this is one, with the same Data.)
        public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(Geometry), typeof(SmoothPath),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

        public Geometry Data
        {
            get => (Geometry)GetValue(DataProperty);
            set => SetValue(DataProperty, value);
        }

        protected override Geometry DefiningGeometry => Data ?? Geometry.Empty;

        public SmoothPath()
        {
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        }

        protected override void OnRender(DrawingContext dc)
        {
            Geometry rendered = RenderedGeometry;
            if (rendered == null || rendered.IsEmpty() || Fill == null && Stroke == null)
            {
                base.OnRender(dc);
                return;
            }

            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            Pen pen = Stroke != null && StrokeThickness > 0 ? new Pen(Stroke, StrokeThickness) : null;
            Geometry geometry = Snap(rendered, dpi) ?? rendered;
            dc.DrawGeometry(Fill, pen, geometry);

            // Less anti-aliasing: the same glyph drawn aliased (hard pixels) over the smooth one, to the part of Sharpness. The pixels that the
            // slants cover by more than half go towards full, the ones they cover by less stay as light as they were.
            if (Sharpness > 0 && Fill != null)
            {
                BitmapSource hard = Rasterize(geometry, dpi, out Rect where);
                if (hard != null)
                {
                    dc.PushOpacity(Sharpness);
                    dc.DrawImage(hard, where);
                    dc.Pop();
                }
            }
        }

        /// <summary>How much of the hard-edged glyph is laid over the smooth one: 0 is fully anti-aliased, 1 is as the pixel glyphs were.</summary>
        public const double Sharpness = 0.5;

        private BitmapSource Rasterize(Geometry geometry, double dpi, out Rect where)
        {
            where = Rect.Empty;
            Rect bounds = geometry.Bounds;
            if (bounds.IsEmpty)
            {
                return null;
            }

            int x0 = (int)Math.Floor(bounds.Left * dpi), y0 = (int)Math.Floor(bounds.Top * dpi);
            int x1 = (int)Math.Ceiling(bounds.Right * dpi), y1 = (int)Math.Ceiling(bounds.Bottom * dpi);
            int w = x1 - x0, h = y1 - y0;
            if (w <= 0 || h <= 0 || w > 256 || h > 256)
            {
                return null;
            }

            var visual = new DrawingVisual();
            RenderOptions.SetEdgeMode(visual, EdgeMode.Aliased);
            using (DrawingContext vc = visual.RenderOpen())
            {
                vc.PushTransform(new TranslateTransform(-x0, -y0));
                vc.PushTransform(new ScaleTransform(dpi, dpi));
                vc.DrawGeometry(Fill, null, geometry);
            }

            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            where = new Rect(x0 / dpi, y0 / dpi, w / dpi, h / dpi);
            return bitmap;
        }

        private static Geometry Snap(Geometry geometry, double dpi)
        {
            try
            {
                PathGeometry flat = geometry.GetFlattenedPathGeometry();
                Rect bounds = flat.Bounds;
                if (bounds.IsEmpty)
                {
                    return null;
                }

                var result = new PathGeometry { FillRule = flat.FillRule };
                foreach (PathFigure figure in flat.Figures)
                {
                    var points = new List<Point> { figure.StartPoint };
                    foreach (PathSegment segment in figure.Segments)
                    {
                        if (segment is LineSegment line)
                        {
                            points.Add(line.Point);
                        }
                        else if (segment is PolyLineSegment poly)
                        {
                            points.AddRange(poly.Points);
                        }
                        else
                        {
                            return null;
                        }
                    }

                    int n = points.Count;
                    // (A closed figure's last point is its first again: the edge back is the closing one.)
                    var snapped = new Point[n];
                    for (int i = 0; i < n; i++)
                    {
                        Point p = points[i];
                        Point prev = points[(i + n - 1) % n];
                        Point next = points[(i + 1) % n];

                        bool snapX = Near(p.X, prev.X) || Near(p.X, next.X) || Near(p.X, bounds.Left) || Near(p.X, bounds.Right);
                        bool snapY = Near(p.Y, prev.Y) || Near(p.Y, next.Y) || Near(p.Y, bounds.Top) || Near(p.Y, bounds.Bottom);
                        snapped[i] = new Point(snapX ? Math.Round(p.X * dpi) / dpi : p.X, snapY ? Math.Round(p.Y * dpi) / dpi : p.Y);
                    }

                    // Two points of one straight edge go to the same place together: the ones that were equal stay equal (done by the rounding).
                    var segments = new PathSegmentCollection();
                    for (int i = 1; i < n; i++)
                    {
                        segments.Add(new LineSegment(snapped[i], true));
                    }

                    result.Figures.Add(new PathFigure(snapped[0], segments, figure.IsClosed));
                }

                result.Freeze();
                return result;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool Near(double a, double b) => Math.Abs(a - b) < 0.0005;
    }
}
