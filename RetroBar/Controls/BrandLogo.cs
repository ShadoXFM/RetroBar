using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RetroBar.Controls
{
    /// <summary>
    /// The sticker of a maker's part (see BrandBadge), in the header of a widget's popup. It takes no room (and none of the gap after it) when
    /// there is none.
    /// </summary>
    public class BrandLogo : FrameworkElement
    {
        public static readonly DependencyProperty BrandProperty = DependencyProperty.Register(
            nameof(Brand), typeof(string), typeof(BrandLogo),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>The badge to show: "ryzen:5", "rtx", "intel:i7", "corsair"... (see BrandLogos).</summary>
        public string Brand
        {
            get => (string)GetValue(BrandProperty);
            set => SetValue(BrandProperty, value);
        }

        /// <summary>The room after the badge, before the text: only there when there is a badge.</summary>
        public double Gap { get; set; } = 6;

        public BrandLogo()
        {
            // Anti-aliased: the borders around it are drawn aliased, and that is passed on to what is inside them.
            RenderOptions.SetEdgeMode(this, EdgeMode.Unspecified);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            Size size = BrandBadge.SizeOf(Brand);
            return size.Width <= 0 ? new Size(0, 0) : new Size(size.Width + Gap, size.Height);
        }

        protected override void OnRender(DrawingContext dc)
        {
            Size size = BrandBadge.SizeOf(Brand);
            if (size.Width <= 0)
            {
                return;
            }

            // Drawn to a picture (anti-aliased as it is made, which the popups' aliased drawing would not do) and the picture shown pixel for
            // pixel: see SoftLineLayer.
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            int pixelWidth = (int)Math.Ceiling(size.Width * dpi);
            int pixelHeight = (int)Math.Ceiling(size.Height * dpi);
            BitmapSource picture = SoftLineLayer.Picture(context => BrandBadge.Draw(context, Brand, dpi), pixelWidth, pixelHeight, dpi);
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
            dc.DrawImage(picture, new Rect(0, 0, pixelWidth / dpi, pixelHeight / dpi));
        }
    }
}
