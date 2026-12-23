using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ManagedShell.Interop;

namespace RetroBar.Controls
{
    /// <summary>
    /// Interaction logic for TaskThumbnail.xaml
    /// </summary>
    public partial class TaskThumbnail : UserControl
    {
        const double DEFAULT_WIDTH = 180;

        // The thumbnail area is a bit narrower than the tab it belongs to (it was a fifth wider, and the previews were big).
        const double SIZE_FACTOR = 0.9;

        // Width of the preview's thumbnail area, in DIPs - bound to the tab's own width by the
        // preview template (TaskButton.xaml), so every preview is as wide as its tab. The height
        // follows the window's own shape (within limits, below), so the thumbnail fills the area with
        // the same padding around it on every preview rather than being letterboxed.
        public static DependencyProperty BoxWidthProperty = DependencyProperty.Register(nameof(BoxWidth), typeof(double), typeof(TaskThumbnail),
            new PropertyMetadata(DEFAULT_WIDTH, (d, e) => ((TaskThumbnail)d).Refresh()));

        public double BoxWidth
        {
            get { return (double)GetValue(BoxWidthProperty); }
            set { SetValue(BoxWidthProperty, value); }
        }

        // Like the Windows taskbar, previews live in a box of limited size: the height follows the
        // window's shape only up to MAX_HEIGHT_RATIO of the width (about 4:3), and a taller window gets
        // its picture fitted into that box instead of a preview that keeps growing taller. The thumbnail
        // is then exactly as big as the picture (narrower than the tab, for a tall window): there are
        // no bars round it.
        private const double MAX_HEIGHT_RATIO = 0.75;

        // Every preview has the same height (a tall window made a preview as tall as the box could be, whatever its size): the picture is as
        // tall as this share of the area's width, and as wide as the window's shape gives it, up to MAX_WIDTH_RATIO of the area's width (a
        // window wider than that has its picture fitted into the width, and is not as tall).
        private const double FIXED_HEIGHT_RATIO = 0.6;
        private const double MAX_WIDTH_RATIO = 1.5;

        // Size of the thumbnail (the picture) for the window currently being shown, in DIPs (set by Refresh).
        private double _boxHeight = Math.Round(DEFAULT_WIDTH * 2.0 / 3.0);
        private double BoxHeight => _boxHeight;
        private double _fitWidth = DEFAULT_WIDTH;

        // The area's width in DIPs, rounded to a whole number of device pixels so its edges (and the
        // frame around it) land cleanly on the pixel grid at any monitor scale.
        private double AreaWidth => Math.Round(EffectiveBoxWidth * SIZE_FACTOR * DpiScale) / DpiScale;

        // The preview is as wide as its tab - except in the Windows 11 style of the taskbar, where the tab is a small square: the preview
        // is then as wide as a tab of the classic style, by default.
        private double EffectiveBoxWidth
        {
            get
            {
                if (Utilities.Settings.Instance.TaskbarStyle == Utilities.TaskbarStyleOption.Windows11 &&
                    Utilities.Settings.Instance.Edge is ManagedShell.AppBar.AppBarEdge.Top or ManagedShell.AppBar.AppBarEdge.Bottom)
                {
                    double tab = Application.Current?.TryFindResource("TaskButtonWidth") as double? ?? DEFAULT_WIDTH;
                    return Math.Max(BoxWidth, tab);
                }

                return BoxWidth;
            }
        }

        public double DpiScale = 1.0;

        private DispatcherTimer _toolTipTimer;
        private EventHandler _renderingHandler;

        public TaskThumbnail()
        {
            InitializeComponent();

            // Never show the title tooltip declared in the XAML - see UserControl_Loaded.
            ToolTip = null;

            _toolTipTimer = new DispatcherTimer();
            _toolTipTimer.Tick += ToolTipTimer_Tick;
            _toolTipTimer.Interval = new TimeSpan(0, 0, 0, 0, ToolTipService.GetInitialShowDelay(this));
        }

        public IntPtr Handle
        {
            get
            {
                HwndSource source = (HwndSource)PresentationSource.FromVisual(this);

                if (source == null)
                {
                    return IntPtr.Zero;
                }

                IntPtr handle = source.Handle;
                return handle;
            }
        }

        private IntPtr _thumbHandle;
        private bool _clientAreaOnlySet;
        private (int, int, int, int, byte)? _lastShown;

        public static DependencyProperty SourceWindowHandleProperty = DependencyProperty.Register(nameof(SourceWindowHandle), typeof(IntPtr), typeof(TaskThumbnail), new PropertyMetadata(new IntPtr()));

