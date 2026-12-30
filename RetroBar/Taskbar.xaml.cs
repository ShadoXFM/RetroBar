using System.Collections.Generic;
using ManagedShell;
using ManagedShell.AppBar;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;
using ManagedShell.Interop;
using ManagedShell.WindowsTray;
using RetroBar.Utilities;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Application = System.Windows.Application;

namespace RetroBar
{
    /// <summary>
    /// Interaction logic for Taskbar.xaml
    /// </summary>
    public partial class Taskbar : AppBarWindow
    {
        public bool IsLocked => Settings.Instance.LockTaskbar;

        public bool IsScaled => DpiScale > 1 || Settings.Instance.TaskbarScale > 1;

        public static readonly DependencyProperty IsMediaPlayingProperty = DependencyProperty.Register(
            nameof(IsMediaPlaying), typeof(bool), typeof(Taskbar), new PropertyMetadata(false));

        /// <summary>
        /// Set by MediaPlayer whenever it starts/stops actively playing - lets the Tray
        /// GroupBox's own template (see System.xaml's TrayBoxBevel tag Binding) shrink the tray
        /// box's left-side "no media" extension back down while media is playing, via a
        /// per-monitor MonitorOffset.Tag switch - the same pattern TaskButton already uses for
        /// its own active-state tag (see TaskStateToMonitorTagConverter).
        /// </summary>
        public bool IsMediaPlaying
        {
            get => (bool)GetValue(IsMediaPlayingProperty);
            set => SetValue(IsMediaPlayingProperty, value);
        }

        public static readonly DependencyProperty IsCpuTempShownProperty = DependencyProperty.Register(
            nameof(IsCpuTempShown), typeof(bool), typeof(Taskbar), new PropertyMetadata(false, (d, e) => ((Taskbar)d).UpdateTrayContentFlags()));

        /// <summary>
        /// Set by CpuTempDisplay whenever it shows/hides itself (Settings.ShowCpuTemp off, or the
        /// CpuTempHelper process isn't currently writing fresh readings) - lets WeatherDisplay
        /// use a different per-monitor position when there's no CPU temp reading next to it to
        /// leave room for, via a MonitorOffset.Tag switch - same pattern as IsMediaPlaying above.
        /// </summary>
        public bool IsCpuTempShown
        {
            get => (bool)GetValue(IsCpuTempShownProperty);
            set => SetValue(IsCpuTempShownProperty, value);
        }

        public static readonly DependencyProperty IsWeatherShownProperty = DependencyProperty.Register(
            nameof(IsWeatherShown), typeof(bool), typeof(Taskbar), new PropertyMetadata(false, (d, e) => ((Taskbar)d).UpdateTrayContentFlags()));

        public static readonly DependencyProperty IsWeatherInTrayProperty = DependencyProperty.Register(
            nameof(IsWeatherInTray), typeof(bool), typeof(Taskbar), new PropertyMetadata(false));

        public static readonly DependencyProperty IsCpuTempInTrayProperty = DependencyProperty.Register(
            nameof(IsCpuTempInTray), typeof(bool), typeof(Taskbar), new PropertyMetadata(false));

        /// <summary>Whether the weather is in the tray box (not in the box of its own it has in the Windows 11 style): with the CPU temperature and the media player, what decides whether the tray box holds anything but the tray icons and the clock.</summary>
        public bool IsWeatherInTray
        {
            get => (bool)GetValue(IsWeatherInTrayProperty);
            private set => SetValue(IsWeatherInTrayProperty, value);
        }

        /// <summary>Whether the CPU temperature is in the tray box (see <see cref="IsWeatherInTray"/>).</summary>
        public bool IsCpuTempInTray
        {
            get => (bool)GetValue(IsCpuTempInTrayProperty);
            private set => SetValue(IsCpuTempInTrayProperty, value);
        }

        internal void UpdateTrayContentFlags()
        {
            IsWeatherInTray = IsWeatherShown && !_windows11Applied;
            IsCpuTempInTray = IsCpuTempShown && !_windows11Applied;
            if (RamDisplayControl != null)
            {
                RamDisplayControl.InTray = !_windows11Applied && !NetworkDisplayControl.IsVisible;
                NetworkDisplayControl.InTray = !_windows11Applied;

                // Whichever of them is the last in the tray box has room at its right.
                CpuTempDisplayControl.TrayRoom = !_windows11Applied && !RamDisplayControl.IsVisible && !NetworkDisplayControl.IsVisible ? Controls.RamDisplay.TrayRoomSize : 0;

                // The graphs and the weather in words are the Windows 11 style's, each with an option of its own.
                WeatherDisplayControl.Details = _windows11Applied && Settings.Instance.WidgetDetails;
                // The PC's readings in two rows with meters (Taskbar.Stats.cs) have no small line graphs.
                bool twoRows = _windows11Applied && Settings.Instance.WidgetTwoRows;
                bool graphs = _windows11Applied && Settings.Instance.WidgetGraphs && !twoRows;
                CpuTempDisplayControl.Details = graphs;
                RamDisplayControl.Details = graphs;
                NetworkDisplayControl.Details = graphs;
                ApplyStatsLook(twoRows);
                UpdateWidgetGraphSizes();
            }
        }

        // The small graphs of the widgets (the CPU temperature's, the memory's, the network's, the graphics card's and the disk's): looked for in
        // the visual tree each time (a control that is not shown has none yet, until it is laid out, so they are not all there at the start).
        private readonly System.Collections.Generic.List<Controls.Sparkline> _widgetGraphs = new System.Collections.Generic.List<Controls.Sparkline>();
        private readonly System.Collections.Generic.HashSet<Controls.Sparkline> _hookedGraphs = new System.Collections.Generic.HashSet<Controls.Sparkline>();
        private bool _graphPassQueued;

        private void CollectWidgetGraphs()
        {
            static void Collect(System.Windows.DependencyObject parent, System.Collections.Generic.List<Controls.Sparkline> found)
            {
                for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
                {
                    System.Windows.DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                    if (child is Controls.Sparkline line)
                    {
                        found.Add(line);
                    }

                    Collect(child, found);
                }
            }

            _widgetGraphs.Clear();
            Collect(WeatherGroup, _widgetGraphs);
            foreach (Controls.Sparkline line in _widgetGraphs)
            {
                if (_hookedGraphs.Add(line))
                {
                    line.IsVisibleChanged += (sender, args) => UpdateWidgetGraphSizes();
                }
            }
        }

        private const double WidgetGraphWidth = 18;
        private const double WideWidgetGraphWidth = 32;

