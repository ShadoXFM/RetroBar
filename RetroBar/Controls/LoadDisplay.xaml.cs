using RetroBar.Utilities;
using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace RetroBar.Controls
{
    public enum LoadKind
    {
        Gpu,
        Disk,
    }

    /// <summary>
    /// The load of the graphics card (Kind = Gpu) or of the disks (Kind = Disk) as a small graph with its name over its value, read by
    /// SystemLoadMonitor, with a larger graph of the last five minutes that opens when the pointer rests on it (the same as the memory's: see
    /// RamDisplay). Collapses itself while its setting (Settings.ShowGpu, Settings.ShowDisk) is off or the machine has no reading of it.
    /// </summary>
    public partial class LoadDisplay : UserControl
    {
        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
        private bool _running;
        private double? _percent;

        public LoadKind Kind { get; set; } = LoadKind.Gpu;

        // The processor's widget, whose popup has the graphics card's graph in it: while it is shown, the pointer here opens that one.
        private CpuTempDisplay _popupHost;
        internal CpuTempDisplay PopupHost
        {
            get => _popupHost;
            set
            {
                _popupHost = value;
                value.Partner = this;
            }
        }

        // The two-row look on the bar (Taskbar.Stats.cs), for the graphics card: its line is under the processor's, and takes the pointer of
        // its own row only.
        private bool _compact;
        public bool Compact
        {
            get => _compact;
            set
            {
                _compact = value;
                // (The place tuned for the one-row look has margins of its own, which set this line apart from the processor's.)
                MonitorOffset.SetTag(LoadPanel, value ? "PcStatsGpu" : "LoadPanel");
                IconHost.Visibility = ValueText.Visibility = Line.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
                Stats.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                HitArea.Margin = new Thickness(-3, value ? 0 : -24, -3, -24);
                if (!value)
                {
                    StatRows.StopReflecting(this);
                }

                ShowReading();
            }
        }

        private UsageHistory History => Kind == LoadKind.Gpu ? SystemLoadMonitor.Gpu : SystemLoadMonitor.Disk;

        private bool Wanted => Kind == LoadKind.Gpu ? Settings.Instance.ShowGpu : Settings.Instance.ShowDisk;

        private string SettingName => Kind == LoadKind.Gpu ? nameof(Settings.ShowGpu) : nameof(Settings.ShowDisk);

        public LoadDisplay()
        {
            InitializeComponent();
            LoadPanel.Margin = new Thickness(4, 0, 4, 0);
            InitializeGraphSlide();

            // A right click inside the popup does nothing: it went on to the taskbar's own menu, opened over the popup.
            GraphFrame.PreviewMouseRightButtonDown += (s, e) => e.Handled = true;
            GraphFrame.PreviewMouseRightButtonUp += (s, e) => e.Handled = true;
            Graph.CollectingText = TryFindResource("cpu_temp_graph_collecting") as string ?? "Collecting readings…";
        }

        private void LoadDisplay_OnLoaded(object sender, RoutedEventArgs e)
        {
            Graph.History = History;
            if (Kind == LoadKind.Gpu)
            {
                // More room at the top, as the CPU's and the memory's popups have (the disk's has not).
                PopupStack.Margin = new Thickness(5.4, 6.8, 5.4, 5.8);
            }

            // Each icon has a tag of its own, so that the two can be placed apart on a monitor.
            if (Kind == LoadKind.Gpu)
            {
                MonitorOffset.SetTag(IconHost, "GpuIcon");
            }
            else
            {
                MonitorOffset.SetTag(IconHost, "DiskIcon");
            }
            IconHost.Content = PixelIcon.Create(Kind == LoadKind.Gpu ? "GPU" : "DSK");
            HoverPopups.StartMenuClosed -= OnStartMenuClosed;
            HoverPopups.StartMenuClosed += OnStartMenuClosed;
            Settings.Instance.PropertyChanged += Settings_PropertyChanged;

            if (Wanted)
            {
                Start();
            }
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != SettingName)
            {
                return;
            }

            if (Wanted)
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
            if (_running)
            {
                return;
            }

            _running = true;
            SystemLoadMonitor.Updated += OnReading;
            SystemLoadMonitor.Acquire();
            ShowReading();
        }

        private void Stop()
        {
            if (_running)
            {
                _running = false;
                SystemLoadMonitor.Updated -= OnReading;
                SystemLoadMonitor.Release();
            }

            _graphOpenTimer?.Stop();
            _graphCloseTimer?.Stop();
            _slide.Reset();
            GraphPopup.IsOpen = false;

            ValueText.Text = "";
            Visibility = Visibility.Collapsed;
        }

        // The reader's thread has a new reading: shown on this one.
        private void OnReading() => _dispatcher.BeginInvoke(new Action(ShowReading));

        private void ShowReading()
        {
            if (!_running)
            {
                return;
            }

            _percent = Kind == LoadKind.Gpu ? SystemLoadMonitor.GpuPercent : SystemLoadMonitor.DiskPercent;
            if (_percent.HasValue)
            {
                ValueText.Text = $"{Math.Round(_percent.Value)}%";
                Line.MinSpan = 10;
                Line.SetValues(History.Last().Select(s => s.Value).ToArray());
                if (_compact)
                {
                    bool fahrenheit = Settings.Instance.WeatherUseFahrenheit;
                    Stats.Show(CpuTempDisplay.LoadColumns(fahrenheit),
                        CpuTempDisplay.LoadRow("GPU", _percent, SystemLoadMonitor.GpuCelsius, fahrenheit));
                    Stats.Reflect(this, 0.65);
                }

                Visibility = Visibility.Visible;
            }
            else
            {
                ValueText.Text = "";
                Visibility = Visibility.Collapsed;
            }

            if (GraphPopup.IsOpen)
            {
                RefreshGraph();
            }
        }

        // "3.1 GB", "12 MB/s": bytes, in the unit that keeps the number short.
        private static string Bytes(double bytes, string suffix = "")
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            int unit = 0;
            while (bytes >= 1000 && unit < units.Length - 1)
            {
                bytes /= 1024;
                unit++;
            }

            return (unit < 2 ? $"{Math.Round(bytes)}" : $"{bytes:0.0}") + " " + units[unit] + suffix;
        }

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
                LoadPanel_OnMouseEnter(this, null);
            }
        }

        private void LoadPanel_OnMouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (_popupHost?.IsVisible == true)
            {
                _popupHost.PartnerEntered();
                return;
            }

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

        private void LoadPanel_OnMouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        {
            _popupHost?.PartnerLeft();
            ScheduleGraphClose();
        }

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

                GraphPopup.PlacementTarget = LoadPanel;
                GraphPopup.Placement = PlacementMode.Custom;
                GraphPopup.CustomPopupPlacementCallback = PlaceGraph;
                RefreshGraph();
                _slide.Show();
            });
        }


        private void RefreshGraph()
        {
            string Percent(double value) => $"{Math.Round(value)}%";

            Graph.History = History;
            Graph.Refresh();
            UsageHistory.Sample[] samples = History.Last();
            if (_percent.HasValue)
            {
                GraphBrand.Brand = Kind == LoadKind.Gpu ? BrandLogos.ForGpu(SystemLoadMonitor.GpuName) : null;
                // The graphics card: its temperature (the load is the graph's), then its name, as the CPU's popup has the processor's.
                GraphHeader.Text = Kind == LoadKind.Gpu
                    ? CpuTempDisplay.Header(SystemLoadMonitor.GpuCelsius, SystemLoadMonitor.GpuName)
                    : $"{Percent(_percent.Value)} \u00b7 \u2193 {Bytes(SystemLoadMonitor.DiskReadBytesPerSecond, "/s")} \u00b7 \u2191 {Bytes(SystemLoadMonitor.DiskWriteBytesPerSecond, "/s")}";
            }

            // The disk: a graph for each drive (C:, D:...) in place of the one for them all, if there are drives to show.
            bool perDrive = Kind == LoadKind.Disk && !SystemLoadMonitor.Drives.IsEmpty;
            Graph.Visibility = StatsGrid.Visibility = perDrive ? Visibility.Collapsed : Visibility.Visible;
            if (perDrive)
            {
                RefreshDrives();
                return;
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

            Stat(GraphMin, "cpu_temp_graph_min", "Min {0}", samples.Length == 0 ? null : samples.Min(s => s.Value));
            Stat(GraphAverage, "cpu_temp_graph_average", "Average {0}", samples.Length == 0 ? null : samples.Average(s => s.Value));
            Stat(GraphMax, "cpu_temp_graph_max", "Max {0}", samples.Length == 0 ? null : samples.Max(s => s.Value));
        }

        // One block for each drive, all the same: a line (the drive's symbol, its name as File Explorer has it, how busy it is) over its graph,
        // with a thin line between one block and the next. Made again when the drives change (one is plugged in, or taken out).
        private readonly System.Collections.Generic.Dictionary<string, (TextBlock Percent, UsageGraph Graph)> _drives = new();
        private string _driveKey = "";

        private const double DriveRowHeight = 18;
        private const double DriveGraphHeight = 78;

        // A line of text in the popup's style.
        private TextBlock PopupText(string text, HorizontalAlignment alignment)
        {
            var block = new TextBlock { Text = text, FontSize = 12, HorizontalAlignment = alignment, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            block.SetResourceReference(StyleProperty, "GlobalFonts");
            block.SetResourceReference(TextBlock.ForegroundProperty, "ButtonForeground");
            block.SetResourceReference(TextBlock.FontFamilyProperty, "WidgetBoldFontFamily");
            block.SetResourceReference(TextBlock.FontWeightProperty, "WidgetFontWeight");
            return block;
        }

        private void BuildDrives(string[] letters)
        {
            DrivesPanel.Children.Clear();
            _drives.Clear();
            foreach (string letter in letters)
            {
                if (_drives.Count > 0)
                {
                    // The menus' separator, the line the weather's popup has between its parts.
                    DrivesPanel.Children.Add(new MenuSeparatorLine { Margin = new Thickness(0, 7, 0, 0) });
                }

                var row = new Grid { Margin = new Thickness(2, 9, 2, 0), Height = DriveRowHeight };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                // The drive's icon and name as File Explorer shows them, 16 units wide whatever the scale.
                (string driveName, ImageSource driveImage) = DriveShell.Get(letter);
                if (driveImage != null)
                {
                    var picture = new Image
                    {
                        Source = driveImage,
                        Width = 16,
                        Height = 16,
                        Margin = new Thickness(0, 0, 6, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    System.Windows.Media.RenderOptions.SetBitmapScalingMode(picture, System.Windows.Media.BitmapScalingMode.HighQuality);
                    row.Children.Add(picture);
                }

                TextBlock nameText = PopupText(driveName, HorizontalAlignment.Left);
                Grid.SetColumn(nameText, 1);
                TextBlock percent = PopupText("", HorizontalAlignment.Right);
                percent.Margin = new Thickness(8, 0, 0, 0);
                Grid.SetColumn(percent, 2);
                row.Children.Add(nameText);
                row.Children.Add(percent);

                var graph = new UsageGraph
                {
                    Height = DriveGraphHeight,
                    Margin = new Thickness(0, 3, 0, 0),
                    History = SystemLoadMonitor.Drives[letter],
                    CollectingText = Graph.CollectingText,
                };
                DrivesPanel.Children.Add(row);
                DrivesPanel.Children.Add(graph);
                _drives[letter] = (percent, graph);
            }
        }

        private void RefreshDrives()
        {
            string[] letters = SystemLoadMonitor.Drives.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
            string key = string.Join(",", letters);
            if (key != _driveKey)
            {
                _driveKey = key;
                BuildDrives(letters);
            }

            foreach ((string letter, (TextBlock percent, UsageGraph graph)) in _drives)
            {
                string text = $"{Math.Round(SystemLoadMonitor.DrivePercent.TryGetValue(letter, out double busy) ? busy : 0)}%";
                if (percent.Text != text)
                {
                    percent.Text = text;
                }

                graph.Refresh();
            }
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
                    frameBottom = LoadPanel.TransformToAncestor(taskbar).Transform(new Point(0, 0)).Y;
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
                    sameAsMedia = mediaBottom - LoadPanel.TransformToAncestor(taskbar).Transform(new Point(0, 0)).Y;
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


        private void LoadDisplay_OnUnloaded(object sender, RoutedEventArgs e)
        {
            HoverPopups.StartMenuClosed -= OnStartMenuClosed;
            Settings.Instance.PropertyChanged -= Settings_PropertyChanged;
            Stop();
        }
    }
}