        public IntPtr SourceWindowHandle
        {
            get
            {
                return (IntPtr)GetValue(SourceWindowHandleProperty);
            }
            set
            {
                SetValue(SourceWindowHandleProperty, value);
            }
        }

        public static DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(TaskThumbnail), new PropertyMetadata(""));

        public string Title
        {
            get
            {
                return (string)GetValue(TitleProperty);
            }
            set
            {
                SetValue(TitleProperty, value);
            }
        }

        public NativeMethods.Rect Rect
        {
            get
            {
                try
                {
                    if (this == null)
                        return new NativeMethods.Rect(0, 0, 0, 0);

                    // Relative to the popup window's root (DWM wants window-client coordinates), not to
                    // this control's parent: the preview can have other content (a title row) above the
                    // thumbnail, so the parent isn't at the window's origin.
                    var generalTransform = TransformToAncestor(
                        (PresentationSource.FromVisual(this)?.RootVisual as System.Windows.Media.Visual) ?? (System.Windows.Media.Visual)Parent);
                    var leftTopPoint = generalTransform.Transform(new Point(0, 0));
                    // Rounded, not truncated: the position is a whole number of pixels in exact arithmetic
                    // (borders, margins and padding are snapped to the pixel grid), so a tiny floating
                    // point shortfall like 10.9999 must land on 11, not 10 - which shifted the picture
                    // a pixel off-center within its frame.
                    // (The left edge is rounded up: the frame round the picture puts a quarter or a half of a pixel more on its left, which it
                    // takes as a whole pixel, and the picture was drawn a pixel to the left of its place, with a pixel less between it and
                    // the frame's left edge than between it and the right one.)
                    int left = (int)Math.Ceiling(leftTopPoint.X * DpiScale - 0.01);
                    int top = (int)Math.Round(leftTopPoint.Y * DpiScale);
                    return new NativeMethods.Rect(
                          left,
                          top,
                          left + (int)Math.Round(_fitWidth * DpiScale),
                          top + (int)Math.Round(BoxHeight * DpiScale)
                         );
                }
                catch
                {
                    return new NativeMethods.Rect(0, 0, 0, 0);
                }
            }
        }

        // The thumbnail is drawn by DWM, not WPF, so fading the preview popup (its ToolTip's Opacity -
        // see TaskButton.Preview.cs) doesn't fade it by itself; Refresh runs every frame and passes the
        // popup's current opacity on to DWM so the thumbnail fades together with the frame around it.
        private byte GetPopupOpacity()
        {
            DependencyObject current = this;
            // (The opacity of the block it is in too: a block that fades in or away takes its picture with it, which the system draws, not WPF.)
            double inner = 1;
            while (current != null)
            {
                if (current is ToolTip tip)
                {
                    return (byte)Math.Round(255 * Math.Max(0, Math.Min(1, tip.Opacity * inner)));
                }

                if (current is UIElement element)
                {
                    inner *= element.Opacity;
                }

                current = current is Visual or System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(current)
                    : LogicalTreeHelper.GetParent(current);
            }

            return 255;
        }

