using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Media;
using System.Windows.Threading;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.WindowsTasks;
using RetroBar.Utilities;

namespace RetroBar.Controls
{
    /// <summary>
    /// Makes the thumbnail preview behave like the regular Windows taskbar's:
    /// - it stays open while the pointer is on the tab *or* on the preview itself, instead of
    ///   vanishing the moment the pointer leaves the tab,
    /// - clicking it activates the window, and its close button closes the window,
    /// - resting the pointer on it peeks at the window (Aero Peek: every other window goes glass).
    ///
    /// The preview is the tab's ToolTip, and WPF's tooltip service closes a tooltip as soon as the
    /// pointer leaves its owner - there's no way to cancel that - so while thumbnails are on, the
    /// service is switched off for this tab and the same ToolTip is opened and closed here by hand:
    /// opened after a short hover delay, closed once the pointer has been off both the tab and the
    /// preview for a short grace period (so it can cross the gap between them).
    ///
    /// WPF also never routes mouse input to a tooltip (its window is click-through and the element
    /// stays non-hit-testable), so the preview's own mouse handling - close button hover/click,
    /// click-to-activate - is done on the raw window messages of its popup window instead.
    /// </summary>
    public partial class TaskButton
    {
        // A bit shorter than the tooltip service's default (500ms), but long enough that sweeping the
        // pointer along the taskbar doesn't flash a preview on every tab it crosses.
        private static readonly TimeSpan PreviewShowDelay = TimeSpan.FromMilliseconds(400);

        // How long the pointer may be off both the tab and the preview before the preview closes (it
        // also has to be long enough to cross the gap between them).
        private static readonly TimeSpan PreviewCloseGrace = TimeSpan.FromMilliseconds(500);

        // The tab whose preview is open. With the grace period this long, a preview can still be on its
        // way out when the pointer reaches the next tab, so opening one closes the other.
        private static TaskButton _previewOwner;

        // How long the pointer has to rest on the preview before the window is peeked at, so just
        // passing over it on the way somewhere else doesn't flash every other window to glass.
        private static readonly TimeSpan PeekDelay = TimeSpan.FromMilliseconds(400);

        private static readonly TimeSpan PreviewPollInterval = TimeSpan.FromMilliseconds(50);

        // Fade durations (the thumbnail inside fades along with the frame - see TaskThumbnail.GetPopupOpacity).
        private static readonly TimeSpan PreviewFadeIn = TimeSpan.FromMilliseconds(150);
        private static readonly TimeSpan PreviewFadeOut = TimeSpan.FromMilliseconds(120);

        // The preview also slides in from the taskbar's edge (and back out), by this much.
        private const double PreviewSlideDistance = 12;

        /// <summary>
        /// The extra margin (DIPs) the preview frame has all round, for its shadow to spread into. It makes the popup
        /// window that much bigger on every side, so the popup is placed that much closer to the tab (see the
        /// tooltip offset converters) to leave the frame where it was.
        /// </summary>
        public const double PreviewShadowRoom = 6;
        private static readonly TimeSpan PreviewSlideIn = TimeSpan.FromMilliseconds(180);

        private bool _previewFadingOut;

        // The ToolTip offset property that slides the preview (along the axis facing away from the
        // taskbar - its resting offset there is 0, see the tooltip offset converters), and where the slide
        // starts from.
        private static (DependencyProperty Property, double Start) PreviewSlideAxis()
        {
            return Settings.Instance.Edge switch
            {
                ManagedShell.AppBar.AppBarEdge.Left => (System.Windows.Controls.ToolTip.HorizontalOffsetProperty, -(PreviewSlideDistance + PreviewShadowRoom)),
                ManagedShell.AppBar.AppBarEdge.Right => (System.Windows.Controls.ToolTip.HorizontalOffsetProperty, (PreviewSlideDistance + PreviewShadowRoom)),
                ManagedShell.AppBar.AppBarEdge.Top => (System.Windows.Controls.ToolTip.VerticalOffsetProperty, -(PreviewSlideDistance + PreviewShadowRoom)),
                _ => (System.Windows.Controls.ToolTip.VerticalOffsetProperty, PreviewSlideDistance + PreviewShadowRoom),
            };
        }

        private static void ClearPreviewSlide(ToolTip tip)
        {
            tip.BeginAnimation(System.Windows.Controls.ToolTip.HorizontalOffsetProperty, null);
            tip.BeginAnimation(System.Windows.Controls.ToolTip.VerticalOffsetProperty, null);
        }

        private DispatcherTimer _previewShowTimer;
        private DispatcherTimer _previewPollTimer;
        private DateTime? _previewOutsideSince;
        private DateTime? _previewHoverSince;
        private bool _isPeekingAtWindow;
        private HwndSource _previewSource;

        // The window whose preview the mouse button is held down on (for the hover fill's pressed look).
        private ApplicationWindow _previewPressedWindow;
        private PreviewHit _previewPressedHit;

        // The window being peeked at, and the one the pointer has been resting on for the peek delay.
        private ApplicationWindow _peekedWindow;
        private ApplicationWindow _previewHoverTarget;

        private void InitHoverablePreview()
        {
            GroupWindows.CollectionChanged += MirrorGroupToPreview;

            Loaded += (s, e) =>
            {
                Settings.Instance.PropertyChanged += PreviewSettings_PropertyChanged;
                UpdatePreviewToolTipService();
            };

            Unloaded += (s, e) =>
            {
                Settings.Instance.PropertyChanged -= PreviewSettings_PropertyChanged;
                ClosePreview(false);
            };

            AppButton.MouseEnter += (s, e) => StartPreviewShowTimer();

            // MouseEnter is not enough: once the pointer has been over a preview, WPF still counts it as on the tab
            // (see IsPointerOverTab), so coming back to the tab raises no MouseEnter. Moving over it still does.
            AppButton.MouseMove += (s, e) => StartPreviewShowTimer();
            AppButton.MouseLeave += (s, e) => _previewShowTimer?.Stop();

            // Clicking the tab, or opening its context menu, dismisses the preview (the tooltip
            // service used to do this itself).
            AppButton.PreviewMouseDown += (s, e) =>
            {
                // A tab standing for several windows keeps its preview up when clicked (see ShowGroupPreview).
                if (!ShowsGroupPreviewOnClick)
                {
                    ClosePreview();
                }
                else if (e.ChangedButton == System.Windows.Input.MouseButton.Left)
                {
                    _previewClicked = true;
                }
            };
            AppButton.ContextMenuOpening += (s, e) => ClosePreview();
        }

        // The tab was clicked while its preview was up or coming: after closing one of its windows from the preview, the preview then
        // stays for the others for as long as the pointer is where it was. With the pointer only resting on the tab it goes soon after,
        // if the pointer is not on it (PreviewKeepAfterCloseHover), rather than lingering.
        private bool _previewClicked;
        private static bool _reopenPreviewClicked;
        private static readonly TimeSpan PreviewKeepAfterCloseClicked = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan PreviewKeepAfterCloseHover = TimeSpan.FromMilliseconds(250);

        private static DateTime _previewKeepUntil = DateTime.MinValue;

        // Where the preview was when a window was closed from it: it keeps open while the pointer stays there (the others come together,
        // so the pointer is soon off them, on the empty place the closed one left - and the preview went a moment later, from under
        // a pointer that had not moved), and goes by the usual rule once the pointer has left it.
        private static RECT? _previewKeepWhilePointerIn;
        private static string _reopenPreviewApp;
        private static DateTime _reopenPreviewUntil = DateTime.MinValue;
        private static RECT? _reopenPreviewFrom;

