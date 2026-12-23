using System.Windows;
using System.Windows.Media;

namespace RetroBar.Controls
{
    /// <summary>
    /// One bar of the VU meter: a rectangle of the element's size, scaled from its left edge. The scale is part of what is drawn, not the
    /// element's RenderTransform: moving it every frame then changes the picture only, with no layout pass (a RenderTransform moving on the
    /// screen's every frame had WPF run hundreds of layout passes a second, each calling every LayoutUpdated listener on both taskbars).
    /// </summary>
    public class VuBar : FrameworkElement
    {
        public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(VuBar),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public Brush Fill
        {
            get => (Brush)GetValue(FillProperty);
            set => SetValue(FillProperty, value);
        }

        private ScaleTransform _scale;

        /// <summary>Set once; its ScaleX is then changed as the sound goes.</summary>
        public ScaleTransform Scale
        {
            get => _scale;
            set
            {
                _scale = value;
                InvalidateVisual();
            }
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            if (_scale == null)
            {
                return;
            }

            drawingContext.PushTransform(_scale);
            drawingContext.DrawRectangle(Fill, null, new Rect(RenderSize));
            drawingContext.Pop();
        }
    }
}
