using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace RetroBar.Utilities
{
    /// <summary>
    /// The media popup's button glyphs as outlines, measured in device pixels: triangles with their points where a pixel glyph's
    /// would be and bars on whole pixels, for SmoothPath to draw (soft slants, crisp straight edges).
    /// </summary>
    public sealed class GlyphOutline
    {
        private readonly List<Point[]> _figures = new List<Point[]>();

        private GlyphOutline(int width)
        {
            Width = width;
        }

        /// <summary>In device pixels.</summary>
        public int Width { get; }

        public static GlyphOutline Play(int height)
        {
            var glyph = new GlyphOutline(height);
            glyph.Triangle(0, height, height, true);
            return glyph;
        }

        /// <summary>Two bars (each bar pixels wide, gap pixels apart).</summary>
        public static GlyphOutline Pause(int height, int bar, int gap)
        {
            var glyph = new GlyphOutline(2 * bar + gap);
            glyph.Bar(0, bar, height);
            glyph.Bar(bar + gap, bar, height);
            return glyph;
        }

        /// <summary>A triangle with a bar at its tip's side ("previous track": pointing left, bar on the left; "next track": pointing
        /// right, bar on the right), the bar a pixel from the triangle.</summary>
        public static GlyphOutline Skip(int height, int bar, bool pointsRight)
        {
            int width = (height + 1) / 2;
            var glyph = new GlyphOutline(width + 1 + bar);
            glyph.Triangle(pointsRight ? 0 : bar + 1, width, height, pointsRight);
            glyph.Bar(pointsRight ? width + 1 : 0, bar, height);
            return glyph;
        }

        /// <summary>Two triangles, one after the other, pointing right ("fast forward") or left ("rewind").</summary>
        public static GlyphOutline DoubleTriangle(int height, bool pointsRight)
        {
            int width = (height + 1) / 2;
            var glyph = new GlyphOutline(2 * width + 1);
            glyph.Triangle(0, width, height, pointsRight);
            glyph.Triangle(width + 1, width, height, pointsRight);
            return glyph;
        }

        /// <summary>The geometry, offsetX / offsetY pixels in from the corner of its box, in DIPs at the given DPI.</summary>
        public Geometry ToGeometry(int offsetX, int offsetY, DpiScale dpi)
        {
            var geometry = new StreamGeometry();

            using (StreamGeometryContext context = geometry.Open())
            {
                foreach (Point[] figure in _figures)
                {
                    Point ToDips(Point p) => new Point((p.X + offsetX) / dpi.DpiScaleX, (p.Y + offsetY) / dpi.DpiScaleY);

                    context.BeginFigure(ToDips(figure[0]), true, true);
                    for (int i = 1; i < figure.Length; i++)
                    {
                        context.LineTo(ToDips(figure[i]), true, false);
                    }
                }
            }

            geometry.Freeze();
            return geometry;
        }

        private void Triangle(int x, int width, int height, bool pointsRight)
        {
            double flat = pointsRight ? x : x + width;
            double tip = pointsRight ? x + width : x;
            _figures.Add(new[] { new Point(flat, 0), new Point(tip, height / 2.0), new Point(flat, height) });
        }

        private void Bar(int x, int width, int height)
        {
            _figures.Add(new[] { new Point(x, 0), new Point(x + width, 0), new Point(x + width, height), new Point(x, height) });
        }
    }
}
