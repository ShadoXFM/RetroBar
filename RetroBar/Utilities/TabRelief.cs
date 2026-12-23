using System;
using System.Windows;
using System.Windows.Media;

namespace RetroBar.Utilities
{
    /// <summary>
    /// The relief of a tab's glass (laid over the Windows 7 glass sprite, inside its outline, under the light of the pointer): a gloss over the
    /// upper half, and a line of light along the top and the left, so the tab reads as a raised piece of glass and not only a lit one. Everything is drawn in whole device pixels.
    /// </summary>
    public sealed class TabRelief : FrameworkElement
    {
        private static readonly Brush Gloss = MakeGloss();
        private static readonly Brush Light = Frozen(Color.FromArgb(0x3A, 255, 255, 255));
        private static readonly Brush LightSoft = Frozen(Color.FromArgb(0x1E, 255, 255, 255));

        // The light and the shade at the sides: not a line but a gradient, widest at the edge and gone a few pixels in (a little weaker than the
        // lines were, and spread over more of the glass).
        private static readonly Brush SideLight = MakeSide(Color.FromArgb(0x20, 255, 255, 255), false);

        private static Brush MakeSide(Color edge, bool atRight)
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            Color clear = Color.FromArgb(0, edge.R, edge.G, edge.B);
            brush.GradientStops.Add(new GradientStop(atRight ? clear : edge, 0));
            brush.GradientStops.Add(new GradientStop(atRight ? edge : clear, 1));
            brush.Freeze();
            return brush;
        }

        private static Brush Frozen(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        // White at the top, fading out at the middle: the gloss of glass.
        private static Brush MakeGloss()
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x4A, 255, 255, 255), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x16, 255, 255, 255), 0.85));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
            brush.Freeze();
            return brush;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double width = ActualWidth, height = ActualHeight;
            if (width <= 0 || height <= 0)
            {
                return;
            }

            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            double px = 1 / dpi.DpiScaleX, py = 1 / dpi.DpiScaleY;

            // The gloss: the upper half (a little under the line of light at the top).
            double glossHeight = Math.Round(height * 0.5 / py) * py;
            dc.DrawRectangle(Gloss, null, new Rect(0, 0, width, glossHeight));

            // Light along the top and the left, a second and fainter line under each. (No shade at the foot, the bottom or the right: it was
            // taken out, the glass has no inner shadow.)
            dc.DrawRectangle(Light, null, new Rect(0, 0, width, py));
            dc.DrawRectangle(LightSoft, null, new Rect(0, py, width, py));
            double spread = Math.Min(width / 3, 4 * px);
            dc.DrawRectangle(SideLight, null, new Rect(0, 0, spread, height));
        }
    }
}
