using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RetroBar.Utilities
{
    /// <summary>
    /// Where the glass's streaks of light lie on each monitor's taskbar: a rectangle filled with a tiled picture has it moved along by what
    /// Properties has for that display (Settings.GlassTextureShift) or else the X, and down by the Y, that monitor-adjustments.json gives its
    /// tag on that monitor (the rectangle stays where it is: moving it would leave a gap).
    /// </summary>
    public static class SheenOffset
    {
        public static readonly DependencyProperty TagProperty = DependencyProperty.RegisterAttached(
            "Tag", typeof(string), typeof(SheenOffset), new PropertyMetadata(null, OnTagChanged));

        public static string GetTag(DependencyObject obj) => (string)obj.GetValue(TagProperty);
        public static void SetTag(DependencyObject obj, string value) => obj.SetValue(TagProperty, value);

        // The brush as the theme has it.
        private static readonly DependencyProperty ThemeBrushProperty = DependencyProperty.RegisterAttached(
            "ThemeBrush", typeof(ImageBrush), typeof(SheenOffset));

        private static void OnTagChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not Rectangle rectangle || e.OldValue != null)
            {
                return;
            }

            EventHandler changed = (s, args) => Apply(rectangle);
            System.ComponentModel.PropertyChangedEventHandler set = (s, args) =>
            {
                if (args.PropertyName == nameof(Settings.GlassTextureShift))
                {
                    Apply(rectangle);
                }
            };
            rectangle.Loaded += (s, args) =>
            {
                MonitorAdjustments.Changed -= changed;
                MonitorAdjustments.Changed += changed;
                Settings.Instance.PropertyChanged -= set;
                Settings.Instance.PropertyChanged += set;
                Apply(rectangle);
            };
            rectangle.Unloaded += (s, args) =>
            {
                MonitorAdjustments.Changed -= changed;
                Settings.Instance.PropertyChanged -= set;
            };
        }

        /// <summary>How far along the streaks are moved on a display.</summary>
        internal static double ShiftOf(string device, string tag = "BarGlassTexture") =>
            Settings.Instance.GlassTextureShift.TryGetValue(device ?? "", out double chosen) ? chosen : MonitorAdjustments.Get(device, tag).X;

        private static void Apply(Rectangle rectangle)
        {
            if (rectangle.GetValue(ThemeBrushProperty) is not ImageBrush brush)
            {
                if (rectangle.Fill is not ImageBrush found)
                {
                    return;
                }

                brush = found;
                rectangle.SetValue(ThemeBrushProperty, brush);
            }

            string device = (Window.GetWindow(rectangle) as Taskbar)?.Screen.DeviceName;
            MonitorOffsetValue offset = MonitorAdjustments.Get(device, GetTag(rectangle));
            double along = ShiftOf(device, GetTag(rectangle));
            if (along == 0 && offset.Y == 0)
            {
                rectangle.Fill = brush;
                return;
            }

            ImageBrush moved = brush.Clone();
            Rect tile = moved.Viewport;
            tile.Offset(along, offset.Y);
            moved.Viewport = tile;
            moved.Freeze();
            rectangle.Fill = moved;
        }
    }
}
