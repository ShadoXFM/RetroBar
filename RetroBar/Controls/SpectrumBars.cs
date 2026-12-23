using System.Windows;
using System.Windows.Media;

namespace RetroBar.Controls
{
    /// <summary>
    /// The bars of the popup's spectrum: a geometry that is drawn as it is. A new one replaces what is in the picture this element
    /// draws, which WPF shows with no layout pass. A Path's Data is a layout property, and even a property that only affects rendering
    /// (InvalidateVisual) queues one: a new shape on every frame had every window of the taskbar laid out again on every frame.
    /// </summary>
    public class SpectrumBars : FrameworkElement
    {
        public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(SpectrumBars),
            new PropertyMetadata(null, OnPictureChanged));

        public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(Geometry), typeof(SpectrumBars),
            new PropertyMetadata(null, OnPictureChanged));

        private readonly DrawingGroup _picture = new();

        public Brush Fill
        {
            get => (Brush)GetValue(FillProperty);
            set => SetValue(FillProperty, value);
        }

        public Geometry Data
        {
            get => (Geometry)GetValue(DataProperty);
            set => SetValue(DataProperty, value);
        }

        private static void OnPictureChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var bars = (SpectrumBars)d;
            using DrawingContext context = bars._picture.Open();
            if (bars.Data != null)
            {
                context.DrawGeometry(bars.Fill, null, bars.Data);
            }
        }

        protected override void OnRender(DrawingContext drawingContext) => drawingContext.DrawDrawing(_picture);
    }
}
