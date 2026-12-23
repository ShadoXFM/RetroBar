using ManagedShell.Interop;
using ManagedShell.WindowsTasks;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace RetroBar.Controls
{
    // A thin bar along the bottom of a tab for the progress a window reports to the taskbar (a download, a copy, an installer: what
    // Windows draws on the taskbar button). The tab shows the progress of the first of its windows that reports any. Green while it
    // goes on, yellow when paused, red on an error, and a block sliding to and fro when it has no value. In the Windows 7 style (icon-only
    // tabs) it is what Windows 7 draws: the glass of the tab fills with colour from the left, as far as the progress has come.
    public partial class TaskButton
    {
        private const double ProgressMax = 65534.0;

        private static readonly Brush ProgressNormal = Frozen(Color.FromRgb(0x06, 0xB0, 0x25));
        private static readonly Brush ProgressPaused = Frozen(Color.FromRgb(0xF6, 0xC0, 0x00));
        private static readonly Brush ProgressError = Frozen(Color.FromRgb(0xDA, 0x00, 0x00));

        // The fill of the glass in the Windows 7 style, as Windows 7 draws it on a taskbar button (read from the pictures of the three states):
        //  - from the left edge to where the progress has come, the whole inside of the tab's glass;
        //  - pale at the top (the glass shows through, white at the very top), going down to the colour, and deepest along the bottom;
        //  - dull at the left and brightest at its right end, the bright colour strongest in the lower part (a vivid edge where it ends, and a
        //    vivid line along the bottom);
        //  - paused is yellow, error is red.
        // The brush is stretched over the bar, so the bright end is the end of the fill whatever the progress.
        private static readonly Brush GlassNormal = GlassFill(
            Color.FromRgb(0xE6, 0xF4, 0xE8), Color.FromRgb(0xC5, 0xDD, 0xC9), Color.FromRgb(0x9D, 0xCD, 0xA4), Color.FromRgb(0x77, 0xA4, 0x70), Color.FromRgb(0x4C, 0xA1, 0x50), Color.FromRgb(0x22, 0xEC, 0x18));
        private static readonly Brush GlassPaused = GlassFill(
            Color.FromRgb(0xF2, 0xF0, 0xC0), Color.FromRgb(0xE2, 0xDE, 0x84), Color.FromRgb(0xCC, 0xC6, 0x48), Color.FromRgb(0xA8, 0xA2, 0x20), Color.FromRgb(0xA0, 0x9A, 0x14), Color.FromRgb(0xFA, 0xFA, 0x20));
        private static readonly Brush GlassError = GlassFill(
            Color.FromRgb(0xF8, 0xC8, 0xC8), Color.FromRgb(0xEE, 0x9C, 0x9C), Color.FromRgb(0xD8, 0x68, 0x68), Color.FromRgb(0xBC, 0x44, 0x44), Color.FromRgb(0xA8, 0x30, 0x30), Color.FromRgb(0xEA, 0x4C, 0x4C));

        // The marquee (a progress that has no value): a soft light low in the glass that goes to and fro along it, strongest low down and fading out
        // to the sides (see MarqueeBrush).
        private static readonly Color MarqueeGreen = Color.FromRgb(0x22, 0xEC, 0x18), MarqueeGreenHalo = Color.FromRgb(0x8A, 0xE8, 0x7C);
        private static readonly Color MarqueeYellow = Color.FromRgb(0xFA, 0xFA, 0x20), MarqueeYellowHalo = Color.FromRgb(0xEE, 0xEA, 0x84);
        private static readonly Color MarqueeRed = Color.FromRgb(0xEA, 0x4C, 0x4C), MarqueeRedHalo = Color.FromRgb(0xF0, 0x9C, 0x9C);

        private static Brush GlassFill(Color white, Color pale, Color light, Color mid, Color deep, Color bright)
        {
            static Color A(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

            var colour = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
            colour.GradientStops.Add(new GradientStop(A(white, 0xF0), 0));
            colour.GradientStops.Add(new GradientStop(A(pale, 0xEC), 0.14));
            colour.GradientStops.Add(new GradientStop(A(light, 0xEA), 0.28));
            colour.GradientStops.Add(new GradientStop(A(mid, 0xEA), 0.5));
            colour.GradientStops.Add(new GradientStop(A(deep, 0xEE), 0.66));
            colour.GradientStops.Add(new GradientStop(A(deep, 0xF2), 1));
            colour.Freeze();

            // The vivid colour from the dull left to the bright end (strongest at the end), only in the lower part.
            var along = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
            along.GradientStops.Add(new GradientStop(A(bright, 0), 0));
            along.GradientStops.Add(new GradientStop(A(bright, 0x70), 0.55));
            along.GradientStops.Add(new GradientStop(A(bright, 0xF0), 1));
            along.Freeze();
            var lower = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
            lower.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.25));
            lower.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0, 0, 0), 0.85));
            lower.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0, 0, 0), 1));
            lower.Freeze();

            // The line along the bottom, vivid.
            var line = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
            line.GradientStops.Add(new GradientStop(A(bright, 0), 0));
            line.GradientStops.Add(new GradientStop(A(bright, 0xC0), 1));
            line.Freeze();

            var brightLayer = new DrawingGroup { OpacityMask = lower };
            brightLayer.Children.Add(new GeometryDrawing(along, null, new RectangleGeometry(new Rect(0, 0, 1, 1))));
            brightLayer.Freeze();

            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(colour, null, new RectangleGeometry(new Rect(0, 0, 1, 1))));
            drawing.Children.Add(brightLayer);
            drawing.Children.Add(new GeometryDrawing(line, null, new RectangleGeometry(new Rect(0, 0.9, 1, 0.1))));

            // The light on the bottom edge, as there is on the top one: a pale reflection on the last row or two of the glass.
            var sheen = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
            sheen.GradientStops.Add(new GradientStop(A(white, 0), 0));
            sheen.GradientStops.Add(new GradientStop(A(white, 0), 0.82));
            sheen.GradientStops.Add(new GradientStop(A(white, 0x90), 1));
            sheen.Freeze();
            drawing.Children.Add(new GeometryDrawing(sheen, null, new RectangleGeometry(new Rect(0, 0, 1, 1))));
            drawing.Freeze();
            var brush = new DrawingBrush(drawing) { Viewbox = new Rect(0, 0, 1, 1), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
            brush.Freeze();
            return brush;
        }

        private static Brush Frozen(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        // Windows that report only a value (the copy dialog of Explorer calls SetProgressValue alone and never sets a state, which then stays
        // "no progress"): that is normal progress, as the documentation of SetProgressValue says. Such a window counts while its value is
        // strictly between nothing and everything; an explicit state, or the value going back to 0 or to the end, takes it out again.
        private readonly System.Collections.Generic.HashSet<ApplicationWindow> _valueOnlyProgress = new();

        private void NoteProgressEvent(ApplicationWindow window, string property)
        {
            if (property == "ProgressState")
            {
                _valueOnlyProgress.Remove(window);
            }
            else if (property == "ProgressValue")
            {
                if (window.ProgressState == NativeMethods.TBPFLAG.TBPF_NOPROGRESS && window.ProgressValue > 0 && window.ProgressValue < ProgressMax)
                {
                    _valueOnlyProgress.Add(window);
                }
                else
                {
                    _valueOnlyProgress.Remove(window);
                }
            }
        }

        private bool ReportsProgress(ApplicationWindow window) =>
            window != null && (window.ProgressState != NativeMethods.TBPFLAG.TBPF_NOPROGRESS || _valueOnlyProgress.Contains(window));

        private TranslateTransform _progressSlide;
        private bool _progressSliding;

        // The light of the marquee: one brush for this tab, its centre going to and fro along the glass. It is started once and goes on (the
        // window says it is in progress many times a second, and an animation started again by each of them stood still at its start).
        // One pass of the light over the glass, and of the icon's glow with it.
        private const double MarqueeSweepSeconds = 1.75;
        private RadialGradientBrush _marqueeBrush;
        private Color _marqueeColor;
        private bool _marqueeMoving;

        private void ShowMarquee(NativeMethods.TBPFLAG state)
        {
            bool error = state.HasFlag(NativeMethods.TBPFLAG.TBPF_ERROR);
            bool paused = state.HasFlag(NativeMethods.TBPFLAG.TBPF_PAUSED);
            Color core = error ? MarqueeRed : paused ? MarqueeYellow : MarqueeGreen;
            Color halo = error ? MarqueeRedHalo : paused ? MarqueeYellowHalo : MarqueeGreenHalo;

            if (_marqueeBrush == null || _marqueeColor != core)
            {
                StopMarquee();
                _marqueeColor = core;
                _marqueeBrush = new RadialGradientBrush { Center = new Point(-0.5, 0.8), GradientOrigin = new Point(-0.5, 0.8), RadiusX = 0.42, RadiusY = 0.95 };
                _marqueeBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xE8, core.R, core.G, core.B), 0));
                _marqueeBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xA0, halo.R, halo.G, halo.B), 0.38));
                _marqueeBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x48, halo.R, halo.G, halo.B), 0.72));
                _marqueeBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, halo.R, halo.G, halo.B), 1));
            }

            TaskProgressBar.Fill = _marqueeBrush;
            // Softer at both ends of the glass: the light fades in and out there, it does not start or stop at the frame.
            // The light is reflected on the bar around the tab (see TaskbarReflection).
            Utilities.TaskbarReflection.SetBeacon(AppButton, core, MarqueeSweepSeconds);
            if (!_marqueeMoving)
            {
                _marqueeMoving = true;
                // Like the light of a beacon that turns: it goes one way only, from fully past the left edge to fully past the right one (so it fades out on the right instead of being cut), and starts again.
                var move = new System.Windows.Media.Animation.PointAnimation(new Point(-0.5, 0.8), new Point(1.5, 0.8), TimeSpan.FromSeconds(MarqueeSweepSeconds))
                {
                    RepeatBehavior = RepeatBehavior.Forever,
                };
                _marqueeBrush.BeginAnimation(RadialGradientBrush.CenterProperty, move);
                _marqueeBrush.BeginAnimation(RadialGradientBrush.GradientOriginProperty, move);
            }
        }

        private static readonly Brush MarqueeEdgeFade = CreateMarqueeEdgeFade();

        private static Brush CreateMarqueeEdgeFade()
        {
            var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            fade.GradientStops.Add(new GradientStop(Color.FromArgb(0x30, 0, 0, 0), 0));
            fade.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0, 0, 0), 0.14));
            fade.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0, 0, 0), 0.86));
            fade.GradientStops.Add(new GradientStop(Color.FromArgb(0x30, 0, 0, 0), 1));
            fade.Freeze();
            return fade;
        }

        private void StopMarquee()
        {
            TaskProgressBar.OpacityMask = null;
            if (_marqueeMoving && _marqueeBrush != null)
            {
                _marqueeBrush.BeginAnimation(RadialGradientBrush.CenterProperty, null);
                _marqueeBrush.BeginAnimation(RadialGradientBrush.GradientOriginProperty, null);
            }

            _marqueeMoving = false;
            _marqueeBrush = null;
        }
        private const double GlassRightExtra = 0;

        private Rect _progressInside = Rect.Empty;

        // Where the tab's glass is, in the coordinates of what holds the fill: inside the outline of the frame the theme draws.
        private Rect ProgressInside(FrameworkElement host)
        {
            FrameworkElement frame = DrawnFrame();
            if (frame == null)
            {
                return Rect.Empty;
            }

            try
            {
                // (The frame is in the button's template, beside the content that holds the host: not an ancestor of it.)
                Rect inside = frame.TransformToVisual(host).TransformBounds(new Rect(0, 0, frame.ActualWidth, frame.ActualHeight));
                inside.Inflate(-1, -1);
                return inside;
            }
            catch (InvalidOperationException)
            {
                return Rect.Empty;
            }
        }

        // The theme's hover glass over the fill (HoverOverFill in the template; its opacity follows the one under it): there while the tab shows a
        // fill, and not while it is pressed (then the glass is the pressed one).
        private void UpdateHoverOverFill()
        {
            AppButton.ApplyTemplate();
            if (AppButton.Template?.FindName("HoverOverFill", AppButton) is UIElement overlay)
            {
                overlay.Visibility = TaskProgressBar.IsVisible && !AppButton.IsPressed ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void InitProgressBar()
        {
            AppButton.SizeChanged += (s, e) => UpdateProgressBar();
            // The theme draws the frame's hover glass over the fill while there is one (see HoverOverFill in the theme).
            TaskProgressBar.IsVisibleChanged += (s, e) => UpdateHoverOverFill();
            System.ComponentModel.DependencyPropertyDescriptor.FromProperty(System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, typeof(System.Windows.Controls.Primitives.ButtonBase))
                ?.AddValueChanged(AppButton, (s, e) => UpdateHoverOverFill());
            AppButton.Loaded += (s, e) => UpdateHoverOverFill();

            // Where the frame is in the tab changes with the tab's state and as the icon is placed (not only with its size): the fill goes with it,
            // not where it was when the progress last changed (it stopped a few pixels short of the frame's left edge, in a state the tab had
            // changed since).
            LayoutUpdated += (s, e) =>
            {
                if (TaskProgressBar.IsVisible && AppButton.Template?.FindName("HoverOverFill", AppButton) is UIElement shown && shown.Visibility == Visibility.Collapsed && !AppButton.IsPressed)
                {
                    // (The tab's style, and with it the template, changes with its state: the new one starts without the hover glass over the fill.)
                    shown.Visibility = Visibility.Visible;
                }

                if (TaskProgressBar.Visibility != Visibility.Visible || Host?.IconOnly != true || TaskProgressBar.Parent is not FrameworkElement host || host.ActualWidth <= 0)
                {
                    return;
                }

                Rect inside = ProgressInside(host);
                if (inside.IsEmpty != _progressInside.IsEmpty
                    || (!inside.IsEmpty && (Math.Abs(inside.Left - _progressInside.Left) > 0.2 || Math.Abs(inside.Top - _progressInside.Top) > 0.2
                        || Math.Abs(inside.Width - _progressInside.Width) > 0.2 || Math.Abs(inside.Height - _progressInside.Height) > 0.2)))
                {
                    UpdateProgressBar();
                }
            };
        }

        private void UpdateProgressBar()
        {
            ApplicationWindow reporting = GroupWindows.FirstOrDefault(ReportsProgress)
                ?? (ReportsProgress(Window) ? Window : null);

            if (reporting == null || TaskProgressBar.Parent is not FrameworkElement host || host.ActualWidth <= 0)
            {
                StopProgressSlide();
                StopMarquee();
                SetProgressGlow(null, 0, false);
                Utilities.TaskbarReflection.SetBeacon(AppButton, null, 0);
                TaskProgressBar.Visibility = Visibility.Collapsed;
                return;
            }

            NativeMethods.TBPFLAG state = reporting.ProgressState;

            // The Windows 7 style: the whole inside of the tab's glass (the content is inset from it by the template's margin), not a bar.
            bool glass = Host?.IconOnly == true;
            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            double width = host.ActualWidth;
            if (glass)
            {
                const double insetX = 2, insetY = 4;
                // The frame the theme draws for the tab: the fill is as tall as it is inside its outline and starts at its left edge (the content
                // of the tab is inset from it by the template's margin, which left a strip of bare glass at the left and a gap above).
                Rect inside = ProgressInside(host);
                _progressInside = inside;

                if (!inside.IsEmpty && inside.Width > 2 && inside.Height > 2)
                {
                    // The fill ends on a whole pixel, just before the frame's outline: measured on the screen, the inside of the frame reaches
                    // a little over the outline's column at the right, so the fill covered it (and, as its edge fell in the middle of a pixel, lit
                    // the bar beyond it a little). The fill is snapped to the pixels, and one pixel in from where the frame says it ends: the frame's outline is seen all round it, the fill is inside it, not over it.
                    double rightInset = 0.5 / dpi;
                    double leftInset = 1 / dpi;
                    // On a screen at 100% the frame's bottom edge is a whole pixel lower than the inside of it comes out to be (the border under
                    // the glass is two rows there, measured): the fill ended on the outline's row. One pixel up from it, there.
                    double bottomInset = dpi < 1.1 ? 1 / dpi : 0.5 / dpi;
                    // At the top, on every screen: the glass's bright top line is the row under the outline, and the fill began on it.
                    double topInset = 1 / dpi;
                    width = inside.Width + GlassRightExtra - rightInset - leftInset;
                    // (The right margin is what makes room for the fill past the host's own edge: the layout cuts an element to the slot it is given.)
                    TaskProgressBar.Margin = new Thickness(inside.Left + leftInset, inside.Top + topInset, host.ActualWidth - inside.Left - leftInset - width, host.ActualHeight - inside.Bottom + bottomInset);
                    TaskProgressBar.SnapsToDevicePixels = true;
                    TaskProgressBar.UseLayoutRounding = true;                }
                else
                {
                    width += 2 * insetX;
                    TaskProgressBar.Margin = new Thickness(-insetX, -insetY, -insetX, -insetY);
                }

                TaskProgressBar.Height = double.NaN;
                TaskProgressBar.VerticalAlignment = VerticalAlignment.Stretch;
                TaskProgressBar.RadiusX = TaskProgressBar.RadiusY = 0;
                TaskProgressBar.Fill = state.HasFlag(NativeMethods.TBPFLAG.TBPF_ERROR) ? GlassError
                    : state.HasFlag(NativeMethods.TBPFLAG.TBPF_PAUSED) ? GlassPaused
                    : GlassNormal;
            }
            else
            {
                TaskProgressBar.Margin = new Thickness(0);
                TaskProgressBar.Height = 3;
                TaskProgressBar.VerticalAlignment = VerticalAlignment.Bottom;
                TaskProgressBar.RadiusX = TaskProgressBar.RadiusY = 0;
                TaskProgressBar.Fill = state.HasFlag(NativeMethods.TBPFLAG.TBPF_ERROR) ? ProgressError
                    : state.HasFlag(NativeMethods.TBPFLAG.TBPF_PAUSED) ? ProgressPaused
                    : ProgressNormal;
            }

            StopProgressSlide();
            if (state.HasFlag(NativeMethods.TBPFLAG.TBPF_INDETERMINATE))
            {
                // No value to show (a download of a size that is not known: the window says only that something is going on, with the value 0, and
                // says it again many times a second). Nothing that moves: the soft light of Windows 7's marquee, in the middle of the tab's glass - a
                // block that slid to and fro was started over by each of those calls, and stood jumping at the left of the tab.
                TaskProgressBar.Width = width;
                TaskProgressBar.Opacity = 1;
                if (glass)
                {
                    ShowMarquee(state);
                }

                SetProgressGlow(glass ? state : null, 0, true);
                TaskProgressBar.Visibility = Visibility.Visible;
                ApplyProgressCorners(glass, true);
                return;
            }

            StopMarquee();
            TaskProgressBar.Opacity = 1;
            double fraction = Math.Clamp(reporting.ProgressValue / ProgressMax, 0, 1);
            double filled = Math.Round(width * fraction * dpi) / dpi;
            // The last stretch looks as the end does: a bar that fills every pixel of the glass (and is not yet at the end) is the full one (the same width, and the
            // same corners at its right end), so that there is no awkward step in the corners as it is finished.
            bool nearlyDone = Math.Round(filled * dpi) >= Math.Round(width * dpi);
            if (nearlyDone)
            {
                fraction = 1;
                filled = width;
            }

            TaskProgressBar.Width = filled;
            SetProgressGlow(glass ? state : null, fraction, false);
            TaskProgressBar.Visibility = Visibility.Visible;
            ApplyProgressCorners(glass, fraction >= 1);
            // The reflection on the bar around the tab, at the end of the fill (see TaskbarReflection).
            Utilities.TaskbarReflection.SetBeacon(AppButton,
                glass ? (state.HasFlag(NativeMethods.TBPFLAG.TBPF_ERROR) ? MarqueeRed : state.HasFlag(NativeMethods.TBPFLAG.TBPF_PAUSED) ? MarqueeYellow : MarqueeGreen) : null,
                MarqueeSweepSeconds, fraction);
        }

        // The icon of a tab that reports progress glows in the colour of its state (green, yellow while paused, red on an error), the stronger
        // the further the progress has come; with no value it pulses once for each pass of the light. (The glow is an effect on the icon only
        // while there is progress.)
        private const double ProgressGlowRadius = 12;
        private const double ProgressGlowFrom = 0.55, ProgressGlowTo = 1.0;
        private bool _progressGlowBreathing;

        private void SetProgressGlow(NativeMethods.TBPFLAG? state, double fraction, bool indeterminate)
        {
            if (state == null)
            {
                if (IconOnlyImage.Effect is DropShadowEffect old)
                {
                    old.BeginAnimation(DropShadowEffect.OpacityProperty, null);
                    IconOnlyImage.Effect = null;
                }

                _progressGlowBreathing = false;
                // The reflection on the bar's edge over the tab has the colour of the icon again.
                Utilities.TaskbarReflection.SetColor(AppButton, null);
                return;
            }

            Color color = state.Value.HasFlag(NativeMethods.TBPFLAG.TBPF_ERROR) ? MarqueeRed
                : state.Value.HasFlag(NativeMethods.TBPFLAG.TBPF_PAUSED) ? MarqueeYellow
                : MarqueeGreen;

            // The reflection on the bar's edge over the tab (the line and glow on the edge that faces the desktop) is in the colour of the
            // progress, not of the icon, while there is progress.
            Utilities.TaskbarReflection.SetColor(AppButton, color);

            if (IconOnlyImage.Effect is not DropShadowEffect glow)
            {
                glow = new DropShadowEffect { ShadowDepth = 0, BlurRadius = ProgressGlowRadius, RenderingBias = RenderingBias.Performance, Opacity = 0 };
                IconOnlyImage.Effect = glow;
            }

            if (glow.Color != color)
            {
                glow.Color = color;
            }

            if (indeterminate)
            {
                if (!_progressGlowBreathing)
                {
                    _progressGlowBreathing = true;
                    // One pulse for each pass of the light: brightest as it goes over the icon.
                    var pulse = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(MarqueeSweepSeconds), RepeatBehavior = RepeatBehavior.Forever };
                    pulse.KeyFrames.Add(new LinearDoubleKeyFrame(ProgressGlowFrom * 0.5, KeyTime.FromPercent(0)));
                    pulse.KeyFrames.Add(new SplineDoubleKeyFrame(ProgressGlowTo, KeyTime.FromPercent(0.5), new KeySpline(0.4, 0, 0.6, 1)));
                    pulse.KeyFrames.Add(new SplineDoubleKeyFrame(ProgressGlowFrom * 0.5, KeyTime.FromPercent(1), new KeySpline(0.4, 0, 0.6, 1)));
                    glow.BeginAnimation(DropShadowEffect.OpacityProperty, pulse);
                }

                return;
            }

            _progressGlowBreathing = false;
            double target = ProgressGlowFrom + (ProgressGlowTo - ProgressGlowFrom) * fraction;
            glow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(250)));
        }
        // The radius of the fill's corners: the frame's own are small, and a larger one left a dark gap in each corner between the fill and the frame.
        private const double ProgressCornerRadius = 0;

        // The tab's own corners on the side where the progress starts (the glass is rounded there), and none on the side where it has come to.
        private void ApplyProgressCorners(bool glass, bool roundedRight)
        {
            if (!glass)
            {
                TaskProgressBar.Clip = null;
                return;
            }

            double width = TaskProgressBar.Width;
            double height = TaskProgressBar.ActualHeight > 0 ? TaskProgressBar.ActualHeight : 24;
            // (A little wider than the bar: the corners at its right end are outside what is seen - unless the bar goes all the way to the frame's
            // right edge, as the light of "no value" does, where they are the frame's own.) Rounded at the top only: the glass is square along
            // its bottom edge, where the fill meets the frame's line.
            double clipWidth = roundedRight ? width : width + 6;
            var clip = new CombinedGeometry(GeometryCombineMode.Union,
                new RectangleGeometry(new Rect(0, 0, clipWidth, height), ProgressCornerRadius, ProgressCornerRadius),
                new RectangleGeometry(new Rect(0, height / 2, clipWidth, height / 2)));            TaskProgressBar.Clip = clip;
        }

        private void StartProgressSlide(double travel)
        {
            _progressSlide ??= new TranslateTransform();
            TaskProgressBar.RenderTransform = _progressSlide;
            _progressSliding = true;
            _progressSlide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, Math.Max(0, travel), TimeSpan.FromSeconds(1.2))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            });
        }

        private void StopProgressSlide()
        {
            if (_progressSliding)
            {
                _progressSliding = false;
                _progressSlide.BeginAnimation(TranslateTransform.XProperty, null);
                TaskProgressBar.RenderTransform = null;
            }
        }
    }
}
