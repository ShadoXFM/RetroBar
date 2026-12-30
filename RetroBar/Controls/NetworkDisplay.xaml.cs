using RetroBar.Utilities;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace RetroBar.Controls
{
    /// <summary>
    /// The speed of the network connection (what comes in), with its signal as four bars. Hovering it opens the details of the connection: the
    /// signal, the name and the speed of the link, the speeds now and the totals, a graph of the last minute, and a link to the network
    /// connections. It has the same frame and slide as the other widgets' popups (see RamDisplay, which this is a copy of). Collapses itself
    /// while Settings.ShowNetwork is off or there is no connection.
    /// </summary>
    public partial class NetworkDisplay : UserControl
    {
        private DispatcherTimer _timer;
        private NetworkMonitor.Reading _reading;

        // In the tray box (the classic style) the notification area's own margin is laid over what is before it: the last widget there has this
        // much more room at its right (see RamDisplay.InTray).
        private const double TrayRoom = 3;
        internal const double TrayRoomSize = TrayRoom;

        private bool _inTray = true;
        public bool InTray
        {
            get => _inTray;
            set
            {
                _inTray = value;
                NetworkPanel.Margin = new Thickness(4, 0, 4 + (value ? TrayRoom : 0), 0);
            }
        }

        // The Windows 11 style's option (Settings.WidgetDetails): a small graph of the last minute at the right of the speed.
        private bool _details;
        public bool Details
        {
            get => _details;
            set
            {
                _details = value;
                NetworkGraphLine.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                UpdateGraphLine();
            }
        }

        // The two-row look on the bar (Taskbar.Stats.cs): what goes out over what comes in, in bytes a second.
        private bool _compact;
        private StackPanel _speedPanel;
        public bool Compact
        {
            get => _compact;
            set
            {
                _compact = value;
                _speedPanel ??= (StackPanel)SpeedText.Parent;
                BarIcon.Visibility = _speedPanel.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
                Stats.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                if (!value)
                {
                    StatRows.StopReflecting(this);
                }

                if (_timer != null)
                {
                    ShowStats();
                }
            }
        }

        private void ShowStats()
        {
            if (!_compact || _reading == null)
            {
                return;
            }

            var columns = new[]
            {
                new StatRows.Column("↓"),
                new StatRows.Column($"{88.8:0.0}", Right: true, Gap: 3),
                new StatRows.Column(" MB/s"),
            };

            // Three figures at most: "8.37 KB/s", "22.4 KB/s", "512 KB/s", "11.2 MB/s".
            static StatRows.Cell[] Row(string arrow, StatTone tone, double bitsPerSecond)
            {
                double value = bitsPerSecond / 8 / 1024;
                string unit = " KB/s";
                if (value >= 999.5)
                {
                    value /= 1024;
                    unit = " MB/s";
                }

                string number = value >= 99.95 ? $"{value:0}" : value >= 9.995 ? $"{value:0.0}" : $"{value:0.00}";
                return new StatRows.Cell[]
                {
                    new StatRows.TextCell((arrow, tone)),
                    new StatRows.TextCell((number, tone)),
                    new StatRows.TextCell((unit, StatTone.Dim)),
                };
            }

            Stats.Show(columns, Row("↑", StatTone.Up, _reading.UpBitsPerSecond), Row("↓", StatTone.Down, _reading.DownBitsPerSecond));
            Stats.Reflect(this);
        }

        private void UpdateGraphLine()
        {
            if (_details)
            {
                NetworkGraphLine.MinSpan = 100_000;
                NetworkGraphLine.SetValues(NetworkMonitor.Last().Select(s => s.DownBitsPerSecond).ToArray());
            }
        }

        public NetworkDisplay()
        {
            InitializeComponent();
            NetworkPanel.Margin = new Thickness(4, 0, 4 + TrayRoom, 0);
            InitializeGraphSlide();

            // A right click inside the popup does nothing: it went on to the taskbar's own menu, opened over the popup.
            GraphFrame.PreviewMouseRightButtonDown += (s, e) => e.Handled = true;
            GraphFrame.PreviewMouseRightButtonUp += (s, e) => e.Handled = true;
            Graph.CollectingText = TryFindResource("cpu_temp_graph_collecting") as string ?? "Collecting readings…";
        }

        private void NetworkDisplay_OnLoaded(object sender, RoutedEventArgs e)
        {
            HoverPopups.StartMenuClosed -= OnStartMenuClosed;
            HoverPopups.StartMenuClosed += OnStartMenuClosed;
            Settings.Instance.PropertyChanged += Settings_PropertyChanged;

            if (Settings.Instance.ShowNetwork)
            {
                Start();
            }
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(Settings.ShowNetwork))
            {
                return;
            }

            if (Settings.Instance.ShowNetwork)
            {
                Start();
            }
            else
            {
                Stop();
            }
        }

        private void Start()
        {
            if (_timer != null)
            {
                return;
            }

            UpdateNetwork();

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (s, args) => UpdateNetworkAsync();
            _timer.Start();
        }

        private void Stop()
        {
            _timer?.Stop();
            _timer = null;

            _graphOpenTimer?.Stop();
            _graphCloseTimer?.Stop();
            _slide.Reset();
            GraphPopup.IsOpen = false;

            _speedTestCancel?.Cancel();
            SpeedText.Text = "";
            SpeedUnit.Text = "";
            Visibility = Visibility.Collapsed;
        }

        // ---- The speed test ----
        // The last result is shared by the widgets of every monitor.
        private static SpeedTest.Result _lastSpeedTest;
        private System.Threading.CancellationTokenSource _speedTestCancel;
        private bool _speedTesting;

        private string Text(string key, string fallback) => TryFindResource(key) as string ?? fallback;

        private async void SpeedTestButton_OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (_speedTesting)
            {
                return;
            }

            _speedTesting = true;
            _speedTestCancel = new System.Threading.CancellationTokenSource();
            var token = _speedTestCancel.Token;

            SpeedTestButtonText.Text = Text("network_speedtest_running", "Testing…");
            SpeedTestButtonText.TextDecorations = null;
            SpeedTestGlyph.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(500))
            {
                AutoReverse = true,
                RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever,
            });
            SpeedTestDownValue.Text = SpeedTestUpValue.Text = SpeedTestLatencyValue.Text = "—";
            SpeedTestStatus.Text = Text("network_speedtest_running", "Testing…");

            var progress = new Progress<(SpeedTest.Phase Phase, double Value)>(p =>
            {
                switch (p.Phase)
                {
                    case SpeedTest.Phase.Latency:
                        SpeedTestLatencyValue.Text = $"{p.Value:F0} ms";
                        break;
                    case SpeedTest.Phase.Download:
                        SpeedTestDownValue.Text = Utilities.NetworkText.Rate(p.Value);
                        break;
                    case SpeedTest.Phase.Upload:
                        SpeedTestUpValue.Text = Utilities.NetworkText.Rate(p.Value);
                        break;
                }
            });

            try
            {
                _lastSpeedTest = await System.Threading.Tasks.Task.Run(() => SpeedTest.RunAsync(progress, token));
                ShowSpeedTestResult();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                string message = token.IsCancellationRequested ? "" : Text("network_speedtest_failed", "The test failed (no connection?)");
                // (What was seen while it ran is not a result: the last whole one is shown again, under the message.)
                ShowSpeedTestResult();
                SpeedTestStatus.Text = message;
            }
            finally
            {
                _speedTesting = false;
                SpeedTestGlyph.BeginAnimation(OpacityProperty, null);
                SpeedTestGlyph.Opacity = 1;
                SpeedTestButtonText.Text = Text("network_speedtest_start", "Start");
            }
        }

        private void SpeedTestButton_OnMouseEnter(object sender, MouseEventArgs e)
        {
            if (!_speedTesting)
            {
                SpeedTestButtonText.TextDecorations = TextDecorations.Underline;
            }
        }

        private void SpeedTestButton_OnMouseLeave(object sender, MouseEventArgs e) => SpeedTestButtonText.TextDecorations = null;

        private void ShowSpeedTestResult()
        {
            SpeedTest.Result result = _lastSpeedTest;
            if (result == null)
            {
                return;
            }

            SpeedTestDownValue.Text = Utilities.NetworkText.Rate(result.DownBitsPerSecond);
            SpeedTestUpValue.Text = Utilities.NetworkText.Rate(result.UpBitsPerSecond);
            SpeedTestLatencyValue.Text = $"{result.LatencyMs:F0} ms";
            SpeedTestStatus.Text = string.Format(Text("network_speedtest_last", "Last test: {0:t}"), result.Time);
        }

        // The reading is taken on another thread (the list of the adapters and the wireless connection take tens of milliseconds, which was
        // a stop in the popup sliding in when the second came round in the middle of it).
        private bool _polling;

        private async void UpdateNetworkAsync()
        {
            if (_polling)
            {
                return;
            }

            _polling = true;
            try
            {
                await System.Threading.Tasks.Task.Run(NetworkMonitor.Poll);
            }
            finally
            {
                _polling = false;
            }

            if (_timer != null)
            {
                UpdateNetwork(false);
            }
        }

        private void UpdateNetwork(bool poll = true)
        {
            if (poll)
            {
                NetworkMonitor.Poll();
            }

            _reading = NetworkMonitor.Current;
            if (_reading == null)
            {
                SpeedText.Text = "";
                SpeedUnit.Text = "";
                Visibility = Visibility.Collapsed;
                if (GraphPopup.IsOpen)
                {
                    _slide.Hide();
                }

                return;
            }

            SpeedText.Text = NetworkText_Rate(_reading.DownBitsPerSecond);
            SpeedUnit.Text = Utilities.NetworkText.MegaUnit;
            BarIcon.Level = NetworkTextBars(_reading);
            Visibility = Visibility.Visible;
            ShowStats();
            UpdateGraphLine();
            if (GraphPopup.IsOpen)
            {
                RefreshDetails();
            }
        }

        private static string NetworkText_Rate(double bitsPerSecond) => Utilities.NetworkText.RateMega(bitsPerSecond);

        private static int NetworkTextBars(NetworkMonitor.Reading reading) => Utilities.NetworkText.Bars(reading.Signal);

        private void RefreshDetails()
        {
            NetworkMonitor.Reading reading = _reading;
            if (reading == null)
            {
                return;
            }

            HeaderBars.Level = Utilities.NetworkText.Bars(reading.Signal);
            // On Wi-Fi the name of the network (the SSID), not the adapter's.
            AdapterName.Text = reading.IsWireless && !string.IsNullOrEmpty(reading.Ssid) ? reading.Ssid : reading.Name;
            LinkSpeedText.Text = Utilities.NetworkText.LinkSpeed(reading.LinkSpeed);
            UploadValue.Text = Utilities.NetworkText.Rate(reading.UpBitsPerSecond);
            DownloadValue.Text = Utilities.NetworkText.Rate(reading.DownBitsPerSecond);
            if (!_speedTesting)
            {
                ShowSpeedTestResult();
                if (_lastSpeedTest == null)
                {
                    SpeedTestDownValue.Text = SpeedTestUpValue.Text = SpeedTestLatencyValue.Text = "—";
                    SpeedTestStatus.Text = Text("network_speedtest_hint", "Press Start to run a test");
                }
            }

            GraphTitle.Text = string.Format(TryFindResource("network_graph_interval") as string ?? "Graph interval ({0} minute)", (int)NetworkMonitor.Span.TotalMinutes);
            Graph.Refresh();
        }

        // The link at the bottom of the details: the text lights up under the pointer, and a click opens the network connections.
        private void OpenConnections_OnMouseEnter(object sender, MouseEventArgs e) => OpenConnections.TextDecorations = TextDecorations.Underline;

        private void OpenConnections_OnMouseLeave(object sender, MouseEventArgs e) => OpenConnections.TextDecorations = null;

        private void OpenConnections_OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo("ncpa.cpl") { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                // Nothing to open.
            }

            _slide.Hide();
        }

        // The details: opens when the pointer rests on the widget, closes shortly after it leaves the widget and the popup, as the weather's
        // forecast does (see WeatherDisplay).
        private static readonly TimeSpan GraphOpenDelay = TimeSpan.FromMilliseconds(250);
        private static readonly TimeSpan GraphCloseDelay = TimeSpan.FromMilliseconds(350);
        private const double ShadowRoom = 10;
        private const double FrameStyleMargin = 2.4;

        private DispatcherTimer _graphOpenTimer;
        private DispatcherTimer _graphCloseTimer;
        private PopupSlide _slide;

        private void InitializeGraphSlide()
        {
            // (No blur window under the widgets' popups: their glass is the darker tint.)
            PopupBlur.SetGate(GraphFrame, () => false);
            _slide = new PopupSlide(GraphPopup, GraphFrame, GraphSlideHost,
                () => Settings.Instance.Edge switch
                {
                    ManagedShell.AppBar.AppBarEdge.Left => SlideDirection.Left,
                    ManagedShell.AppBar.AppBarEdge.Right => SlideDirection.Right,
                    ManagedShell.AppBar.AppBarEdge.Top => SlideDirection.Up,
                    _ => SlideDirection.Down,
                },
                GraphWindowOverlap);
            _slide.KeepFrameNearEdges(GraphContent, ShadowRoom);
        }

        private static DispatcherTimer MakeTimer(TimeSpan interval, Action tick)
        {
            var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = interval };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                tick();
            };
            return timer;
        }

        // The Start menu has gone with the pointer on this widget: it opens its popup as if the pointer had just come on it.
        private void OnStartMenuClosed()
        {
            if (IsVisible && IsMouseOver)
            {
                NetworkPanel_OnMouseEnter(this, null);
            }
        }

        private void NetworkPanel_OnMouseEnter(object sender, MouseEventArgs e)
        {
            _graphCloseTimer?.Stop();
            if (GraphPopup.IsOpen && !_slide.Closing)
            {
                return;
            }

            _graphOpenTimer ??= MakeTimer(GraphOpenDelay, OpenGraph);
            _graphOpenTimer.Stop();

            // Going from another widget's popup to this is quick; it is the rest on the widget that waits.
            _graphOpenTimer.Interval = HoverPopups.AnyOpen ? HoverPopups.SwitchDelay : GraphOpenDelay;
            _graphOpenTimer.Start();
        }

        private void NetworkPanel_OnMouseLeave(object sender, MouseEventArgs e) => ScheduleGraphClose();

        private void GraphPopup_OnMouseEnter(object sender, MouseEventArgs e)
        {
            _graphCloseTimer?.Stop();
            if (_slide.Closing)
            {
                _slide.Show();
            }
        }

        private void GraphPopup_OnMouseLeave(object sender, MouseEventArgs e) => ScheduleGraphClose();

        private void ScheduleGraphClose()
        {
            _graphOpenTimer?.Stop();
            _graphCloseTimer ??= MakeTimer(GraphCloseDelay, CloseUnlessPointerIsOver);
            _graphCloseTimer.Stop();
            _graphCloseTimer.Start();
        }

        // The pointer is in the popup's window outside what is drawn (the room of its shadow), or on the widget again: it stays, and is asked
        // again after the same delay.
        private void CloseUnlessPointerIsOver()
        {
            if (IsMouseOver || _slide.PointerOverWindow())
            {
                _graphCloseTimer.Start();
                return;
            }

            _slide.Hide();
        }

        private void OpenGraph()
        {
            if ((GraphPopup.IsOpen && !_slide.Closing) || !IsMouseOver || _reading == null)
            {
                return;
            }

            // One at a time with the other widgets' popups: if one is open it slides away first (see HoverPopups).
            HoverPopups.Open(_slide, () =>
            {
                if (!IsMouseOver)
                {
                    return;
                }

                GraphPopup.PlacementTarget = NetworkPanel;
                GraphPopup.Placement = PlacementMode.Custom;
                GraphPopup.CustomPopupPlacementCallback = PlaceGraph;
                RefreshDetails();
                _slide.Show();
            });
        }

        // On a taskbar at the bottom: how far the popup's window reaches below the taskbar's top, so that only what is above it shows while
        // it slides (see WeatherDisplay.ForecastWindowOverlap).
        private double? GraphWindowOverlap()
        {
            if (Window.GetWindow(this) is not Taskbar taskbar ||
                Settings.Instance.Edge is ManagedShell.AppBar.AppBarEdge.Left or ManagedShell.AppBar.AppBarEdge.Right or ManagedShell.AppBar.AppBarEdge.Top)
            {
                return null;
            }

            if (PopupSlide.MeasureOverlap(GraphFrame, taskbar) is double measured)
            {
                return measured;
            }

            double? frameBottom = taskbar.MediaPlayerControl.GetSeekFrameBottom(taskbar);
            if (frameBottom == null)
            {
                try
                {
                    frameBottom = NetworkPanel.TransformToAncestor(taskbar).Transform(new Point(0, 0)).Y;
                }
                catch (InvalidOperationException)
                {
                    frameBottom = 0;
                }
            }

            return Math.Max(0, frameBottom.Value + ShadowRoom + FrameStyleMargin);
        }

        private CustomPopupPlacement[] PlaceGraph(Size popupSize, Size targetSize, Point offset)
        {
            double sameAsMedia = 0;
            if (Window.GetWindow(this) is Taskbar taskbar && taskbar.MediaPlayerControl.GetSeekFrameBottom(taskbar) is double mediaBottom)
            {
                try
                {
                    sameAsMedia = mediaBottom - NetworkPanel.TransformToAncestor(taskbar).Transform(new Point(0, 0)).Y;
                }
                catch (InvalidOperationException)
                {
                }
            }

            double centeredX = (targetSize.Width - popupSize.Width) / 2;
            double centeredY = (targetSize.Height - popupSize.Height) / 2;
            return Settings.Instance.Edge switch
            {
                ManagedShell.AppBar.AppBarEdge.Left => new[] { new CustomPopupPlacement(new Point(targetSize.Width + offset.X - ShadowRoom, centeredY), PopupPrimaryAxis.Vertical) },
                ManagedShell.AppBar.AppBarEdge.Right => new[] { new CustomPopupPlacement(new Point(-popupSize.Width + offset.X + ShadowRoom, centeredY), PopupPrimaryAxis.Vertical) },
                ManagedShell.AppBar.AppBarEdge.Top => new[] { new CustomPopupPlacement(new Point(centeredX, targetSize.Height + offset.Y - ShadowRoom), PopupPrimaryAxis.Horizontal) },
                _ => new[] { new CustomPopupPlacement(new Point(centeredX, -popupSize.Height + offset.Y + ShadowRoom + FrameStyleMargin + sameAsMedia), PopupPrimaryAxis.Horizontal) },
            };
        }

        private void NetworkDisplay_OnUnloaded(object sender, RoutedEventArgs e)
        {
            HoverPopups.StartMenuClosed -= OnStartMenuClosed;
            Settings.Instance.PropertyChanged -= Settings_PropertyChanged;
            Stop();
        }
    }
}
