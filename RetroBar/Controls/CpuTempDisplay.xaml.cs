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
    /// Shows the CPU's average temperature, read from the shared file RetroBar.CpuTempHelper
    /// (a separate always-elevated process) writes to - see CpuTemperatureMonitor. Collapses
    /// itself entirely - rather than showing a "N/A" placeholder the way WeatherDisplay does for
    /// a missing location - whenever Settings.ShowCpuTemp is off or the helper isn't currently
    /// writing fresh readings (not running, or the user hasn't set up its scheduled task yet),
    /// since unlike weather there's no useful fallback state worth taking up taskbar space for.
    /// Each poll independently decides visibility, so this comes and goes live if the helper
    /// starts or stops while RetroBar is already running, rather than only being checked once at
    /// RetroBar's own startup.
    /// </summary>
    public partial class CpuTempDisplay : UserControl
    {
        private readonly CpuTemperatureMonitor _monitor = new CpuTemperatureMonitor();
        private DispatcherTimer _timer;
        private double? _celsius;

        // The Windows 11 style's option (Settings.WidgetDetails): a small graph of the last five minutes at the right of the temperature.
        private bool _details;
        public bool Details
        {
            get => _details;
            set
            {
                _details = value;
                CpuGraphLine.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                UpdateGraphLine();
            }
        }

        // The two-row look on the bar (Taskbar.Stats.cs): the processor's line, with its load beside the temperature. It is there
        // with no temperature too (the helper not running), and takes only the pointer of its own row (the graphics card's is under it).
        private bool _compact;
        public bool Compact
        {
            get => _compact;
            set
            {
                _compact = value;
                CpuTempChip.Visibility = CpuTempText.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
                CpuStats.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                HitArea.Margin = new Thickness(-3, -24, -3, value ? 0 : -24);
                if (!value)
                {
                    StatRows.StopReflecting(this);
                }

                if (_timer != null)
                {
                    ShowTemperature();
                }
            }
        }

        private void ShowStats()
        {
            bool fahrenheit = Settings.Instance.WeatherUseFahrenheit;
            CpuStats.Alone = !Settings.Instance.ShowGpu;
            CpuStats.Show(LoadColumns(fahrenheit), LoadRow("CPU", SystemLoadMonitor.CpuPercent, _celsius, fahrenheit));
            // (The graphics card's light is over the same stretch of the edge: each a little weaker.)
            CpuStats.Reflect(this, 0.65);
        }

        // The columns and a line of them, for the processor and the graphics card alike.
        internal static StatRows.Column[] LoadColumns(bool fahrenheit) => new[]
        {
            new StatRows.Column("GPU"),
            new StatRows.Column(Gap: 4, Drawn: typeof(StatRows.MeterCell)),
            new StatRows.Column("100%", Right: true, Gap: 3),
            new StatRows.Column(fahrenheit ? "188°F" : "88°C", Right: true, Gap: 6),
        };

        internal static StatRows.Cell[] LoadRow(string name, double? load, double? celsius, bool fahrenheit)
        {
            StatTone heat = celsius is double c ? StatRows.HeatTone(c) : StatTone.Dim;
            double? degrees = fahrenheit ? celsius * 9 / 5 + 32 : celsius;
            return new StatRows.Cell[]
            {
                new StatRows.TextCell((name, StatTone.Label)),
                new StatRows.MeterCell(load ?? 0),
                new StatRows.TextCell((load is double l ? $"{Math.Round(l)}%" : "–", load is double p ? StatRows.LoadTone(p) : StatTone.Dim)),
                new StatRows.TextCell((degrees is double d ? $"{Math.Round(d)}" : "–", heat), (fahrenheit ? "°F" : "°C", StatTone.Dim)),
            };
        }

        private void UpdateGraphLine()
        {
            if (_details)
            {
                CpuGraphLine.MinSpan = 10;
                CpuGraphLine.SetValues(CpuTemperatureHistory.Last().Select(s => s.Celsius).ToArray());
            }
        }

        // The notification area's negative margin is laid over what is before it in the tray box (the classic style), so the last widget
        // there has this much more room at its right (see RamDisplay.InTray): the CPU temperature, when the memory is not shown after it.
        private double _trayRoom;
        public double TrayRoom
        {
            get => _trayRoom;
            set
            {
                _trayRoom = value;
                CpuTempPanel.Margin = new Thickness(4, 0, 4 + value, 0);
            }
        }

        public CpuTempDisplay()
        {
            InitializeComponent();
            InitializeGraphSlide();

            // A right click inside the popup does nothing: it went on to the taskbar's own menu, opened over the popup.
            GraphFrame.PreviewMouseRightButtonDown += (s, e) => e.Handled = true;
            GraphFrame.PreviewMouseRightButtonUp += (s, e) => e.Handled = true;
            Graph.CollectingText = TryFindResource("cpu_temp_graph_collecting") as string ?? "Collecting readings…";
        }

        private void CpuTempDisplay_OnLoaded(object sender, RoutedEventArgs e)
        {
            HoverPopups.StartMenuClosed -= OnStartMenuClosed;
            HoverPopups.StartMenuClosed += OnStartMenuClosed;
            Settings.Instance.PropertyChanged += Settings_PropertyChanged;

            if (Settings.Instance.ShowCpuTemp)
            {
                Start();
            }
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(Settings.WeatherUseFahrenheit) or nameof(Settings.ShowGpu))
            {
                if (_timer != null)
                {
                    ShowTemperature();
                }

                return;
            }

            if (e.PropertyName != nameof(Settings.ShowCpuTemp))
            {
                return;
            }

            if (Settings.Instance.ShowCpuTemp)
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

            // The processor's load comes from the same reader as the GPU's and the disk's (see SystemLoadMonitor).
            SystemLoadMonitor.Acquire();
            _loadAcquired = true;

            UpdateTemperature();

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _timer.Tick += (s, args) => UpdateTemperature();
            _timer.Start();
        }

        private bool _loadAcquired;

        private void Stop()
        {
            _timer?.Stop();
            _timer = null;
            if (_loadAcquired)
            {
                _loadAcquired = false;
                SystemLoadMonitor.Release();
            }

            _graphOpenTimer?.Stop();
            _graphCloseTimer?.Stop();
            _slide.Reset();
            GraphPopup.IsOpen = false;

            CpuTempText.Text = "";
            Visibility = Visibility.Collapsed;
            SetIsCpuTempShown(false);
        }

        private void UpdateTemperature()
        {
            _celsius = _monitor.ReadTemperature();
            ShowTemperature();
            UpdateGraphLine();
            if (GraphPopup.IsOpen)
            {
                RefreshGraph();
            }
        }

        // In the unit of the weather's setting (Settings.WeatherUseFahrenheit, "Use Fahrenheit" for both temperatures).
        private void ShowTemperature()
        {
            if (_compact)
            {
                ShowStats();
                Visibility = Visibility.Visible;
            }
            else if (_celsius.HasValue)
            {
                double value = Settings.Instance.WeatherUseFahrenheit ? _celsius.Value * 9 / 5 + 32 : _celsius.Value;
                CpuTempText.Text = $"{Math.Round(value)}°";
                Visibility = Visibility.Visible;
            }
            else
            {
                CpuTempText.Text = "";
                Visibility = Visibility.Collapsed;
            }

            SetIsCpuTempShown(Visibility == Visibility.Visible);
        }

        // The graphics card's widget, whose graph is in this popup too: the pointer on it counts as on this one (see LoadDisplay.PopupHost).
        internal FrameworkElement Partner { get; set; }

        private bool PointerOnWidgets => IsMouseOver || Partner?.IsMouseOver == true;

        internal void PartnerEntered() => CpuTempPanel_OnMouseEnter(this, null);

        internal void PartnerLeft() => ScheduleGraphClose();

        private static bool HasGpu => Settings.Instance.ShowGpu && SystemLoadMonitor.GpuPercent.HasValue;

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
            if (IsVisible && PointerOnWidgets)
            {
                CpuTempPanel_OnMouseEnter(this, null);
            }
        }

        private void CpuTempPanel_OnMouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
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

        private void CpuTempPanel_OnMouseLeave(object sender, System.Windows.Input.MouseEventArgs e) => ScheduleGraphClose();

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
            if (PointerOnWidgets || _slide.PointerOverWindow())
            {
                _graphCloseTimer.Start();
                return;
            }

            _slide.Hide();
        }

        private void OpenGraph()
        {
            if ((GraphPopup.IsOpen && !_slide.Closing) || !PointerOnWidgets || (!_celsius.HasValue && !SystemLoadMonitor.CpuPercent.HasValue && !HasGpu))
            {
                return;
            }

            // One at a time with the weather's forecast: if that is open it slides away first (see HoverPopups).
            HoverPopups.Open(_slide, () =>
            {
                if (!PointerOnWidgets)
                {
                    return;
                }

                GraphPopup.PlacementTarget = CpuTempPanel;
                GraphPopup.Placement = PlacementMode.Custom;
                GraphPopup.CustomPopupPlacementCallback = PlaceGraph;
                RefreshGraph();
                _slide.Show();
            });
        }

        // The name of the processor, as Windows has it in the registry, without the marks and the words that say nothing ("(R)", "Processor").
        private static string _processorName;

        private static string ProcessorName
        {
            get
            {
                if (_processorName != null)
                {
                    return _processorName;
                }

                string name = null;
                try
                {
                    using Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                    name = key?.GetValue("ProcessorNameString") as string;
                }
                catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
                {
                    // The name is not shown.
                }

                name = System.Text.RegularExpressions.Regex.Replace(name ?? "CPU", @"\((R|TM)\)|\bProcessor\b|\bCPU\b|\b\d+-Core\b", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                return _processorName = System.Text.RegularExpressions.Regex.Replace(name, @"\s+", " ").Trim();
            }
        }

        // "62\u00b0 \u00b7 AMD Ryzen 5 5600X": the temperature in the weather's unit, then the name; the name alone where there is no temperature.
        internal static string Header(double? celsius, string name) => celsius is double c
            ? $"{Math.Round(Settings.Instance.WeatherUseFahrenheit ? c * 9 / 5 + 32 : c)}\u00b0 \u00b7 {name}"
            : name;

        private void RefreshGraph()
        {
            // The graphics card's, under the processor's.
            GpuBlock.Visibility = HasGpu ? Visibility.Visible : Visibility.Collapsed;
            if (HasGpu)
            {
                GpuBlock.Show(BrandLogos.ForGpu(SystemLoadMonitor.GpuName),
                    Header(SystemLoadMonitor.GpuCelsius, SystemLoadMonitor.GpuName), SystemLoadMonitor.Gpu);
            }

            Graph.History = SystemLoadMonitor.Cpu;
            Graph.Refresh();
            UsageHistory.Sample[] samples = SystemLoadMonitor.Cpu.Last();
            GraphHeader.Text = Header(_celsius, ProcessorName);
            GraphBrand.Brand = BrandLogos.ForProcessor(ProcessorName);

            // Each its own text, to be spread across the width: the word in the theme's font, the percentage in Tahoma bold as the others.
            string Percent(double value) => $"{Math.Round(value)}%";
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

            Stat(GraphMin, "cpu_temp_graph_min", "Min {0}", samples.Length == 0 ? null : samples.Min(s => s.Value));
            Stat(GraphAverage, "cpu_temp_graph_average", "Average {0}", samples.Length == 0 ? null : samples.Average(s => s.Value));
            Stat(GraphMax, "cpu_temp_graph_max", "Max {0}", samples.Length == 0 ? null : samples.Max(s => s.Value));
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
                    frameBottom = CpuTempPanel.TransformToAncestor(taskbar).Transform(new Point(0, 0)).Y;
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
                    sameAsMedia = mediaBottom - CpuTempPanel.TransformToAncestor(taskbar).Transform(new Point(0, 0)).Y;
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

        private void SetIsCpuTempShown(bool isShown)
        {
            if (Window.GetWindow(this) is Taskbar taskbar)
            {
                taskbar.IsCpuTempShown = isShown;
            }
        }

        private void CpuTempDisplay_OnUnloaded(object sender, RoutedEventArgs e)
        {
            HoverPopups.StartMenuClosed -= OnStartMenuClosed;
            Settings.Instance.PropertyChanged -= Settings_PropertyChanged;
            Stop();
        }
    }
}
