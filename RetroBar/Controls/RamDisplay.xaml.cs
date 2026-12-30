using RetroBar.Utilities;
using System;
using System.ComponentModel;
using System.Windows;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace RetroBar.Controls
{
    /// <summary>
    /// Shows the memory in use as a percentage, read once every two seconds, with a graph of the last five minutes that opens when the
    /// pointer rests on it (the same as the CPU temperature's, which this is a copy of: see CpuTempDisplay). Collapses itself when
    /// Settings.ShowRam is off.
    /// </summary>
    public partial class RamDisplay : UserControl
    {
        private DispatcherTimer _timer;
        private double? _percent;
        private double _totalGb, _usedGb;

        // In the tray box (the classic style) the notification area's own margin (TrayNotifyList, negative) is laid over what is before it,
        // which the CPU temperature's degree sign has room for and the percent sign has not (it was cut by the hide button): the widget
        // has that much more room at its right there.
        private const double TrayRoom = 3;
        internal const double TrayRoomSize = TrayRoom;

        private bool _inTray = true;
        public bool InTray
        {
            get => _inTray;
            set
            {
                _inTray = value;
                RamPanel.Margin = new Thickness(4, 0, 4 + (value ? TrayRoom : 0), 0);
            }
        }

        // The Windows 11 style's option (Settings.WidgetDetails): a small graph of the last five minutes at the right of the percentage.
        private bool _details;
        public bool Details
        {
            get => _details;
            set
            {
                _details = value;
                RamGraphLine.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                UpdateGraphLine();
            }
        }

        // The two-row look on the bar (Taskbar.Stats.cs): the memory, and under it the graphics card's own, which comes from the reader of
        // the loads (held on to while this look is on).
        private bool _compact;
        private bool _loadAcquired;
        public bool Compact
        {
            get => _compact;
            set
            {
                _compact = value;
                RamChip.Visibility = RamText.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
                Stats.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                HoldLoadReader(value && _timer != null);
                if (!value)
                {
                    StatRows.StopReflecting(this);
                }

                if (_timer != null)
                {
                    ShowPercent();
                }
            }
        }

        private void HoldLoadReader(bool hold)
        {
            if (hold == _loadAcquired)
            {
                return;
            }

            _loadAcquired = hold;
            if (hold)
            {
                SystemLoadMonitor.Acquire();
            }
            else
            {
                SystemLoadMonitor.Release();
            }
        }

        private void ShowStats()
        {
            const double Gigabyte = 1073741824.0;
            var columns = new[]
            {
                new StatRows.Column("VRAM"),
                new StatRows.Column(Gap: 4, Drawn: typeof(StatRows.MeterCell)),
                new StatRows.Column("100%", Right: true, Gap: 3),
                new StatRows.Column($"{(_totalGb >= 100 ? 888.8 : 88.8):0.0}/{(_totalGb >= 100 ? 888 : 88)} GB", Right: true, Gap: 6),
            };

            static StatRows.Cell[] Row(string name, double percent, double used, double total) => new StatRows.Cell[]
            {
                new StatRows.TextCell((name, StatTone.Label)),
                new StatRows.MeterCell(percent),
                new StatRows.TextCell(($"{Math.Round(percent)}%", StatRows.LoadTone(percent))),
                new StatRows.TextCell(($"{used:0.0}/{Math.Round(total)}", StatTone.Normal), (" GB", StatTone.Dim)),
            };

            StatRows.Cell[] memory = Row("RAM", _percent ?? 0, _usedGb, _totalGb);
            if (SystemLoadMonitor.GpuMemoryBytes is double held && SystemLoadMonitor.GpuMemoryTotalBytes is double has && has > 0)
            {
                Stats.Show(columns, memory, Row("VRAM", Math.Min(100, held * 100 / has), held / Gigabyte, has / Gigabyte));
            }
            else
            {
                Stats.Show(columns, memory);
            }

            Stats.Reflect(this);
        }

        private void UpdateGraphLine()
        {
            if (_details)
            {
                RamGraphLine.MinSpan = 10;
                RamGraphLine.SetValues(RamHistory.Last().Select(s => s.Percent).ToArray());
            }
        }

        public RamDisplay()
        {
            InitializeComponent();
            RamPanel.Margin = new Thickness(4, 0, 4 + TrayRoom, 0);
            InitializeGraphSlide();

            // A right click inside the popup does nothing: it went on to the taskbar's own menu, opened over the popup.
            GraphFrame.PreviewMouseRightButtonDown += (s, e) => e.Handled = true;
            GraphFrame.PreviewMouseRightButtonUp += (s, e) => e.Handled = true;
            Graph.CollectingText = TryFindResource("cpu_temp_graph_collecting") as string ?? "Collecting readings…";
        }

        private void RamDisplay_OnLoaded(object sender, RoutedEventArgs e)
        {
            HoverPopups.StartMenuClosed -= OnStartMenuClosed;
            HoverPopups.StartMenuClosed += OnStartMenuClosed;
            Settings.Instance.PropertyChanged += Settings_PropertyChanged;

            if (Settings.Instance.ShowRam)
            {
                Start();
            }
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(Settings.ShowRam))
            {
                return;
            }

            if (Settings.Instance.ShowRam)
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

            HoldLoadReader(_compact);
            UpdateMemory();

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _timer.Tick += (s, args) => UpdateMemory();
            _timer.Start();
        }

        private void Stop()
        {
            _timer?.Stop();
            _timer = null;
            HoldLoadReader(false);

            _graphOpenTimer?.Stop();
            _graphCloseTimer?.Stop();
            _slide.Reset();
            GraphPopup.IsOpen = false;

            RamText.Text = "";
            Visibility = Visibility.Collapsed;
        }

        private void UpdateMemory()
        {
            _percent = ReadMemory();
            if (_percent.HasValue)
            {
                RamHistory.Record(_percent.Value, DateTime.UtcNow);
            }

            ShowPercent();
            UpdateGraphLine();
            if (GraphPopup.IsOpen)
            {
                RefreshGraph();
            }
        }

        private double? ReadMemory()
        {
            var status = new MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (!GlobalMemoryStatusEx(ref status))
            {
                return null;
            }

            _totalGb = status.ullTotalPhys / 1073741824.0;
            _usedGb = (status.ullTotalPhys - status.ullAvailPhys) / 1073741824.0;
            return status.dwMemoryLoad;
        }

        private void ShowPercent()
        {
            if (_percent.HasValue)
            {
                RamText.Text = $"{Math.Round(_percent.Value)}%";
                if (_compact)
                {
                    ShowStats();
                }

                Visibility = Visibility.Visible;
            }
            else
            {
                RamText.Text = "";
                Visibility = Visibility.Collapsed;
            }
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);

        // The graph: opens when the pointer rests on the widget, closes shortly after it leaves the widget and the popup, as the weather's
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
                RamPanel_OnMouseEnter(this, null);
            }
        }

        private void RamPanel_OnMouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
        {
            _graphCloseTimer?.Stop();
            if (GraphPopup.IsOpen && !_slide.Closing)
            {
                return;
            }

            _graphOpenTimer ??= MakeTimer(GraphOpenDelay, OpenGraph);
            _graphOpenTimer.Stop();

            // Going from the weather's forecast to this is quick; it is the rest on the widget that waits.
            _graphOpenTimer.Interval = HoverPopups.AnyOpen ? HoverPopups.SwitchDelay : GraphOpenDelay;
            _graphOpenTimer.Start();
        }

        private void RamPanel_OnMouseLeave(object sender, System.Windows.Input.MouseEventArgs e) => ScheduleGraphClose();

        private void GraphPopup_OnMouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
        {
            _graphCloseTimer?.Stop();
            if (_slide.Closing)
            {
                _slide.Show();
            }
        }

        private void GraphPopup_OnMouseLeave(object sender, System.Windows.Input.MouseEventArgs e) => ScheduleGraphClose();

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
            if ((GraphPopup.IsOpen && !_slide.Closing) || !IsMouseOver || !_percent.HasValue)
            {
                return;
            }

            // One at a time with the weather's forecast: if that is open it slides away first (see HoverPopups).
            HoverPopups.Open(_slide, () =>
            {
                if (!IsMouseOver)
                {
                    return;
                }

                GraphPopup.PlacementTarget = RamPanel;
                GraphPopup.Placement = PlacementMode.Custom;
                GraphPopup.CustomPopupPlacementCallback = PlaceGraph;
                RefreshGraph();
                _slide.Show();
            });
        }

        private void RefreshGraph()
        {
            string Percent(double value) => $"{Math.Round(value)}%";

            // The graphics memory's, under the memory's (while the card's readings are taken at all).
            if (SystemLoadMonitor.GpuMemoryBytes is double held && SystemLoadMonitor.GpuMemoryTotalBytes is double has && has > 0)
            {
                VramBlock.Visibility = Visibility.Visible;
                VramBlock.Show(BrandLogos.ForGpu(SystemLoadMonitor.GpuName), $"{held / 1073741824.0:0.0} GB \u00b7 {SystemLoadMonitor.GpuName}",
                    SystemLoadMonitor.GpuMemory);
            }
            else
            {
                VramBlock.Visibility = Visibility.Collapsed;
            }

            Graph.Refresh();
            RamHistory.Sample[] samples = RamHistory.Last();
            if (_percent.HasValue)
            {
                // The memory in use (whole gigabytes, to leave room) and the modules' full name: the percentage is on the bar already.
                string moduleName = BrandLogos.MemoryName();
                GraphHeader.Text = moduleName != null
                    ? $"{Math.Round(_usedGb)} GB \u00b7 {moduleName}"
                    : $"{_usedGb:0.0} / {_totalGb:0.0} GB";
                GraphBrand.Brand = BrandLogos.ForMemory();
            }

            // Each its own text, to be spread across the width: the word in the theme's font, the percentage in Tahoma bold as the others.
            void Stat(TextBlock block, string key, string fallback, double? value)
            {
                // Left as it is while it reads the same, so the line is not laid out and drawn again every two seconds.
                string reading = value == null ? null : (TryFindResource(key) as string ?? fallback) + Percent(value.Value);
                if (reading == (block.Tag as string))
                {
                    return;
                }

                block.Tag = reading;
                block.Inlines.Clear();
                if (value == null)
                {
                    return;
                }

                string[] parts = (TryFindResource(key) as string ?? fallback).Split("{0}");
                block.Inlines.Add(new System.Windows.Documents.Run(parts[0]));
                block.Inlines.Add(new System.Windows.Documents.Run(Percent(value.Value)) { FontFamily = (TryFindResource("WidgetBoldFontFamily") as System.Windows.Media.FontFamily ?? new System.Windows.Media.FontFamily("Tahoma")), FontWeight = TryFindResource("WidgetFontWeight") is FontWeight weight ? weight : FontWeights.Bold });
                if (parts.Length > 1 && parts[1].Length > 0)
                {
                    block.Inlines.Add(new System.Windows.Documents.Run(parts[1]));
                }
            }

            Stat(GraphMin, "cpu_temp_graph_min", "Min {0}", samples.Length == 0 ? null : samples.Min(s => s.Percent));
            Stat(GraphAverage, "cpu_temp_graph_average", "Average {0}", samples.Length == 0 ? null : samples.Average(s => s.Percent));
            Stat(GraphMax, "cpu_temp_graph_max", "Max {0}", samples.Length == 0 ? null : samples.Max(s => s.Percent));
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
                    frameBottom = RamPanel.TransformToAncestor(taskbar).Transform(new Point(0, 0)).Y;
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
                    sameAsMedia = mediaBottom - RamPanel.TransformToAncestor(taskbar).Transform(new Point(0, 0)).Y;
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

        private void RamDisplay_OnUnloaded(object sender, RoutedEventArgs e)
        {
            HoverPopups.StartMenuClosed -= OnStartMenuClosed;
            Settings.Instance.PropertyChanged -= Settings_PropertyChanged;
            Stop();
        }
    }
}