        // A window was closed from its preview, and the tab that stood for it has been replaced by this one: show the preview again
        // for the windows that are left.
        private void ReopenPreviewAfterClose()
        {
            if (_reopenPreviewApp == null || DateTime.UtcNow > _reopenPreviewUntil || Window == null ||
                TaskOpenOrderComparer.AppKey(Window) != _reopenPreviewApp || !Settings.Instance.ShowTaskThumbnails)
            {
                return;
            }

            _reopenPreviewApp = null;
            RECT? from = _reopenPreviewFrom;
            _reopenPreviewFrom = null;

            // Shown at once (not faded in), and slid from where the old tab's preview was.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                OpenPreview(true, true);
                _previewClicked = _reopenPreviewClicked;
                _previewKeepWhilePointerIn = _reopenPreviewClicked ? from : null;

                if (from != null)
                {
                    Dispatcher.BeginInvoke(new Action(() => SlidePreviewFrom(from.Value, true)), DispatcherPriority.Loaded);
                }
            }), DispatcherPriority.Loaded);
        }

        // ---- The windows of a tab come and go while its preview is open ----
        // A window that is closed has its block fade away, and the blocks that are left glide together as the frame closes in round them; a
        // window that is opened has the frame open out, the blocks glide apart, and its block fade in. The motion is all WPF's, in the window of the
        // preview, from one clock - a layered window like this one is handed to the screen at about half its rate, and every beat of anything else
        // moving against it (the pictures the system draws, which have a beat of their own) showed as unevenness. So while the blocks move, their
        // pictures are stills (see TaskThumbnail.Freeze) that WPF moves with them, and the system's pictures are put back when they are at rest.
        private static readonly TimeSpan PreviewItemFade = TimeSpan.FromMilliseconds(110);

        // How long a still has to be on the screen, under the system's picture, before that is taken away (or there is a frame with no picture).
        private static readonly TimeSpan PreviewStillWait = TimeSpan.FromMilliseconds(30);

        private Action _previewAfterStills;

        // The pictures of a preview are the system's, live, all through the motion of a change (a window that is closed, one that comes): no copy of them
        // is taken and swapped for the live ones at the end, which was a flicker. RETROBAR_PREVIEW_CAPTURE=1 brings back the copies (and the window of
        // its own that draws the motion, see TryOverlay).
        private static readonly TimeSpan PreviewChangeSlide = TimeSpan.FromMilliseconds(220);
        private static readonly TimeSpan PreviewCloseFade = TimeSpan.FromMilliseconds(90);
        private HorizontalAlignment? _previewFrameAlignment;

        // The window of a preview that was held at its widest (see ChangePreview) is given its own size again, and its frame its place.
        private void ReleasePreviewHold(ToolTip tip)
        {
            if (_previewFrameAlignment is not HorizontalAlignment alignment)
            {
                return;
            }

            _previewFrameAlignment = null;
            Grid root = Descendants<Grid>(tip).FirstOrDefault(g => g.Name == "PreviewRoot");
            ContentControl frame = root == null ? null : Descendants<ContentControl>(root).FirstOrDefault(c => c.Tag as string == "PreviewPopup");
            if (frame != null)
            {
                frame.ClearValue(FrameworkElement.WidthProperty);
                frame.HorizontalAlignment = alignment;
            }

            root?.ClearValue(FrameworkElement.MinWidthProperty);
        }

        // A window that is asked to close, with live pictures: its block fades away where it is, and when it has, the window is asked to close (one
        // that is closing dims its picture, which the preview shows) and the others glide over, all at once, not when the window has gone.
        private bool LiveRemove(ApplicationWindow window, Action sendClose)
        {
            if (AppButton.ToolTip is not ToolTip { IsOpen: true } || _previewFadingOut)
            {
                return false;
            }

            FlushPreviewStills();
            FinishPreviewMotion();
            ContentPresenter container = PreviewContainer(window);
            void Remove()
            {
                sendClose();
                ChangePreview(() => PreviewWindows.Remove(window), null, AppButton.ToolTip is ToolTip { IsOpen: true } && !_previewFadingOut, true);
            }

            if (container == null)
            {
                Remove();
                return true;
            }

            container.IsHitTestVisible = false;
            RunPreviewMotion(PreviewCloseFade, null, progress => container.Opacity = 1 - progress, Remove);
            return true;
        }

        private static readonly bool LivePreviewPictures = Environment.GetEnvironmentVariable("RETROBAR_PREVIEW_CAPTURE") != "1";

        // The motion of the blocks is by default the overlay's (its own window and thread, paced to the screen's refresh) with the system's live pictures
        // in it, not copies: WPF hands a see-through window to the screen unevenly. RETROBAR_PREVIEW_INWINDOW=1 has it done in the preview's own window.
        private static readonly bool InWindowMotion = Environment.GetEnvironmentVariable("RETROBAR_PREVIEW_INWINDOW") == "1";

        // Takes a still of every picture, and when they are on the screen takes the system's pictures away and does next.
        private void ShowStillsThen(Action next)
        {
            FlushPreviewStills();
            if (LivePreviewPictures)
            {
                // (No copy of the pictures: they stay the system's own, live, and follow the blocks as they move.)
                next();
                return;
            }

            List<TaskThumbnail> stills = AppButton.ToolTip is ToolTip tip
                ? Descendants<TaskThumbnail>(tip).Where(t => t.Freeze()).ToList()
                : new List<TaskThumbnail>();

            var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = PreviewStillWait };
            bool done = false;
            Action run = () =>
            {
                if (done)
                {
                    return;
                }

                done = true;
                timer.Stop();
                _previewAfterStills = null;
                foreach (TaskThumbnail still in stills)
                {
                    still.HideLive();
                }

                next();
            };
            _previewAfterStills = run;
            timer.Tick += (s, e) => run();
            timer.Start();
        }

        // What waits for the stills is done at once (a change came before they were on the screen).
        private void FlushPreviewStills()
        {
            Action run = _previewAfterStills;
            _previewAfterStills = null;
            run?.Invoke();
        }

        private void ThawPreviewPictures(double stillMilliseconds = 50)
        {
            if (AppButton.ToolTip is ToolTip tip)
            {
                foreach (TaskThumbnail thumbnail in Descendants<TaskThumbnail>(tip))
                {
                    thumbnail.Thaw(stillMilliseconds);
                }
            }
        }

        // Whether a window that was asked to close is going: true once it is hidden or gone, false when a prompt is up (the window is disabled
        // while it waits for the answer, or has a window of its own over it), null while it is not known.
        private static bool? ClosingWindowState(ApplicationWindow window)
        {
            IntPtr handle = window.Handle;
            if (handle == IntPtr.Zero || !IsWindow(handle) || !IsWindowVisible(handle))
            {
                return true;
            }

            if (!IsWindowEnabled(handle) || GetLastActivePopup(handle) != handle)
            {
                return false;
            }

            return null;
        }

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetLastActivePopup(IntPtr hWnd);

        // A window whose block was taken out when it was asked to close, and which is still there (it asked to save something, say): its block is put back.
        private void RestoreClosingWindow(ApplicationWindow window)
        {
            int inGroup = -1;
            for (int i = 0; i < GroupWindows.Count; i++)
            {
                if (ReferenceEquals(GroupWindows[i], window))
                {
                    inGroup = i;
                    break;
                }
            }

            if (inGroup < 0 || PreviewWindows.Contains(window))
            {
                return;
            }

            int at = PreviewWindows.Count;
            for (int i = inGroup + 1; i < GroupWindows.Count; i++)
            {
                int index = PreviewWindows.IndexOf(GroupWindows[i]);
                if (index >= 0)
                {
                    at = index;
                    break;
                }
            }

            ChangePreview(() => PreviewWindows.Insert(at, window), window, AppButton.ToolTip is ToolTip { IsOpen: true } && !_previewFadingOut);
        }

        private void MirrorGroupToPreview(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            bool open = AppButton.ToolTip is ToolTip { IsOpen: true } && !_previewFadingOut;

            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add && e.NewItems is { Count: 1 } && e.NewItems[0] is ApplicationWindow added &&
                !PreviewWindows.Contains(added))
            {
                // Before the window that follows it in the tab (one that is only fading away is not in the tab any more, and is passed).
                int at = PreviewWindows.Count;
                for (int i = e.NewStartingIndex + 1; i < GroupWindows.Count; i++)
                {
                    int index = PreviewWindows.IndexOf(GroupWindows[i]);
                    if (index >= 0)
                    {
                        at = index;
                        break;
                    }
                }

                ChangePreview(() => PreviewWindows.Insert(at, added), added, open);
                return;
            }

            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove && e.OldItems is { Count: 1 } && e.OldItems[0] is ApplicationWindow gone)
            {
                    if (!PreviewWindows.Contains(gone))
                {
                    // (Its block went when it was asked to close, see where the close button is pressed.)
                    return;
                }

                if (!open)
                {
                    FlushPreviewStills();
                    FinishPreviewMotion();
                    PreviewWindows.Remove(gone);
                    return;
                }

                // Its block fades away where it is; then it is taken out and the others glide over.
                FlushPreviewStills();
                FinishPreviewMotion();
                if (TryOverlay(() => PreviewWindows.Remove(gone), null, gone))
                {
                    return;
                }

                ContentPresenter container = PreviewContainer(gone);
                if (container == null)
                {
                    ChangePreview(() => PreviewWindows.Remove(gone), null, true);
                    return;
                }

                container.IsHitTestVisible = false;
                ShowStillsThen(() => RunPreviewMotion(PreviewItemFade, null, progress => container.Opacity = 1 - progress, () =>
                    ChangePreview(() => PreviewWindows.Remove(gone), null, AppButton.ToolTip is ToolTip { IsOpen: true } && !_previewFadingOut, true)));
                return;
            }

            // Anything else (a move, a reset): the preview shows the tab as it is now.
            FlushPreviewStills();
            FinishPreviewMotion();
            PreviewWindows.Clear();
            foreach (ApplicationWindow window in GroupWindows)
            {
                PreviewWindows.Add(window);
            }
        }

        // One motion at a time, from the screen's frames (CompositionTarget.Rendering): frame gets the eased progress, from 0 to 1.
        private Action<double> _previewMotionFrame;
        private Action _previewMotionDone;
        private IEasingFunction _previewMotionEase;
        private System.Diagnostics.Stopwatch _previewMotionClock;
        private TimeSpan _previewMotionTime;
        private EventHandler _previewMotionHandler;

        // WPF takes the screen's frames for CompositionTarget.Rendering at 60 a second unless an animation is running that asks for more (see
        // AnimationFrameRate): the motion is moved by the clock of its own, so a running animation that nothing is seen of keeps the frames at the
        // screen's rate.
        private System.Windows.Media.TranslateTransform _previewMotionPump;
        private List<double> _previewMotionTicks;
        private readonly List<double> _previewMotionWork = new();
        private readonly List<string> _previewMotionJobs = new();
        private System.Windows.Threading.DispatcherHookEventHandler _jobStarted, _jobCompleted;

        private void RunPreviewMotion(TimeSpan time, IEasingFunction ease, Action<double> frame, Action done)
        {
            FinishPreviewMotion();
            _previewMotionFrame = frame;
            _previewMotionDone = done;
            _previewMotionEase = ease;
            _previewMotionTime = time;
            _previewMotionClock = System.Diagnostics.Stopwatch.StartNew();
            _previewMotionPump = new System.Windows.Media.TranslateTransform();
            _previewMotionPump.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, new DoubleAnimation(0, 1, time + TimeSpan.FromMilliseconds(100)));
            PreviewGlow(false);
            frame(0);
            _previewMotionTicks = System.IO.File.Exists(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "retrobar_motion.enable")) ? new List<double>() : null;
            _previewMotionWork.Clear();
            _previewMotionJobs.Clear();
            if (_previewMotionTicks != null)
            {
                // Measuring: how long each job of the UI thread takes while the motion runs (the priority it had, and when).
                var jobClock = _previewMotionClock;
                long started = 0;
                Dispatcher.Hooks.OperationStarted += _jobStarted = (s, e) => started = System.Diagnostics.Stopwatch.GetTimestamp();
                Dispatcher.Hooks.OperationCompleted += _jobCompleted = (s, e) =>
                {
                    double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    if (ms >= 1.5 && _previewMotionClock != null)
                    {
                        _previewMotionJobs.Add($"{jobClock.Elapsed.TotalMilliseconds:F0}ms {e.Operation.Priority}={ms:F1}");
                    }
                };
            }

            _previewMotionHandler = (s, args) =>
            {
                double startedAt = _previewMotionClock.Elapsed.TotalMilliseconds;
                double raw = Math.Clamp(startedAt / _previewMotionTime.TotalMilliseconds, 0, 1);
                _previewMotionFrame(_previewMotionEase == null ? raw : _previewMotionEase.Ease(raw));
                if (_previewMotionTicks != null)
                {
                    _previewMotionTicks.Add(startedAt);
                    _previewMotionWork.Add(_previewMotionClock.Elapsed.TotalMilliseconds - startedAt);
                }
                if (raw >= 1)
                {
                    FinishPreviewMotion();
                }
            };
            CompositionTarget.Rendering += _previewMotionHandler;
        }

        // Ends the motion where it ends (the last frame, then done), at once if it is still going.
        private void FinishPreviewMotion()
        {
            FinishOverlay();
            if (_previewMotionHandler == null)
            {
                return;
            }

            CompositionTarget.Rendering -= _previewMotionHandler;
            _previewMotionHandler = null;
            _previewMotionPump?.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null);
            _previewMotionPump = null;
            if (_previewMotionTicks != null)
            {
                try
                {
                    Dispatcher.Hooks.OperationStarted -= _jobStarted;
                    Dispatcher.Hooks.OperationCompleted -= _jobCompleted;
                    System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "retrobar_motion.log"),
                        "  jobs>=1.5ms: " + string.Join(" | ", _previewMotionJobs) + Environment.NewLine);
                    var ticks = _previewMotionTicks;
                    System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "retrobar_motion.log"),
                        "motion " + _previewMotionTime.TotalMilliseconds + "ms ticks=" + ticks.Count + " at " + string.Join(" ", ticks.Select((t, i) => t.ToString("F1") + "/" + (i < _previewMotionWork.Count ? _previewMotionWork[i].ToString("F1") : "?"))) + Environment.NewLine);
                }
                catch
                {
                }

                _previewMotionTicks = null;
            }

            Action<double> frame = _previewMotionFrame;
            Action done = _previewMotionDone;
            _previewMotionFrame = null;
            _previewMotionDone = null;
            frame?.Invoke(1);
            PreviewGlow(true);
            done?.Invoke();
        }

        // The X of each block's close button is the picture for the monitor's scale, put in when the preview opens (see ScaleCloseGlyphToPixels): the
        // blocks that were there are given theirs again after a change, and a block that came after the preview opened is given its first.
        private void FitPreviewCloseButtons()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (AppButton.ToolTip is ToolTip { IsOpen: true } tip && PresentationSource.FromVisual(tip) is HwndSource source)
                {
                    ScaleCloseGlyphToPixels(tip, source);
                }
            }), DispatcherPriority.Loaded);
        }

        // The soft dark glow behind the text of the previews (PopupContentShadow, an effect on the whole line of them) is drawn again, in software,
        // every frame that anything in the line changes. It is off while the blocks move.
        private int _previewItemAnimations;
        private ItemsControl _previewItemsWithoutGlow;

        private void PreviewGlow(bool on)
        {
            if (on)
            {
                if (--_previewItemAnimations > 0)
                {
                    return;
                }

                _previewItemAnimations = 0;
                _previewItemsWithoutGlow?.SetResourceReference(UIElement.EffectProperty, "PopupContentShadow");
                _previewItemsWithoutGlow = null;
                return;
            }

            if (_previewItemAnimations++ > 0 || AppButton.ToolTip is not ToolTip tip)
            {
                return;
            }

            _previewItemsWithoutGlow = Descendants<ItemsControl>(tip).FirstOrDefault(c => c.Name == "PreviewItems");
            if (_previewItemsWithoutGlow != null)
            {
                _previewItemsWithoutGlow.Effect = null;
            }
        }

        private bool PreviewVertical => Settings.Instance.Edge is ManagedShell.AppBar.AppBarEdge.Left or ManagedShell.AppBar.AppBarEdge.Right;

        private static ContentPresenter ContainerOf(FrameworkElement root)
        {
            for (DependencyObject parent = root; parent != null; parent = VisualTreeHelper.GetParent(parent))
            {
                if (parent is ContentPresenter presenter)
                {
                    return presenter;
                }
            }

            return null;
        }

        private ContentPresenter PreviewContainer(ApplicationWindow window)
        {
            if (AppButton.ToolTip is not ToolTip tip || !tip.IsOpen)
            {
                return null;
            }

            PreviewItem item = GetPreviewItems(tip).FirstOrDefault(i => ReferenceEquals(i.Window, window));
            return item == null ? null : ContainerOf(item.Root);
        }

        // Where each block is along the line of them (the place it is laid out at, not where a transform has moved it).
        private Dictionary<ApplicationWindow, double> PreviewPositions(ToolTip tip, ItemsControl items)
        {
            var positions = new Dictionary<ApplicationWindow, double>();
            foreach (PreviewItem item in GetPreviewItems(tip))
            {
                ContentPresenter container = ContainerOf(item.Root);
                if (container != null)
                {
                    Point at = container.TranslatePoint(new Point(), items);
                    positions[item.Window] = PreviewVertical ? at.Y : at.X;
                }
            }

            return positions;
        }

        // Makes the change to the list of windows. The window of the preview is held at the size it has (or is to have, if that is more) while the
        // frame in it closes in or opens out about its middle - the middle the window is centered on, so the frame stays over the tab - and is
        // neither resized nor moved on any frame; its size and place are put right in one step when the motion is over. The blocks that stay
        // glide from where they were along the line; the block of a window that came fades in once they are in place. On a bar at the side the
        // change is made at once. (stillsShown: the stills are up already, the block of a window that went has faded away.)
        private void ChangePreview(Action change, ApplicationWindow entering, bool animate, bool stillsShown = false)
        {
            FlushPreviewStills();
            FinishPreviewMotion();
            ToolTip tip = AppButton.ToolTip as ToolTip;
            Grid root = tip == null || !animate || PreviewVertical ? null : Descendants<Grid>(tip).FirstOrDefault(g => g.Name == "PreviewRoot");
            ContentControl frame = root == null ? null : Descendants<ContentControl>(root).FirstOrDefault(c => c.Tag as string == "PreviewPopup");
            ItemsControl items = frame == null ? null : Descendants<ItemsControl>(frame).FirstOrDefault(c => c.Name == "PreviewItems");
            if (items == null || root.ActualWidth <= 0 || frame.ActualWidth <= 0)
            {
                change();
                if (stillsShown)
                {
                    root?.UpdateLayout();
                    ThawPreviewPictures();
                }

                FitPreviewCloseButtons();
                return;
            }

            if (!stillsShown)
            {
                if (TryOverlay(change, entering, null))
                {
                    return;
                }

                ShowStillsThen(() => ChangePreview(change, entering, animate, true));
                return;
            }

            double frameBefore = frame.ActualWidth, rootBefore = root.ActualWidth;
            Dictionary<ApplicationWindow, double> before = PreviewPositions(tip, items);
            HorizontalAlignment alignment = _previewFrameAlignment ??= frame.HorizontalAlignment;

            // The window keeps its size, and the frame is centered in it, while the list changes.
            root.MinWidth = rootBefore;
            frame.HorizontalAlignment = HorizontalAlignment.Center;
            change();
            root.UpdateLayout();

            double frameAfter = frame.ActualWidth, rootAfter = root.ActualWidth;
            Dictionary<ApplicationWindow, double> after = PreviewPositions(tip, items);

            // The window is as wide as the widest of what it was and what it is to be, until the motion is over; the frame is as wide as it was.
            root.MinWidth = Math.Max(rootBefore, rootAfter);
            frame.Width = frameBefore;
            root.UpdateLayout();

            var moving = new List<(TranslateTransform Shift, double From)>();
            ContentPresenter coming = null;
            foreach (PreviewItem item in GetPreviewItems(tip))
            {
                ContentPresenter container = ContainerOf(item.Root);
                if (container == null || !after.TryGetValue(item.Window, out double place))
                {
                    continue;
                }

                container.RenderTransform = null;
                container.Opacity = 1;
                if (ReferenceEquals(item.Window, entering))
                {
                    // (Not seen until the others are in place.)
                    container.Opacity = 0;
                    container.IsHitTestVisible = false;
                    coming = container;
                    continue;
                }

                double from = before.TryGetValue(item.Window, out double was) ? was - place : 0;
                if (Math.Abs(from) < 0.5)
                {
                    continue;
                }

                var shift = new TranslateTransform();
                container.RenderTransform = shift;
                moving.Add((shift, from));
            }

            // The blur stays at the smaller of the two frames, made once (see PopupBlur.Hold).
            PopupShadow shadow = Descendants<PopupShadow>(root).FirstOrDefault();
            shadow?.HoldBlur(Math.Max(0, frameBefore - frameAfter) / 2);

            RunPreviewMotion(LivePreviewPictures ? PreviewChangeSlide : PreviewSlideIn, new CubicEase { EasingMode = EasingMode.EaseOut }, progress =>
            {
                double remaining = 1 - progress;
                frame.Width = frameBefore + (frameAfter - frameBefore) * progress;
                foreach (var m in moving)
                {
                    m.Shift.X = m.From * remaining;
                }
            }, () =>
            {
                foreach (PreviewItem item in GetPreviewItems(tip))
                {
                    ContentPresenter container = ContainerOf(item.Root);
                    if (container != null && container != coming)
                    {
                        container.RenderTransform = null;
                        container.Opacity = 1;
                        container.IsHitTestVisible = true;
                    }
                }

                frame.ClearValue(FrameworkElement.WidthProperty);
                if (!LivePreviewPictures)
                {
                    frame.HorizontalAlignment = alignment;
                    root.ClearValue(FrameworkElement.MinWidthProperty);
                }

                // (With live pictures the window is not made smaller, nor the frame moved in it, until the preview is closed: the system's pictures are
                // placed by the window's place and size, and with a window that changed at one moment and the pictures at another, they were seen for a
                // frame where the window had been, shifted to the side. The frame is centered in the window, as it was all through the motion, so
                // nothing is to be seen of it.)
                root.UpdateLayout();
                shadow?.ReleaseBlur();
                FitPreviewCloseButtons();

                // The window has its size and place when the system's pictures are put back (they are placed by it).
                var settle = new DispatcherTimer(DispatcherPriority.Render) { Interval = LivePreviewPictures ? TimeSpan.FromMilliseconds(1) : PreviewStillWait };
                settle.Tick += (s, e) =>
                {
                    settle.Stop();
                    ThawPreviewPictures();
                    if (coming != null)
                    {
                        RunPreviewMotion(PreviewItemFade, null, progress => coming.Opacity = progress, () =>
                        {
                            coming.Opacity = 1;
                            coming.IsHitTestVisible = true;
                        });
                    }
                };
                settle.Start();
            });
        }

        // Moves the preview from where it was (a screen rectangle) to where it is now, over the preview's slide time. A preview
        // that has only just opened is slow to reach the screen with software rendering, so its slide waits for that.
        private void SlidePreviewFrom(RECT before, bool justOpened)
        {
            if (AppButton.ToolTip is not ToolTip tip || !tip.IsOpen || _previewFadingOut ||
                PresentationSource.FromVisual(tip) is not HwndSource source || !GetWindowRect(source.Handle, out RECT now))
            {
                return;
            }

            double startDelay = justOpened && Settings.Instance.UseSoftwareRendering ? 70 : 0;
            int dx = before.Left - now.Left;
            int dy = before.Top - now.Top;
            if (dx == 0 && dy == 0)
            {
                return;
            }

            IntPtr handle = source.Handle;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(8) };

            void Place(double progress)
            {
                double remaining = 1 - ease.Ease(progress);
                SetWindowPos(handle, IntPtr.Zero, now.Left + (int)Math.Round(dx * remaining), now.Top + (int)Math.Round(dy * remaining), 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
            }

            Place(0);
            timer.Tick += (s, args) =>
            {
                double progress = Math.Clamp((clock.Elapsed.TotalMilliseconds - startDelay) / PreviewSlideIn.TotalMilliseconds, 0, 1);
                Place(progress);
                if (progress >= 1 || !tip.IsOpen)
                {
                    timer.Stop();
                }
            };
            timer.Start();
        }

        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        private bool ShowsGroupPreviewOnClick => Settings.Instance.ShowTaskThumbnails && GroupWindows.Count > 1;

        // Clicking a tab that stands for several windows shows their previews straight away (instead of
        // jumping to one of them) - pick the one wanted from there.
        private void ShowGroupPreview()
        {
            _previewShowTimer?.Stop();

            if (AppButton.ToolTip is ToolTip tip && (!tip.IsOpen || _previewFadingOut))
            {
                OpenPreview();
            }
        }

        private void PreviewSettings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Settings.ShowTaskThumbnails))
            {
                UpdatePreviewToolTipService();
            }
        }

        // With thumbnails on, this class opens/closes the tooltip itself, so the tooltip service must
        // not also do it; with them off the plain title tooltip is left entirely to the service.
        private void UpdatePreviewToolTipService()
        {
            bool previews = Settings.Instance.ShowTaskThumbnails;
            ToolTipService.SetIsEnabled(AppButton, !previews);

            if (!previews)
            {
                ClosePreview(false);
            }
        }

        private void StartPreviewShowTimer()
        {
            if (!Settings.Instance.ShowTaskThumbnails || AppButton.ToolTip is not ToolTip tip || (tip.IsOpen && !_previewFadingOut))
            {
                return;
            }

            if (_previewShowTimer == null)
            {
                _previewShowTimer = new DispatcherTimer();
                _previewShowTimer.Tick += (s, e) =>
                {
                    _previewShowTimer.Stop();
                    OpenPreview();
                };
            }

            // Already counting down (moving over the tab raises this again and again): let it.
            if (!_previewShowTimer.IsEnabled)
            {
                _previewShowTimer.Interval = PreviewShowDelay;
                _previewShowTimer.Start();
            }
        }

        private void OpenPreview(bool force = false, bool instant = false)
        {
            if ((!force && !IsPointerOverTab()) || AppButton.ToolTip is not ToolTip tip || AppButton.ContextMenu?.IsOpen == true)
            {
                return;
            }

            RefreshGroup();

            if (_previewOwner != null && !ReferenceEquals(_previewOwner, this))
            {
                _previewOwner.ClosePreview();
            }

            FinishOverlay();
            _previewOwner = this;
            tip.PlacementTarget = AppButton;

            // The popup's own built-in fade is off: it only animates the WPF part of the preview (frame,
            // title, close button) while the thumbnail inside is drawn by DWM and would pop in at full
            // strength. Instead the whole tooltip's Opacity is animated here, and TaskThumbnail passes that
            // opacity on to DWM every frame, so frame and thumbnail fade together.
            if (tip.Parent is System.Windows.Controls.Primitives.Popup existingPopup)
            {
                existingPopup.PopupAnimation = System.Windows.Controls.Primitives.PopupAnimation.None;
            }

            // Start (or resume, if it was still fading out) from the current opacity.
            (DependencyProperty slideAxis, double slideStart) = PreviewSlideAxis();
            double startOpacity = instant ? 1 : tip.IsOpen ? tip.Opacity : 0;
            double startOffset = instant ? 0 : tip.IsOpen ? (double)tip.GetValue(slideAxis) : slideStart;
            _previewFadingOut = false;
            tip.BeginAnimation(UIElement.OpacityProperty, null);
            ClearPreviewSlide(tip);
            tip.Opacity = startOpacity;
            SetPreviewKeepOpen(tip, true);
            if (!tip.IsOpen)
            {
                _previewOpenedAt = Environment.TickCount64;
            }

            tip.IsOpen = true;

            if (tip.Parent is System.Windows.Controls.Primitives.Popup openedPopup)
            {
                openedPopup.PopupAnimation = System.Windows.Controls.Primitives.PopupAnimation.None;
            }

            tip.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(startOpacity, 1, PreviewFadeIn)
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            });
            tip.BeginAnimation(slideAxis, new DoubleAnimation
            {
                From = startOffset,
                Duration = new Duration(PreviewSlideIn),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
            _previewOutsideSince = null;
            _previewHoverSince = null;

            // Hooked up once the preview has actually loaded: its window doesn't exist before that,
            // and forcing the template to be built any earlier (ApplyTemplate before the tooltip is
            // open) creates the thumbnail before it has its data context, so it shows nothing.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (tip.IsOpen)
                {
                    HookPreviewWindow(tip);
                }
            }));

            if (_previewPollTimer == null)
            {
                _previewPollTimer = new DispatcherTimer { Interval = PreviewPollInterval };
                _previewPollTimer.Tick += PreviewPollTimer_Tick;
            }

            _previewPollTimer.Start();
        }

        // The keys (not the mouse buttons) that were down at the last poll: a key already held when the preview came up does not count, and
        // one held on does not count again.
        private readonly bool[] _previewKeysDown = new bool[256];
        private bool _previewKeysKnown;

        private bool AnyKeyPressedSinceLastPoll()
        {
            bool pressed = false;
            for (int key = 8; key < 255; key++)
            {
                bool down = (GetAsyncKeyState(key) & 0x8000) != 0;
                if (down && !_previewKeysDown[key] && _previewKeysKnown)
                {
                    pressed = true;
                }

                _previewKeysDown[key] = down;
            }

            _previewKeysKnown = true;
            return pressed;
        }

        private ApplicationWindow _dragActivatedWindow;

        private void PreviewPollTimer_Tick(object sender, EventArgs e)
        {
            if (AppButton.ToolTip is not ToolTip tip || !tip.IsOpen)
            {
                StopPeek();
                _previewPollTimer?.Stop();
                return;
            }

            // A key pressed (anywhere: the app is being used, not looked at) takes the preview away.
            if (AnyKeyPressedSinceLastPoll())
            {
                ClosePreview();
                return;
            }

            CloseWindowMenuOnOutsideClick();

            bool overPreview = IsPointerOverPopup(tip);
            List<PreviewItem> items = GetPreviewItems(tip);
            (PreviewItem hovered, PreviewHit hit) = overPreview ? HitTestPointer(tip, items) : (null, PreviewHit.Body);

            // The preview under the pointer is highlighted, and the close button shows hot/pressed when the
            // pointer is on it; the close buttons are always visible while the preview is open.
            UpdatePreviewItemStates(items, overPreview ? hovered : null, hit);

            // Peek at the window once the pointer has rested on its preview (not just the tab), and
            // stop as soon as it leaves the preview again or moves on to another window's.
            if (overPreview)
            {
                ApplicationWindow target = hovered?.Window ?? Window;

                if (hit == PreviewHit.Close)
                {
                    // Pointing at a close button is not asking for a look at the window: no peek, and none started when it
                    // moves off the button until it has rested on the preview again.
                    StopPeek();
                    _previewHoverTarget = target;
                    _previewHoverSince = DateTime.UtcNow;
                }
                else if (!ReferenceEquals(_previewHoverTarget, target))
                {
                    StopPeek();
                    _previewHoverTarget = target;
                    _previewHoverSince = DateTime.UtcNow;
                    _dragActivatedWindow = null;
                }
                else if ((GetAsyncKeyState(0x01) & 0x8000) != 0 && !ReferenceEquals(_dragActivatedWindow, target) &&
                         _previewHoverSince.HasValue && DateTime.UtcNow - _previewHoverSince.Value >= SystemParameters.MouseHoverTime)
                {
                    // Something is being dragged (the button is down) and has rested on this window's preview: the window is brought up, as a
                    // dragged file does to a tab of one window, so the file can be dropped on it.
                    _dragActivatedWindow = target;
                    target.BringToFront();
                }
                else if (!_isPeekingAtWindow && _windowMenu?.IsOpen != true && _previewHoverSince.HasValue && DateTime.UtcNow - _previewHoverSince.Value >= PeekDelay)
                {
                    StartPeek(target);
                }
            }
            else
            {
                _previewHoverSince = null;
                _previewHoverTarget = null;
                _previewPressedWindow = null;
                _previewPressedHit = PreviewHit.Body;
                StopPeek();
            }

            // After a window was closed from the preview the others are re-centered, and the pointer is then often off the preview for
            // a moment: it is given a little longer before the preview goes.
            if (_previewKeepWhilePointerIn is RECT keep)
            {
                if (GetCursorPos(out POINT pointer) && pointer.X >= keep.Left && pointer.X < keep.Right && pointer.Y >= keep.Top && pointer.Y < keep.Bottom)
                {
                    _previewOutsideSince = null;
                    return;
                }

                _previewKeepWhilePointerIn = null;
            }

            if (IsPointerOverTab() || overPreview || _windowMenu?.IsOpen == true || DateTime.UtcNow < _previewKeepUntil)
            {
                _previewOutsideSince = null;
                return;
            }

            _previewOutsideSince ??= DateTime.UtcNow;

            if (DateTime.UtcNow - _previewOutsideSince.Value >= PreviewCloseGrace)
            {
                ClosePreview();
            }
        }

        private static void SetPreviewKeepOpen(ToolTip tip, bool keepOpen)
        {
            if (tip is PreviewToolTip preview)
            {
                preview.KeepOpen = keepOpen;
            }
        }

        // animate: fade out (the normal case); false closes at once (tab unloaded, thumbnails turned off).
        private void ClosePreview(bool animate = true)
        {
            FinishOverlay();
            CloseWindowMenu(animate);
            _previewShowTimer?.Stop();
            _previewPollTimer?.Stop();
            _previewKeepWhilePointerIn = null;
            _previewClicked = false;
            _dragActivatedWindow = null;
            _previewKeysKnown = false;
            _previewOutsideSince = null;
            _previewHoverSince = null;
            _previewHoverTarget = null;
            _previewPressedWindow = null;
            _previewPressedHit = PreviewHit.Body;
            StopPeek();
            UnhookPreviewWindow();

            if (ReferenceEquals(_previewOwner, this))
            {
                _previewOwner = null;
            }

            ClearStaleHover();

            if (AppButton.ToolTip is ToolTip tip && tip.IsOpen)
            {
                FadeOutPreview(tip, animate);
            }
        }

        private void FadeOutPreview(ToolTip tip, bool animate)
        {
            if (!animate || !AppButton.IsLoaded)
            {
                _previewFadingOut = false;
                tip.BeginAnimation(UIElement.OpacityProperty, null);
                ClearPreviewSlide(tip);
                SetPreviewKeepOpen(tip, false);
                tip.IsOpen = false;
                ReleasePreviewHold(tip);
                return;
            }

            if (_previewFadingOut)
            {
                return;
            }

            _previewFadingOut = true;

            (DependencyProperty slideAxis, double slideEnd) = PreviewSlideAxis();
            tip.BeginAnimation(slideAxis, new DoubleAnimation
            {
                From = (double)tip.GetValue(slideAxis),
                To = slideEnd,
                Duration = new Duration(PreviewFadeOut),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
            });

            var fade = new DoubleAnimation(tip.Opacity, 0, PreviewFadeOut)
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
            };
            fade.Completed += (sender, args) =>
            {
                // Only if it wasn't reopened (or closed some other way) while fading.
                if (_previewFadingOut)
                {
                    _previewFadingOut = false;
                    tip.BeginAnimation(UIElement.OpacityProperty, null);
                    ClearPreviewSlide(tip);
                    SetPreviewKeepOpen(tip, false);
                    tip.IsOpen = false;
                    ReleasePreviewHold(tip);
                }
            };
            tip.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        #region Preview window mouse handling

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WM_MOUSEMOVE = 0x0200;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_LBUTTONUP = 0x0202;
        private const int WM_RBUTTONUP = 0x0205;

        private enum CloseButtonState
        {
            Normal,
            Hot,
            Pressed,
        }

        // WPF creates a tooltip's window click-through (WS_EX_TRANSPARENT), so mouse input falls
        // straight through it to whatever is underneath. Clear the flag so the window receives mouse
        // messages, and listen to them directly.
        private void HookPreviewWindow(ToolTip tip)
        {
            if (PresentationSource.FromVisual(tip) is not HwndSource source)
            {
                return;
            }

            int style = GetWindowLong32(source.Handle, GWL_EXSTYLE);
            if ((style & WS_EX_TRANSPARENT) != 0)
            {
                SetWindowLong32(source.Handle, GWL_EXSTYLE, style & ~WS_EX_TRANSPARENT);
            }

            // A peek hides every window except the one being peeked at - including this popup, unless it
            // opts out, which this does.
            int exclude = 1;
            DwmSetWindowAttribute(source.Handle, DWMWA_EXCLUDED_FROM_PEEK, ref exclude, sizeof(int));

            ScaleCloseGlyphToPixels(tip, source);

            if (!ReferenceEquals(_previewSource, source))
            {
                UnhookPreviewWindow();
                _previewSource = source;
                _previewSource.AddHook(PreviewWndProc);
            }
        }

        private void UnhookPreviewWindow()
        {
            _previewSource?.RemoveHook(PreviewWndProc);
            _previewSource = null;
        }

        // What the pointer is on within a window's preview.
        private enum PreviewHit
        {
            Body,
            Close,
        }

        // One window in the preview: its block of title row + thumbnail (see the DataTemplate in TaskButton.xaml).
        private sealed class PreviewItem
        {
            public FrameworkElement Root;
            public ApplicationWindow Window;
            public Button CloseButton;
            public Border Hover;
        }

        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            int count = VisualTreeHelper.GetChildrenCount(root);

            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);

                if (child is T match)
                {
                    yield return match;
                }

                foreach (T nested in Descendants<T>(child))
                {
                    yield return nested;
                }
            }
        }

        private static List<PreviewItem> GetPreviewItems(ToolTip tip)
        {
            var items = new List<PreviewItem>();

            foreach (FrameworkElement root in Descendants<FrameworkElement>(tip))
            {
                if (root.Name != "PreviewItem" || root.DataContext is not ApplicationWindow window)
                {
                    continue;
                }

                items.Add(new PreviewItem
                {
                    Root = root,
                    Window = window,
                    CloseButton = Descendants<Button>(root).FirstOrDefault(b => b.Name == "PreviewCloseButton"),
                    Hover = Descendants<Border>(root).FirstOrDefault(b => b.Name == "PreviewHover"),
                });
            }

            return items;
        }

        // Which window's preview the pointer is on, and which part of it. x/y are the client pixels of the
        // preview's window; a pointer in the frame around the previews (or the gap between them) counts as
        // the nearest one.
        private static (PreviewItem Item, PreviewHit Hit) HitTestAt(ToolTip tip, List<PreviewItem> items, int x, int y)
        {
            if (items.Count == 0 ||
                PresentationSource.FromVisual(tip) is not HwndSource source || source.RootVisual is not Visual root)
            {
                return (null, PreviewHit.Body);
            }

            try
            {
                Matrix fromDevice = source.CompositionTarget.TransformFromDevice;
                Point pointer = fromDevice.Transform(new Point(x, y));

                PreviewItem best = null;
                double bestDistance = double.MaxValue;

                foreach (PreviewItem item in items)
                {
                    Rect bounds = item.Root.TransformToAncestor(root).TransformBounds(new Rect(0, 0, item.Root.ActualWidth, item.Root.ActualHeight));
                    double dx = Math.Max(0, Math.Max(bounds.Left - pointer.X, pointer.X - bounds.Right));
                    double dy = Math.Max(0, Math.Max(bounds.Top - pointer.Y, pointer.Y - bounds.Bottom));
                    double distance = Math.Sqrt(dx * dx + dy * dy);

                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = item;
                    }
                }

                if (best?.CloseButton != null && best.CloseButton.IsVisible && best.CloseButton.ActualWidth > 0 &&
                    best.CloseButton.TransformToAncestor(root).TransformBounds(new Rect(0, 0, best.CloseButton.ActualWidth, best.CloseButton.ActualHeight)).Contains(pointer))
                {
                    return (best, PreviewHit.Close);
                }

                return (best, PreviewHit.Body);
            }
            catch (InvalidOperationException)
            {
                return (null, PreviewHit.Body);
            }
        }

        private static (PreviewItem Item, PreviewHit Hit) HitTestPointer(ToolTip tip, List<PreviewItem> items)
        {
            if (PresentationSource.FromVisual(tip) is HwndSource source && GetCursorPos(out POINT cursor) &&
                GetWindowRect(source.Handle, out RECT rect))
            {
                return HitTestAt(tip, items, cursor.X - rect.Left, cursor.Y - rect.Top);
            }

            return (null, PreviewHit.Body);
        }

        private IntPtr PreviewWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg is not (WM_MOUSEMOVE or WM_LBUTTONDOWN or WM_LBUTTONUP or WM_RBUTTONUP) || AppButton.ToolTip is not ToolTip tip)
            {
                return IntPtr.Zero;
            }

            // lParam is the pointer position in the window's client pixels.
            int x = (short)((long)lParam & 0xFFFF);
            int y = (short)(((long)lParam >> 16) & 0xFFFF);
            List<PreviewItem> items = GetPreviewItems(tip);
            (PreviewItem item, PreviewHit hit) = HitTestAt(tip, items, x, y);

            switch (msg)
            {
                case WM_MOUSEMOVE:
                    UpdatePreviewItemStates(items, item, hit);
                    break;

                case WM_RBUTTONUP:
                    // The window's own menu (restore, move, size, ...).
                    ApplicationWindow menuWindow = item?.Window ?? Window;
                    StopPeek();
                    Dispatcher.BeginInvoke(new Action(() => ShowWindowMenu(menuWindow)));
                    break;

                case WM_LBUTTONDOWN:
                    _previewPressedWindow = item?.Window;
                    _previewPressedHit = hit;
                    UpdatePreviewItemStates(items, item, hit);
                    break;

                case WM_LBUTTONUP:
                    ApplicationWindow pressedWindow = _previewPressedWindow;
                    PreviewHit pressedHit = _previewPressedHit;
                    _previewPressedWindow = null;
                    _previewPressedHit = PreviewHit.Body;
                    ApplicationWindow target = item?.Window ?? Window;

                    bool pressedOnButton = pressedHit != PreviewHit.Body;
                    bool releasedOnSame = hit == pressedHit && ReferenceEquals(pressedWindow, item?.Window);

                    if (pressedOnButton && !releasedOnSame)
                    {
                        // Pressed on a button, released elsewhere: cancelled, like any button.
                        UpdatePreviewItemStates(items, item, hit);
                        break;
                    }

                    // Clicking a preview anywhere but its close button activates that window; the close
                    // button closes it. Either way the preview is done.
                    bool close = pressedHit == PreviewHit.Close;

                    // Closing one of several windows leaves the preview open for the others. If the tab itself goes with the window
                    // (it stood for that one), the tab that takes its place opens the preview again (see ReopenPreviewAfterClose).
                    if (close && items.Count > 1 && target != null)
                    {
                        _reopenPreviewApp = TaskOpenOrderComparer.AppKey(target);
                        _reopenPreviewUntil = DateTime.UtcNow + TimeSpan.FromSeconds(3);
                        _reopenPreviewClicked = _previewClicked;
                        _previewKeepUntil = DateTime.UtcNow + (_previewClicked ? PreviewKeepAfterCloseClicked : PreviewKeepAfterCloseHover);
                        _reopenPreviewFrom = GetWindowRect(hwnd, out RECT here) ? here : null;
                        _previewKeepWhilePointerIn = _previewClicked ? _reopenPreviewFrom : null;
                        // Its thumbnail has gone grey (the window's icon on a plain box) in the moments before the window is
                        // gone from the list, so it is hidden - kept in its place, so the others don't move yet - at once. If the
                        // window is still there a little later (it asked to save something, say), it is shown again.
                        // (The window itself takes a while to go - the preview waited for that to move the others - so its block is taken out
                        // now, with the motion of the others, while the window is still there to take the picture of; see TryOverlay.)
                        FrameworkElement closing = item?.Root;
                        ApplicationWindow closingWindow = item?.Window;

                        // (Asked on another thread: the message is sent to the window and waits for it, which for a window of Explorer is a
                        // good while, and the motion of the preview waited with it. And not before the motion's window is up: a window that is
                        // closing dims its picture, which the preview shows, in the moments before that.)
                        Action sendClose = () => System.Threading.Tasks.Task.Run(() =>
                        {
                            try
                            {
                                target.Close();
                            }
                            catch (Exception)
                            {
                            }
                        });
                        bool taken = closingWindow != null && PreviewWindows.Contains(closingWindow) &&
                            (InWindowMotion ? LiveRemove(closingWindow, sendClose) : TryOverlay(() => PreviewWindows.Remove(closingWindow), null, closingWindow, () => ClosingWindowState(closingWindow), sendClose));
                        if (closing != null || taken)
                        {
                            if (!taken)
                            {
                                closing.Visibility = Visibility.Hidden;
                            }

                            var restore = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                            restore.Tick += (t, a) =>
                            {
                                restore.Stop();
                                if (taken)
                                {
                                    RestoreClosingWindow(closingWindow);
                                }
                                else
                                {
                                    closing.Visibility = Visibility.Visible;
                                }
                            };
                            restore.Start();
                        }

                        if (!taken)
                        {
                            sendClose();
                        }

                        break;
                    }

                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        ClosePreview();

                        if (close)
                        {
                            target?.Close();
                        }
                        else
                        {
                            target?.BringToFront();
                        }
                    }));
                    break;
            }

            handled = true;
            return IntPtr.Zero;
        }

        // The close glyph's geometry is authored with one cell per unit; dividing by the monitor's DPI
        // scale makes each cell exactly one device pixel, so the X is the same crisp shape at 100%,
        // 125%, and so on.
        private static void ScaleCloseGlyphToPixels(ToolTip tip, HwndSource source)
        {
            foreach (PreviewItem item in GetPreviewItems(tip))
            {
                if (item.CloseButton is Button win7Button && win7Button.Template?.FindName("Win7Glyph", win7Button) is NineSlice win7Glyph)
                {
                    FitWin7CloseButton(win7Button, win7Glyph, source);
                    continue;
                }

                if (item.CloseButton is not Button button ||
                    button.Template?.FindName("Glyph", button) is not System.Windows.Shapes.Path glyph ||
                    glyph.Data == null || glyph.Data.Transform is ScaleTransform)
                {
                    continue;
                }

                Matrix fromDevice = source.CompositionTarget.TransformFromDevice;

                // A bigger and heavier X than the theme's 8x7 one, the same size (in DIPs) on every monitor and as many whole
                // pixels as that makes at the monitor's scale.
                // At 100% the theme's own 8x7 X is kept; a bigger one is built for scaled monitors.
                Geometry data = fromDevice.M11 >= 1 / 1.1 ? glyph.Data.CloneCurrentValue() : BuildGlyph(CloseGlyphRows(1 / fromDevice.M11));
                data.Transform = new ScaleTransform(fromDevice.M11, fromDevice.M22);
                glyph.Data = data;
            }
        }

        // The Windows 7 style's close button (see TaskPreviewCloseButton in its theme): its X is the picture Windows 7 has for the monitor's
        // scale (8, 10, 12 or 16 pixels square), and the button is a square of 14 DIPs as whole device pixels (14, 18, 21 ... as Windows 7 draws it).
        private static void FitWin7CloseButton(Button button, NineSlice glyph, HwndSource source)
        {
            double scale = 1 / source.CompositionTarget.TransformFromDevice.M11;
            string key = scale >= 2 ? "Win7ThumbCloseGlyph192" : scale >= 1.5 ? "Win7ThumbCloseGlyph144" : scale >= 1.25 ? "Win7ThumbCloseGlyph120" : "Win7ThumbCloseGlyph";
            if (button.TryFindResource(key) is not System.Windows.Media.Imaging.BitmapSource picture)
            {
                return;
            }

            int size = picture.PixelWidth;
            glyph.Source = picture;
            glyph.Width = size / scale;
            glyph.Height = size / scale;
            button.Width = Math.Round(14 * scale, MidpointRounding.AwayFromZero) / scale;
            button.Height = Math.Round(14 * scale, MidpointRounding.AwayFromZero) / scale;

            // One device pixel in from the right edge of the title row, which would cut off the button's last column.
            button.Margin = new Thickness(0, 0, 1 / scale, 0);
        }

        // The X for a monitor scale (1 = 100%): about 8.8 x 7.2 DIPs, its strokes about 2.4 DIPs across - 9x7 pixels with 2-pixel
        // strokes at 100%, 11x9 with 3 at 125%, and so on. Each row has the two strokes of the X, stepping evenly from the corners
        // to the middle.
        private static string[] CloseGlyphRows(double scale)
        {
            int width = (int)Math.Round(8.8 * scale);
            int height = (int)Math.Round(7.2 * scale);
            int stroke = Math.Max(2, (int)Math.Round(2.4 * scale));
            var rows = new string[height];

            for (int y = 0; y < height; y++)
            {
                int left = (int)Math.Round(y * (width - stroke) / (double)(height - 1));
                int right = width - stroke - left;
                var cells = new char[width];
                Array.Fill(cells, '.');

                for (int k = 0; k < stroke; k++)
                {
                    cells[left + k] = 'X';
                    cells[right + k] = 'X';
                }

                rows[y] = new string(cells);
            }

            return rows;
        }

        // One 1x1 cell of the rows' 'X's is one unit of the geometry (a run of cells in a row is one rectangle).
        private static Geometry BuildGlyph(string[] rows)
        {
            var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };

            using (StreamGeometryContext context = geometry.Open())
            {
                for (int y = 0; y < rows.Length; y++)
                {
                    int x = 0;
                    while (x < rows[y].Length)
                    {
                        if (rows[y][x] != 'X')
                        {
                            x++;
                            continue;
                        }

                        int start = x;
                        while (x < rows[y].Length && rows[y][x] == 'X')
                        {
                            x++;
                        }

                        context.BeginFigure(new Point(start, y), true, true);
                        context.LineTo(new Point(x, y), true, false);
                        context.LineTo(new Point(x, y + 1), true, false);
                        context.LineTo(new Point(start, y + 1), true, false);
                    }
                }
            }

            return geometry;
        }

        // The hover fill reaches out over the padding between the previews and the frame's inner edge. That
        // padding is snapped to whole device pixels (see ButtonChromeDpiSnap), so at a scale like 125% it is a
        // little more than the 3 DIPs written in the XAML - and the fill, left at 3, fell a pixel short.
        private static void FitHoverToFrame(PreviewItem item, List<PreviewItem> items)
        {
            DependencyObject parent = VisualTreeHelper.GetParent(item.Root);
            while (parent != null && !(parent is Border { Name: "SnapBorder4" or "PreviewPadding" }))
            {
                parent = VisualTreeHelper.GetParent(parent);
            }

            if (parent is Border frame)
            {
                Thickness padding = frame.Padding;
                // (A theme whose frame has a rounded outline, PreviewPadding: the fill stops a DIP inside it and is rounded, so it does not
                // go out over the corners.)
                double inset = frame.Name == "PreviewPadding" ? 1 : 0;
                // Towards another preview the fill stops half way across the gap between them, not at the frame's edge (it went over the
                // neighbour's fill, and over the neighbour itself).
                double left = padding.Left, top = padding.Top, right = padding.Right, bottom = padding.Bottom;
                try
                {
                    Rect mine = item.Root.TransformToAncestor(frame).TransformBounds(new Rect(0, 0, item.Root.ActualWidth, item.Root.ActualHeight));
                    foreach (PreviewItem other in items)
                    {
                        if (ReferenceEquals(other, item) || other.Root == null || other.Root.ActualWidth <= 0)
                        {
                            continue;
                        }

                        Rect theirs = other.Root.TransformToAncestor(frame).TransformBounds(new Rect(0, 0, other.Root.ActualWidth, other.Root.ActualHeight));
                        bool sameRow = theirs.Top < mine.Bottom - 1 && theirs.Bottom > mine.Top + 1;
                        bool sameColumn = theirs.Left < mine.Right - 1 && theirs.Right > mine.Left + 1;
                        if (sameRow && theirs.Left >= mine.Right - 1)
                        {
                            right = Math.Min(right, Math.Max(0, (theirs.Left - mine.Right) / 2));
                        }
                        else if (sameRow && theirs.Right <= mine.Left + 1)
                        {
                            left = Math.Min(left, Math.Max(0, (mine.Left - theirs.Right) / 2));
                        }
                        else if (sameColumn && theirs.Top >= mine.Bottom - 1)
                        {
                            bottom = Math.Min(bottom, Math.Max(0, (theirs.Top - mine.Bottom) / 2));
                        }
                        else if (sameColumn && theirs.Bottom <= mine.Top + 1)
                        {
                            top = Math.Min(top, Math.Max(0, (mine.Top - theirs.Bottom) / 2));
                        }
                    }
                }
                catch (InvalidOperationException)
                {
                }

                var margin = new Thickness(-left + inset, -top + inset, -right + inset, -bottom + inset);
                if (item.Hover.Margin != margin)
                {
                    item.Hover.Margin = margin;
                }

                if (inset > 0)
                {
                    item.Hover.CornerRadius = new CornerRadius(4);
                }
            }
        }

        // Which preview is highlighted (hovered or pressed), and how its close button looks: it follows its
        // Tag ("hot" / "pressed", see TaskPreviewCloseButton in System.xaml).
        private void UpdatePreviewItemStates(List<PreviewItem> items, PreviewItem hovered, PreviewHit hit)
        {
            foreach (PreviewItem item in items)
            {
                bool isHovered = ReferenceEquals(item, hovered);
                bool isPressed = isHovered && ReferenceEquals(_previewPressedWindow, item.Window);

                if (item.Hover != null)
                {
                    FitHoverToFrame(item, items);
                    item.Hover.Opacity = !isHovered ? 0 : (isPressed && _previewPressedHit == PreviewHit.Body ? 0.16 : 0.1);
                }

                if (item.CloseButton != null)
                {
                    bool onClose = isHovered && hit == PreviewHit.Close;
                    bool closePressed = isPressed && _previewPressedHit == PreviewHit.Close;
                    item.CloseButton.Tag = closePressed ? "pressed" : (onClose ? "hot" : null);

                    // The theme moves the X when pressed with a margin of 1 on a centered element, which is half a DIP: a whole
                    // pixel at 125%, nothing at 100%. It is moved here by exactly one device pixel (right and down) instead.
                    foreach (string glyphName in new[] { "Glyph", "GlyphShadow" })
                    {
                        if (item.CloseButton.Template?.FindName(glyphName, item.CloseButton) is System.Windows.Shapes.Path pressedGlyph &&
                            (pressedGlyph.RenderTransform is TranslateTransform) != closePressed)
                        {
                            DpiScale dpi = VisualTreeHelper.GetDpi(pressedGlyph);
                            pressedGlyph.Margin = new Thickness(0);
                            pressedGlyph.RenderTransform = closePressed ? new TranslateTransform(1 / dpi.DpiScaleX, 1 / dpi.DpiScaleY) : null;
                        }
                    }
                }

            }
        }

        #endregion

        #region Peek

        // Aero Peek for one window: DWM hides every other top-level window (leaving glass outlines)
        // except the peeked one and the window passed to stay on top, which here is the preview
        // popup itself so it stays on screen. (Argument order is DwmActivateLivePreview's own:
        // the keep-on-top window comes before the peek target - the desktop peek in
        // ShowDesktopButton passes the taskbar in that same slot.)
        private void StartPeek(ApplicationWindow target)
        {
            if (target == null || target.Handle == IntPtr.Zero)
            {
                return;
            }

            _isPeekingAtWindow = true;
            _peekedWindow = target;
            ActivateLivePreview(1, target.Handle);
        }

        private void StopPeek()
        {
            if (!_isPeekingAtWindow)
            {
                return;
            }

            _isPeekingAtWindow = false;

            if (_peekedWindow != null)
            {
                ActivateLivePreview(0, _peekedWindow.Handle);
            }

            _peekedWindow = null;
        }

        // Argument order, found empirically: the window to peek at comes first (DWM keeps that one
        // visible and hides the rest), the taskbar - the caller - second. The desktop peek in
        // ShowDesktopButton passes the taskbar first and nothing second, since its "target" is the
        // desktop itself.
        private void ActivateLivePreview(uint activate, IntPtr peekTarget)
        {
            IntPtr taskbar = new WindowInteropHelper(System.Windows.Window.GetWindow(this)).Handle;

            if (EnvironmentHelper.IsWindows81OrBetter)
            {
                NativeMethods.DwmActivateLivePreview(activate, peekTarget, taskbar, NativeMethods.AeroPeekType.Window, IntPtr.Zero);
            }
            else
            {
                NativeMethods.DwmActivateLivePreview(activate, peekTarget, taskbar, NativeMethods.AeroPeekType.Window);
            }
        }

        #endregion

        private const uint WM_MOUSELEAVE = 0x02A3;

        // Once the pointer has been over the preview, WPF still counts it as over the tab - and keeps the tab's hover
        // highlight on - after it has gone elsewhere, because the preview's own window took the mouse input in
        // between. If the pointer is not over the taskbar, tell the taskbar window that it left (what Windows does
        // itself when it is not in the way).
        private void ClearStaleHover()
        {
            if (System.Windows.Window.GetWindow(this) is not System.Windows.Window window)
            {
                return;
            }

            IntPtr handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero || !GetCursorPos(out POINT cursor) || !GetWindowRect(handle, out RECT rect))
            {
                return;
            }

            bool overTaskbar = cursor.X >= rect.Left && cursor.X < rect.Right && cursor.Y >= rect.Top && cursor.Y < rect.Bottom;
            if (!overTaskbar)
            {
                PostMessage(handle, WM_MOUSELEAVE, IntPtr.Zero, IntPtr.Zero);
            }
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        // Whether the pointer is on the tab, measured against its screen rectangle rather than read from
        // AppButton.IsMouseOver: that goes stale once the pointer has been over the preview - the preview's own
        // window takes the mouse input (see PreviewWndProc), so WPF never hears the pointer leave the tab - and a
        // preview waiting for it to turn false would then never close. A few pixels are added below the tab: its
        // clickable area reaches down to the screen edge (see HitAreaExtension).
        private bool IsPointerOverTab()
        {
            if (!GetCursorPos(out POINT cursor) || !AppButton.IsVisible)
            {
                return false;
            }

            Point topLeft = AppButton.PointToScreen(new Point(0, 0));
            Point bottomRight = AppButton.PointToScreen(new Point(AppButton.ActualWidth, AppButton.ActualHeight));
            double extra = 4 * VisualTreeHelper.GetDpi(AppButton).DpiScaleY;

            return cursor.X >= topLeft.X && cursor.X < bottomRight.X && cursor.Y >= topLeft.Y && cursor.Y < bottomRight.Y + extra;
        }

        private bool _windowMenuFading;

        // The window menu goes along with the preview: faded out over the same time as the preview's own fade when that is
        // animated, so the two vanish together.
        private void CloseWindowMenu(bool animate = false)
        {
            ContextMenu menu = _windowMenu;
            if (menu?.IsOpen != true)
            {
                return;
            }

            if (!animate)
            {
                _windowMenuFading = false;
                menu.IsOpen = false;
                return;
            }

            if (_windowMenuFading)
            {
                return;
            }

            _windowMenuFading = true;
            var fade = new DoubleAnimation(1, 0, PreviewFadeOut)
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
            };
            fade.Completed += (sender, args) =>
            {
                if (_windowMenuFading)
                {
                    _windowMenuFading = false;
                    menu.IsOpen = false;
                }
            };
            menu.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        // A click anywhere but on the window menu (another window, the desktop, the preview) closes it - checked by the
        // mouse buttons' state, since a click in another program never reaches the menu's own input handling.
        private void CloseWindowMenuOnOutsideClick()
        {
            if (_windowMenu?.IsOpen != true)
            {
                return;
            }

            bool pressed = ((GetAsyncKeyState(VK_LBUTTON) | GetAsyncKeyState(VK_RBUTTON) | GetAsyncKeyState(VK_MBUTTON)) & 0x8000) != 0;
            if (!pressed)
            {
                return;
            }

            bool overMenu = PresentationSource.FromVisual(_windowMenu) is HwndSource source && GetCursorPos(out POINT cursor) &&
                            GetWindowRect(source.Handle, out RECT rect) &&
                            cursor.X >= rect.Left && cursor.X < rect.Right && cursor.Y >= rect.Top && cursor.Y < rect.Bottom;
            if (overMenu || _windowMenuFading)
            {
                return;
            }

            if (AppButton.ToolTip is ToolTip tip && tip.IsOpen && !IsPointerOverPopup(tip) && !IsPointerOverTab())
            {
                // Away from the preview too: preview and menu fade out together.
                ClosePreview();
            }
            else
            {
                _windowMenu.IsOpen = false;
            }
        }

        private const int VK_LBUTTON = 0x01;
        private const int VK_RBUTTON = 0x02;
        private const int VK_MBUTTON = 0x04;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);

        // Compared against the popup window's screen rectangle rather than ToolTip.IsMouseOver: the
        // thumbnail itself is drawn by DWM over the window, and WPF's own hit-testing doesn't see the
        // pointer over parts of the popup that have no background brush.
        private static bool IsPointerOverPopup(ToolTip tip)
        {
            if (PresentationSource.FromVisual(tip) is not HwndSource source ||
                !GetCursorPos(out POINT cursor) ||
                !GetWindowRect(source.Handle, out RECT rect))
            {
                return false;
            }

            return cursor.X >= rect.Left && cursor.X < rect.Right && cursor.Y >= rect.Top && cursor.Y < rect.Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        private const int DWMWA_EXCLUDED_FROM_PEEK = 12;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out POINT point);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    }
}
