using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RetroBar.Controls
{
    /// <summary>
    /// A round clock with hands, over the digital time of the clock's flyout: a dark dial of glass (a faint fill, with the light on it that Windows
    /// 7's clock has: a pale cap over its upper half and a thin light at the lower edge), a rim, the twelve marks of the hours, and the hands of the
    /// hours, the minutes and the seconds, in the popups' own colour. It shows the time it is given (see Set), and is drawn again when it changes.
    /// It is drawn to a picture at twice the pixels of its size, anti-aliased, and shown smoothed down (the popups' windows draw their edges
    /// aliased, which would make every line of it crisp and stepped).
    /// </summary>
    public class AnalogClock : FrameworkElement
    {
        // How many times the pixels of the clock the picture it is drawn to has.
        private const int Supersample = 2;

        private DateTime _time = DateTime.Now;

        public AnalogClock()
        {
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            IsHitTestVisible = false;
        }

        /// <summary>Shows this time (the clock is drawn again).</summary>
        public void Set(DateTime time)
        {
            _time = time;
            InvalidateVisual();
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            double size = double.IsNaN(Width) ? 120 : Width;
            return new Size(size, double.IsNaN(Height) ? size : Height);
        }

        private static Brush Frozen(Brush brush)
        {
            brush.Freeze();
            return brush;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double width = ActualWidth, height = ActualHeight;
            if (Math.Min(width, height) < 30)
            {
                return;
            }

            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            Brush foreground = TryFindResource("ButtonForeground") as Brush ?? Brushes.White;
            BitmapSource picture = SoftLineLayer.Picture(c => Draw(c, width, height, foreground),
                (int)Math.Ceiling(width * dpi * Supersample), (int)Math.Ceiling(height * dpi * Supersample), dpi * Supersample);
            dc.DrawImage(picture, new Rect(0, 0, width, height));
        }

        private void Draw(DrawingContext dc, double width, double height, Brush foreground)
        {
            // (The picture's own edge mode is the anti-aliased one: not the popup's.)
            double size = Math.Min(width, height);
            var center = new Point(width / 2, height / 2);
            double radius = size / 2 - 3;

            Brush Faded(double opacity)
            {
                Brush faded = foreground.Clone();
                faded.Opacity = foreground.Opacity * opacity;
                return Frozen(faded);
            }

            // A shadow under the clock, a little down and to the right.
            dc.DrawEllipse(Frozen(new SolidColorBrush(Color.FromArgb(0x50, 0, 0, 0))), null, new Point(center.X + 1.2, center.Y + 2.2), radius, radius);

            // The bezel: a ring of polished metal (light at the top and the bottom, dark between), then a thin dark ring inside it, as a clock of the
            // time had round its glass.
            var metal = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
            metal.GradientStops.Add(new GradientStop(Color.FromRgb(0xF2, 0xF5, 0xF8), 0));
            metal.GradientStops.Add(new GradientStop(Color.FromRgb(0x8E, 0x98, 0xA3), 0.35));
            metal.GradientStops.Add(new GradientStop(Color.FromRgb(0x4A, 0x52, 0x5B), 0.62));
            metal.GradientStops.Add(new GradientStop(Color.FromRgb(0xC4, 0xCC, 0xD4), 1));
            dc.DrawEllipse(Frozen(metal), new Pen(Frozen(new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0))), 0.9), center, radius, radius);
            double groove = radius - 2.6;
            dc.DrawEllipse(Frozen(new SolidColorBrush(Color.FromArgb(0xD0, 0x06, 0x08, 0x0A))), null, center, groove, groove);

            // The dial: dark, a little lighter near the top, and darker towards its edge (the depth of the glass over it).
            double dial = groove - 1.2;
            var face = new RadialGradientBrush
            {
                GradientOrigin = new Point(0.5, 0.35),
                Center = new Point(0.5, 0.5),
                RadiusX = 0.62,
                RadiusY = 0.62,
            };
            face.GradientStops.Add(new GradientStop(Color.FromRgb(0x3E, 0x47, 0x52), 0));
            face.GradientStops.Add(new GradientStop(Color.FromRgb(0x1F, 0x25, 0x2C), 0.72));
            face.GradientStops.Add(new GradientStop(Color.FromRgb(0x0C, 0x0F, 0x13), 1));
            dc.DrawEllipse(Frozen(face), null, center, dial, dial);

            // The glass over the dial, lit as the glass of the time was: a reflection over the upper half that does not reach the edge of the dial (a
            // fine dark gap between it and the bezel), brightest at the top and gone towards its lower edge, a fine light along the top of the dial
            // under the bezel, and a faint light on the dial's lower edge.
            dc.PushClip(new EllipseGeometry(center, dial, dial));
            double reflectionTop = center.Y - dial * 0.94;
            var reflection = new StreamGeometry();
            using (StreamGeometryContext g = reflection.Open())
            {
                // A shape like a dome seen from the front: the upper edge follows the dial, a little in from it, the lower edge is a gentle curve (lower
                // in the middle than at the sides).
                double inset = dial * 0.07;
                double r = dial - inset;
                double sideY = center.Y - dial * 0.12;
                double dx = Math.Sqrt(Math.Max(0, r * r - (sideY - center.Y) * (sideY - center.Y)));
                g.BeginFigure(new Point(center.X - dx, sideY), true, true);
                g.ArcTo(new Point(center.X + dx, sideY), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                g.BezierTo(new Point(center.X + dx * 0.55, sideY + dial * 0.26), new Point(center.X - dx * 0.55, sideY + dial * 0.26), new Point(center.X - dx, sideY), true, false);
            }

            reflection.Freeze();
            var glass = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
            glass.GradientStops.Add(new GradientStop(Color.FromArgb(0x7E, 0xFF, 0xFF, 0xFF), 0));
            glass.GradientStops.Add(new GradientStop(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF), 0.55));
            glass.GradientStops.Add(new GradientStop(Color.FromArgb(0x0C, 0xFF, 0xFF, 0xFF), 1));
            // (Turned a little to the left about the middle of the dial: the glass is lit from the upper left, and its reflection sits more on that side.)
            dc.PushTransform(new RotateTransform(-12, center.X, center.Y));
            dc.DrawGeometry(Frozen(glass), null, reflection);
            dc.Pop();

            // The fine light under the bezel, along the top: an arc that fades at its ends.
            double arcRadius = dial - 0.9;
            double arcAngle = 52 * Math.PI / 180;
            var arcPen = new Pen(Frozen(new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0),
                    new GradientStop(Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF), 0.5),
                    new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1),
                }, new Point(0, 0), new Point(1, 0))), 1.1) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var arc = new StreamGeometry();
            using (StreamGeometryContext g = arc.Open())
            {
                g.BeginFigure(new Point(center.X - Math.Sin(arcAngle) * arcRadius, center.Y - Math.Cos(arcAngle) * arcRadius), false, false);
                g.ArcTo(new Point(center.X + Math.Sin(arcAngle) * arcRadius, center.Y - Math.Cos(arcAngle) * arcRadius), new Size(arcRadius, arcRadius), 0, false, SweepDirection.Clockwise, true, false);
            }

            arc.Freeze();
            dc.DrawGeometry(null, arcPen, arc);

            var below = new RadialGradientBrush(Color.FromArgb(0x34, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF))
            {
                GradientOrigin = new Point(0.5, 1),
                Center = new Point(0.5, 1),
                RadiusX = 0.5,
                RadiusY = 0.38,
            };
            dc.DrawEllipse(Frozen(below), null, new Point(center.X, center.Y + dial * 0.86), dial * 0.75, dial * 0.42);
            dc.Pop();

            // The marks of the minutes, small, all round (the hours' are over them).
            var minutePen = new Pen(Faded(0.5), Math.Max(0.7, size / 140)) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat };
            for (int i = 0; i < 60; i++)
            {
                if (i % 5 == 0)
                {
                    continue;
                }

                double angle = i * Math.PI / 30;
                double outer = dial - 2.5, inner = outer - size * 0.03;
                dc.DrawLine(minutePen, new Point(center.X + Math.Sin(angle) * inner, center.Y - Math.Cos(angle) * inner),
                    new Point(center.X + Math.Sin(angle) * outer, center.Y - Math.Cos(angle) * outer));
            }

            // The twelve marks of the hours.
            var markPen = new Pen(Faded(0.95), Math.Max(1.7, size / 60)) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat };
            for (int i = 0; i < 12; i++)
            {
                double angle = i * Math.PI / 6;
                double outer = dial - 2.5, inner = dial - 2.5 - (i % 3 == 0 ? size * 0.095 : size * 0.07);
                dc.DrawLine(markPen, new Point(center.X + Math.Sin(angle) * inner, center.Y - Math.Cos(angle) * inner),
                    new Point(center.X + Math.Sin(angle) * outer, center.Y - Math.Cos(angle) * outer));
            }

            // The hands: the hour's moves with the minutes, the minute's with the seconds. Each has its shadow under it.
            double minutes = _time.Minute + _time.Second / 60.0;
            double hours = _time.Hour % 12 + minutes / 60;
            Brush hand = Faded(1);
            var shadow = Frozen(new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)));

            void Hand(double angle, double length, double tail, double thickness, Brush color = null)
            {
                Point From(double dx, double dy) => new(center.X - Math.Sin(angle) * tail + dx, center.Y + Math.Cos(angle) * tail + dy);
                Point To(double dx, double dy) => new(center.X + Math.Sin(angle) * length + dx, center.Y - Math.Cos(angle) * length + dy);
                dc.DrawLine(new Pen(shadow, thickness + 0.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, From(1.2, 1.8), To(1.2, 1.8));
                dc.DrawLine(new Pen(color ?? hand, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, From(0, 0), To(0, 0));
            }

            Hand(hours * Math.PI / 6, dial * 0.5, 0, Math.Max(3.4, size / 30));
            Hand(minutes * Math.PI / 30, dial * 0.78, 0, Math.Max(2.6, size / 40));
            // The seconds' hand is red.
            Brush red = Frozen(new SolidColorBrush(Color.FromRgb(0xE8, 0x55, 0x4A)));
            Hand(_time.Second * Math.PI / 30, dial * 0.86, dial * 0.18, Math.Max(1.1, size / 100), red);

            // The pin at the middle, with a light on it.
            dc.DrawEllipse(red, null, center, size * 0.034, size * 0.034);
            dc.DrawEllipse(Frozen(new SolidColorBrush(Color.FromArgb(0xA0, 0x30, 0x38, 0x42))), null, center, size * 0.014, size * 0.014);
        }
    }
}
