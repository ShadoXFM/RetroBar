using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;
using ManagedShell.UWPInterop;
using Microsoft.Win32;
using RetroBar.Utilities;
using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace RetroBar.Controls
{
    /// <summary>
    /// Interaction logic for Clock.xaml
    /// </summary>
    public partial class Clock : UserControl
    {
        public static readonly DependencyProperty NowProperty = DependencyProperty.Register(nameof(Now), typeof(DateTime), typeof(Clock));

        public DateTime Now
        {
            get => (DateTime)GetValue(NowProperty);
            set => SetValue(NowProperty, value);
        }

        private readonly DispatcherTimer _clock = new DispatcherTimer(DispatcherPriority.Background);
        private bool _isLoaded;

        private const int LOCALE_NAME_MAX_LENGTH = 85;

        /// <summary>The button is down on the clock: the theme's template shows its pressed glass (see ClockTemplateKey).</summary>
        public static readonly DependencyProperty IsPressedLookProperty = DependencyProperty.Register(
            nameof(IsPressedLook), typeof(bool), typeof(Clock), new PropertyMetadata(false, (d, e) => ((Clock)d).ApplyPressedLook((bool)e.NewValue)));

        public bool IsPressedLook
        {
            get => (bool)GetValue(IsPressedLookProperty);
            private set => SetValue(IsPressedLookProperty, value);
        }

        // The pressed look is set on the template's own parts (the glass of a pressed tab, and the text a pixel right and down, as a tab's content is).
        private void ApplyPressedLook(bool pressed)
        {
            if (Template == null)
            {
                return;
            }

            ApplyTemplate();
            if (Template.FindName("ClockDownGlass", this) is UIElement glass)
            {
                glass.Visibility = pressed ? Visibility.Visible : Visibility.Collapsed;
            }

            if (Template.FindName("ClockContent", this) is FrameworkElement content)
            {
                // (A render transform: a margin would make the clock larger, and what is at its left would be moved.)
                double pixel = 1 / VisualTreeHelper.GetDpi(this).DpiScaleX;
                content.RenderTransform = pressed ? new TranslateTransform(pixel, pixel) : null;
            }
        }

        public Clock()
        {
            InitializeComponent();
            DataContext = this;

            _clock.Interval = TimeSpan.FromMilliseconds(200);
            _clock.Tick += Clock_Tick;
        }

        private void Initialize()
        {
            UpdateUserCulture();
            if (Settings.Instance.ShowClock)
            {
                StartClock();
            }
            else
            {
                Visibility = Visibility.Collapsed;
            }

            Settings.Instance.PropertyChanged += Settings_PropertyChanged;
            SystemEvents.TimeChanged += TimeChanged;
            SystemEvents.UserPreferenceChanged += UserPreferenceChanged;
        }

        private void StartClock()
        {
            SetTime();

            _clock.Start();

            Visibility = Visibility.Visible;
        }

        private void StopClock()
        {
            _clock.Stop();

            Visibility = Visibility.Collapsed;
        }

        private void Settings_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(Settings.ShowClock):
                    if (Settings.Instance.ShowClock)
                    {
                        StartClock();
                    }
                    else
                    {
                        StopClock();
                    }
                    break;
                case nameof(Settings.ShowClockSeconds):
                case nameof(Settings.OverrideClockFormat):
                case nameof(Settings.ClockFormat):
                case nameof(Settings.OverrideAMPMDesignators):
                case nameof(Settings.AMDesignator):
                case nameof(Settings.PMDesignator):
                    UpdateUserCulture();
                    break;
            }
        }

        private void Clock_Tick(object sender, EventArgs args)
        {
            SetTime();
        }

        private void TimeChanged(object sender, EventArgs e)
        {
            TimeZoneInfo.ClearCachedData();
        }

        private static void SetConverterCultureRecursively(DependencyObject main, CultureInfo ci)
        {
            if (main != null)
            {
                var binding = BindingOperations.GetBinding(main, TextBlock.TextProperty);

                if (binding != null)
                {
                    BindingOperations.SetBinding(main, TextBlock.TextProperty,
                        new Binding(binding.Path.Path)
                            { StringFormat = binding.StringFormat, ConverterCulture = ci });
                }

                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(main); i++)
                {
                    if (VisualTreeHelper.GetChild(main, i) is UIElement sub)
                    {
                        SetConverterCultureRecursively(sub, ci);
                    }
                }
            }
        }

        private void UpdateUserCulture()
        {
            CultureInfo userCulture;

            try
            {
                string localeName = GetUserDefaultLocaleNameWrapper();

                if (!string.IsNullOrEmpty(localeName))
                {
                    userCulture = new CultureInfo(localeName);
                }
                else
                {
                    // Fallback: use LCID if locale name isn't available.
                    int lcid = GetUserDefaultLCID();
                    userCulture = new CultureInfo(lcid);
                }
            }
            catch (Exception e)
            {
                ShellLogger.Error($"Clock: Unable to get the user culture: {e.Message}, defaulting to current culture");
                userCulture = CultureInfo.CurrentCulture;
            }

            if (userCulture.IsReadOnly)
            {
                userCulture = (CultureInfo)userCulture.Clone();
            }

            if (Settings.Instance.ShowClockSeconds)
            {
                userCulture.DateTimeFormat.ShortTimePattern = userCulture.DateTimeFormat.LongTimePattern;
            }

            // Override culture info if desired, inserting newlines where appropriate
            if (Settings.Instance.OverrideClockFormat && !string.IsNullOrEmpty(Settings.Instance.ClockFormat))
            {
                userCulture.DateTimeFormat.ShortTimePattern = Settings.Instance.ClockFormat.Replace("\\n", "\n");
            }

            if (Settings.Instance.OverrideAMPMDesignators)
            {
                if (Settings.Instance.AMDesignator != "")
                {
                    userCulture.DateTimeFormat.AMDesignator = Settings.Instance.AMDesignator;
                }
                if (Settings.Instance.PMDesignator != "")
                {
                    userCulture.DateTimeFormat.PMDesignator = Settings.Instance.PMDesignator;
                }
            }

            SetConverterCultureRecursively(this, userCulture);
            SetConverterCultureRecursively(ClockTip, userCulture);
        }

        private void UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.Locale)
            {
                CultureInfo.CurrentCulture.ClearCachedData();
                UpdateUserCulture();
            }
        }

        private void SetTime()
        {
            Now = DateTime.Now;
        }

        private static string GetUserDefaultLocaleNameWrapper()
        {
            var sb = new StringBuilder(LOCALE_NAME_MAX_LENGTH);
            int ret = GetUserDefaultLocaleName(sb, sb.Capacity);
            return ret > 0 ? sb.ToString() : null;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetUserDefaultLocaleName(StringBuilder lpLocaleName, int cchLocaleName);

        [DllImport("kernel32.dll")]
        private static extern int GetUserDefaultLCID();

        // The click is done when the button is let go over the clock, as a tab's is: the clock has its pressed look while the button is down (it
        // would not be seen if the flyout opened at the press, which keeps the program busy for a moment).
        private void Clock_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (Settings.Instance.ClockClickAction == ClockClickOption.DoNothing)
            {
                return;
            }

            e.Handled = true;
            CaptureMouse();
            IsPressedLook = true;
        }

        private bool PointerIsOnClock(MouseEventArgs e)
        {
            // (The area to click reaches past the clock's box: see the theme's template.)
            Point position = e.GetPosition(this);
            return position.X >= -3 && position.Y >= -24 && position.X < ActualWidth && position.Y < ActualHeight + 24;
        }

        private void Clock_OnMouseMove(object sender, MouseEventArgs e)
        {
            if (IsMouseCaptured)
            {
                IsPressedLook = PointerIsOnClock(e);
            }
        }

        private void Clock_OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!IsMouseCaptured)
            {
                return;
            }

            bool inside = PointerIsOnClock(e);
            ReleaseMouseCapture();
            IsPressedLook = false;
            e.Handled = true;
            if (inside)
            {
                RunClockClick();
            }
        }

        private void RunClockClick()
        {
            switch (Settings.Instance.ClockClickAction)
            {
                case ClockClickOption.OpenModernCalendar:
                    Point screenPosition = PointToScreen(new(0, 0));
                    ManagedShell.Interop.NativeMethods.Rect rect = new(
                        (int)screenPosition.X, (int)screenPosition.Y,
                        (int)(screenPosition.X + RenderSize.Width),
                        (int)(screenPosition.Y + RenderSize.Height)
                    );
                    ImmersiveShellHelper.ShowClockFlyout(rect);
                    break;
                case ClockClickOption.OpenAeroCalendar:
                    IntPtr hWnd = (PresentationSource.FromVisual(this) as System.Windows.Interop.HwndSource).Handle;
                    ClockFlyoutLauncher.ShowAeroClockFlyout(hWnd);
                    break;
                case ClockClickOption.OpenGadgetCalendar:
                case ClockClickOption.OpenGadgetSidebar:
                    ToggleFlyout();
                    break;
                case ClockClickOption.OpenNotificationCenter:
                    if (EnvironmentHelper.IsWindows10RS4OrBetter)
                    {
                        ImmersiveShellHelper.ShowActionCenter();
                    }
                    else
                    {
                        ShellHelper.ShowActionCenter();
                    }
                    break;
            }
        }

        private void Clock_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            ShellHelper.StartProcess("timedate.cpl");

            e.Handled = true;
        }

        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            if (!_isLoaded)
            {
                Initialize();

                _isLoaded = true;
            }
        }

        private void UserControl_Unloaded(object sender, RoutedEventArgs e)
        {
            StopClock();

            Settings.Instance.PropertyChanged -= Settings_PropertyChanged;
            SystemEvents.TimeChanged -= TimeChanged;
            SystemEvents.UserPreferenceChanged -= UserPreferenceChanged;

            _isLoaded = false;
        }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            UpdateUserCulture();
        }
    }
}