using System;
using System.Windows;
using System.Windows.Media;

namespace RetroBar.Controls
{
    /// <summary>
    /// Four bars of rising height, the first Level of them lit: the signal of a connection. Each bar is a whole number of device pixels wide and
    /// apart (at 125% a DIP is not a pixel, and a bar of two DIPs drawn as it is would be smeared over three).
    /// </summary>
    public class SignalBars : FrameworkElement
    {
        public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
            nameof(Level), typeof(int), typeof(SignalBars), new FrameworkPropertyMetadata(4, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(
            nameof(Foreground), typeof(Brush), typeof(SignalBars), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty BarWidthProperty = DependencyProperty.Register(
            nameof(BarWidth), typeof(double), typeof(SignalBars), new FrameworkPropertyMetadata(2.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty BarGapProperty = DependencyProperty.Register(
            nameof(BarGap), typeof(double), typeof(SignalBars), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

        public int Level
        {
            get => (int)GetValue(LevelProperty);
            set => SetValue(LevelProperty, value);
        }

        public Brush Foreground
        {
            get => (Brush)GetValue(ForegroundProperty);
            set => SetValue(ForegroundProperty, value);
        }

        public double BarWidth
        {
            get => (double)GetValue(BarWidthProperty);
            set => SetValue(BarWidthProperty, value);
        }

        public double BarGap
        {
            get => (double)GetValue(BarGapProperty);
            set => SetValue(BarGapProperty, value);
        }

        private const int Bars = 4;

        protected override Size MeasureOverride(Size availableSize)
        {
            double width = Bars * BarWidth + (Bars - 1) * BarGap;
            return new Size(width, double.IsNaN(Height) ? 10 : Height);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            int gapPixels = Math.Max(1, (int)Math.Round(BarGap * dpi));
            // With a Width of its own (a monitor's adjustment sets one) the bars are as wide as fit in it, whole pixels each.
            int barPixels = double.IsNaN(Width)
                ? Math.Max(1, (int)Math.Round(BarWidth * dpi))
                : Math.Max(1, (int)Math.Floor((ActualWidth * dpi - (Bars - 1) * gapPixels) / Bars));
            int heightPixels = Math.Max(Bars, (int)Math.Round(ActualHeight * dpi));

            Brush dim = Foreground.Clone();
            dim.Opacity = Foreground.Opacity * 0.3;
            // Each bar a whole number of pixels taller than the one before, by the same number (a height of 9 pixels with its quarters
            // rounded gives 2, 4, 7, 9: two bars the same step and two not).
            int first = Math.Max(1, (int)Math.Round(heightPixels / (double)Bars, MidpointRounding.AwayFromZero));
            int step = Math.Max(1, (int)Math.Round((heightPixels - first) / (double)(Bars - 1), MidpointRounding.AwayFromZero));
            for (int i = 0; i < Bars; i++)
            {
                int barHeight = Math.Max(1, heightPixels - step * (Bars - 1 - i));
                var rect = new Rect(i * (barPixels + gapPixels) / dpi, (heightPixels - barHeight) / dpi, barPixels / dpi, barHeight / dpi);
                dc.DrawRectangle(i < Level ? Foreground : dim, null, rect);
            }
        }
    }
}
