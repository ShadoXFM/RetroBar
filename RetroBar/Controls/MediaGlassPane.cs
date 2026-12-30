using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RetroBar.Utilities;

namespace RetroBar.Controls
{
    /// <summary>
    /// The pane of glass the media part of the taskbar lies on: from the album art's left edge to the end of the bar, behind all that
    /// is on it, while the media player is there. It comes in gradually across the art, and stays under the bar's top line. The same
    /// stretch is tinted with the colour of the cover (Settings.MediaGlassTint), which also spills out to the left of the art, fading.
    /// </summary>
    public sealed class MediaGlassPane : FrameworkElement
    {
        public static readonly DependencyProperty PlayerProperty = DependencyProperty.Register(
            nameof(Player), typeof(MediaPlayer), typeof(MediaGlassPane), new PropertyMetadata(null));

        public MediaPlayer Player
        {
            get => (MediaPlayer)GetValue(PlayerProperty);
            set => SetValue(PlayerProperty, value);
        }

        // A gloss on the upper half, only a faint lightening below it.
        private static readonly Brush Glass = MakeGlass();

        // The bar's top line (a dark row and a light one, in the screen's own pixels): the pane begins under it.
        private const double TopLinePixels = 2;

        // Where the pane begins, and over what width it comes in; NaN while there is none.
        private double _left = double.NaN;
        private double _ramp;

        // The colour of the cover that is shown, the picture it was taken from, and the image whose changes of picture are watched.
        private Brush _tint;
        private ImageSource _tintOf;
        private Image _art;

        // How much of the cover's colour there is, at the top and at the bottom.
        private const byte TintTop = 0x2C;
        private const byte TintBottom = 0x1D;

        // How far to the left of the art the colour is still seen, fading.
        private const double TintReach = 155;

        // How much of the colour there is over the player itself, to the right of the art.
        private const double TintOverPlayer = 0.45;

        public MediaGlassPane()
        {
            IsHitTestVisible = false;
            Loaded += (s, e) =>
            {
                LayoutUpdated += OnLayoutUpdated;
                Settings.Instance.PropertyChanged += OnSettingChanged;
                Watch(Player?.AlbumArtImage);
                Update();
            };
            Unloaded += (s, e) =>
            {
                LayoutUpdated -= OnLayoutUpdated;
                Settings.Instance.PropertyChanged -= OnSettingChanged;
                Watch(null);
            };
        }

        private void OnLayoutUpdated(object sender, EventArgs e) => Update();

        private void OnSettingChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(Settings.MediaGlassPane) or nameof(Settings.MediaGlassTint))
            {
                Update();
                InvalidateVisual();
            }
        }

        private void Watch(Image art)
        {
            var source = DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image));
            if (_art != null)
            {
                source.RemoveValueChanged(_art, OnArtChanged);
            }

            _art = art;
            if (_art != null)
            {
                source.AddValueChanged(_art, OnArtChanged);
            }
        }

        private void OnArtChanged(object sender, EventArgs e) => Update();

        // The tint of the cover that is shown: worked out once for each picture.
        private void UpdateTint()
        {
            ImageSource cover = Settings.Instance.MediaGlassTint ? Player?.AlbumArtImage.Source : null;
            if (ReferenceEquals(cover, _tintOf))
            {
                return;
            }

            _tintOf = cover;
            _tint = null;
            if (CoverColor.Vibrant(cover) is Color colour)
            {
                var brush = new LinearGradientBrush(Color.FromArgb(TintTop, colour.R, colour.G, colour.B),
                    Color.FromArgb(TintBottom, colour.R, colour.G, colour.B), 90);
                brush.Freeze();
                _tint = brush;
            }

            InvalidateVisual();
        }

        private void Update()
        {
            double left = double.NaN;
            double ramp = 0;

            // (A bar on a side of the screen has no left-to-right media part to lay it under.)
            UpdateTint();
            if ((Settings.Instance.MediaGlassPane || _tint != null) && Player?.IsVisible == true && ActualWidth > ActualHeight)
            {
                FrameworkElement from = Player.ArtFrame is { IsVisible: true } art ? art : Player;
                double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
                left = Math.Round(from.TransformToVisual(this).Transform(new Point()).X * scale) / scale;
                ramp = from == Player ? 32 : from.ActualWidth;
            }

            if (!left.Equals(_left) || ramp != _ramp)
            {
                _left = left;
                _ramp = ramp;
                InvalidateVisual();
            }
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            if (!double.IsNaN(_left) && ActualWidth > _left)
            {
                double top = TopLinePixels / VisualTreeHelper.GetDpi(this).DpiScaleY;
                double full = _left + Math.Max(1, _ramp);
                double height = Math.Max(0, ActualHeight - top);
                if (_tint != null)
                {
                    // The colour reaches further than the pane: it fades away to the left of the art.
                    double from = _left - TintReach;
                    drawingContext.PushOpacityMask(TintMask(from, _left, full));
                    drawingContext.DrawRectangle(_tint, null, new Rect(from, top, ActualWidth - from, height));
                    drawingContext.Pop();
                }

                if (Settings.Instance.MediaGlassPane)
                {
                    drawingContext.PushOpacityMask(MediaPlayer.ArtRamp(_left, full));
                    drawingContext.DrawRectangle(Glass, null, new Rect(_left, top, ActualWidth - _left, height));
                    drawingContext.Pop();
                }
            }
        }

        // The colour comes up to the art's left edge, where it is strongest, and is weaker again over the player, from the art's right edge on.
        private static Brush TintMask(double from, double peak, double end)
        {
            var brush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(from, 0), EndPoint = new Point(end, 0) };
            double top = (peak - from) / (end - from);
            foreach (var (at, alpha) in new (double, byte)[] { (0, 0), (0.25, 40), (0.5, 128), (0.75, 215), (1, 255) })
            {
                brush.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, 0, 0, 0), at * top));
            }

            brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(255 * TintOverPlayer), 0, 0, 0), 1));
            brush.Freeze();
            return brush;
        }

        private static Brush MakeGlass()
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x1F, 255, 255, 255), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x12, 255, 255, 255), 0.5));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x07, 255, 255, 255), 0.5));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x07, 255, 255, 255), 1));
            brush.Freeze();
            return brush;
        }
    }
}
