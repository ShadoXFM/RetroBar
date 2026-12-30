using RetroBar.Utilities;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace RetroBar.Controls
{
    /// <summary>
    /// The shadow behind a popup's frame - see PopupShadow.xaml. Put it first in the grid that holds the frame, filling
    /// the popup's whole window: <see cref="Room"/> is the margin the window has around the frame for the shadow to spread
    /// into, and <see cref="Strength"/> how dark it is.
    /// </summary>
    public partial class PopupShadow : UserControl
    {
        // How far inside the frame's top-left the shadow's rectangle starts (DIPs), and the clip, which is this much past
        // the frame's own edge so that none of the frame's edge pixels is covered by the black of the rectangle.
        private const double Inset = 3;
        private const double ClipOverlap = 1;

        // How far the rectangle's right and bottom are kept inside the frame's (DIPs): at a fractional scale (125%) the
        // offscreen bitmap the shadow effect draws the rectangle into is rounded outward, and without this its opaque black
        // stuck out a pixel or two past the frame's outline there (a hard black band; the shadow itself is soft).
        private const double Tuck = 2;

        public static readonly DependencyProperty RoomProperty = DependencyProperty.Register(
            nameof(Room), typeof(Thickness), typeof(PopupShadow),
            new PropertyMetadata(new Thickness(10), (d, e) => ((PopupShadow)d).Apply()));

        /// <summary>
        /// Whether the popup has the blur window under it when the theme asks for one (default). A popup that says no (the tab previews, in
        /// a theme that gives them the widgets' look) is drawn over what is behind it, with the glass of the frame alone, as the widgets' are.
        /// </summary>
        public static readonly DependencyProperty BlurProperty = DependencyProperty.Register(
            nameof(Blur), typeof(bool), typeof(PopupShadow),
            new PropertyMetadata(true, (d, e) =>
            {
                var shadow = (PopupShadow)d;
                if (e.NewValue is false)
                {
                    PopupBlur.SetGate(shadow, () => false);
                }
            }));

        public bool Blur
        {
            get => (bool)GetValue(BlurProperty);
            set => SetValue(BlurProperty, value);
        }

        /// <summary>The blur under the frame is Windows' own, in a window of its own (see PopupBlur.UseNative), not the glass of OpenGlass: it has none of
        /// the glass's streaks of reflection.</summary>
        public static readonly DependencyProperty NativeBlurProperty = DependencyProperty.Register(
            nameof(NativeBlur), typeof(bool), typeof(PopupShadow),
            new PropertyMetadata(false, (d, e) => PopupBlur.UseNative((PopupShadow)d, e.NewValue is true)));

        public bool NativeBlur
        {
            get => (bool)GetValue(NativeBlurProperty);
            set => SetValue(NativeBlurProperty, value);
        }

        /// <summary>The system's glass (OpenGlass's) behind the popup has no reflection and no corner glare: a mark on its window that the fork of
        /// OpenGlass reads (see PopupBlur.NoReflection).</summary>
        public static readonly DependencyProperty NoReflectionProperty = DependencyProperty.Register(
            nameof(NoReflection), typeof(bool), typeof(PopupShadow),
            new PropertyMetadata(false, (d, e) => PopupBlur.NoReflection((PopupShadow)d, e.NewValue is true)));

        public bool NoReflection
        {
            get => (bool)GetValue(NoReflectionProperty);
            set => SetValue(NoReflectionProperty, value);
        }

        public static readonly DependencyProperty AllSidesProperty = DependencyProperty.Register(
            nameof(AllSides), typeof(bool), typeof(PopupShadow),
            new PropertyMetadata(false, (d, e) => ((PopupShadow)d).Apply()));

        public static readonly DependencyProperty StrengthProperty = DependencyProperty.Register(
            nameof(Strength), typeof(double), typeof(PopupShadow),
            new PropertyMetadata(0.75, (d, e) => ((PopupShadow)d).Apply()));

        /// <summary>
        /// The room (DIPs) between the frame and the edge of this control on each side, for the shadow to spread into. A
        /// popup whose window has the same room on every side keeps the default of 10; a menu, whose frame is placed by the
        /// control itself, passes only the right and bottom (and gives the control a negative margin of the same size).
        /// </summary>
        public Thickness Room
        {
            get => (Thickness)GetValue(RoomProperty);
            set => SetValue(RoomProperty, value);
        }

        /// <summary>
        /// The shadow also spreads out above and to the left of the frame (a glow all round it, as Windows 7's thumbnails have), not only
        /// down and to the right. The room round the frame has to be there for it (the default is).
        /// </summary>
        public bool AllSides
        {
            get => (bool)GetValue(AllSidesProperty);
            set => SetValue(AllSidesProperty, value);
        }

        /// <summary>
        /// The popup is docked to the edge of the screen (the sidebar): its frame goes out past its window on three sides, and the shadow is cast on
        /// the left only, as far as the room the window has there.
        /// </summary>
        public static readonly DependencyProperty DockedProperty = DependencyProperty.Register(
            nameof(Docked), typeof(bool), typeof(PopupShadow),
            new PropertyMetadata(false, (d, e) => ((PopupShadow)d).Apply()));

        public bool Docked
        {
            get => (bool)GetValue(DockedProperty);
            set => SetValue(DockedProperty, value);
        }

        /// <summary>
        /// No shadow is drawn: the control is only what the system's blur is put behind the frame by. For a popup whose frame is as high as the screen
        /// (the sidebar), whose blurred shadow took ~70 ms to draw in software, with the window blank while it was.
        /// </summary>
        public static readonly DependencyProperty BlurOnlyProperty = DependencyProperty.Register(
            nameof(BlurOnly), typeof(bool), typeof(PopupShadow),
            new PropertyMetadata(false, (d, e) => ((PopupShadow)d).Apply()));

        public bool BlurOnly
        {
            get => (bool)GetValue(BlurOnlyProperty);
            set => SetValue(BlurOnlyProperty, value);
        }

        /// <summary>The shadow's opacity.</summary>
        public double Strength
        {
            get => (double)GetValue(StrengthProperty);
            set => SetValue(StrengthProperty, value);
        }

        public PopupShadow()
        {
            InitializeComponent();
            Apply();

            // The popup's window is made when it opens (again each time): the blur is asked for in it then.
            Loaded += (s, e) =>
            {
                PopupBlur.Update(this, Room);
                WatchFrames(IsVisible);
            };
            Unloaded += (s, e) =>
            {
                WatchFrames(false);
                PopupBlur.Remove(this);
            };
            // A closed popup's content is loaded all the same: watched then, each of them kept WPF drawing 60 frames a second for nothing.
            IsVisibleChanged += (s, e) =>
            {
                WatchFrames(IsVisible && IsLoaded);
                PopupBlur.Update(this, Room);
            };
            PresentationSource.AddSourceChangedHandler(this, (s, e) => PopupBlur.Update(this, Room));
        }

        // Every frame while it is shown: a popup that slides in moves its frame inside its window.
        private void WatchFrames(bool watch)
        {
            CompositionTarget.Rendering -= OnRendering;
            if (watch)
            {
                CompositionTarget.Rendering += OnRendering;
            }
        }

        private Rect _frameSeen;

        /// <summary>Holds the blur at the frame as it is now, less this much (DIPs) at each side, until ReleaseBlur: for a frame that changes size
        /// for a moment (see PopupBlur.Hold).</summary>
        public void HoldBlur(double insetEachSide)
        {
            if (FrameRect() is Rect frame)
            {
                double inset = System.Math.Min(System.Math.Max(0, insetEachSide), frame.Width / 2 - 1);
                PopupBlur.Hold(this, new Rect(frame.Left + inset, frame.Top, System.Math.Max(1, frame.Width - 2 * inset), frame.Height));
                PopupBlur.Update(this, Room);
            }
        }

        /// <summary>Takes the glass down to a region of one pixel (not off) until it is put back (see PopupBlur.Shrink).</summary>
        public void ShrinkBlur(bool on)
        {
            PopupBlur.Shrink(this, on);
            PopupBlur.Update(this, Room);
        }

        /// <summary>Keeps the blur on while the popup's content is not shown (see PopupBlur.Force).</summary>
        public void KeepBlur(bool on)
        {
            PopupBlur.Force(this, on);
            PopupBlur.Update(this, Room);
        }

        public void ReleaseBlur()
        {
            PopupBlur.Release(this);
            PopupBlur.Update(this, Room);
        }

        private void OnRendering(object sender, System.EventArgs e)
        {
            PopupBlur.Update(this, Room);

            if (FrameRect() is Rect frame && frame != _frameSeen)
            {
                _frameSeen = frame;
                Apply();
            }
        }

        private Rect? FrameRect()
        {
            FrameworkElement frame = PopupBlur.FrameOf(this);
            if (frame == null || frame.ActualWidth <= 0 || frame.ActualHeight <= 0)
            {
                return null;
            }

            try
            {
                return frame.TransformToVisual(this).TransformBounds(new Rect(0, 0, frame.ActualWidth, frame.ActualHeight));
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        private void Apply()
        {
            // (Called by the property callbacks while the constructor is still running, before the template exists.)
            if (ShadowClip == null || ShadowShape == null || ShadowShape3 == null)
            {
                return;
            }

            // The room round the frame on whole device pixels (at 125% it is 12.5 of them: the frame is laid out on 13, and a shadow rectangle and
            // a cut-out that stayed on 12.5 left a row half black above the frame).
            DpiScale dpiScale = VisualTreeHelper.GetDpi(this);
            // Where the frame really is in this control, not where it is at rest in a window with all its room (a popup at the edge of the
            // screen has less of it on that side, and the shadow was cast from inside the frame there, with only its outline showing).
            Thickness roomDips = Room;
            if (FrameRect() is Rect seen && ActualWidth > 0 && ActualHeight > 0)
            {
                roomDips = new Thickness(seen.Left, seen.Top, System.Math.Max(0, ActualWidth - seen.Right), System.Math.Max(0, ActualHeight - seen.Bottom));
            }

            Thickness room = new Thickness(
                Snap(roomDips.Left, dpiScale.DpiScaleX), Snap(roomDips.Top, dpiScale.DpiScaleY),
                Snap(roomDips.Right, dpiScale.DpiScaleX), Snap(roomDips.Bottom, dpiScale.DpiScaleY));
            // A theme can ask for the shadow to fall all round the popups (PopupShadowAllSides) and for it to be stronger (PopupShadowBoost:
            // the strength of each popup is multiplied by it, up to 1), for the glass frames, whose shadow is all there is to set them off.
            bool allSides = AllSides || TryFindResource("PopupShadowAllSides") is true;
            double boost = TryFindResource("PopupShadowBoost") is double b ? b : 1;
            if (allSides)
            {
                ShadowClip.Margin = new Thickness(0);
                // (Flush with the frame, not past it: the rectangle itself is solid black, and a pixel of it outside the frame showed as a black
                // line along the top and left.)
                // A theme can have the shadow's rectangle reach out past the frame (PopupShadowSpread, DIPs) for a stronger shadow: the part of
                // it inside the frame is cut out (see below), so it only makes the shadow denser outside it.
                double spread = TryFindResource("PopupShadowSpread") is double s ? s : 0;
                ShadowShape.Margin = new Thickness(room.Left + Tuck - spread, room.Top + Tuck - spread, room.Right + Tuck - spread, room.Bottom + Tuck - spread);
            }
            else
            {
                ShadowClip.Margin = new Thickness(room.Left + ClipOverlap, room.Top + ClipOverlap, 0, 0);
                ShadowShape.Margin = new Thickness(Inset, Inset, room.Right + Tuck, room.Bottom + Tuck);
            }

            if (ShadowShape.Effect is DropShadowEffect effect)
            {
                effect.Opacity = System.Math.Min(1, Strength * boost);
                // All round, it is not thrown as far down and to the right (so it reaches as much on the left and above).
                effect.ShadowDepth = allSides ? 0 : 3;
                effect.BlurRadius = System.Math.Min(TryFindResource("PopupShadowBlur") is double blur ? blur : 8, ReachLimit(room, allSides, Docked) - SpreadBeyondTuck(allSides));
            }

            // The black rectangle that casts the shadow has the frame's rounded corners too (a square one showed as a black corner through the
            // frame's smoothed edge, over a light background).
            ShadowShape.CornerRadius = TryFindResource("PopupShadowOutsideOnly") is true ? new CornerRadius(FrameRadius()) : new CornerRadius(0);

            // A theme can have a second shadow under the first, wider (up to the room the window has round the frame), for a stronger one.
            bool second = allSides && TryFindResource("PopupShadowSecond") is true;
            ShadowShape2.Visibility = second ? Visibility.Visible : Visibility.Collapsed;
            if (second)
            {
                ShadowShape2.Margin = ShadowShape.Margin;
                // (Square corners: the shadow of a rectangle is thinner at its corners than along its sides, and rounded as well it was thinner
                // still there. This one is under the other and wider, so its corners fill in the other's.)
                ShadowShape2.CornerRadius = new CornerRadius(0);
                if (ShadowShape2.Effect is DropShadowEffect effect2)
                {
                    effect2.Opacity = System.Math.Min(1, Strength * boost);
                    effect2.BlurRadius = System.Math.Min((TryFindResource("PopupShadowBlur") is double blur2 ? blur2 : 8) * 1.6, ReachLimit(room, allSides, Docked) - SpreadBeyondTuck(allSides));
                }
            }

            // A third shadow, as the first, for a denser one.
            bool third = allSides && TryFindResource("PopupShadowThird") is true;
            ShadowShape3.Visibility = third ? Visibility.Visible : Visibility.Collapsed;
            if (third)
            {
                ShadowShape3.Margin = ShadowShape.Margin;
                // (Square corners, as the second one has: the shadow of a rounded rectangle is thinnest at its corners, and a square one is not as thin.)
                ShadowShape3.CornerRadius = new CornerRadius(0);
                if (ShadowShape3.Effect is DropShadowEffect effect3 && ShadowShape.Effect is DropShadowEffect first)
                {
                    effect3.Opacity = first.Opacity;
                    effect3.BlurRadius = first.BlurRadius;
                    effect3.ShadowDepth = first.ShadowDepth;
                }
            }

            // A theme whose frames are see-through (PopupShadowOutsideOnly = True) must not have the black rectangle behind them: the shadow is
            // then only what spreads outside the frame, and the frame's own area is cut out of it.
            if (TryFindResource("PopupShadowOutsideOnly") is true && ActualWidth > 0 && ActualHeight > 0)
            {
                var whole = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight));
                // The frame's corners are rounded: cut out with square ones, the shadow was missing from the pixels between the curve and the
                // square (a white dot at each corner over a light background). A little less round than the frame, so the shadow runs under its
                // smoothed edge.
                double radius = FrameRadius();
                var frame = new RectangleGeometry(new Rect(room.Left, room.Top, System.Math.Max(0, ActualWidth - room.Left - room.Right), System.Math.Max(0, ActualHeight - room.Top - room.Bottom)), radius, radius);
                var cut = new CombinedGeometry(GeometryCombineMode.Exclude, whole, frame);
                cut.Freeze();
                Clip = cut;
            }
            else if (Clip != null)
            {
                ClearValue(ClipProperty);
            }

            // The patches of shadow at the corners (a theme asks for them with PopupShadowCorners): centred on the frame's own corners.
            bool corners = allSides && !BlurOnly && TryFindResource("PopupShadowCorners") is true && ActualWidth > 0 && ActualHeight > 0;
            CornerPatches.Visibility = corners ? Visibility.Visible : Visibility.Collapsed;
            if (corners)
            {
                double half = CornerTL.Width / 2;
                double left = room.Left - half, top = room.Top - half;
                double right = ActualWidth - room.Right - half, bottom = ActualHeight - room.Bottom - half;
                void Place(FrameworkElement patch, double x, double y)
                {
                    Canvas.SetLeft(patch, x);
                    Canvas.SetTop(patch, y);
                    patch.Opacity = System.Math.Min(1, Strength * boost) * 0.08;
                }

                Place(CornerTL, left, top);
                Place(CornerTR, right, top);
                Place(CornerBL, left, bottom);
                Place(CornerBR, right, bottom);
            }

            if (BlurOnly)
            {
                ShadowShape.Visibility = Visibility.Collapsed;
                ShadowShape2.Visibility = Visibility.Collapsed;
                ShadowShape3.Visibility = Visibility.Collapsed;
            }
            else
            {
                ShadowShape.Visibility = Visibility.Visible;
            }

            PopupBlur.Update(this, Room);
        }

        // How far a shadow can spread before the window's edge cuts it (a hard edge where it was still dark): the room the window has between
        // the frame and its edge on the side that has the least, a little more than it as the rectangle that casts it is inside the frame by
        // a little. A popup at the edge of the screen has less room on that side (see PopupSlide.KeepFrameNearEdges); the shadow is the same
        // all round, so it is that much smaller everywhere. (The bottom is not counted: it is at the taskbar.)
        // How far past the frame the rectangle that casts the shadow reaches (PopupShadowSpread) is room the blur cannot have: the shadow reaches
        // that much further, and was cut by the window's edge on the side with the least room (a band that did not fade, where the others do).
        private double SpreadBeyondTuck(bool allSides) =>
            allSides && TryFindResource("PopupShadowSpread") is double spread ? System.Math.Max(0, spread - 0.5) : 0;

        private static double ReachLimit(Thickness room, bool allSides, bool docked)
        {
            double least = docked ? room.Left : allSides ? System.Math.Min(System.Math.Min(room.Left, room.Top), room.Right) : System.Math.Min(room.Right, room.Bottom);
            return System.Math.Max(3, least + 0.5);
        }

        private static double Snap(double dips, double scale) => System.Math.Round(dips * scale, MidpointRounding.AwayFromZero) / scale;

        // The radius of the cut-out of the shadow, in DIPs: the frame image's corners are 8 device pixels in radius whatever the scale, and the cut-out is
        // as round as they are and a pixel more. A squarer cut-out than the frame took the shadow from the pixels between its curve and the corner of the
        // cut-out, a light dot at each corner over a light background.
        private double FrameRadius() => TryFindResource("PopupBlurCornerRadius") is double ? 9.0 / System.Math.Max(0.5, System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX) : 0;

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            Apply();
        }
    }
}