        // ---- A still of the picture, for while the blocks of a preview move ----
        // The picture is drawn by the system, in its own time, and a block that moves with a picture the system moves on its own beat (and the
        // frame, which WPF hands over at its own) is two things moving unevenly against each other. For the moment the blocks move, the picture is
        // taken from the screen as it is (the same pixels) and drawn by WPF, with the block; the system's picture is put back at the end.
        private Image _still;
        private bool _frozen;
        private NativeMethods.PSIZE _sourceSize;
        private long _sourceSizeAt;
        private DispatcherTimer _stillTimer;

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowRect
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out WindowRect rect);

        /// <summary>Shows a still of the picture, as it is on the screen now, over it (the system's picture stays, under it, until HideLive).</summary>
        public bool Freeze()
        {
            if (_frozen)
            {
                return true;
            }

            if (_thumbHandle == IntPtr.Zero || ActualWidth <= 0 || ActualHeight <= 0 || _lastShown == null ||
                PresentationSource.FromVisual(this) is not HwndSource source || !GetWindowRect(source.Handle, out WindowRect window))
            {
                return false;
            }

            NativeMethods.Rect place = Rect;
            int width = place.Right - place.Left, height = place.Bottom - place.Top;
            if (width <= 0 || height <= 0)
            {
                return false;
            }

            try
            {
                using var bitmap = new System.Drawing.Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
                {
                    graphics.CopyFromScreen(window.Left + place.Left, window.Top + place.Top, 0, 0, new System.Drawing.Size(width, height));
                }

                var data = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, width, height), System.Drawing.Imaging.ImageLockMode.ReadOnly,
                    System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                BitmapSource picture;
                try
                {
                    picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, data.Scan0, data.Stride * height, data.Stride);
                }
                finally
                {
                    bitmap.UnlockBits(data);
                }

                picture.Freeze();
                _stillTimer?.Stop();
                _still = new Image { Source = picture, Stretch = Stretch.Fill, SnapsToDevicePixels = true, IsHitTestVisible = false };
                RenderOptions.SetBitmapScalingMode(_still, BitmapScalingMode.NearestNeighbor);
                Content = _still;
                _frozen = true;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private bool _suspended;

        /// <summary>The system's picture is taken off the screen while another window (the overlay of a preview's motion) has one of its own for the
        /// same window; ResumeLive puts it back where the block is by then.</summary>
        public void SuspendLive()
        {
            if (_suspended || _thumbHandle == IntPtr.Zero)
            {
                return;
            }

            _suspended = true;
            var props = new NativeMethods.DWM_THUMBNAIL_PROPERTIES { dwFlags = NativeMethods.DWM_TNP_VISIBLE, fVisible = false };
            NativeMethods.DwmUpdateThumbnailProperties(_thumbHandle, ref props);
            _lastShown = null;
        }

        public void ResumeLive()
        {
            if (!_suspended)
            {
                return;
            }

            _suspended = false;
            _lastShown = null;
            Refresh();
        }

        /// <summary>Takes the system's picture off the screen (the still is what is seen).</summary>
        public void HideLive()
        {
            if (!_frozen || _thumbHandle == IntPtr.Zero)
            {
                return;
            }

            var props = new NativeMethods.DWM_THUMBNAIL_PROPERTIES { dwFlags = NativeMethods.DWM_TNP_VISIBLE, fVisible = false };
            NativeMethods.DwmUpdateThumbnailProperties(_thumbHandle, ref props);
            _lastShown = null;
        }

        /// <summary>Puts the system's picture back, where the block is now, and takes the still away once it is there.</summary>
        public void Thaw(double stillMilliseconds = 50)
        {
            if (!_frozen)
            {
                return;
            }

            _frozen = false;
            _lastShown = null;
            Refresh();

            _stillTimer ??= new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
            _stillTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, stillMilliseconds));
            _stillTimer.Tick -= StillTimer_Tick;
            _stillTimer.Tick += StillTimer_Tick;
            _stillTimer.Stop();
            _stillTimer.Start();
        }

        private void StillTimer_Tick(object sender, EventArgs e)
        {
            _stillTimer.Stop();
            if (!_frozen)
            {
                Content = null;
                _still = null;
            }
        }

        public void Refresh()
        {
            if (this == null)
                return;

            if (_thumbHandle == IntPtr.Zero || _frozen || _suspended)
                return;

            if (this != null)
            {
                // (Once, not on every frame: this runs for every thumbnail on every frame the preview is open, and each call is to another
                // process - the preview's frames were mostly spent on it.)
                if (!_clientAreaOnlySet)
                {
                    var clientAreaProps = new NativeMethods.DWM_THUMBNAIL_PROPERTIES
                    {
                        dwFlags = NativeMethods.DWM_TNP_SOURCECLIENTAREAONLY,
                        fSourceClientAreaOnly = true
                    };
                    NativeMethods.DwmUpdateThumbnailProperties(_thumbHandle, ref clientAreaProps);
                    _clientAreaOnlySet = true;
                }

                // (The size of the window the picture is of: asked of the system at most every 250 ms - a call to another process, and for every
                // picture on every frame it took the frames of the preview's motion, which came in bursts with gaps.)
                long now = Environment.TickCount64;
                if (_sourceSizeAt == 0 || now - _sourceSizeAt > 250 || _sourceSize.x <= 0)
                {
                    NativeMethods.DwmQueryThumbnailSourceSize(_thumbHandle, out _sourceSize);
                    _sourceSizeAt = now;
                }

                NativeMethods.PSIZE size = _sourceSize;

                var props = new NativeMethods.DWM_THUMBNAIL_PROPERTIES
                {
                    fVisible = true,
                    dwFlags = NativeMethods.DWM_TNP_VISIBLE | NativeMethods.DWM_TNP_RECTDESTINATION | NativeMethods.DWM_TNP_OPACITY,
                    rcDestination = Rect,
                    opacity = GetPopupOpacity()
                };

                // The widest the picture can be is the tab's width (scaled up a little), and the tallest follows the
                // window's shape (clamped): the picture is scaled to fill that, and the thumbnail is as big as the picture.
                double areaWidth = AreaWidth;
                if (size.x > 0 && size.y > 0)
                {
                    double boxWidthPx = areaWidth * MAX_WIDTH_RATIO * DpiScale;
                    double boxHeightPx = Math.Round(areaWidth * FIXED_HEIGHT_RATIO * DpiScale);
                    double scale = Math.Min(boxWidthPx / size.x, boxHeightPx / size.y);
                    int boxWidth = (int)Math.Round(boxWidthPx);
                    int boxHeight = (int)Math.Round(boxHeightPx);
                    int width = Math.Max(1, (int)Math.Round(size.x * scale));
                    int height = Math.Max(1, (int)Math.Round(size.y * scale));

                    // The picture fills the area on whichever axis limited its size: truncating the scaled
                    // size left it a pixel short, which made the padding uneven (one pixel more on the
                    // right or bottom than the left or top).
                    if (Math.Abs(width - boxWidth) <= 1)
                    {
                        width = boxWidth;
                    }

                    if (Math.Abs(height - boxHeight) <= 1)
                    {
                        height = boxHeight;
                    }

                    // At 125% the frame round the picture is 7.5 pixels wider than it (3 DIPs of padding each side) and takes whole pixels:
                    // with a picture of an even width it had 4 pixels on its left and 3 on its right, with an odd one 4 on both.
                    if (Math.Abs(DpiScale - 1.25) < 0.001 && width % 2 == 0)
                    {
                        width += 1;
                    }

                    _fitWidth = width / DpiScale;
                    _boxHeight = height / DpiScale;
                }
                else
                {
                    _fitWidth = areaWidth;
                }

                Width = _fitWidth;
                // At 125% the frame has a pixel more under the picture than it has at its sides: the picture's box is a pixel less tall (the
                // picture is drawn over that pixel of the frame's padding, see Rect), so the frame is a pixel less tall.
                Height = Math.Abs(DpiScale - 1.25) < 0.001 ? BoxHeight - 1 / DpiScale : BoxHeight;
                props.rcDestination = Rect;

                // Only when something is not as it was told to the system (the place, the size, the opacity): the same properties again are the
                // same picture.
                var shown = (props.rcDestination.Left, props.rcDestination.Top, props.rcDestination.Right, props.rcDestination.Bottom, props.opacity);
                if (_lastShown == shown)
                {
                    return;
                }

                _lastShown = shown;
                if (this != null)
                    NativeMethods.DwmUpdateThumbnailProperties(_thumbHandle, ref props);
            }
        }

        private void UserControl_Unloaded(object sender, RoutedEventArgs e)
        {
            if (_renderingHandler != null)
            {
                CompositionTarget.Rendering -= _renderingHandler;
                _renderingHandler = null;
            }

            if (_thumbHandle != IntPtr.Zero)
            {
                NativeMethods.DwmUnregisterThumbnail(_thumbHandle);
                _thumbHandle = IntPtr.Zero;
            }

            _toolTipTimer.Stop();
            if (ToolTip is ToolTip tip)
            {
                tip.IsOpen = false;
            }
        }

        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            DpiScale = PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice.M11;

            // No NativeMethods.DwmIsCompositionEnabled() pre-check: composition has been permanently on
            // since Windows 8, and that call was observed to (incorrectly) report false on a plain
            // local Windows 11 session, which silently disabled every thumbnail. DwmRegisterThumbnail
            // itself fails (non-zero) if composition genuinely isn't available, and that is checked.
            if (SourceWindowHandle != IntPtr.Zero && Handle != IntPtr.Zero && NativeMethods.DwmRegisterThumbnail(Handle, SourceWindowHandle, out _thumbHandle) == 0)
            {
                _clientAreaOnlySet = false;
                _lastShown = null;
                _sourceSizeAt = 0;
                _frozen = false;
                _still = null;
                Content = null;
                Refresh();
                // once loaded, we need to refresh the thumbnail...
                _renderingHandler = (s, a) => Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(Refresh));
                CompositionTarget.Rendering += _renderingHandler;
            }

            // (No title tooltip any more: the preview has its own title row, and the extra tooltip faded
            // in a second after the preview itself, on top of it.)
        }

        private void ToolTipTimer_Tick(object sender, EventArgs e)
        {
            if (ToolTip is ToolTip tip)
            {
                tip.PlacementTarget = this;
                tip.IsOpen = true;
            }
        }
    }
}