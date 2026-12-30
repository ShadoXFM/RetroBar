using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using RetroBar.Utilities;

namespace RetroBar.Controls
{
    // The album art on the taskbar blurring away at its left and right, so that it has no hard edges there, and the popup's at all four sides
    // (Settings.MediaArtFade).
    public partial class MediaPlayer
    {
        private const double ArtBlurRadius = 3;

        // As shares of the art's width: how far the way out reaches past each of the art's side edges, and how far in the art is soft.
        private const double ArtTail = 0.12;
        private const double ArtSoftEdge = 0.09;

        private (ImageSource Art, double Width, double Height, double Scale, ImageSource Faded) _fadedArt;

        // Only for a cover on a bar that runs left to right: an app's icon has clear parts and no hard edge to soften.
        private bool ArtFades => Settings.Instance.MediaArtFade && !_albumArtIsAppIcon && Settings.Instance.Edge is
            ManagedShell.AppBar.AppBarEdge.Top or ManagedShell.AppBar.AppBarEdge.Bottom;

        /// <summary>
        /// The picture of the art with its way out on both sides: <paramref name="width"/> of the art, and a way out before and after it. It is
        /// drawn once for each cover (at the screen's own pixels), so the blur costs nothing while it is up.
        /// </summary>
        private ImageSource FadedArt(ImageSource art, double width, double height, double scale)
        {
            if (ReferenceEquals(_fadedArt.Art, art) && _fadedArt.Width == width && _fadedArt.Height == height && _fadedArt.Scale == scale)
            {
                return _fadedArt.Faded;
            }

            double tail = width * ArtTail;
            double all = width + 2 * tail;
            var bitmap = new RenderTargetBitmap((int)Math.Round(all * scale), (int)Math.Round(height * scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);

            // The cover, and mirrored all round it (so there is no seam at its sides, and the blur has something to take from at the top and
            // bottom instead of thinning out there).
            var mirrored = new ImageBrush(art)
            {
                Stretch = Stretch.UniformToFill,
                TileMode = TileMode.FlipXY,
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(tail, 0, width, height),
            };

            var blurred = new DrawingVisual { Effect = new BlurEffect { Radius = ArtBlurRadius } };
            using (DrawingContext context = blurred.RenderOpen())
            {
                context.DrawRectangle(mirrored, null,
                    new Rect(-ArtBlurRadius, -ArtBlurRadius, all + 2 * ArtBlurRadius, height + 2 * ArtBlurRadius));
            }

            // (A ramp that runs backwards is the right side's.)
            double reach = tail + width * ArtSoftEdge / 2;
            var left = new ContainerVisual { OpacityMask = ArtRamp(0, reach) };
            left.Children.Add(blurred);
            var way = new ContainerVisual { OpacityMask = ArtRamp(all, all - reach) };
            way.Children.Add(left);
            bitmap.Render(way);

            // The sharp cover over it, soft only at its side edges.
            var sharp = new DrawingVisual();
            using (DrawingContext context = sharp.RenderOpen())
            {
                context.PushOpacityMask(ArtRamp(tail, tail + width * ArtSoftEdge));
                context.PushOpacityMask(ArtRamp(tail + width, tail + width * (1 - ArtSoftEdge)));
                context.DrawRectangle(new ImageBrush(art) { Stretch = Stretch.UniformToFill }, null, new Rect(tail, 0, width, height));
                context.Pop();
                context.Pop();
            }

            bitmap.Render(sharp);
            bitmap.Freeze();

            _fadedArt = (art, width, height, scale, bitmap);
            return bitmap;
        }

        // The popup's art blurs away all round, less than on the bar: how far the way out reaches past it and how far in it is soft, as shares
        // of its shorter side (the way out no further than the margin there is round it).
        private const double PopupArtTail = 0.035;
        private const double PopupArtTailMost = 8;
        private const double PopupArtSoftEdge = 0.05;
        private const double PopupArtBlurRadius = 5;

        private (ImageSource Art, double Width, double Height, double Scale) _popupFade;

        // The faded picture is drawn over the popup's art (by a rectangle that reaches past it), and the art itself, which the popup is laid
        // out by, is not seen.
        private void UpdatePopupArtFade()
        {
            System.Windows.Controls.Image art = SeekAlbumArtImage;
            double width = art.ActualWidth, height = art.ActualHeight;
            if (!Settings.Instance.MediaArtFade || _albumArtIsAppIcon || art.Visibility != Visibility.Visible || art.Source == null
                || width <= 0 || height <= 0)
            {
                art.Opacity = 1;
                SeekAlbumArtFade.Visibility = Visibility.Collapsed;
                SeekAlbumArtFade.Fill = null;
                _popupFade = default;
                return;
            }

            double side = Math.Min(width, height);
            double tail = Math.Min(PopupArtTailMost, side * PopupArtTail);
            var key = (art.Source, width, height, VisualTreeHelper.GetDpi(art).DpiScaleX);
            if (!_popupFade.Equals(key))
            {
                _popupFade = key;
                SeekAlbumArtFade.Fill = new ImageBrush(PopupFadedArt(art.Source, width, height, tail, side * PopupArtSoftEdge, key.DpiScaleX));
            }

            SeekAlbumArtFade.Width = width + 2 * tail;
            SeekAlbumArtFade.Height = height + 2 * tail;
            SeekAlbumArtFade.Margin = new Thickness(art.Margin.Left - art.Margin.Right, art.Margin.Top - tail, 0, art.Margin.Bottom - tail);
            SeekAlbumArtFade.RenderTransform = art.RenderTransform;
            SeekAlbumArtFade.Visibility = Visibility.Visible;
            art.Opacity = 0;
        }

        // The art with its way out on all four sides, as FadedArt has it on two.
        private static ImageSource PopupFadedArt(ImageSource art, double width, double height, double tail, double soft, double scale)
        {
            double wide = width + 2 * tail, high = height + 2 * tail;
            var bitmap = new RenderTargetBitmap((int)Math.Round(wide * scale), (int)Math.Round(high * scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);

            var mirrored = new ImageBrush(art)
            {
                Stretch = Stretch.UniformToFill,
                TileMode = TileMode.FlipXY,
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(tail, tail, width, height),
            };

            var blurred = new DrawingVisual { Effect = new BlurEffect { Radius = PopupArtBlurRadius } };
            using (DrawingContext context = blurred.RenderOpen())
            {
                context.DrawRectangle(mirrored, null, new Rect(-PopupArtBlurRadius, -PopupArtBlurRadius,
                    wide + 2 * PopupArtBlurRadius, high + 2 * PopupArtBlurRadius));
            }

            double reach = tail + soft;
            ContainerVisual way = null;
            foreach (Brush ramp in new[] { ArtRamp(0, reach), ArtRamp(wide, wide - reach), ArtRampDown(0, reach), ArtRampDown(high, high - reach) })
            {
                var around = new ContainerVisual { OpacityMask = ramp };
                around.Children.Add((Visual)way ?? blurred);
                way = around;
            }

            bitmap.Render(way);

            var sharp = new DrawingVisual();
            using (DrawingContext context = sharp.RenderOpen())
            {
                context.PushOpacityMask(ArtRamp(tail, tail + soft));
                context.PushOpacityMask(ArtRamp(tail + width, tail + width - soft));
                context.PushOpacityMask(ArtRampDown(tail, tail + soft));
                context.PushOpacityMask(ArtRampDown(tail + height, tail + height - soft));
                context.DrawRectangle(new ImageBrush(art) { Stretch = Stretch.UniformToFill }, null, new Rect(tail, tail, width, height));
                context.Pop();
                context.Pop();
                context.Pop();
                context.Pop();
            }

            bitmap.Render(sharp);
            bitmap.Freeze();
            return bitmap;
        }

        // From clear to solid between two places across, easing in and out.
        internal static Brush ArtRamp(double from, double to) => Ramp(new Point(from, 0), new Point(to, 0));

        // The same, between two places down.
        private static Brush ArtRampDown(double from, double to) => Ramp(new Point(0, from), new Point(0, to));

        private static Brush Ramp(Point from, Point to)
        {
            var brush = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                StartPoint = from,
                EndPoint = to,
            };
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(40, 0, 0, 0), 0.25));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(128, 0, 0, 0), 0.5));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(215, 0, 0, 0), 0.75));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 1));
            brush.Freeze();
            return brush;
        }
    }
}