        // With two graphs or fewer on the bar there is room: they are wider.
        private void UpdateWidgetGraphSizes()
        {
            CollectWidgetGraphs();
            if (!_graphPassQueued)
            {
                // And again when the window is idle: what has just been shown is laid out then.
                _graphPassQueued = true;
                Dispatcher.BeginInvoke(new System.Action(() =>
                {
                    _graphPassQueued = false;
                    CollectWidgetGraphs();
                    ApplyWidgetGraphSizes();
                }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }

            ApplyWidgetGraphSizes();
        }

        private void ApplyWidgetGraphSizes()
        {
            int shown = 0;
            foreach (Controls.Sparkline line in _widgetGraphs)
            {
                if (line.IsVisible)
                {
                    shown++;
                }
            }

            double width = shown > 0 && shown <= 2 ? WideWidgetGraphWidth : WidgetGraphWidth;
            foreach (Controls.Sparkline line in _widgetGraphs)
            {
                if (line.Width != width)
                {
                    line.Width = width;
                }
            }
        }

        /// <summary>
        /// Set by WeatherDisplay whenever it shows/hides itself (Settings.ShowWeather) - with IsMediaPlaying and IsCpuTempShown, what
        /// decides whether the tray box holds anything but the tray icons and the clock (see TrayAloneToMonitorTagConverter).
        /// </summary>
        public bool IsWeatherShown
        {
            get => (bool)GetValue(IsWeatherShownProperty);
            set => SetValue(IsWeatherShownProperty, value);
        }

        private double _unlockedMargin;
        public double DesiredRowHeight { get; private set; }

        public int Rows
        {
            // A per-monitor RowCount in monitor-adjustments.json overrides the global setting on
            // just this monitor - how many task buttons fit before they're silently dropped (see
            // TaskList.SetTaskButtonWidth) depends on this monitor's own available width in DIPs,
            // which a single shared RowCount can't account for. The setter still targets the
            // global setting: this override is static hand-edited config, not something the
            // in-app row +/- hotkeys are meant to reach into.
            get => MonitorAdjustments.GetRowCount(Screen?.DeviceName) ?? Settings.Instance.RowCount;
            set => Settings.Instance.RowCount = value;
        }

        private bool _startMenuOpen;
        private LowLevelMouseHook _mouseDragHook;
        private Point? _mouseDragStart = null;
        private bool _mouseDragResize = false;
        private readonly DictionaryManager _dictionaryManager;
        private readonly ShellManager _shellManager;
        private readonly StartMenuMonitor _startMenuMonitor;
        private readonly Updater _updater;
        private bool _fullScreenSuppressed;
        private int _openMenus;
        
        public WindowManager windowManager;
        public HotkeyManager hotkeyManager;

        public Taskbar(WindowManager windowManager, DictionaryManager dictionaryManager, ShellManager shellManager, StartMenuMonitor startMenuMonitor, Updater updater, HotkeyManager hotkeyManager, AppBarScreen screen, AppBarEdge edge, AppBarMode mode)
            : base(shellManager.AppBarManager, shellManager.ExplorerHelper, shellManager.FullScreenHelper, screen, edge, mode, 0)
        {
            _dictionaryManager = dictionaryManager;
            _shellManager = shellManager;
            _startMenuMonitor = startMenuMonitor;
            _updater = updater;
            this.windowManager = windowManager;
            this.hotkeyManager = hotkeyManager;

            InitializeComponent();
            GpuDisplayControl.PopupHost = CpuTempDisplayControl;
            RamDisplayControl.IsVisibleChanged += (s, e) => UpdateTrayContentFlags();
            NetworkDisplayControl.IsVisibleChanged += (s, e) => UpdateTrayContentFlags();
            Loaded += (s, e) => UpdateWidgetGraphSizes();
            GpuDisplayControl.IsVisibleChanged += (s, e) => UpdateWidgetGraphSizes();
            DiskDisplayControl.IsVisibleChanged += (s, e) => UpdateWidgetGraphSizes();
            DataContext = _shellManager;
            StartButton.StartMenuMonitor = startMenuMonitor;

            RecalculateSize(false);

            AllowsTransparency = mode == AppBarMode.AutoHide || (Application.Current.FindResource("AllowsTransparency") as bool? ?? false);

            FlowDirection = Application.Current.FindResource("flow_direction") as FlowDirection? ?? FlowDirection.LeftToRight;

            Settings.Instance.PropertyChanged += Settings_PropertyChanged;
            MonitorAdjustments.Changed += MonitorAdjustments_Changed;

            if (Settings.Instance.ShowQuickLaunch)
            {
                QuickLaunchToolbar.Visibility = Visibility.Visible;
            }

            UpdateShowDesktopButtonVisibility();

            UpdateStartButton();
            InitializeTaskbarStyle();

            StartWorkAreaWatchdog();

            AutoHideElement = TaskbarContentControl;

            // The faint light of the things on the bar, on its edge (see TaskbarReflection).
            TaskbarReflection.Attach(TaskbarDock, () => AppBarEdge);

            // The gradient across the taskbar starts at the weather widget, which is only known after layout.
            Loaded += (s, e) => TaskbarContentControl.LayoutUpdated += (s2, e2) => UpdateGradient();

            PropertyChanged += Taskbar_PropertyChanged;

            _startMenuMonitor.StartMenuVisibilityChanged += StartMenuMonitor_StartMenuVisibilityChanged;
            _shellManager.TasksService.WindowActivated += TasksService_WindowActivated;
        }

        private void TasksService_WindowActivated(object sender, ManagedShell.WindowsTasks.WindowEventArgs e)
        {
            // If full-screen is suppressed, and a full-screen window is activated, it's time to un-suppress.

            if (!_fullScreenSuppressed)
            {
                return;
            }

            _fullScreenSuppressed = false;

            if (!HasFullScreenApp())
            {
                return;
            }

            for (int i = 0; i < _fullScreenHelper.FullScreenApps.Count; i++)
            {
                if (_fullScreenHelper.FullScreenApps[i].hWnd == e.Window.Handle)
                {
                    base.OnFullScreenEnter(_fullScreenHelper.FullScreenApps[i]);
                    return;
                }
            }
        }

        private void StartMenuMonitor_StartMenuVisibilityChanged(object sender, StartMenuMonitor.StartMenuMonitorEventArgs e)
        {
            if (!HasFullScreenApp() || !e.Visible)
            {
                return;
            }

            _fullScreenSuppressed = true;
            base.OnFullScreenLeave();
        }

        /// <summary>The height the taskbar is meant to have, in DIPs (its window is taller than that for a moment when it starts).</summary>
        public double BarHeight => DesiredHeight;

        private void MonitorAdjustments_Changed(object sender, EventArgs e)
        {
            // Fires on a background (file-watcher) thread; RowCount and HeightAdjustment are the
            // only fields here that affect window size/Rows, but there's no cheap way to tell from
            // this event alone whether either of those is what changed, so this just always
            // re-checks - redundant but harmless when it wasn't.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                PeekDuringAutoHide();
                RecalculateSize();
                OnPropertyChanged(nameof(Rows));
            }));
        }

