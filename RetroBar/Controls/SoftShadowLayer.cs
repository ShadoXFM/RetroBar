using RetroBar.Utilities;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace RetroBar.Controls
{
    /// <summary>
    /// The glow of the text on glass, as Explorer has it (DrawThemeTextEx with a glow), behind the text and the icons of an element
    /// (Settings.TraySoftShadows): black copies of what the element draws (its
    /// alpha, through an opacity mask), blurred to a few sizes, behind it. Put it under the element in a Grid. The element itself is not in an
    /// Effect, so its text keeps its crisp rendering.
    /// </summary>
    public sealed class SoftShadowLayer : Grid
    {
        private static readonly (double Radius, double Opacity)[] Layers = { (3, 1.0), (7, 0.95), (14, 0.65) };

        public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
            nameof(Source), typeof(FrameworkElement), typeof(SoftShadowLayer), new PropertyMetadata(null, (d, e) => ((SoftShadowLayer)d).Build()));

        /// <summary>What the shadows are of.</summary>
        public FrameworkElement Source
        {
            get => (FrameworkElement)GetValue(SourceProperty);
            set => SetValue(SourceProperty, value);
        }

        public static readonly DependencyProperty ExcludeProperty = DependencyProperty.Register(
            nameof(Exclude), typeof(FrameworkElement), typeof(SoftShadowLayer), new PropertyMetadata(null, (d, e) => ((SoftShadowLayer)d).UpdateExclusion()));

        /// <summary>An element inside what the shadows are of that gets none (its part of the shadows is cut out).</summary>
        public FrameworkElement Exclude
        {
            get => (FrameworkElement)GetValue(ExcludeProperty);
            set => SetValue(ExcludeProperty, value);
        }

        private Rect _excluded = Rect.Empty;
        private Size _clipFor;

        private void UpdateExclusion()
        {
            FrameworkElement element = Exclude;
            if (element == null || !IsLoaded || !element.IsLoaded || ActualWidth <= 0)
            {
                if (Clip != null)
                {
                    Clip = null;
                    _excluded = Rect.Empty;
                }

                return;
            }

            Rect rect;
            try
            {
                rect = element.TransformToVisual(this).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
            }
            catch (InvalidOperationException)
            {
                return;
            }

            var size = new Size(ActualWidth, ActualHeight);
            if (rect == _excluded && size == _clipFor)
            {
                return;
            }

            _excluded = rect;
            _clipFor = size;
            var geometry = new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(new Rect(-200, -200, size.Width + 400, size.Height + 400)),
                // The whole height at the element's place: what it draws (the meter of the media player) may reach beyond its box.
                new RectangleGeometry(new Rect(rect.X, -200, rect.Width, size.Height + 400)));
            geometry.Freeze();
            Clip = geometry;
        }

        // The layer asks for no room of its own: the shadows are the size of what they are of (explicit sizes), and a layer that wanted that room
        // made the box around it (the media text's, which is as wide as the clip that the layer is of) unable to get smaller again.
        protected override Size MeasureOverride(Size constraint)
        {
            base.MeasureOverride(constraint);
            return new Size(0, 0);
        }

        public SoftShadowLayer()
        {
            Loaded += (s, e) => { LayoutUpdated += OnLayoutUpdated; UpdateExclusion(); };
            Unloaded += (s, e) => LayoutUpdated -= OnLayoutUpdated;
            IsHitTestVisible = false;
            // The shadows are drawn once and shown from a bitmap until what they are of changes: with the media text sliding, the meter
            // moving and the clock beside them, the parts of the bar that are redrawn every frame reach them, and three blurs of a live
            // picture were redone in each of those frames.
            CacheMode = new BitmapCache(1.0);
            SetBinding(VisibilityProperty, new Binding(nameof(Settings.TraySoftShadows))
            {
                Source = Settings.Instance,
                Converter = new BooleanToVisibilityConverter(),
            });
        }

        private readonly System.Collections.Generic.List<VisualBrush> _brushes = new System.Collections.Generic.List<VisualBrush>();
        private FrameworkElement _watched;

        // The brush is of the element's own box (what it is laid out in), not of everything drawn inside it (a line of text that is wider than
        // its box and cut by it, such as the media player's, would make the picture wider and the shadows not be where the text is).
        private void UpdateViewbox()
        {
            if (Source == null || Source.ActualWidth <= 0 || Source.ActualHeight <= 0)
            {
                return;
            }

            foreach (VisualBrush brush in _brushes)
            {
                brush.ViewboxUnits = BrushMappingMode.Absolute;
                brush.Viewbox = new Rect(0, 0, Source.ActualWidth, Source.ActualHeight);
                brush.Stretch = Stretch.Fill;
            }

            // The shadows are the size of the source and where it is in this layer (the layer may be around more than the source, as a wrapper).
            _offset = OffsetOfSource();
            foreach (UIElement child in Children)
            {
                if (child is Rectangle rectangle)
                {
                    rectangle.Width = Source.ActualWidth;
                    rectangle.Height = Source.ActualHeight;
                    rectangle.Margin = new Thickness(_offset.X, _offset.Y, 0, 0);
                }
            }
        }

        private Point _offset;

        private Point OffsetOfSource()
        {
            if (Source == null || !Source.IsLoaded || !IsLoaded)
            {
                return new Point(0, 0);
            }

            try
            {
                Point at = Source.TransformToVisual(this).Transform(new Point(0, 0));
                // The source's own render transform (the per-monitor nudge, see MonitorOffset) is in the picture the brush takes of it
                // already: placing the shadows by it as well moved them twice as far as what they are of.
                if (Source.RenderTransform?.Value is Matrix own)
                {
                    at.Offset(-own.OffsetX, -own.OffsetY);
                }

                return new Point(Math.Round(at.X, 2), Math.Round(at.Y, 2));
            }
            catch (InvalidOperationException)
            {
                return new Point(0, 0);
            }
        }

        private void Build()
        {
            if (_watched != null)
            {
                System.ComponentModel.DependencyPropertyDescriptor.FromProperty(OpacityMaskProperty, typeof(UIElement)).RemoveValueChanged(_watched, Source_OnMaskChanged);
                _watched.SizeChanged -= Source_OnSizeChanged;
                _watched = null;
            }

            Children.Clear();
            _brushes.Clear();
            if (Source == null)
            {
                return;
            }

            _watched = Source;
            _watched.SizeChanged += Source_OnSizeChanged;
            System.ComponentModel.DependencyPropertyDescriptor.FromProperty(OpacityMaskProperty, typeof(UIElement)).AddValueChanged(_watched, Source_OnMaskChanged);
            Source_OnMaskChanged(null, null);

            foreach ((double radius, double opacity) in Layers)
            {
                var brush = new VisualBrush(Source);
                _brushes.Add(brush);
                Children.Add(new Rectangle
                {
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Fill = Brushes.Black,
                    Opacity = opacity,
                    IsHitTestVisible = false,
                    OpacityMask = brush,
                    Effect = new BlurEffect { Radius = radius, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance },
                });
            }

            UpdateViewbox();
        }

        private void OnLayoutUpdated(object sender, EventArgs e)
        {
            if (Exclude != null)
            {
                UpdateExclusion();
            }

            if (Source != null && OffsetOfSource() != _offset)
            {
                UpdateViewbox();
            }
        }

        private void Source_OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateViewbox();
            Source_OnMaskChanged(null, null);
        }

        // A source that fades out at its ends (the media text, which is cut by its box and faded by an opacity mask the brush does not carry)
        // has its shadows faded by the same mask and cut at the same ends: no dark smudge where the text fades away.
        private void Source_OnMaskChanged(object sender, EventArgs e)
        {
            if (Source?.OpacityMask != null && Source.ActualWidth > 0)
            {
                OpacityMask = Source.OpacityMask;
                if (Exclude == null)
                {
                    Clip = new RectangleGeometry(new Rect(_offset.X, _offset.Y - 60, Source.ActualWidth, Source.ActualHeight + 120));
                }
            }
            else
            {
                ClearValue(OpacityMaskProperty);
                if (Exclude == null)
                {
                    ClearValue(ClipProperty);
                }
            }
        }
    }
}
