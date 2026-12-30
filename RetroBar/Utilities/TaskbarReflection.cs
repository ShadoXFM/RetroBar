using ManagedShell.AppBar;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace RetroBar.Utilities
{
    /// <summary>Something whose parts each have a light of their own on the edge (see TaskbarReflection): where each part is, in the element's own
    /// units, and its colour.</summary>
    internal interface ILitParts
    {
        IReadOnlyList<(Rect Part, Color Color)> Lights { get; }
    }

    /// <summary>
    /// The light of the things on the taskbar, on the taskbar's edge (as the glass of Windows 7 does): over each tab, pinned program, tray
    /// icon, widget and the Start button there is a faint reflection, in the colour of its icon (green over Spotify, yellow over a folder),
    /// along the edge of the taskbar that faces the desktop.
    ///
    ///   <Button utilities:TaskbarReflection.Enabled="True" />                      the colour is the one of the icon the element shows
    ///   <Border utilities:TaskbarReflection.Enabled="True" utilities:TaskbarReflection.Color="#3FA9F5" />   a colour of its own (a widget)
    ///
    /// One layer (an adorner over the whole bar, see <see cref="Layer"/>) draws them all, so what a reflection is over (a tab that slides, one
    /// that fades in) is followed, and the elements themselves are not touched.
    /// </summary>
    public static class TaskbarReflection
    {
        public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
            "Enabled", typeof(bool), typeof(TaskbarReflection), new PropertyMetadata(false, OnEnabledChanged));

        public static bool GetEnabled(DependencyObject obj) => (bool)obj.GetValue(EnabledProperty);
        public static void SetEnabled(DependencyObject obj, bool value) => obj.SetValue(EnabledProperty, value);

        /// <summary>The colour of the reflection over the element, when it is not the colour of its icon (a widget has no icon).</summary>
        public static readonly DependencyProperty ColorProperty = DependencyProperty.RegisterAttached(
            "Color", typeof(Color?), typeof(TaskbarReflection), new PropertyMetadata(null, (d, e) => RaiseChanged()));

        public static Color? GetColor(DependencyObject obj) => (Color?)obj.GetValue(ColorProperty);
        public static void SetColor(DependencyObject obj, Color? value) => obj.SetValue(ColorProperty, value);

        /// <summary>The reflection has the colour of the element's text (the first text in it that is seen), as the theme gives it.</summary>
        public static readonly DependencyProperty TextColorProperty = DependencyProperty.RegisterAttached(
            "TextColor", typeof(bool), typeof(TaskbarReflection), new PropertyMetadata(false, (d, e) => RaiseChanged()));

        public static bool GetTextColor(DependencyObject obj) => (bool)obj.GetValue(TextColorProperty);
        public static void SetTextColor(DependencyObject obj, bool value) => obj.SetValue(TextColorProperty, value);

        /// <summary>The element's parts have lights of their own (<see cref="ILitParts"/>): it has none as a whole on a horizontal bar.</summary>
        public static readonly DependencyProperty LitByPartsProperty = DependencyProperty.RegisterAttached(
            "LitByParts", typeof(bool), typeof(TaskbarReflection), new PropertyMetadata(false, (d, e) => RaiseChanged()));

        public static bool GetLitByParts(DependencyObject obj) => (bool)obj.GetValue(LitByPartsProperty);
        public static void SetLitByParts(DependencyObject obj, bool value) => obj.SetValue(LitByPartsProperty, value);

        /// <summary>Raised when the parts of an <see cref="ILitParts"/> have changed: only their lights are drawn again.</summary>
        internal static event EventHandler PartsChanged;

        internal static void RaisePartsChanged() => PartsChanged?.Invoke(null, EventArgs.Empty);

        private static Color? FindTextColor(DependencyObject parent)
        {
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                if (child is System.Windows.Controls.TextBlock text && text.IsVisible && !string.IsNullOrWhiteSpace(text.Text))
                {
                    Color? color = text.Foreground switch
                    {
                        SolidColorBrush solid => solid.Color,
                        GradientBrush gradient when gradient.GradientStops.Count > 0 => gradient.GradientStops[0].Color,
                        _ => null,
                    };
                    if (color is Color found && found.A > 0)
                    {
                        return Color.FromRgb(found.R, found.G, found.B);
                    }
                }

                if (FindTextColor(child) is Color inner)
                {
                    return inner;
                }
            }

            return null;
        }

        /// <summary>How strong the reflection over the element is, as a multiple of the usual (1): stronger over a tab of a program that is open.</summary>
        public static readonly DependencyProperty StrengthProperty = DependencyProperty.RegisterAttached(
            "Strength", typeof(double), typeof(TaskbarReflection), new PropertyMetadata(1.0, (d, e) => RaiseChanged()));

        public static double GetStrength(DependencyObject obj) => (double)obj.GetValue(StrengthProperty);
        public static void SetStrength(DependencyObject obj, double value) => obj.SetValue(StrengthProperty, value);

        /// <summary>How strong the light inside the element (the soft glow under the line on the edge) is, as a multiple of the usual (1), on top of Strength.</summary>
        public static readonly DependencyProperty GlowStrengthProperty = DependencyProperty.RegisterAttached(
            "GlowStrength", typeof(double), typeof(TaskbarReflection), new PropertyMetadata(1.0, (d, e) => RaiseChanged()));

        public static double GetGlowStrength(DependencyObject obj) => (double)obj.GetValue(GlowStrengthProperty);
        public static void SetGlowStrength(DependencyObject obj, double value) => obj.SetValue(GlowStrengthProperty, value);

        /// <summary>How wide the reflection is along the edge, as a multiple of the element's width (1: as wide as it; more: it reaches past its sides).</summary>
        public static readonly DependencyProperty SpreadProperty = DependencyProperty.RegisterAttached(
            "Spread", typeof(double), typeof(TaskbarReflection), new PropertyMetadata(1.0, (d, e) => RaiseChanged()));

        public static double GetSpread(DependencyObject obj) => (double)obj.GetValue(SpreadProperty);
        public static void SetSpread(DependencyObject obj, double value) => obj.SetValue(SpreadProperty, value);

        /// <summary>How far the reflection is moved along the edge from the middle of the element (device-independent units; to the right on a
        /// horizontal bar, down on a vertical one).</summary>
        public static readonly DependencyProperty OffsetProperty = DependencyProperty.RegisterAttached(
            "Offset", typeof(double), typeof(TaskbarReflection), new PropertyMetadata(0.0, (d, e) => RaiseChanged()));

        public static double GetOffset(DependencyObject obj) => (double)obj.GetValue(OffsetProperty);
        public static void SetOffset(DependencyObject obj, double value) => obj.SetValue(OffsetProperty, value);

        /// <summary>How many device pixels in from the taskbar's edge the reflection starts: a tab's frame has its own bright outline at the edge (a dark
        /// pixel and a white one), which the reflection is not over.</summary>
        public static readonly DependencyProperty EdgeInsetProperty = DependencyProperty.RegisterAttached(
            "EdgeInset", typeof(int), typeof(TaskbarReflection), new PropertyMetadata(0, (d, e) => RaiseChanged()));

        public static int GetEdgeInset(DependencyObject obj) => (int)obj.GetValue(EdgeInsetProperty);
        public static void SetEdgeInset(DependencyObject obj, int value) => obj.SetValue(EdgeInsetProperty, value);

        /// <summary>An image whose colour the reflection has (the media player's album art: the player's own images are not seen as such). While it
        /// has no picture, the element has no reflection.</summary>
        public static readonly DependencyProperty ColorSourceProperty = DependencyProperty.RegisterAttached(
            "ColorSource", typeof(System.Windows.Controls.Image), typeof(TaskbarReflection), new PropertyMetadata(null, OnColorSourceChanged));

        public static System.Windows.Controls.Image GetColorSource(DependencyObject obj) => (System.Windows.Controls.Image)obj.GetValue(ColorSourceProperty);
        public static void SetColorSource(DependencyObject obj, System.Windows.Controls.Image value) => obj.SetValue(ColorSourceProperty, value);

        private static void OnColorSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var descriptor = DependencyPropertyDescriptor.FromProperty(System.Windows.Controls.Image.SourceProperty, typeof(System.Windows.Controls.Image));
            if (e.OldValue is System.Windows.Controls.Image old)
            {
                descriptor.RemoveValueChanged(old, ColorSource_OnChanged);
            }

            if (e.NewValue is System.Windows.Controls.Image image)
            {
                descriptor.AddValueChanged(image, ColorSource_OnChanged);
            }

            RaiseChanged();
        }

        /// <summary>The element that shows the icon of this one, when it is not in it (a tab's icon is a layer over its button): the light of a beacon is not over it.</summary>
        public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached(
            "Icon", typeof(FrameworkElement), typeof(TaskbarReflection), new PropertyMetadata(null));

        public static FrameworkElement GetIcon(DependencyObject obj) => (FrameworkElement)obj.GetValue(IconProperty);
        public static void SetIcon(DependencyObject obj, FrameworkElement value) => obj.SetValue(IconProperty, value);

        private static void ColorSource_OnChanged(object sender, EventArgs e) => RaiseChanged();

        // A beacon: the light that goes over a tab whose program reports "no value" progress (see TaskButton.Progress.cs) is reflected around it: this
        // layer draws a faint glow on the bar near the tab that goes along with the light (at the same turn of it).
        private sealed class Beacon
        {
            public FrameworkElement Element;
            public Color Color;
            public double Period;
            public long Start;
            // A progress that has a value (0 to 1): the reflection stays where the fill has come to. -1: the light of a progress with none, which turns.
            public double Fraction = -1;
        }

        private static readonly List<Beacon> Beacons = new();

        /// <summary>Starts (or, with no colour, stops) the reflection of a turning light over a tab: one turn lasts <paramref name="periodSeconds"/>, begun now.
        /// Setting it again while it is on changes only its colour: the turn goes on.</summary>
        public static void SetBeacon(FrameworkElement element, Color? color, double periodSeconds, double fraction = -1)
        {
            Beacon existing = Beacons.Find(b => b.Element == element);
            if (color is not Color value)
            {
                if (existing != null)
                {
                    Beacons.Remove(existing);
                    RaiseChanged();
                }

                return;
            }

            if (existing != null)
            {
                if ((existing.Fraction >= 0) != (fraction >= 0))
                {
                    existing.Start = System.Diagnostics.Stopwatch.GetTimestamp();
                }

                existing.Color = value;
                existing.Period = periodSeconds;
                existing.Fraction = fraction;
                return;
            }

            Beacons.Add(new Beacon { Element = element, Color = value, Period = Math.Max(0.2, periodSeconds), Start = System.Diagnostics.Stopwatch.GetTimestamp(), Fraction = fraction });
            RaiseChanged();
        }

        private static readonly List<FrameworkElement> Elements = new();

        /// <summary>Raised when something that is seen in a reflection (what is over, its colour) may have changed.</summary>
        internal static event EventHandler Changed;

        internal static void RaiseChanged() => Changed?.Invoke(null, EventArgs.Empty);

        private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not FrameworkElement element)
            {
                return;
            }

            element.Loaded -= Element_OnLoaded;
            element.Unloaded -= Element_OnUnloaded;
            if (e.NewValue is true)
            {
                element.Loaded += Element_OnLoaded;
                element.Unloaded += Element_OnUnloaded;
                if (element.IsLoaded)
                {
                    Add(element);
                }
            }
            else
            {
                Remove(element);
            }
        }

        private static void Element_OnLoaded(object sender, RoutedEventArgs e) => Add((FrameworkElement)sender);

        private static void Element_OnUnloaded(object sender, RoutedEventArgs e) => Remove((FrameworkElement)sender);

        private static void Add(FrameworkElement element)
        {
            if (!Elements.Contains(element))
            {
                Elements.Add(element);
                RaiseChanged();
            }
        }

        private static void Remove(FrameworkElement element)
        {
            if (Elements.Remove(element))
            {
                RaiseChanged();
            }
        }

        /// <summary>The adorner that draws the reflections of a bar: put it in the adorner layer over the bar.</summary>
        public static void Attach(FrameworkElement bar, Func<AppBarEdge> edge)
        {
            void Add()
            {
                AdornerLayer layer = AdornerLayer.GetAdornerLayer(bar);
                if (layer != null)
                {
                    layer.Add(new Layer(bar, edge));
                }
            }

            if (bar.IsLoaded)
            {
                Add();
            }
            else
            {
                RoutedEventHandler loaded = null;
                loaded = (s, e) =>
                {
                    bar.Loaded -= loaded;
                    Add();
                };
                bar.Loaded += loaded;
            }
        }

        private sealed class Layer : Adorner
        {
            // How much of the bar the light reaches across, and how bright it is at its brightest.
            private const double Reach = 0.65;
            private const byte GlowAlpha = 45;
            private const byte LineAlpha = 90;

            private readonly FrameworkElement _bar;
            private readonly Func<AppBarEdge> _edge;
            private string _signature = "";
            private bool _hooked;

            // What the reflections are over moves without a layout pass (the tabs slide, and the one carried follows the pointer, by transforms
            // and an adorner): a timer looks now and then, and when something has moved every frame is looked at until it has been still.
            private System.Windows.Threading.DispatcherTimer _poll;
            private bool _rendering;
            private int _stableFrames;

            public Layer(FrameworkElement bar, Func<AppBarEdge> edge) : base(bar)
            {
                _bar = bar;
                _edge = edge;
                IsHitTestVisible = false;
                SnapsToDevicePixels = true;
                Loaded += (s, e) => Hook(true);
                Unloaded += (s, e) => Hook(false);
                Hook(true);
            }

            private void Hook(bool on)
            {
                if (on == _hooked)
                {
                    return;
                }

                _hooked = on;
                if (on)
                {
                    _bar.LayoutUpdated += Bar_OnLayoutUpdated;
                    Changed += OnChanged;
                    PartsChanged += Parts_OnChanged;
                    Settings.Instance.PropertyChanged += Settings_OnChanged;
                    _poll = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
                    _poll.Tick += (s, e) => Poll();
                    _poll.Start();
                }
                else
                {
                    _bar.LayoutUpdated -= Bar_OnLayoutUpdated;
                    Changed -= OnChanged;
                    PartsChanged -= Parts_OnChanged;
                    Settings.Instance.PropertyChanged -= Settings_OnChanged;
                    _poll?.Stop();
                    _poll = null;
                    StopFast();
                }
            }

            // What moves without telling of it (a tab carried by the pointer) does so with the pointer on the bar; otherwise one look in four
            // is enough, as a change of layout or of the lights is told (LayoutUpdated, Changed, PartsChanged).
            private int _quietTicks;

            private void Poll()
            {
                if (!_rendering && !_bar.IsMouseOver && ++_quietTicks < 4)
                {
                    return;
                }

                _quietTicks = 0;
                Check();
            }

            private void StartFast()
            {
                _stableFrames = 0;
                if (!_rendering)
                {
                    _rendering = true;
                    CompositionTarget.Rendering += Frame;
                }
            }

            private void StopFast()
            {
                if (_rendering)
                {
                    _rendering = false;
                    CompositionTarget.Rendering -= Frame;
                }
            }

            private void Frame(object sender, EventArgs e) => Check();

            private void Settings_OnChanged(object sender, PropertyChangedEventArgs e)
            {
                if (e.PropertyName == nameof(Settings.TaskbarReflections))
                {
                    _signature = null;
                    InvalidateVisual();
                }
            }

            private void OnChanged(object sender, EventArgs e) => Check();

            private void Bar_OnLayoutUpdated(object sender, EventArgs e) => Check();

            private void Check()
            {
                // Only when what is drawn is not what it was.
                string signature = Settings.Instance.TaskbarReflections ? Snapshot(null) + BeaconSnapshot() : "";
                if (signature != _signature)
                {
                    _signature = signature;
                    InvalidateVisual();
                    StartFast();
                }
                else if (_rendering && ++_stableFrames > 40)
                {
                    StopFast();
                }
            }

            private struct Item
            {
                public Rect Bounds;
                public Color Color;
                public double Opacity;
                public double GlowScale;
                public double Spread;
                public double Offset;
                public int Inset;
                public Rect Icon;
                public ImageSource IconSource;
            }

            // The elements that are over something now, with where they are (in the bar) and their colour. Builds the string the layer
            // compares between two passes when <paramref name="items"/> is null.
            private string Snapshot(List<Item> items)
            {
                var text = items == null ? new System.Text.StringBuilder() : null;
                foreach (FrameworkElement element in Elements.ToArray())
                {
                    if (!element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0)
                    {
                        continue;
                    }

                    double opacity = 1;
                    for (DependencyObject up = element; up != null && up != _bar; up = VisualTreeHelper.GetParent(up))
                    {
                        if (up is UIElement ui)
                        {
                            opacity *= ui.Opacity;
                        }
                    }

                    if (opacity < 0.02)
                    {
                        continue;
                    }

                    Rect bounds;
                    try
                    {
                        bounds = element.TransformToVisual(_bar).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
                    }
                    catch (InvalidOperationException)
                    {
                        continue;
                    }

                    bool across = _edge() is AppBarEdge.Top or AppBarEdge.Bottom;
                    if (across && GetLitByParts(element))
                    {
                        continue;
                    }

                    if (element is ILitParts)
                    {
                        // (Its lights are drawn apart, in DrawParts: here only where it is matters.)
                        if (items == null)
                        {
                            text.Append('m').Append((int)Math.Round(bounds.X * 4)).Append(',').Append((int)Math.Round(bounds.Y * 4)).Append(',')
                                .Append((int)Math.Round(opacity * 50)).Append(';');
                        }

                        continue;
                    }

                    Color color;
                    if (GetColor(element) is Color fixedColor)
                    {
                        color = fixedColor;
                    }
                    else if (GetTextColor(element))
                    {
                        color = FindTextColor(element) ?? Color.FromRgb(255, 255, 255);
                    }
                    else if (GetColorSource(element) is System.Windows.Controls.Image colorImage)
                    {
                        if (colorImage.Source is not System.Windows.Media.Imaging.BitmapSource art)
                        {
                            continue;
                        }

                        color = HotTrackGlow.ColorOfSource(art);
                    }
                    else
                    {
                        color = HotTrackGlow.IconColorOf(element);
                    }

                    if (items != null)
                    {
                        Rect iconBounds = Rect.Empty;
                        if (GetIcon(element) is FrameworkElement iconElement && iconElement.IsVisible && iconElement.ActualWidth > 0)
                        {
                            try
                            {
                                iconBounds = iconElement.TransformToVisual(_bar).TransformBounds(new Rect(0, 0, iconElement.ActualWidth, iconElement.ActualHeight));
                            }
                            catch (InvalidOperationException)
                            {
                            }
                        }

                        double spread = GetSpread(element), offset = GetOffset(element), progressStrength = 1;
                        Beacon turning = Beacons.Find(b => b.Element == element);
                        if (turning != null)
                        {
                            // A tab with progress: the reflection on the edge is where the progress is. With a value, over what has been filled; with
                            // none, over the light, which goes from one side to the other (and is fainter at the sides). Not as strong as the icon's.
                            double w = bounds.Width;
                            if (turning.Fraction >= 0)
                            {
                                spread = Math.Max(0.15, turning.Fraction);
                                offset = w * spread / 2 - w / 2;
                                progressStrength = 0.22;
                            }
                            else
                            {
                                double turns = (System.Diagnostics.Stopwatch.GetTimestamp() - turning.Start) / (double)System.Diagnostics.Stopwatch.Frequency / turning.Period;
                                double phase = turns - Math.Floor(turns);
                                spread = 0.6;
                                offset = phase * w - w / 2;
                                progressStrength = 0.08 + 0.2 * Math.Sin(Math.PI * phase);
                            }
                        }

                        items.Add(new Item { Icon = iconBounds, IconSource = (GetIcon(element) as System.Windows.Controls.Image)?.Source, Bounds = bounds, Color = color, Opacity = Math.Min(opacity * GetStrength(element) * progressStrength, 2.5), GlowScale = GetGlowStrength(element), Spread = spread, Offset = offset, Inset = GetEdgeInset(element) });
                    }
                    else
                    {
                        text.Append((int)Math.Round(bounds.X * 4)).Append(',').Append((int)Math.Round(bounds.Y * 4)).Append(',')
                            .Append((int)Math.Round(bounds.Width * 4)).Append(',').Append((int)Math.Round(opacity * GetStrength(element) * GetGlowStrength(element) * 50)).Append(',').Append((int)Math.Round(GetSpread(element) * 10)).Append(',').Append((int)Math.Round(GetOffset(element))).Append(',')
                            .Append(color.R).Append('.').Append(color.G).Append('.').Append(color.B).Append(';');
                    }
                }

                return text?.ToString();
            }

            // The beacons that are over this bar now: the bounds of the tab and where the light is along it (0 at its left side, 1 at its right).
            private List<(Rect Bounds, double Phase, Color Color, bool Steady)> BeaconsHere()
            {
                var here = new List<(Rect, double, Color, bool)>();
                foreach (Beacon beacon in Beacons.ToArray())
                {
                    FrameworkElement element = beacon.Element;
                    if (!element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0)
                    {
                        continue;
                    }

                    try
                    {
                        Rect bounds = element.TransformToVisual(_bar).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
                        double turns = (System.Diagnostics.Stopwatch.GetTimestamp() - beacon.Start) / (double)System.Diagnostics.Stopwatch.Frequency / beacon.Period;
                        here.Add(beacon.Fraction >= 0 ? (bounds, beacon.Fraction, beacon.Color, true) : (bounds, turns - Math.Floor(turns), beacon.Color, false));
                    }
                    catch (InvalidOperationException)
                    {
                        // (A tab of another taskbar.)
                    }
                }

                return here;
            }

            // What changes the picture while a beacon turns: the light moves with every frame.
            private string BeaconSnapshot()
            {
                var text = new System.Text.StringBuilder();
                foreach (var beacon in BeaconsHere())
                {
                    text.Append('b').Append((int)Math.Round(beacon.Bounds.X * 4)).Append(',').Append((int)Math.Round(beacon.Phase * 90)).Append(';');
                }

                return text.ToString();
            }

            // Faint, and not much wider than the tab: a reflection, not a lamp.
            private const byte BeaconAlpha = 44;
            private const double BeaconReach = 1.0;
            private const double BeaconOverThings = 3.2;
            private const double BeaconFeather = 5;

            private void DrawBeacons(DrawingContext dc, double width, double height, bool horizontal, List<Item> over)
            {
                var here = BeaconsHere();
                if (here.Count == 0)
                {
                    return;
                }

                dc.PushClip(new RectangleGeometry(new Rect(0, 0, width, height)));
                foreach (var (bounds, phase, colour, steady) in here)
                {
                    // Strongest as the light is in the middle of its tab, and none as it comes in and goes out.
                    // (A progress with a value: the light stays at the end of the fill, stronger the further it has come.)
                    byte alpha = (byte)(BeaconAlpha * (steady ? 0.3 + 0.7 * phase : Math.Sin(Math.PI * phase)));

                    if (alpha == 0)
                    {
                        continue;
                    }

                    static RadialGradientBrush Glow(Color c, byte a)
                    {
                        var b = new RadialGradientBrush();
                        b.GradientStops.Add(new GradientStop(Color.FromArgb(a, c.R, c.G, c.B), 0));
                        b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(a * 0.35), c.R, c.G, c.B), 0.5));
                        b.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1));
                        b.Freeze();
                        return b;
                    }

                    double along = horizontal ? bounds.Width : bounds.Height;
                    double reach = Math.Max(along * BeaconReach, 28);
                    // (A progress with a value: over the middle of what is filled, not at its end.)
                    double reachedAlong = steady ? phase / 2 : phase;
                    double x = horizontal ? bounds.X + reachedAlong * bounds.Width : width / 2;
                    double y = horizontal ? height / 2 : bounds.Y + reachedAlong * bounds.Height;
                    var centre = new Point(x, y);
                    double rx = horizontal ? reach : width, ry = horizontal ? height : reach;
                    dc.DrawEllipse(Glow(colour, alpha), null, centre, rx, ry);

                    // The things on the bar (tabs, icons) are light, and the same light is hardly seen on them: over them it is stronger. The
                    // stronger light fades across the side of each, a little each way of its edge: cut at the edge itself it stopped short, in a
                    // step, just past the tab's frame.
                    Brush boost = Glow(colour, (byte)Math.Min(255, alpha * BeaconOverThings));
                    foreach (Item thing in over)
                    {
                        Rect r = thing.Bounds;
                        double span = r.Width + 2 * BeaconFeather;
                        double edge = 2 * BeaconFeather / span;
                        var soft = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(r.Left - BeaconFeather, 0), EndPoint = new Point(r.Right + BeaconFeather, 0) };
                        soft.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0));
                        soft.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0, 0, 0), edge));
                        soft.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0, 0, 0), 1 - edge));
                        soft.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1));
                        soft.Freeze();
                        dc.PushClip(new RectangleGeometry(new Rect(r.Left - BeaconFeather, r.Top, span, r.Height)));
                        dc.PushOpacityMask(soft);
                        dc.DrawEllipse(boost, null, centre, rx, ry);
                        dc.Pop();
                        dc.Pop();
                    }                }

                // The icon of the tab that has the light is not under it: drawn again over it, as it is (the transparent parts of it are lit, it is
                // not cut out as a square). The icons of the other tabs are: the light is on them.
                foreach (Item thing in over)
                {
                    bool own = false;
                    foreach (var turning in here)
                    {
                        if (turning.Bounds == thing.Bounds)
                        {
                            own = true;
                            break;
                        }
                    }

                    if (own && !thing.Icon.IsEmpty && thing.IconSource != null)
                    {
                        dc.DrawImage(thing.IconSource, thing.Icon);
                    }
                }

                dc.Pop();
            }

            // How much of the line each of the two rows of the border has (see OnRender).
            private const double OutlineShare = 0.12;
            private const double HighlightShare = 1.15;

            private static void DrawEdgeLine(DrawingContext dc, Color c, AppBarEdge edge, bool horizontal, double centre, double radius, bool flat,
                double width, double height, double inset, double thickness, byte alpha, double fade = 0.12)
            {
                Rect rect = edge switch
                {
                    AppBarEdge.Top => new Rect(centre - radius, height - inset - thickness, radius * 2, thickness),
                    AppBarEdge.Left => new Rect(width - inset - thickness, centre - radius, thickness, radius * 2),
                    AppBarEdge.Right => new Rect(inset, centre - radius, thickness, radius * 2),
                    _ => new Rect(centre - radius, inset, radius * 2, thickness),
                };
                var brush = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = horizontal ? new Point(1, 0) : new Point(0, 1),
                };
                brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0));
                if (flat)
                {
                    // Full along most of its length, and fading at the two ends.
                    brush.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, c.R, c.G, c.B), fade));
                    brush.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, c.R, c.G, c.B), 1 - fade));
                }
                else
                {
                    brush.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, c.R, c.G, c.B), 0.5));
                }

                brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1));
                brush.Freeze();
                dc.DrawRectangle(brush, null, rect);
            }

            // The lights of the parts of the PC's readings (each label, lit stretch of a meter and number), soft as the others are. They are a
            // drawing of their own, filled again as the readings change, so that the rest is not redone for it.
            private readonly DrawingGroup _parts = new();

            // How much of the usual light a part has, and how much of that when it is in the further half of the bar.
            private const double PartStrength = 1.0;
            private const double PartFar = 0.45;

            // How far a part's light reaches past its sides, along the line and in the glow under it, and how much of the line fades at each end.
            private const double PartLineRoom = 9;
            private const double PartGlowRoom = 12;
            private const double PartFade = 0.5;

            private void Parts_OnChanged(object sender, EventArgs e) => DrawParts();

            private void DrawParts()
            {
                using DrawingContext dc = _parts.Open();
                AppBarEdge edge = _edge();
                if (!Settings.Instance.TaskbarReflections || edge is not (AppBarEdge.Top or AppBarEdge.Bottom))
                {
                    return;
                }

                double width = _bar.ActualWidth, height = _bar.ActualHeight;
                double pixel = 1 / Math.Max(0.5, VisualTreeHelper.GetDpi(this).DpiScaleX * Math.Max(0.1, Settings.Instance.TaskbarScale));
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, width, height)));
                foreach (FrameworkElement element in Elements.ToArray())
                {
                    if (element is not ILitParts lit || !element.IsVisible || !_bar.IsAncestorOf(element))
                    {
                        continue;
                    }

                    GeneralTransform toBar = element.TransformToVisual(_bar);
                    foreach (var (part, colour) in lit.Lights)
                    {
                        Rect r = toBar.TransformBounds(part);
                        double from = edge == AppBarEdge.Bottom ? r.Top : height - r.Bottom;
                        double strength = PartStrength * (from > height / 2 ? PartFar : 1);
                        Color c = Color.FromRgb(
                            (byte)(colour.R + (255 - colour.R) * 0.12),
                            (byte)(colour.G + (255 - colour.G) * 0.12),
                            (byte)(colour.B + (255 - colour.B) * 0.12));
                        byte glow = (byte)Math.Min(255, GlowAlpha * strength * colour.A / 255);
                        byte line = (byte)Math.Min(255, LineAlpha * strength * colour.A / 255);
                        double centre = r.X + r.Width / 2;

                        var brush = new RadialGradientBrush();
                        brush.GradientStops.Add(new GradientStop(Color.FromArgb(glow, c.R, c.G, c.B), 0));
                        brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(glow * 0.4), c.R, c.G, c.B), 0.5));
                        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1));
                        brush.Freeze();

                        // (As for the others: the glow starts under the dark outline on the edge.)
                        dc.PushClip(new RectangleGeometry(new Rect(0, edge == AppBarEdge.Bottom ? pixel : 0, width, Math.Max(0, height - pixel))));
                        dc.DrawEllipse(brush, null, new Point(centre, edge == AppBarEdge.Bottom ? 0 : height), r.Width / 2 + PartGlowRoom, height * Reach);
                        dc.Pop();

                        double radius = r.Width / 2 + PartLineRoom;
                        DrawEdgeLine(dc, c, edge, true, centre, radius, true, width, height, 0, pixel, (byte)Math.Min(255, line * OutlineShare), PartFade);
                        DrawEdgeLine(dc, c, edge, true, centre, radius, true, width, height, pixel, pixel, (byte)Math.Min(255, line * HighlightShare), PartFade);
                    }
                }

                dc.Pop();
            }

            protected override void OnRender(DrawingContext dc)
            {
                if (!Settings.Instance.TaskbarReflections)
                {
                    return;
                }

                DrawParts();
                dc.DrawDrawing(_parts);

                var items = new List<Item>();
                Snapshot(items);
                DrawBeacons(dc, _bar.ActualWidth, _bar.ActualHeight, _edge() == AppBarEdge.Top || _edge() == AppBarEdge.Bottom, items);
                if (items.Count == 0)
                {
                    return;
                }

                double width = _bar.ActualWidth, height = _bar.ActualHeight;
                // One device pixel, in the bar's own units (the bar is scaled by the taskbar scale, and by the display's).
                double scale = VisualTreeHelper.GetDpi(this).DpiScaleX * Math.Max(0.1, Settings.Instance.TaskbarScale);
                double pixel = 1 / Math.Max(0.5, scale);
                AppBarEdge edge = _edge();
                bool horizontal = edge == AppBarEdge.Top || edge == AppBarEdge.Bottom;
                // The edge that faces the desktop: the top of a bar at the bottom, the bottom of one at the top, and so on.
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, width, height)));
                foreach (Item item in items)
                {
                    Color c = Color.FromRgb(
                        (byte)(item.Color.R + (255 - item.Color.R) * 0.12),
                        (byte)(item.Color.G + (255 - item.Color.G) * 0.12),
                        (byte)(item.Color.B + (255 - item.Color.B) * 0.12));

                    // Along the edge: the extent of the element; across the bar: how far the light reaches.
                    double along = (horizontal ? item.Bounds.Width : item.Bounds.Height) * item.Spread;
                    double centre = (horizontal ? item.Bounds.X + item.Bounds.Width / 2 : item.Bounds.Y + item.Bounds.Height / 2) + item.Offset;
                    double across = (horizontal ? height : width) * Reach;
                    // A wide element (the weather, the media player) has the light over the whole of its width, not only a bump in the middle of it.
                    bool wide = along > 70;
                    double radiusAlong = wide ? Math.Min(along * 0.95, 320) : Math.Max(along * 0.75, 14);
                    double lineRadius = wide ? along / 2 + 8 : radiusAlong;

                    byte glow = (byte)Math.Min(255, GlowAlpha * item.Opacity * item.GlowScale);
                    byte line = (byte)Math.Min(255, LineAlpha * item.Opacity);
                    var brush = new RadialGradientBrush();
                    brush.GradientStops.Add(new GradientStop(Color.FromArgb(glow, c.R, c.G, c.B), 0));
                    brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(glow * 0.4), c.R, c.G, c.B), 0.5));
                    brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1));
                    brush.Freeze();

                    // A half ellipse on the edge, and a thin line along it, bright in the middle, as the taskbar's border catching the light.
                    Point origin;
                    double rx, ry;
                    switch (edge)
                    {
                        case AppBarEdge.Top:
                            origin = new Point(centre, height);
                            rx = radiusAlong; ry = across;
                            break;
                        case AppBarEdge.Left:
                            origin = new Point(width, centre);
                            rx = across; ry = radiusAlong;
                            break;
                        case AppBarEdge.Right:
                            origin = new Point(0, centre);
                            rx = across; ry = radiusAlong;
                            break;
                        default:
                            origin = new Point(centre, 0);
                            rx = radiusAlong; ry = across;
                            break;
                    }

                    // The glow is strongest on the edge itself, which is the dark outline of the taskbar: it starts under the outline (so the
                    // outline only has the trace of light the line gives it, and the light is on the glass under it).
                    double lit = pixel * (1 + item.Inset);
                    Rect below = edge switch
                    {
                        AppBarEdge.Top => new Rect(0, 0, width, Math.Max(0, height - lit)),
                        AppBarEdge.Left => new Rect(0, 0, Math.Max(0, width - lit), height),
                        AppBarEdge.Right => new Rect(lit, 0, Math.Max(0, width - lit), height),
                        _ => new Rect(0, lit, width, Math.Max(0, height - lit)),
                    };
                    if (item.Inset == 0)
                    {
                        dc.PushClip(new RectangleGeometry(below));
                        dc.DrawEllipse(brush, null, origin, rx, ry);
                        dc.Pop();
                    }

                    // The border of the taskbar is two rows of pixels: a dark outline on the edge, and the bright line of the glass right under
                    // it. The light is on the bright one (over a dark row the same colour is far more seen than over a light one, and it
                    // was the outline that carried it): the outline has only a trace of it.
                    // (A tab has only these two rows: the light is on the taskbar's own outline, and none of it goes in under it, into the tab.)
                    {
                        DrawEdgeLine(dc, c, edge, horizontal, centre, lineRadius, wide, width, height, 0, pixel, (byte)Math.Min(255, line * OutlineShare));
                        DrawEdgeLine(dc, c, edge, horizontal, centre, lineRadius, wide, width, height, pixel, pixel, (byte)Math.Min(255, line * HighlightShare));
                    }
                }

                dc.Pop();
            }
        }
    }
}
