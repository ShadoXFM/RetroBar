using RetroBar.Utilities;
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace RetroBar.Controls
{
    /// <summary>
    /// Interaction logic for ToolbarButton.xaml
    /// </summary>
    public partial class ToolbarButton : UserControl
    {
        // True for a pinned program among the tabs of the Windows 11 style: the button is as big as the control is (the size of a tab's
        // frame, which the task list gives the control), not the size of the per-monitor ToolbarButtonBox tag.
        public static readonly DependencyProperty StretchedProperty = DependencyProperty.Register(
            nameof(Stretched), typeof(bool), typeof(ToolbarButton), new PropertyMetadata(false, (d, e) => ((ToolbarButton)d).ApplyStretched()));

        public bool Stretched
        {
            get => (bool)GetValue(StretchedProperty);
            set => SetValue(StretchedProperty, value);
        }

        // (Kept for the task list's binding; the place of the icon is worked out here now, see PlaceIcon.)
        public static readonly DependencyProperty IconMarginProperty = DependencyProperty.Register(
            nameof(IconMargin), typeof(Thickness), typeof(ToolbarButton), new PropertyMetadata(new Thickness()));

        public Thickness IconMargin
        {
            get => (Thickness)GetValue(IconMarginProperty);
            set => SetValue(IconMarginProperty, value);
        }

        // Where the middle of the picture of a tab's icon is in the frame of its tab (device pixels from the frame's top left), as the task
        // list reads it from a tab at rest; NaN until it is known. The icon of this pin is put at that place of its own box (which is the size
        // and place a tab's frame has).
        public static readonly DependencyProperty IconTargetProperty = DependencyProperty.Register(
            nameof(IconTarget), typeof(Vector), typeof(ToolbarButton), new PropertyMetadata(new Vector(double.NaN, double.NaN), (d, e) => ((ToolbarButton)d).PlaceIcon()));

        public Vector IconTarget
        {
            get => (Vector)GetValue(IconTargetProperty);
            set => SetValue(IconTargetProperty, value);
        }

        // The icon is an image of the size a tab's icon has (whole device pixels), at the top left of the button, and put where it goes by
        // its margin in whole device pixels, which layout rounding draws exactly there: no transform is put on it that is worked out again
        // when the layout changes, which moved it by a pixel for a moment (the size the task list gives the button changes just after it is
        // made, the tabs slide, a window opens or closes). It is the same when the button is pressed: the theme moves what is in it by a DIP,
        // which rounds to a pixel down and to the right.
        // Device pixels this pin's icon is sent off the place worked out from a tab's frame (found by the task list, which looks at where it lands).
        private Vector _iconNudge;
        private bool _placedOnce;
        private int _lastPress;

        internal void NudgeIcon(double dx, double dy)
        {
            _iconNudge = new Vector(_iconNudge.X + dx, _iconNudge.Y + dy);
            PlaceIcon();
        }

        private void PlaceIcon()
        {
            // (Where the icon is measured on the screen: not while it is raised, which would be taken for a place to correct.)
            if (!Stretched || !IsLoaded || ToolbarIcon.Source == null || double.IsNaN(IconTarget.X) || IconLifted)
            {
                return;
            }

            try
            {
                var box = LauncherButton.Template?.FindName("ButtonRightBottomBorder", LauncherButton) as FrameworkElement;
                if (box == null || box.ActualWidth <= 0 || !ToolbarIcon.IsVisible || PresentationSource.FromVisual(this) == null)
                {
                    return;
                }

                double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
                double step = 1 / (dpi > 0 ? dpi : 1);

                // Drawn by the monitor's TaskIconBar tag, as the icon of a tab is (its size, scale and the pixels it is drawn on: the same
                // icon at the same pixels whether the program is open or not, on every monitor); the tag clears the scaling it was given,
                // and the icon of a pin has always had the theme's HighQuality, which is softer.
                if (ToolbarIcon.Width != 16 || ToolbarIcon.Height != 16)
                {
                    ToolbarIcon.Width = 16;
                    ToolbarIcon.Height = 16;
                }

                if (RenderOptions.GetBitmapScalingMode(ToolbarIcon) != BitmapScalingMode.HighQuality)
                {
                    RenderOptions.SetBitmapScalingMode(ToolbarIcon, BitmapScalingMode.HighQuality);
                }

                // Where the icon is in the button for the margin it has, to take that margin off for what the button gives it.
                Point boxTopLeft = box.PointToScreen(new Point(0, 0));
                Point iconTopLeft = ToolbarIcon.PointToScreen(new Point(0, 0));
                Point iconBottomRight = ToolbarIcon.PointToScreen(new Point(ToolbarIcon.ActualWidth, ToolbarIcon.ActualHeight));
                double sidePixels = iconBottomRight.X - iconTopLeft.X;
                Thickness margin = ToolbarIcon.Margin;
                double baseX = iconTopLeft.X - boxTopLeft.X - Math.Round(margin.Left * dpi);
                double baseY = iconTopLeft.Y - boxTopLeft.Y - Math.Round(margin.Top * dpi);

                // The middle of the picture, not of the image, goes to the place the tab's icon has it.
                (double artX, double artY) = TaskButton.ArtCenterOffset(ToolbarIcon.Source, sidePixels, sidePixels);
                // The theme moves what is in a pressed button down and to the right by a DIP (the 3D effect): the place is taken from where the
                // icon is now, which has that move in it, so it was taken off again by the margin and the icon did not move; it is a pixel
                // down and to the right of where it is at rest instead.
                int press = LauncherButton.IsPressed ? 1 : 0;

                // (A half goes to the right and down, as it does for a tab: see TaskButton.WholePixels.)
                double rawX = IconTarget.X + _iconNudge.X + press - sidePixels / 2 - artX - baseX;
                double rawY = IconTarget.Y + _iconNudge.Y + press - sidePixels / 2 - artY - baseY;
                double wantX = TaskButton.WholePixels(rawX);
                double wantY = TaskButton.WholePixels(rawY);

                // An icon whose middle is a half pixel off (a ring such as Opera's) is rounded one way or the other by the noise in the
                // positions it is worked out from (they move a hair as the bar's text scrolls or its layout updates), and it shivered by a
                // pixel. Once it is somewhere that is within a bit more than a half of where it is worked out to be, it stays.
                double nowX = margin.Left * dpi, nowY = margin.Top * dpi;
                // (Not for the pixel a press moves it by, which is only a half pixel from where it is when the middle of its picture is on a half:
                // it did not move on a display where it is, and moved on the other.)
                if (_placedOnce && press == _lastPress && Math.Abs(rawX - nowX) <= 0.62 && Math.Abs(rawY - nowY) <= 0.62)
                {
                    return;
                }

                _lastPress = press;
                _placedOnce = true;
                var wanted = new Thickness(wantX * step, wantY * step, 0, 0);
                if (Math.Abs(margin.Left - wanted.Left) > step / 4 || Math.Abs(margin.Top - wanted.Top) > step / 4)
                {
                    ToolbarIcon.Margin = wanted;
                }
            }
            catch (InvalidOperationException)
            {
            }
        }

        // The icon of the program the pin starts, the one its tab shows when it is open (not the small icon of the link, which is another
        // picture, with its own empty space at the sides, and was a pixel or two off its tab's icon when the program opened or closed).
        private void ApplyProgramIcon()
        {
            if (!Stretched)
            {
                return;
            }

            ImageSource program = null;
            try
            {
                if (DataContext is ManagedShell.ShellFolders.ShellFile file && !string.IsNullOrEmpty(file.Path))
                {
                    string exe = PinnedApps.TargetPath(file.Path);
                    if (!string.IsNullOrEmpty(exe) && !exe.Contains("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase))
                    {
                        program = TaskButton.ProgramIconOf(exe, null);
                    }
                }
            }
            catch (Exception)
            {
            }

            if (program != null)
            {
                BindingOperations.ClearBinding(ToolbarIcon, Image.SourceProperty);
                ToolbarIcon.Source = program;
            }
            else
            {
                setIconBinding("LargeIcon");
            }

            PlaceIcon();
        }

        private Canvas _iconCanvas;

        // The reflection of the icon on the glass under it, as a tab's icon has (see TaskButton.UpdateIconReflection): a picture made for the room
        // there is, in the canvas the icon is in (which does not cut what is outside it) under the icon.
        private Image _reflection;

        private Image Reflection => _reflection ??= new Image
        {
            Stretch = Stretch.Fill,
            IsHitTestVisible = false,
            UseLayoutRounding = true,
            SnapsToDevicePixels = true,
            Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };

        private void UpdateReflection()
        {
            if (_reflection == null)
            {
                return;
            }

            try
            {
                if (!Stretched || !Settings.Instance.TabIconReflection || !IsLoaded || !ToolbarIcon.IsVisible || ToolbarIcon.Source is not BitmapSource art
                    || ToolbarIcon.ActualWidth <= 0 || ToolbarIcon.ActualHeight <= 0 || _iconCanvas == null || !ReferenceEquals(LauncherButton.Content, _iconCanvas))
                {
                    _reflection.Visibility = Visibility.Collapsed;
                    return;
                }

                double dpi = VisualTreeHelper.GetDpi(this).DpiScaleY;
                double px = 1 / (dpi > 0 ? dpi : 1);
                Rect icon = ToolbarIcon.TransformToVisual(_iconCanvas).TransformBounds(new Rect(0, 0, ToolbarIcon.ActualWidth, ToolbarIcon.ActualHeight));
                double pad = TaskButton.EmptyFootFraction(art) * icon.Height;
                double top = icon.Bottom - pad;
                double visible = icon.Height + pad;
                if (LauncherButton.Template?.FindName("ButtonRightBottomBorder", LauncherButton) is FrameworkElement box && box.ActualHeight > 0)
                {
                    Rect glass = box.TransformToVisual(_iconCanvas).TransformBounds(new Rect(0, 0, box.ActualWidth, box.ActualHeight));
                    visible = Math.Min(visible, glass.Bottom - 2 * px - top);
                }

                double height = Math.Min(visible, icon.Height);
                if (height <= px || icon.Height <= 0)
                {
                    _reflection.Visibility = Visibility.Collapsed;
                    return;
                }

                _reflection.Source = TaskButton.ReflectionOf(art, height / icon.Height);
                var place = new Thickness(icon.Left, top, 0, 0);
                if (_reflection.Margin != place)
                {
                    _reflection.Margin = place;
                }

                if (_reflection.Width != icon.Width || _reflection.Height != height)
                {
                    _reflection.Width = icon.Width;
                    _reflection.Height = height;
                }

                _reflection.Visibility = _reflection.Source == null ? Visibility.Collapsed : Visibility.Visible;
            }
            catch (InvalidOperationException)
            {
                _reflection.Visibility = Visibility.Collapsed;
            }
        }

        internal bool IconLifted => _liftGroup != null && _iconCanvas != null && ReferenceEquals(_iconCanvas.RenderTransform, _liftGroup);

        private TransformGroup _liftGroup;
        private TranslateTransform _liftMove;
        private ScaleTransform _liftScale;

        /// <summary>Raises the icon (0 = at rest, 1 = as far as it goes) as the mouse comes near it (see TaskList.HoverLift.cs).</summary>
        internal void SetIconLift(double factor)
        {
            if (_iconCanvas == null)
            {
                return;
            }

            if (!Stretched || !ReferenceEquals(LauncherButton.Content, _iconCanvas) || factor <= 0.001 || ToolbarIcon.ActualWidth <= 0)
            {
                if (_liftGroup != null && ReferenceEquals(_iconCanvas.RenderTransform, _liftGroup))
                {
                    _iconCanvas.ClearValue(RenderTransformProperty);
                }

                return;
            }

            if (_liftGroup == null)
            {
                _liftScale = new ScaleTransform(1, 1);
                _liftMove = new TranslateTransform();
                _liftGroup = new TransformGroup();
                _liftGroup.Children.Add(_liftScale);
                _liftGroup.Children.Add(_liftMove);
            }

            if (!ReferenceEquals(_iconCanvas.RenderTransform, _liftGroup))
            {
                _iconCanvas.RenderTransform = _liftGroup;
            }

            // The canvas has no size of its own: the scale is about the middle of the icon.
            Point middle = ToolbarIcon.TransformToVisual(_iconCanvas).Transform(new Point(ToolbarIcon.ActualWidth / 2, ToolbarIcon.ActualHeight / 2));
            _liftScale.CenterX = middle.X;
            _liftScale.CenterY = middle.Y;
            _liftScale.ScaleX = _liftScale.ScaleY = 1 + TaskButton.HoverLiftScale * factor;
            _liftMove.Y = -TaskButton.HoverLiftRise * factor;
        }

        private void ApplyStretched()
        {
            if (Stretched)
            {
                MonitorOffset.SetTag(LauncherButton, null);
                LauncherButton.ClearValue(WidthProperty);
                LauncherButton.ClearValue(HeightProperty);
                LauncherButton.Margin = new Thickness(0);
                LauncherButton.ClearValue(RenderTransformProperty);
                LauncherButton.HorizontalAlignment = HorizontalAlignment.Stretch;
                LauncherButton.VerticalAlignment = VerticalAlignment.Stretch;

                // In a canvas, which has no room of its own to cut its child to: the icon is made 16 DIP and shrunk by a transform, and in the
                // room the button gives it (smaller than that, with its margin) the layout cut it at the slot, a pixel or two of its bottom and right.
                if (!ReferenceEquals(LauncherButton.Content, _iconCanvas))
                {
                    LauncherButton.Content = null;
                    _iconCanvas ??= new Canvas();
                    _iconCanvas.Children.Clear();
                    _iconCanvas.Children.Add(Reflection);
                    _iconCanvas.Children.Add(ToolbarIcon);
                    LauncherButton.Content = _iconCanvas;
                }

                // The tag of the icons of the tabs (see PlaceIcon); the place of the icon is its margin, in whole pixels.
                MonitorOffset.SetTag(ToolbarIcon, "TaskIconBar");
                ToolbarIcon.HorizontalAlignment = HorizontalAlignment.Left;
                ToolbarIcon.VerticalAlignment = VerticalAlignment.Top;
                ToolbarIcon.Margin = new Thickness(0);
                // The shell's large icon, drawn the way the icon of a tab is (its scaling is the default one, not the theme's HighQuality, which
                // was softer than the tab's: the icon looked different when its program opened).
                RenderOptions.SetBitmapScalingMode(ToolbarIcon, BitmapScalingMode.HighQuality);
                ToolbarIcon.UseLayoutRounding = true;
                ToolbarIcon.SnapsToDevicePixels = true;
                ApplyProgramIcon();
            }
            else
            {
                if (_iconCanvas != null && ReferenceEquals(LauncherButton.Content, _iconCanvas))
                {
                    LauncherButton.Content = null;
                    _iconCanvas.Children.Clear();
                    LauncherButton.Content = ToolbarIcon;
                }

                ToolbarIcon.ClearValue(RenderTransformProperty);
                ToolbarIcon.ClearValue(RenderTransformOriginProperty);
                MonitorOffset.SetTag(ToolbarIcon, "ToolbarIcon");
                ToolbarIcon.ClearValue(HorizontalAlignmentProperty);
                ToolbarIcon.ClearValue(VerticalAlignmentProperty);
                ToolbarIcon.ClearValue(WidthProperty);
                ToolbarIcon.ClearValue(HeightProperty);
                ToolbarIcon.ClearValue(RenderOptions.BitmapScalingModeProperty);
                ToolbarIcon.ClearValue(UseLayoutRoundingProperty);
                ToolbarIcon.ClearValue(SnapsToDevicePixelsProperty);
                setIconBinding();
                ToolbarIcon.ClearValue(MarginProperty);
                LauncherButton.ClearValue(HorizontalAlignmentProperty);
                LauncherButton.ClearValue(VerticalAlignmentProperty);
                MonitorOffset.SetTag(LauncherButton, "ToolbarButtonBox");
            }
        }

        public ToolbarButton()
        {
            InitializeComponent();

            setIconBinding();
            DataContextChanged += (s, e) => ApplyProgramIcon();

            // After every layout: cheap (it only sets a margin when the place has changed), and a margin set here is laid out before the
            // frame is drawn.
            DependencyPropertyDescriptor pressedDescriptor = DependencyPropertyDescriptor.FromProperty(System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, typeof(Button));
            Loaded += (s, e) =>
            {
                LayoutUpdated += ToolbarButton_OnLayoutUpdated;
                pressedDescriptor.AddValueChanged(LauncherButton, ToolbarButton_OnPressedChanged);
                PlaceIcon();
                TrimHoverGlass();
            };
            Unloaded += (s, e) =>
            {
                LayoutUpdated -= ToolbarButton_OnLayoutUpdated;
                pressedDescriptor.RemoveValueChanged(LauncherButton, ToolbarButton_OnPressedChanged);
                ToolbarIcon.Effect = null;
            };

            LauncherButton.MouseEnter += (s, e) => SetIconGlow(true);
            LauncherButton.MouseLeave += (s, e) => SetIconGlow(false);
        }

        // The icon of a pin glows a little while the pointer is over it (in the tab's accent colour: the colour the icon mostly is), coming up quickly and going
        // more quickly still. The effect is on the icon only while it glows.
        private const double IconGlowOpacity = 0.7;
        private const double IconGlowRadius = 9;

        private void SetIconGlow(bool on)
        {
            if (!Stretched)
            {
                on = false;
            }

            if (on)
            {
                if (ToolbarIcon.Effect is not DropShadowEffect glow)
                {
                    Color color = Utilities.HotTrackGlow.IconColorOf(ToolbarIcon);
                    glow = new DropShadowEffect
                    {
                        Color = color,
                        BlurRadius = IconGlowRadius,
                        ShadowDepth = 0,
                        Opacity = 0,
                        RenderingBias = RenderingBias.Performance,
                    };
                    ToolbarIcon.Effect = glow;
                }

                glow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(IconGlowOpacity, TimeSpan.FromMilliseconds(180)));
            }
            else if (ToolbarIcon.Effect is DropShadowEffect glow)
            {
                var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(110));
                fade.Completed += (s, e) =>
                {
                    if (!LauncherButton.IsMouseOver && ToolbarIcon.Effect is DropShadowEffect current && current.Opacity <= 0.001)
                    {
                        ToolbarIcon.Effect = null;
                    }
                };
                glow.BeginAnimation(DropShadowEffect.OpacityProperty, fade);
            }
        }

        // The hover glass of Windows 7 (the picture's state 8) is not drawn as the frame of a tab is: the frame has a dark pixel and a bright one at
        // each side (two lines in from the edge), the glass a dark and a bright one at the left and a dark and a bright one at the right, so it
        // came out a pixel wider than the frame beside it (an odd width between its bright lines, 29 where the tab has 28). Its right side
        // is taken in by a device pixel, which puts its lines where the frame's are.
        private void TrimHoverGlass()
        {
            if (!Stretched || LauncherButton.Template == null)
            {
                return;
            }

            LauncherButton.ApplyTemplate();
            if (LauncherButton.Template.FindName("HoverGlass", LauncherButton) is Utilities.NineSlice glass && glass.State == 8)
            {
                double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
                glass.Margin = new Thickness(0, 0, 1 / (dpi > 0 ? dpi : 1), 0);
            }
        }

        private void ToolbarButton_OnLayoutUpdated(object sender, EventArgs e)
        {
            PlaceIcon();
            UpdateReflection();
        }

        private void ToolbarButton_OnPressedChanged(object sender, EventArgs e)
        {
            PlaceIcon();
            UpdateReflection();
        }

        private void setIconBinding(string forcedPath = null)
        {
            string bindingPath = "SmallIcon";
            bool useLargeIcons = Settings.Instance.TaskbarScale > 1 || (Application.Current.FindResource("UseLargeIcons") as bool? ?? false);

            if (useLargeIcons || forcedPath != null)
            {
                bindingPath = forcedPath ?? "LargeIcon";
            }

            Binding iconBinding = new Binding(bindingPath);
            iconBinding.Mode = BindingMode.OneWay;
            ToolbarIcon.SetBinding(Image.SourceProperty, iconBinding);
        }
    }
}
