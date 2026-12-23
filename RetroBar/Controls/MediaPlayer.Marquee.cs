using ManagedShell;
using ManagedShell.Common.Logging;
using ManagedShell.WindowsTasks;
using RetroBar.Converters;
using RetroBar.Utilities;
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace RetroBar.Controls
{
    /// <summary>
    /// The track text that slides when it is too long for its room (the taskbar's and the popup's), the fades at its ends and the speed per monitor.
    /// </summary>
    public partial class MediaPlayer
    {
        // Marquee tuning.
        private const double MarqueePixelsPerSecond = 30d;

        private const double MarqueeEndPauseSeconds = 2d;

        // True when they changed.
        private bool LoadMarqueeSettings()
        {
            string deviceName = (Window.GetWindow(this) as Taskbar)?.Screen.DeviceName;
            MonitorOffsetValue value = MonitorAdjustments.Get(deviceName, "MediaTrackText");
            double speed = value.ScrollSpeed is > 0 ? value.ScrollSpeed.Value : MarqueePixelsPerSecond;
            double pause = value.ScrollPause is >= 0 ? value.ScrollPause.Value : MarqueeEndPauseSeconds;
            bool changed = speed != _marqueeSpeed || pause != _marqueePause;
            _marqueeSpeed = speed;
            _marqueePause = pause;
            return changed;
        }

        // Ignore sub-pixel overflow so we don't animate text that already fits.
        private const double MarqueeOverflowThreshold = 1d;

        // How much further than the end of the text the scroll goes (DIPs): the last letter was cut by a pixel or two at the end of the scroll
        // (its right edge is not exactly where the width of the text says, on the displays at a scale other than the first, where the pixels
        // the clip and the text are laid out on do not meet), so the text ends a little inside the room.
        private const double MarqueeEndPad = 3d;

        /// <summary>
        /// Refreshes VuMeterContainer's own Width and left-shift RenderTransform. It's plain
        /// (non-Adorner) content, declared before the Border/TrackTextCanvas in MediaPlayer.xaml
        /// so it paints behind the track text, and behind the album art's own Adorner too
        /// (Adorners always paint above ordinary content, regardless of tree position - see
        /// UpdateAlbumArtAdorner above for that technique). It only needs a RenderTransform to
        /// reach past TrackTextHost's own left edge, now that TrackTextHost itself is no longer
        /// clipped (see MediaPlayerTrackTextHostStyle) - unlike the album art, it never needs to
        /// escape the Tray GroupBox's own clip, since it never grows further left than
        /// MediaPlayerRoot's own edge.
        /// </summary>
        // The most the track text shows before it slides: the style's own MaxWidth, or a monitor's own "MediaTrackTextMax" Width in
        // monitor-adjustments.json (the same text takes a little different room at another scale, from how the font rounds to pixels).
        private double GetTrackTextMaxWidth()
        {
            string deviceName = (Window.GetWindow(this) as Taskbar)?.Screen.DeviceName;
            double? configured = MonitorAdjustments.Get(deviceName, "MediaTrackTextMax").Width;
            if (configured.HasValue)
            {
                // The style's own MaxWidth (150) would cap the host whatever width it is given: a width set for this monitor replaces it.
                TrackTextHost.MaxWidth = double.PositiveInfinity;
                return configured.Value;
            }

            return TrackTextHost.MaxWidth;
        }

        // The font's line height can be shorter than its tallest glyphs (g, j, p, y hang below it), so the
        // clip that keeps the marquee inside the row leaves room under the text for them.
        private const double TrackTextDescenderRoom = 4;

        private void TrackTextClip_OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            TrackTextClip.Clip = new RectangleGeometry(new Rect(0, 0, TrackTextClip.ActualWidth, TrackTextClip.ActualHeight + TrackTextDescenderRoom));
            UpdateTrackTextFadeOffsets();
        }

        // A line too long for its room fades out at the end it is sliding away from or towards (not at the end that is showing all of it), so
        // the text neither starts nor ends in a faded edge. How much of each fade there is follows where the slide is (read on every frame,
        // so it can not be out of step with it): the taskbar's text has a mask on the text only (the VU meter behind it is not faded), and
        // the popup's lines have a gradient over each end in the popup's colour.
        private const double MarqueeFadeWidth = 16;

        // The taskbar's text fades over less (a smaller text in a smaller room).
        private const double TrackTextFadeWidth = 11;

        private LinearGradientBrush _trackTextMask;

        private GradientStop _trackTextMaskLeft;

        private GradientStop _trackTextMaskRight;

        private bool _fadeRenderingHooked;

        private static double Clamp01(double value) => Math.Clamp(value, 0, 1);

        private void EnsureFadeRendering()
        {
            if (!_fadeRenderingHooked)
            {
                _fadeRenderingHooked = true;
                CompositionTarget.Rendering += FadeRendering;
            }
        }

        private void FadeRendering(object sender, EventArgs e)
        {
            if (PopupSlide.ActiveWindowSlides > 0)
            {
                return;
            }

            UpdateFades();

            // Only while a line slides: every frame of an idle taskbar is a frame it would not have to draw.
            if (_trackTextMask == null && !AnySeekLineSliding())
            {
                CompositionTarget.Rendering -= FadeRendering;
                _fadeRenderingHooked = false;
            }
        }

        private bool AnySeekLineSliding()
        {
            return SeekPopup.IsOpen &&
                   ((_seekMarqueeOverflow.TryGetValue(SeekTitleText, out double title) && title > 0) ||
                    (_seekMarqueeOverflow.TryGetValue(SeekArtistText, out double artist) && artist > 0));
        }

        private void UpdateFades()
        {
            if (_trackTextMask != null)
            {
                // The text is at TrackTextTransform.X (0 to -overflow): the fade at the left end is as far as it has slid, at the right
                // end as far as is left to slide.
                double x = TrackTextTransform.X;
                _trackTextMaskLeft.Color = Color.FromArgb((byte)Math.Round(255 * (1 - Clamp01(-x / TrackTextFadeWidth))), 0, 0, 0);
                _trackTextMaskRight.Color = Color.FromArgb((byte)Math.Round(255 * (1 - Clamp01((_marqueeOverflow + x) / TrackTextFadeWidth))), 0, 0, 0);
            }

            if (SeekPopup.IsOpen)
            {
                UpdateSeekFade(SeekTitleText, SeekTitleFadeLeft, SeekTitleFade);
                UpdateSeekFade(SeekArtistText, SeekArtistFadeLeft, SeekArtistFade);
            }
        }

        // The fade at the ends of a line of the popup that slides: an opacity mask on its clip (as the taskbar's own text has), so that the
        // popup's own background shows through it, whatever that is (a translucent popup showed a box in the colour of a solid fade).
        private sealed class SeekFadeMask
        {
            public GradientStop Left;
            public GradientStop Right;
        }

        private readonly System.Collections.Generic.Dictionary<TextBlock, SeekFadeMask> _seekFadeMasks = new();

        private void UpdateSeekFade(TextBlock text, Rectangle fadeLeft, Rectangle fadeRight)
        {
            if (!_seekMarqueeOverflow.TryGetValue(text, out double overflow) || overflow <= 0 || !_seekFadeMasks.TryGetValue(text, out SeekFadeMask mask))
            {
                return;
            }

            double x = (double)text.GetValue(SeekSlideXProperty);
            mask.Left.Color = Color.FromArgb((byte)Math.Round(255 * (1 - Clamp01(-x / MarqueeFadeWidth))), 0, 0, 0);
            mask.Right.Color = Color.FromArgb((byte)Math.Round(255 * (1 - Clamp01((overflow + x) / MarqueeFadeWidth))), 0, 0, 0);
        }

        private void SetSeekFadeMask(TextBlock text, Border clip, bool on)
        {
            if (!on || clip.ActualWidth <= MarqueeFadeWidth * 2)
            {
                clip.OpacityMask = null;
                _seekFadeMasks.Remove(text);
                return;
            }

            double width = clip.ActualWidth;
            var left = new GradientStop(Colors.Black, 0);
            var right = new GradientStop(Colors.Black, 1);
            var brush = new LinearGradientBrush(new GradientStopCollection
            {
                left,
                new GradientStop(Colors.Black, MarqueeFadeWidth / width),
                new GradientStop(Colors.Black, 1 - MarqueeFadeWidth / width),
                right,
            })
            {
                // In DIPs of the clip: the bounds of what it holds include the whole text, much wider than the clip (see StartTrackTextFade).
                MappingMode = BrushMappingMode.Absolute,
                StartPoint = new Point(0, 0),
                EndPoint = new Point(width, 0),
            };
            clip.OpacityMask = brush;
            _seekFadeMasks[text] = new SeekFadeMask { Left = left, Right = right };
            UpdateSeekFade(text, null, null);
        }

        private void StartTrackTextFade()
        {
            double width = TrackTextClip.ActualWidth;
            if (width <= TrackTextFadeWidth * 2 || !Settings.Instance.FadeLongMediaText)
            {
                StopTrackTextFade();
                return;
            }

            _trackTextMaskLeft = new GradientStop(Colors.Black, 0);
            _trackTextMaskRight = new GradientStop(Colors.Black, 1);
            _trackTextMask = new LinearGradientBrush(new GradientStopCollection
            {
                _trackTextMaskLeft,
                new GradientStop(Colors.Black, TrackTextFadeWidth / width),
                new GradientStop(Colors.Black, 1 - TrackTextFadeWidth / width),
                _trackTextMaskRight,
            }, new Point(0, 0), new Point(1, 0));

            // In DIPs of the clip, not relative to the element's bounds: those include the whole text, which is much wider than the clip
            // (it sits on a Canvas), so the fade did not reach the end of what shows.
            _trackTextMask.MappingMode = BrushMappingMode.Absolute;
            _trackTextMask.EndPoint = new Point(width, 0);
            for (int i = 1; i <= 2; i++)
            {
                _trackTextMask.GradientStops[i].Offset = i == 1 ? TrackTextFadeWidth / width : 1 - TrackTextFadeWidth / width;
            }

            TrackTextClip.OpacityMask = _trackTextMask;
            EnsureFadeRendering();
            UpdateFades();
        }

        private void StopTrackTextFade()
        {
            _trackTextMask = null;
            TrackTextClip.ClearValue(UIElement.OpacityMaskProperty);
        }

        // The fades keep their width in DIPs when the clip's width changes.
        private void UpdateTrackTextFadeOffsets()
        {
            double width = TrackTextClip.ActualWidth;
            if (_trackTextMask == null && _marqueeRunning && width > TrackTextFadeWidth * 2 && Settings.Instance.FadeLongMediaText)
            {
                // The slide began before the clip had a width, so it started without a mask.
                StartTrackTextFade();
                return;
            }

            if (_trackTextMask == null || width <= TrackTextFadeWidth * 2)
            {
                return;
            }

            _trackTextMask.EndPoint = new Point(width, 0);
            _trackTextMask.GradientStops[1].Offset = TrackTextFadeWidth / width;
            _trackTextMask.GradientStops[2].Offset = 1 - TrackTextFadeWidth / width;
        }

        private double _trackTextMarginWidth;

        // The text's Margin changed (its file was saved): the host's width has to follow.
        private void TrackTextCanvas_OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (Math.Abs(TrackTextCanvas.Margin.Left + TrackTextCanvas.Margin.Right - _trackTextMarginWidth) > 0.01)
            {
                Dispatcher.BeginInvoke(new Action(UpdateMarquee), System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }

        private void TrackText_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (e.WidthChanged)
            {
                Dispatcher.BeginInvoke(new Action(UpdateMarquee), System.Windows.Threading.DispatcherPriority.Loaded);
                Dispatcher.BeginInvoke(new Action(UpdateVuMeterOffset), System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }

        /// <summary>
        /// The text sits on a Canvas, so it is always laid out (and rendered) at
        /// its full natural width. This sizes the clipping host to the width we
        /// actually want to show, then slides the text if it doesn't all fit.
        /// </summary>
        private void UpdateMarquee()
        {
            LoadMarqueeSettings();

            if (Visibility != Visibility.Visible || string.IsNullOrEmpty(TrackText.Text))
            {
                StopMarquee();
                return;
            }

            // The Canvas child is measured with infinite width, so ActualWidth is
            // the full untruncated text width.
            double fullWidth = Math.Ceiling(TrackText.ActualWidth);

            if (fullWidth <= 0)
            {
                StopMarquee();
                return;
            }

            double max = GetTrackTextMaxWidth();
            double visibleWidth = double.IsInfinity(max) || double.IsNaN(max) || max <= 0
                ? fullWidth
                : Math.Min(fullWidth, max);

            // A Margin on the text (monitor-adjustments.json, MediaTrackText) is room around it, not a cut into it: the host is wider by it.
            _trackTextMarginWidth = TrackTextCanvas.Margin.Left + TrackTextCanvas.Margin.Right;
            double hostWidth = Math.Max(1, visibleWidth + _trackTextMarginWidth);
            if (double.IsNaN(TrackTextHost.Width) || Math.Abs(TrackTextHost.Width - hostWidth) > 0.5)
            {
                TrackTextHost.Width = hostWidth;
            }

            double overflow = Math.Ceiling(fullWidth - visibleWidth);

            if (overflow <= MarqueeOverflowThreshold)
            {
                StopMarquee();
                return;
            }

            overflow += MarqueeEndPad;

            // Don't restart an identical animation on every tick of the session.
            if (_marqueeRunning && Math.Abs(_marqueeOverflow - overflow) < 0.5)
            {
                return;
            }

            StartMarquee(overflow);
        }

        private DoubleAnimationUsingKeyFrames CreateMarqueeAnimation(double overflow)
        {
            double travelSeconds = Math.Max(overflow / _marqueeSpeed, 0.5);

            TimeSpan pause = TimeSpan.FromSeconds(_marqueePause);
            TimeSpan travel = TimeSpan.FromSeconds(travelSeconds);

            TimeSpan atStartEnd = pause;
            TimeSpan atEnd = atStartEnd + travel;
            TimeSpan atEndPause = atEnd + pause;
            TimeSpan atFinish = atEndPause + travel;

            var animation = new DoubleAnimationUsingKeyFrames
            {
                Duration = new Duration(atFinish),
                RepeatBehavior = RepeatBehavior.Forever
            };

            animation.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(atStartEnd)));
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow, KeyTime.FromTimeSpan(atEnd)));
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow, KeyTime.FromTimeSpan(atEndPause)));
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(atFinish)));

            return animation;
        }

        private void StartMarquee(double overflow)
        {
            DoubleAnimationUsingKeyFrames animation = CreateMarqueeAnimation(overflow);

            // On a clock of its own, so that it can be held while a popup's window slides (see PauseMarquees).
            AnimationClock clock = animation.CreateClock();
            _marqueeClock = clock;
            TrackTextTransform.ApplyAnimationClock(TranslateTransform.XProperty, clock);
            if (PopupSlide.ActiveWindowSlides > 0)
            {
                clock.Controller.Pause();
            }

            _marqueeRunning = true;
            _marqueeOverflow = overflow;
            StartTrackTextFade();
        }

        // The seek popup's title and artist slide the same way, by the RenderTransform of the Canvas each is on (not the line's own, which
        // is the position set for it in the monitor file). Not by Canvas.Left: that is layout, and every window of the taskbar was laid out
        // again in every frame of the slide. The position is rounded to whole pixels, as layout rounded it, so the line is only drawn again
        // (with its shadow) when it reaches the next one.
        private static readonly DependencyProperty SeekSlideXProperty = DependencyProperty.RegisterAttached(
            "SeekSlideX", typeof(double), typeof(MediaPlayer), new PropertyMetadata(0d, OnSeekSlideXChanged));

        private static void OnSeekSlideXChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is TextBlock { Parent: UIElement host } text && host.RenderTransform is TranslateTransform slide)
            {
                double scale = VisualTreeHelper.GetDpi(text).DpiScaleX;
                slide.X = Math.Round((double)e.NewValue * scale) / scale;
            }
        }

        private readonly System.Collections.Generic.Dictionary<TextBlock, double> _seekMarqueeOverflow = new();

        private void SeekClip_OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            var clip = (Border)sender;
            clip.Clip = new RectangleGeometry(new Rect(0, 0, clip.ActualWidth, clip.ActualHeight + TrackTextDescenderRoom));
            Dispatcher.BeginInvoke(new Action(() => UpdateSeekMarquees(false)), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void SeekText_OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (e.WidthChanged)
            {
                Dispatcher.BeginInvoke(new Action(() => UpdateSeekMarquees(false)), System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }

        // The taskbar's text and the popup's lines start their slides at the same moment (each waiting at its start for the same time, and
        // sliding at the same speed: how long that takes to the end is each line's own, by how much of it is cut off).
        private void SyncMarquees()
        {
            if (_marqueeRunning)
            {
                StartMarquee(_marqueeOverflow);
            }

            UpdateSeekMarquees(true);
        }

        private void UpdateSeekMarquees(bool restart)
        {
            LoadMarqueeSettings();
            UpdateSeekMarquee(SeekTitleText, SeekTitleClip, restart);
            UpdateSeekMarquee(SeekArtistText, SeekArtistClip, restart);
        }

        private void UpdateSeekMarquee(TextBlock text, Border clip, bool restart)
        {
            double overflow = Math.Ceiling(Math.Ceiling(text.ActualWidth) - clip.ActualWidth);
            if (clip.ActualWidth <= 0 || overflow <= MarqueeOverflowThreshold)
            {
                overflow = 0;
            }
            else
            {
                overflow += MarqueeEndPad;
            }

            Rectangle fadeRight = text == SeekTitleText ? SeekTitleFade : SeekArtistFade;
            Rectangle fadeLeft = text == SeekTitleText ? SeekTitleFadeLeft : SeekArtistFadeLeft;
            // (The rectangles are not used any more: the fade is an opacity mask on the clip.)
            fadeRight.Visibility = Visibility.Collapsed;
            fadeLeft.Visibility = Visibility.Collapsed;
            SetSeekFadeMask(text, clip, overflow > 0 && Settings.Instance.FadeLongMediaText);

            _seekMarqueeOverflow.TryGetValue(text, out double running);
            if (!restart && Math.Abs(running - overflow) < 0.5)
            {
                return;
            }

            _seekMarqueeOverflow[text] = overflow;
            text.ApplyAnimationClock(SeekSlideXProperty, null);
            _seekMarqueeClocks.Remove(text);
            text.SetValue(SeekSlideXProperty, 0d);
            fadeLeft.Opacity = 0;
            fadeRight.Opacity = 1;
            UpdateSeekFade(text, fadeLeft, fadeRight);

            if (overflow > 0)
            {
                AnimationClock clock = CreateMarqueeAnimation(overflow).CreateClock();
                _seekMarqueeClocks[text] = clock;
                text.ApplyAnimationClock(SeekSlideXProperty, clock);
                if (PopupSlide.ActiveWindowSlides > 0)
                {
                    clock.Controller.Pause();
                }

                EnsureFadeRendering();
            }
        }

        // The title slides are held while a popup's window slides (and go on from where they were): each redraws the taskbar's window, or the
        // popup's own, in every frame, which holds up the calls that move and cut the sliding window (the move took 3-5 ms instead of 1, and
        // the popup was seen cut or over the taskbar for a frame).
        private AnimationClock _marqueeClock;
        private readonly System.Collections.Generic.Dictionary<TextBlock, AnimationClock> _seekMarqueeClocks = new();

        private void OnWindowSlideChanged(bool sliding)
        {
            var clocks = new System.Collections.Generic.List<AnimationClock>(_seekMarqueeClocks.Values);
            if (_marqueeClock != null)
            {
                clocks.Add(_marqueeClock);
            }

            foreach (AnimationClock clock in clocks)
            {
                if (clock.Controller == null)
                {
                    continue;
                }

                if (sliding)
                {
                    clock.Controller.Pause();
                }
                else
                {
                    clock.Controller.Resume();
                }
            }
        }

        // The setting changed: the fades are put on or taken off the slides that are running now.
        private void ApplyFadeSetting()
        {
            if (Settings.Instance.FadeLongMediaText)
            {
                if (_marqueeRunning)
                {
                    StartTrackTextFade();
                }
            }
            else
            {
                StopTrackTextFade();
            }

            UpdateSeekMarquees(false);
        }

        private void StopMarquee()
        {
            if (_marqueeRunning)
            {
                TrackTextTransform.ApplyAnimationClock(TranslateTransform.XProperty, null);
                _marqueeClock = null;
                _marqueeRunning = false;
                _marqueeOverflow = 0;
            }

            TrackTextTransform.X = 0;
            StopTrackTextFade();
        }
    }
}