        // ---- the optional gradient across the taskbar (TaskbarBackgroundStart/End in the theme)
        private Border _gradientOverlay;
        private Color _gradientStart;
        private Color _gradientEnd;
        private double _gradientOffset = -1;

        /// <summary>
        /// Paints the theme's gradient over the taskbar, from its first color at the left edge to the second at the right edge.
        /// Does nothing (and clears it) while the theme has no opaque color for it.
        /// </summary>
        private void UpdateGradient()
        {
            // The template is built again when a theme is applied (its style is a new object then), with a new overlay in it.
            Border overlay = TaskbarContentControl.Template?.FindName("GradientOverlay", TaskbarContentControl) as Border;
            if (!ReferenceEquals(overlay, _gradientOverlay))
            {
                _gradientOverlay = overlay;
                _gradientOffset = -1;
            }

            if (_gradientOverlay == null || _gradientOverlay.ActualWidth <= 0)
            {
                return;
            }

            // Either end left transparent (not set by the theme) is the theme's own face, ButtonFace; neither set is no gradient.
            Color face = (Application.Current.TryFindResource("ButtonFace") as SolidColorBrush)?.Color ?? Colors.Transparent;
            Color start = Application.Current.TryFindResource("TaskbarBackgroundStart") is Color s ? s : Colors.Transparent;
            Color end = Application.Current.TryFindResource("TaskbarBackgroundEnd") is Color e ? e : Colors.Transparent;
            bool gradient = start.A > 0 || end.A > 0;
            if (start.A == 0)
            {
                start = face;
            }

            if (end.A == 0)
            {
                end = face;
            }

            if (!gradient)
            {
                if (_gradientOffset != -2)
                {
                    _gradientOverlay.Background = Brushes.Transparent;
                    _gradientOffset = -2;
                }

                return;
            }

            // From the left edge of the taskbar to the right (the same on a vertical taskbar), across everything on it.
            double offset = 0;
            if (offset == _gradientOffset && start == _gradientStart && end == _gradientEnd)
            {
                return;
            }

            _gradientOffset = offset;
            _gradientStart = start;
            _gradientEnd = end;

            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            brush.GradientStops.Add(new GradientStop(start, offset));
            brush.GradientStops.Add(new GradientStop(end, 1));
            brush.Freeze();
            _gradientOverlay.Background = brush;
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Settings.Theme))
            {
                // (After the theme has been applied.)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _gradientOffset = -1;
                    UpdateGradient();
                }), DispatcherPriority.Loaded);

                bool newTransparency = AppBarMode == AppBarMode.AutoHide || (Application.Current.FindResource("AllowsTransparency") as bool? ?? false);

                if (AllowsTransparency != newTransparency && Screen.Primary)
                {
                    // Transparency cannot be changed on an open window.
                    windowManager.ReopenTaskbars();
                    return;
                }

                UpdateBlur();
                PeekDuringAutoHide();
                RecalculateSize();
            }
            else if (e.PropertyName == nameof(Settings.ShowQuickLaunch))
            {
                if (Settings.Instance.ShowQuickLaunch)
                {
                    QuickLaunchToolbar.Visibility = Visibility.Visible;
                }
                else
                {
                    QuickLaunchToolbar.Visibility = Visibility.Collapsed;
                }
            }
            else if (e.PropertyName == nameof(Settings.Edge))
            {
                PeekDuringAutoHide();
                AppBarEdge = Settings.Instance.Edge;
                UpdatePosition();
            }
            else if (e.PropertyName == nameof(Settings.Language))
            {
                FlowDirection newFlowDirection = Application.Current.FindResource("flow_direction") as FlowDirection? ?? FlowDirection.LeftToRight;

                if (FlowDirection != newFlowDirection && Screen.Primary)
                {
                    // It is necessary to reopen the taskbars to refresh menu sizes.
                    windowManager.ReopenTaskbars();
                    return;
                }
            }
            else if (e.PropertyName == nameof(Settings.ShowDesktopButton) || e.PropertyName == nameof(Settings.PeekAtDesktop))
            {
                UpdateShowDesktopButtonVisibility();
            }
            else if (e.PropertyName == nameof(Settings.TaskbarScale))
            {
                PeekDuringAutoHide();
                RecalculateSize();
                OnPropertyChanged(nameof(IsScaled));
            }
            else if (e.PropertyName == nameof(Settings.AutoHide))
            {
                bool newTransparency = Settings.Instance.AutoHide || (Application.Current.FindResource("AllowsTransparency") as bool? ?? false);

                if (AllowsTransparency == newTransparency)
                {
                    AppBarMode = Settings.Instance.AutoHide ? AppBarMode.AutoHide : AppBarMode.Normal;
                }
                else if (Screen.Primary)
                {
                    // Auto hide requires transparency
                    // Transparency cannot be changed on an open window.
                    windowManager.ReopenTaskbars();
                }
            }
            else if (e.PropertyName == nameof(Settings.LockTaskbar))
            {
                OnPropertyChanged(nameof(IsLocked));
                PeekDuringAutoHide();
                RecalculateSize();
            }
            else if (e.PropertyName == nameof(Settings.RowCount))
            {
                PeekDuringAutoHide();
                RecalculateSize();
                OnPropertyChanged(nameof(Rows));
            }
            else if (e.PropertyName == nameof(Settings.TaskbarWidth))
            {
                PeekDuringAutoHide();
                RecalculateSize();
            }
            else if (e.PropertyName == nameof(Settings.ShowStartButtonMultiMon) || e.PropertyName == nameof(Settings.ShowStartButton))
            {
                UpdateStartButton();
            }
            else if (e.PropertyName == nameof(Settings.AutoHideTransparent))
            {
                PeekDuringAutoHide();
            }
            else if (e.PropertyName == nameof(Settings.AllowBlurBehind) || e.PropertyName == nameof(Settings.TransparentTaskbar))
            {
                UpdateBlur();
            }
        }

        // ManagedShell asks Windows for the acrylic kind of blur-behind. A theme with a BlurBehindKind of 3 (the plain kind, the one the
        // glass of Windows 7 was) gets that one instead, alone: not asked for together with the acrylic.
        private void UpdateBlur()
        {
            bool allows = AllowsBlur();
            if (allows && Handle != IntPtr.Zero && Application.Current.TryFindResource("BlurBehindKind") is int kind && kind != 4)
            {
                var accent = new AccentPolicy { AccentState = kind };
                int size = System.Runtime.InteropServices.Marshal.SizeOf(accent);
                IntPtr buffer = System.Runtime.InteropServices.Marshal.AllocHGlobal(size);
                try
                {
                    System.Runtime.InteropServices.Marshal.StructureToPtr(accent, buffer, false);
                    var data = new WindowCompositionAttributeData { Attribute = 19 /* WCA_ACCENT_POLICY */, SizeOfData = size, Data = buffer };
                    SetWindowCompositionAttribute(Handle, ref data);
                }
                finally
                {
                    System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer);
                }

                return;
            }

            SetBlur(allows);
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;
            public int GradientColor;
            public int AnimationId;
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        // ---- the system's blur is a few frames behind, and a window that goes from under the bar fast can leave its blur there until something makes
        // the compositor draw the bar again (taking a screenshot did): when a window that is over the bar changes place, shows or hides, the bar's
        // blur is asked for again once things have settled.
        private System.Windows.Threading.DispatcherTimer _blurRefresh;
        private static IntPtr _blurHook;
        private static readonly WinEventProc BlurHookProc = OnBlurWinEvent;
        private static readonly List<Taskbar> BlurBars = new();

        private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out NativeMethods.Rect rect);

        private void WatchBlur()
        {
            if (_blurRefresh != null || !(Application.Current.TryFindResource("BlurBehindKind") is int))
            {
                return;
            }

            _blurRefresh = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _blurRefresh.Tick += (s, e) =>
            {
                _blurRefresh.Stop();
                UpdateBlur();
            };
            lock (BlurBars)
            {
                BlurBars.Add(this);
            }

            if (_blurHook == IntPtr.Zero)
            {
                // EVENT_OBJECT_DESTROY .. EVENT_OBJECT_LOCATIONCHANGE (0x8001 - 0x800B), called back on this thread.
                _blurHook = SetWinEventHook(0x8001, 0x800B, IntPtr.Zero, BlurHookProc, 0, 0, 0);
            }
        }

        private static void OnBlurWinEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (idObject != 0 || hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out NativeMethods.Rect moved))
            {
                return;
            }

            Taskbar[] bars;
            lock (BlurBars)
            {
                bars = BlurBars.ToArray();
            }

            foreach (Taskbar bar in bars)
            {
                if (!bar.Dispatcher.CheckAccess() || bar.Handle == IntPtr.Zero || hwnd == bar.Handle || bar._blurRefresh == null)
                {
                    continue;
                }

                if (GetWindowRect(bar.Handle, out NativeMethods.Rect mine) && moved.Left < mine.Right && moved.Right > mine.Left && moved.Top < mine.Bottom && moved.Bottom > mine.Top)
                {
                    // (Again from now: it is the last change that counts.)
                    bar._blurRefresh.Stop();
                    bar._blurRefresh.Start();
                }
            }
        }

        #region AppBarWindow overrides
        protected override void OnSourceInitialized(object sender, EventArgs e)
        {
            base.OnSourceInitialized(sender, e);

            SetLayoutRounding();
            UpdateBlur();
            WatchBlur();
            UpdateTrayPosition();
        }
        
        protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // A bar that had to be kept on its edge (see KeepOnEdge) answers the desktop's "your place may have changed" itself: the
            // library's way would register the wrong place again.
            if (_keptOnEdge && msg == AppBarCallbackMessage && wParam.ToInt64() == AbnPosChanged)
            {
                RegisterTruePlace(onlyIfNotReserved: true);
                handled = true;
                return IntPtr.Zero;
            }

            base.WndProc(hwnd, msg, wParam, lParam, ref handled);

            if (msg == (int)NativeMethods.WM.WINDOWPOSCHANGING)
            {
                KeepOnEdge(lParam);
            }

            if ((msg == (int)NativeMethods.WM.SYSCOLORCHANGE || 
                    msg == (int)NativeMethods.WM.SETTINGCHANGE) && 
                Settings.Instance.Theme.StartsWith(DictionaryManager.THEME_DEFAULT))
            {
                handled = true;

                // If the color scheme changes, re-apply the current theme to get updated colors.
                _dictionaryManager.SetThemeFromSettings();
            }
            else if (msg == (int)NativeMethods.WM.SETTINGCHANGE && wParam == (IntPtr)NativeMethods.SPI.SETWORKAREA && Settings.Instance.ShowMultiMon)
            {
                windowManager.NotifyWorkAreaChange();
            }

            return IntPtr.Zero;
        }

        // ---- keeping the space the taskbar takes from the desktop reserved
        //
        // A taskbar (an "app bar") reserves its strip of the screen by setting the monitor's work area, which is
        // what stops maximized windows from covering it. Windows resets the work area on its own when the displays
        // change (a monitor turned off or on, a resolution change) and then only tells the app bars that are
        // registered at that moment - a taskbar that misses it keeps showing, but windows are free to maximize
        // right over it. So the work area is checked every few seconds, and set again if it has lost the strip.
        private DispatcherTimer _workAreaWatchdog;

        [StructLayout(LayoutKind.Sequential)]
        private struct WatchRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WatchMonitorInfo
        {
            public int Size;
            public WatchRect Monitor;
            public WatchRect Work;
            public int Flags;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref WatchMonitorInfo info);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(IntPtr hWnd, out WatchRect rect);

        private void StartWorkAreaWatchdog()
        {
            _workAreaWatchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _workAreaWatchdog.Tick += (s, e) => EnsureWorkAreaReserved();
            _workAreaWatchdog.Start();
        }

        private bool _keptOnEdge;

        // The bar is not let float, with free desktop between it and its edge: on the second monitor after a start, Windows can answer the
        // app bar's request for its place with a height that goes with the main screen's taskbar and scale, and it gives the same answer
        // however often it is asked. So the move itself is corrected. (Over another app bar it is not floating: the work area ends before
        // them both.) Only a move across the whole of the monitor's side is looked at, which is what placing an app bar is.
        private void KeepOnEdge(IntPtr lParam)
        {
            if (AppBarMode != AppBarMode.Normal || Screen == null)
            {
                return;
            }

            var pos = NativeMethods.WINDOWPOS.FromMessage(lParam);
            var info = new WatchMonitorInfo { Size = Marshal.SizeOf<WatchMonitorInfo>() };
            if ((pos.flags & (NativeMethods.SetWindowPosFlags.SWP_NOMOVE | NativeMethods.SetWindowPosFlags.SWP_NOSIZE)) != 0 ||
                !GetMonitorInfo(Screen.HMonitor, ref info))
            {
                return;
            }

            bool across = pos.x == info.Monitor.Left && pos.x + pos.cx == info.Monitor.Right;
            bool down = pos.y == info.Monitor.Top && pos.y + pos.cy == info.Monitor.Bottom;
            int x = pos.x, y = pos.y;
            switch (AppBarEdge)
            {
                case AppBarEdge.Bottom when across && info.Work.Bottom - (pos.y + pos.cy) > 2:
                    y = info.Monitor.Bottom - pos.cy;
                    break;
                case AppBarEdge.Top when across && pos.y - info.Work.Top > 2:
                    y = info.Monitor.Top;
                    break;
                case AppBarEdge.Left when down && pos.x - info.Work.Left > 2:
                    x = info.Monitor.Left;
                    break;
                case AppBarEdge.Right when down && info.Work.Right - (pos.x + pos.cx) > 2:
                    x = info.Monitor.Right - pos.cx;
                    break;
                default:
                    return;
            }

            // (The library has just registered the place that is being corrected: the true one is registered after it.)
            Dispatcher.BeginInvoke(new Action(() => RegisterTruePlace(onlyIfNotReserved: false)));

            if (!_keptOnEdge)
            {
                _keptOnEdge = true;
                ShellLogger.Info($"Taskbar: the bar of {Screen.DeviceName} was to be placed off its edge (at {pos.x},{pos.y}); kept at {x},{y}");
            }

            pos.x = x;
            pos.y = y;
            pos.UpdateMessage(lParam);
        }

        private const long AbnPosChanged = 1;
        private const int AbmSetPos = 3;
        private static readonly int AppBarCallbackMessage = NativeMethods.RegisterWindowMessage("AppBarMessage");

        [DllImport("user32.dll")]
        private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

        // Tells the desktop where the bar is, in the screen's own pixels (the thread made per-monitor aware for the length of the call):
        // asked in the process's scaled coordinates about the bar's own window, Windows answers with the main screen's taskbar's height,
        // and reserves nothing on the bar's screen.
        private void RegisterTruePlace(bool onlyIfNotReserved)
        {
            if (AppBarMode != AppBarMode.Normal || IsClosing || Screen == null || Handle == IntPtr.Zero)
            {
                return;
            }

            IntPtr previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
            try
            {
                var info = new WatchMonitorInfo { Size = Marshal.SizeOf<WatchMonitorInfo>() };
                if (!GetWindowRect(Handle, out WatchRect bar) || !GetMonitorInfo(Screen.HMonitor, ref info))
                {
                    return;
                }

                int gap = AppBarEdge switch
                {
                    AppBarEdge.Bottom => info.Work.Bottom - bar.Top,
                    AppBarEdge.Top => bar.Bottom - info.Work.Top,
                    AppBarEdge.Left => bar.Right - info.Work.Left,
                    _ => info.Work.Right - bar.Left,
                };
                if (onlyIfNotReserved && gap <= 2)
                {
                    return;
                }

                var data = new NativeMethods.APPBARDATA
                {
                    cbSize = Marshal.SizeOf<NativeMethods.APPBARDATA>(),
                    hWnd = Handle,
                    uEdge = (int)AppBarEdge,
                    rc = new NativeMethods.Rect { Left = bar.Left, Top = bar.Top, Right = bar.Right, Bottom = bar.Bottom },
                };
                NativeMethods.SHAppBarMessage(AbmSetPos, ref data);
            }
            finally
            {
                SetThreadDpiAwarenessContext(previous);
            }
        }

        private void EnsureWorkAreaReserved()
        {
            // Only a normal taskbar reserves space (an auto-hidden one doesn't), and only once it is on its edge.
            if (AppBarMode != AppBarMode.Normal || IsClosing || Screen == null || Handle == IntPtr.Zero ||
                !GetWindowRect(Handle, out WatchRect bar))
            {
                return;
            }

            var info = new WatchMonitorInfo { Size = Marshal.SizeOf<WatchMonitorInfo>() };
            if (!GetMonitorInfo(Screen.HMonitor, ref info))
            {
                return;
            }

            // How far into the bar's strip the work area reaches (more than a pixel or two means the strip is
            // not reserved).
            int overlap = AppBarEdge switch
            {
                AppBarEdge.Bottom => info.Work.Bottom - bar.Top,
                AppBarEdge.Top => bar.Bottom - info.Work.Top,
                AppBarEdge.Left => bar.Right - info.Work.Left,
                _ => info.Work.Right - bar.Left,
            };

            // The bar must also be on the monitor's own edge for this to mean anything.
            bool onEdge = AppBarEdge switch
            {
                AppBarEdge.Bottom => Math.Abs(bar.Bottom - info.Monitor.Bottom) <= 2,
                AppBarEdge.Top => Math.Abs(bar.Top - info.Monitor.Top) <= 2,
                AppBarEdge.Left => Math.Abs(bar.Left - info.Monitor.Left) <= 2,
                _ => Math.Abs(bar.Right - info.Monitor.Right) <= 2,
            };

            if (onEdge && overlap > 2)
            {
                ShellLogger.Info($"Taskbar: the work area of {Screen.DeviceName} had lost the taskbar's strip; setting it again");
                _shellManager.AppBarManager.SetWorkArea(Screen);
            }
        }

        protected override void CustomClosing()
        {
            _workAreaWatchdog?.Stop();

            if (AllowClose)
            {
                QuickLaunchToolbar.Visibility = Visibility.Collapsed;

                Settings.Instance.PropertyChanged -= Settings_PropertyChanged;
                ReleaseTaskbarStyle();
                MonitorAdjustments.Changed -= MonitorAdjustments_Changed;
                _startMenuMonitor.StartMenuVisibilityChanged -= StartMenuMonitor_StartMenuVisibilityChanged;
                _shellManager.TasksService.WindowActivated -= TasksService_WindowActivated;
            }
        }

        protected override void SetScreenProperties(ScreenSetupReason reason)
        {
            if (reason == ScreenSetupReason.DpiChange)
            {
                // DPI change is per-monitor, update ourselves
                UpdatePosition();
                SetLayoutRounding();
                return;
            }

            if (Settings.Instance.ShowMultiMon)
            {
                // Re-create RetroBar windows based on new screen setup
                windowManager.NotifyDisplayChange(reason);
            }
            else
            {
                // Update window as necessary
                base.SetScreenProperties(reason);
            }
        }

        protected override bool ShouldAllowAutoHide()
        {
            return (!_startMenuOpen || !Screen.Primary) && _openMenus < 1 && base.ShouldAllowAutoHide();
        }

        protected override void OnAutoHideAnimationBegin(bool isHiding)
        {
            base.OnAutoHideAnimationBegin(isHiding);

            // Prevent focus indicators and tooltips while hidden
            ResetControlFocus();

            if (!isHiding && Opacity < 1)
            {
                Opacity = 1;
                OnPropertyChanged(nameof(Opacity));
            }
        }

        protected override void OnAutoHideAnimationComplete(bool isHiding)
        {
            base.OnAutoHideAnimationComplete(isHiding);

            if (isHiding && Settings.Instance.AutoHideTransparent && AllowsTransparency && AllowAutoHide)
            {
                Opacity = 0.01;
                OnPropertyChanged(nameof(Opacity));
            }
        }

        protected override void OnFullScreenEnter(FullScreenApp app)
        {
            base.OnFullScreenEnter(app);
            StartButton?.UpdateFloatingStartTopmost(false);
        }

        protected override void OnFullScreenLeave()
        {
            base.OnFullScreenLeave();
            StartButton?.UpdateFloatingStartTopmost(true);
        }
        #endregion

        #region Taskbar events
        private void Taskbar_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(DpiScale))
            {
                OnPropertyChanged(nameof(IsScaled));
            }
        }

        private void Taskbar_OnLocationChanged(object sender, EventArgs e)
        {
            UpdateTrayPosition();
            StartButton?.UpdateFloatingStartCoordinates();
        }

        private void Taskbar_OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateTrayPosition();
            StartButton?.UpdateFloatingStartCoordinates();
        }

        private void Taskbar_Deactivated(object sender, EventArgs e)
        {
            if (AppBarMode != AppBarMode.AutoHide)
            {
                // Prevent focus indicators and tooltips while not the active window
                // When auto-hide is enabled, this is performed by auto-hide events instead
                ResetControlFocus();
            }
        }
        #endregion

        #region Context menu
        private void ContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            if (_updater.IsUpdateAvailable)
            {
                UpdateAvailableMenuItem.Visibility = Visibility.Visible;
            }
        }

        private void SetTimeMenuItem_OnClick(object sender, RoutedEventArgs e)
        {
            ShellHelper.StartProcess("timedate.cpl");
        }

        private void CustomizeNotificationsMenuItem_OnClick(object sender, RoutedEventArgs e)
        {
            PropertiesWindow propWindow = PropertiesWindow.Open(_shellManager.NotificationArea, _dictionaryManager, Screen, DpiScale, Orientation == Orientation.Horizontal ? DesiredHeight : DesiredWidth);
            propWindow.OpenCustomizeNotifications();
        }

        private void TaskManagerMenuItem_OnClick(object sender, RoutedEventArgs e)
        {
            ShellHelper.StartTaskManager();
        }

        // Ends File Explorer (its windows and the shell) and brings it back. Windows starts the shell again by itself a moment after it
        // ends; if it has not by then, it is started here. RetroBar follows what the shell does (see ExplorerMonitor).
        private void RestartExplorerMenuItem_OnClick(object sender, RoutedEventArgs e)
        {
            if (EnvironmentHelper.IsAppRunningAsShell)
            {
                // RetroBar is the shell: there is no Explorer shell to restart.
                return;
            }

            try
            {
                foreach (Process explorer in Process.GetProcessesByName("explorer"))
                {
                    try
                    {
                        explorer.Kill();
                    }
                    catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                    {
                        ShellLogger.Warning($"Taskbar: Unable to end an explorer process: {ex.Message}");
                    }
                    finally
                    {
                        explorer.Dispose();
                    }
                }

                var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
                wait.Tick += (s, args) =>
                {
                    wait.Stop();
                    if (NativeMethods.GetShellWindow() == IntPtr.Zero)
                    {
                        Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
                    }
                };
                wait.Start();
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                ShellLogger.Error("Taskbar: Unable to restart Explorer", ex);
            }
        }

        private void UpdateAvailableMenuItem_OnClick(object sender, RoutedEventArgs e)
        {
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = _updater.DownloadUrl,
                UseShellExecute = true
            };

            Process.Start(psi);
        }

        private void PropertiesMenuItem_OnClick(object sender, RoutedEventArgs e)
        {
            PropertiesWindow.Open(_shellManager.NotificationArea, _dictionaryManager, Screen, DpiScale, Orientation == Orientation.Horizontal ? DesiredHeight : DesiredWidth);
        }

        private void ExitMenuItem_OnClick(object sender, RoutedEventArgs e)
        {
            ((App)Application.Current).ExitGracefully();
        }

        private void RestartMenuItem_Click(object sender, RoutedEventArgs e)
        {
            ((App)Application.Current).RestartApp();
        }
        #endregion

        private void RecalculateSize(bool performResize = true)
        {
            _unlockedMargin = Settings.Instance.TaskbarScale * (Application.Current.FindResource("TaskbarUnlockedSize") as double? ?? 0);
            DesiredRowHeight = Settings.Instance.TaskbarScale * (Application.Current.FindResource("TaskbarRowHeight") as double? ?? 0);
            double newWidth = (Settings.Instance.TaskbarScale * (Application.Current.FindResource("TaskbarWidth") as double? ?? 0)) + DesiredRowHeight * (Settings.Instance.TaskbarWidth - 1);
            double newHeight = (Settings.Instance.TaskbarScale * (Application.Current.FindResource("TaskbarHeight") as double? ?? 0)) + DesiredRowHeight * (Rows - 1);
            newHeight += MonitorAdjustments.GetHeightAdjustment(Screen?.DeviceName);

            if (AppBarMode == AppBarMode.AutoHide || !Settings.Instance.LockTaskbar)
            {
                newHeight += _unlockedMargin;
                newWidth += _unlockedMargin;
            }

            bool heightChanged = newHeight != DesiredHeight;
            bool widthChanged = newWidth != DesiredWidth;

            DesiredHeight = newHeight;
            DesiredWidth = newWidth;

            if (!performResize)
            {
                return;
            }

            if ((Orientation == Orientation.Horizontal && heightChanged) || (Orientation == Orientation.Vertical && widthChanged))
            {
                UpdatePosition();
            }
        }

        private void ResetControlFocus()
        {
            FocusDummyButton.MoveFocus(new TraversalRequest(FocusNavigationDirection.Left));
        }

        private void SetLayoutRounding()
        {
            // Layout rounding causes incorrect sizing on non-integer scales
            if (DpiScale % 1 != 0)
            {
                UseLayoutRounding = false;
            }
            else
            {
                UseLayoutRounding = true;
            }
        }

        public void SetStartMenuOpen(bool isOpen)
        {
            bool currentAutoHide = AllowAutoHide;
            _startMenuOpen = isOpen;

            if (AllowAutoHide != currentAutoHide)
            {
                OnPropertyChanged(nameof(AllowAutoHide));
            }
        }

        public void SetTrayHost()
        {
            _shellManager.NotificationArea.SetTrayHostSizeData(new TrayHostSizeData
            {
                edge = (NativeMethods.ABEdge)AppBarEdge,
                rc = new NativeMethods.Rect
                {
                    Top = (int)(Top * DpiScale),
                    Left = (int)(Left * DpiScale),
                    Bottom = (int)((Top + Height) * DpiScale),
                    Right = (int)((Left + Width) * DpiScale)
                }
            });
        }

        public void AddOpenMenu()
        {
            bool currentAutoHide = AllowAutoHide;
            _openMenus++;

            if (AllowAutoHide != currentAutoHide)
            {
                OnPropertyChanged(nameof(AllowAutoHide));
            }
        }

        public void RemoveOpenMenu()
        {
            bool currentAutoHide = AllowAutoHide;
            _openMenus--;

            if (AllowAutoHide != currentAutoHide)
            {
                OnPropertyChanged(nameof(AllowAutoHide));
            }
        }

        private void UpdateTrayPosition()
        {
            if (Screen.Primary)
            {
                SetTrayHost();
            }
        }

        // Keeps ShowDesktopButtonTray in the tree whenever ITS OWN visible button is wanted
        // (ShowDesktopButton) OR the corner hover-to-peek behavior is wanted on its own
        // (PeekAtDesktop) - the same control hosts both (see ShowDesktopButton.xaml.cs's
        // UpdateCompactMode, which shrinks it to an invisible hotspot instead of the full button
        // when only PeekAtDesktop is on). Fully Collapsed only when neither is wanted.
        private void UpdateShowDesktopButtonVisibility()
        {
            ShowDesktopButtonTray.Visibility = Settings.Instance.ShowDesktopButton || Settings.Instance.PeekAtDesktop
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void UpdateStartButton()
        {
            // The edge where the button was opens the Start menu when it is clicked, if the button is off by the option (not just a taskbar
            // that has none) and this taskbar can open it.
            bool canOpenStart = Screen.Primary || Settings.Instance.ShowStartButtonMultiMon;
            StartEdge.Visibility = !Settings.Instance.ShowStartButton && canOpenStart && Orientation == Orientation.Horizontal ? Visibility.Visible : Visibility.Collapsed;

            if (!Settings.Instance.ShowStartButton || (!Screen.Primary && !Settings.Instance.ShowStartButtonMultiMon))
            {
                StartButton.Visibility = Visibility.Collapsed;
                return;
            }

            StartButton.Visibility = Visibility.Visible;
        }

        private void StartEdge_OnPreviewMouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            StartButton.ToggleStartMenu();
            e.Handled = true;
        }

        // The Start button's own right-click menu, from the edge where it was.
        private void StartEdge_OnPreviewMouseRightButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (StartButton.ShowStartContextMenu(StartEdge))
            {
                e.Handled = true;
            }
        }

        private bool HasFullScreenApp()
        {
            bool hasFullScreenApp = false;

            foreach (var app in _fullScreenHelper.FullScreenApps)
            {
                if (app.screen.DeviceName == Screen.DeviceName || app.screen.IsVirtualScreen)
                {
                    hasFullScreenApp = true;
                    break;
                }
            }

            return hasFullScreenApp;
        }

        private bool AllowsBlur()
        {
            // A theme can say it does not want the blur (AllowsBlurBehind = False), for a glass that is only see-through (Windows XFM Aero).
            return Settings.Instance.AllowBlurBehind && !Settings.Instance.TransparentTaskbar &&
                   (Application.Current.FindResource("AllowsTransparency") as bool? ?? false) &&
                   (Application.Current.TryFindResource("AllowsBlurBehind") as bool? ?? true);
        }

        #region Unlocked taskbar drag hook
        private void Taskbar_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // A press in a popup (the media player's, the weather's, a menu...) reaches this handler too, as the popup's events bubble up to
            // the window it belongs to: it is not a press on the taskbar, and must not start dragging or resizing it (the popup being dragged
            // made the taskbar grow row by row, or go to another edge).
            if (e.OriginalSource is Visual source && PresentationSource.FromVisual(source) is System.Windows.Interop.HwndSource hwndSource &&
                hwndSource.Handle != new System.Windows.Interop.WindowInteropHelper(this).Handle)
            {
                return;
            }

            if (!IsLocked)
            {
                // Start low-level mouse hook to receive current drag position
                // The hook should be stopped upon mouse up
                StartMouseDragHook();
            }
        }

        private AppBarEdge DragCoordsToScreenEdge(int x, int y)
        {
            // The areas of the screen which determine the dragged-to edge are divided in an X.
            // To determine the edge, split the screen into quadrants, and then split the quadrants diagonally, alternating.
            double relativeX = ((double)x - Screen.Bounds.Left) / Screen.Bounds.Width;
            double relativeY = ((double)y - Screen.Bounds.Top) / Screen.Bounds.Height;

            // We will use the relative coordinates to form quadrants
            // Determine the edge based on the quadrant

            if (relativeX < 0.5 && relativeY < 0.5)
            {
                // top-left quadrant
                if (relativeX >= relativeY)
                {
                    return AppBarEdge.Top;
                }
                else
                {
                    return AppBarEdge.Left;
                }
            }
            else if (relativeX >= 0.5 && relativeY < 0.5)
            {
                // top-right quadrant
                // adjust relativeX to the same base as relativeY
                relativeX -= 0.5;

                if (relativeX + relativeY < 0.5)
                {
                    return AppBarEdge.Top;
                }
                else
                {
                    return AppBarEdge.Right;
                }
            }
            else if (relativeX < 0.5 && relativeY >= 0.5)
            {
                // bottom-left quadrant
                // adjust relativeY to the same base as relativeX
                relativeY -= 0.5;

                if (relativeX + relativeY < 0.5)
                {
                    return AppBarEdge.Left;
                }
                else
                {
                    return AppBarEdge.Bottom;
                }
            }
            else
            {
                // bottom-right quadrant
                if (relativeX >= relativeY)
                {
                    return AppBarEdge.Right;
                }
                else
                {
                    return AppBarEdge.Bottom;
                }
            }
        }

        private void MouseDragHook_LowLevelMouseEvent(object sender, LowLevelMouseHook.LowLevelMouseEventArgs e)
        {
            switch (e.Message)
            {
                case NativeMethods.WM.MOUSEMOVE:
                    if (_mouseDragStart == null)
                    {
                        return;
                    }

                    if (_mouseDragResize)
                    {
                        Dispatcher.BeginInvoke(() => {
                            int mouseX = e.HookStruct.pt.X;
                            int mouseY = e.HookStruct.pt.Y;
                            // Calculate where the resize edge should be, in case the actual resize operation is lagging behind the mouse
                            double scaledRowHeight = DesiredRowHeight * DpiScale;
                            if (Orientation == Orientation.Horizontal)
                            {
                                double taskbarEdge = AppBarEdge == AppBarEdge.Top ? Screen.Bounds.Top + (DesiredHeight * DpiScale) : Screen.Bounds.Bottom - (DesiredHeight * DpiScale);
                                if ((AppBarEdge == AppBarEdge.Top && mouseY < taskbarEdge - SystemParameters.MinimumVerticalDragDistance ||
                                     AppBarEdge == AppBarEdge.Bottom && mouseY > taskbarEdge + SystemParameters.MinimumVerticalDragDistance) &&
                                     Settings.Instance.RowCount > 1)
                                {
                                    // If mouse is inside the taskbar and more than the minimum drag distance away, decrement size
                                    Settings.Instance.RowCount -= 1;
                                }
                                else if ((AppBarEdge == AppBarEdge.Top && mouseY >= taskbarEdge + scaledRowHeight ||
                                          AppBarEdge == AppBarEdge.Bottom && mouseY <= taskbarEdge - scaledRowHeight) &&
                                          Settings.Instance.RowCount < Settings.Instance.RowLimit)
                                {
                                    // If mouse is outside the taskbar and at least one row height away, increment size
                                    Settings.Instance.RowCount += 1;
                                }
                            }
                            else
                            {
                                double taskbarEdge = AppBarEdge == AppBarEdge.Left ? Screen.Bounds.Left + (DesiredWidth * DpiScale) : Screen.Bounds.Right - (DesiredWidth * DpiScale);
                                if ((AppBarEdge == AppBarEdge.Left && mouseX > taskbarEdge + scaledRowHeight ||
                                     AppBarEdge == AppBarEdge.Right && mouseX < taskbarEdge - scaledRowHeight) &&
                                    Settings.Instance.TaskbarWidth < Settings.Instance.TaskbarWidthLimit)
                                {
                                    Settings.Instance.TaskbarWidth += 1;
                                }
                                else if ((AppBarEdge == AppBarEdge.Left && mouseX < taskbarEdge - SystemParameters.MinimumHorizontalDragDistance ||
                                          AppBarEdge == AppBarEdge.Right && mouseX > taskbarEdge + SystemParameters.MinimumHorizontalDragDistance) &&
                                    Settings.Instance.TaskbarWidth > 1)
                                {
                                    Settings.Instance.TaskbarWidth -= 1;
                                }
                            }
                        });
                        return;
                    }

                    if (Math.Abs(e.HookStruct.pt.X - (double)(_mouseDragStart?.X)) <= SystemParameters.MinimumHorizontalDragDistance ||
                        Math.Abs(e.HookStruct.pt.Y - (double)(_mouseDragStart?.Y)) <= SystemParameters.MinimumVerticalDragDistance)
                    {
                        return;
                    }

                    AppBarEdge newEdge = DragCoordsToScreenEdge(e.HookStruct.pt.X, e.HookStruct.pt.Y);
                    if (newEdge != AppBarEdge)
                    {
                        Settings.Instance.Edge = newEdge;
                    }
                    break;
                case NativeMethods.WM.LBUTTONUP:
                case NativeMethods.WM.LBUTTONDOWN:
                case NativeMethods.WM.MBUTTONUP:
                case NativeMethods.WM.MBUTTONDOWN:
                case NativeMethods.WM.RBUTTONUP:
                case NativeMethods.WM.RBUTTONDOWN:
                case NativeMethods.WM.XBUTTONUP:
                case NativeMethods.WM.XBUTTONDOWN:
                    StopMouseDragHook();
                    break;
            }
        }

        private void StartMouseDragHook()
        {
            if (_mouseDragHook != null)
            {
                return;
            }

            _mouseDragHook = new LowLevelMouseHook();
            _mouseDragHook.LowLevelMouseEvent += MouseDragHook_LowLevelMouseEvent;
            _mouseDragHook.Initialize();
            _mouseDragStart = new Point(System.Windows.Forms.Cursor.Position.X, System.Windows.Forms.Cursor.Position.Y);
            _mouseDragResize = IsMouseInResizeArea();

            ShellLogger.Debug($"Mouse drag hook started");
        }

        private void StopMouseDragHook()
        {
            _mouseDragHook.LowLevelMouseEvent -= MouseDragHook_LowLevelMouseEvent;
            _mouseDragHook.Dispose();
            _mouseDragHook = null;
            _mouseDragStart = null;
            _mouseDragResize = false;

            ShellLogger.Debug("Mouse drag hook removed");
        }

        private bool IsMouseInResizeArea()
        {
            if (IsLocked) return false;

            int resizeRegionSize = (int)((_unlockedMargin > 0 ? _unlockedMargin : SystemParameters.MinimumVerticalDragDistance * Settings.Instance.TaskbarScale) * DpiScale);
            int mouseX = System.Windows.Forms.Cursor.Position.X;
            int mouseY = System.Windows.Forms.Cursor.Position.Y;

            if (AppBarEdge == AppBarEdge.Bottom && mouseY <= (int)(Top * DpiScale) + resizeRegionSize)
            {
                return true;
            }
            else if (AppBarEdge == AppBarEdge.Top && mouseY >= (int)((Top + Height) * DpiScale) - resizeRegionSize)
            {
                return true;
            }
            else if (AppBarEdge == AppBarEdge.Left && mouseX >= (int)((Left + Width) * DpiScale) - resizeRegionSize)
            {
                return true;
            }
            else if (AppBarEdge == AppBarEdge.Right && mouseX <= (int)(Left * DpiScale) + resizeRegionSize)
            {
                return true;
            }

            return false;
        }

        private void Taskbar_MouseMove(object sender, MouseEventArgs e)
        {
            // Show resize cursor for resizable taskbars
            if (IsMouseInResizeArea() || _mouseDragResize)
            {
                Cursor = Orientation == Orientation.Horizontal ? Cursors.SizeNS : Cursors.SizeWE;
            }
            else
            {
                Cursor = Cursors.Arrow;
            }
        }
        #endregion
    }
}