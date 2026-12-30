using RetroBar.Utilities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace RetroBar.Controls
{
    /// <summary>The colour a part of a row of <see cref="StatRows"/> is in.</summary>
    public enum StatTone
    {
        Normal,
        Label,
        Dim,
        Warm,
        Hot,
        Critical,
        Up,
        Down,
    }

    /// <summary>
    /// One or two lines of the PC's readings on the bar ("CPU ▮▮▮▯▯ 34% 45°C 4.2 GHz"): text and small segmented meters,
    /// in columns as wide as the widest thing each can show, so that nothing moves when a number changes. It draws into a drawing of its own,
    /// which is filled again when a reading changes: the bar is not laid out again for it.
    /// </summary>
    public sealed class StatRows : FrameworkElement, ILitParts
    {
        public abstract record Cell;

        public sealed record TextCell(params (string Text, StatTone Tone)[] Parts) : Cell;

        public sealed record MeterCell(double Percent) : Cell;

        /// <summary>A column: the widest text it can have (none for a meter), where its text sits, and the room before it.</summary>
        public sealed record Column(string Sample = null, bool Right = false, double Gap = 0, Type Drawn = null);

        private const double TextSize = 10;
        private const double RowPitch = 13;
        private const double CapHeight = 0.7;
        private const int Segments = 10;

        private readonly DrawingGroup _drawing = new();
        private Column[] _columns = Array.Empty<Column>();
        private Cell[][] _rows = Array.Empty<Cell[]>();
        private string _signature;
        private Size _size;
        private List<(Rect Part, Color Color)> _lights = new();

        IReadOnlyList<(Rect Part, Color Color)> ILitParts.Lights => _lights;

        /// <summary>A line on its own (the processor's with the graphics card's turned off): in the size of the weather's text.</summary>
        public bool Alone { get; set; }

        /// <summary>The row of the two-row look these lines start on: 1 for the graphics card's, which is under the processor's.</summary>
        public int FirstRow { get; set; }

        public StatRows()
        {
            // Each part of the lines has a light of its own on the taskbar's edge above it (see TaskbarReflection).
            TaskbarReflection.SetEnabled(this, true);
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            VerticalAlignment = VerticalAlignment.Center;
            Loaded += (s, e) =>
            {
                MonitorAdjustments.Changed += OnAdjustmentsChanged;
                Draw(true);
            };
            Unloaded += (s, e) => MonitorAdjustments.Changed -= OnAdjustmentsChanged;
        }

        private void OnAdjustmentsChanged(object sender, EventArgs e) => Draw(true);

        /// <summary>The colour of a load: the usual one until it is high.</summary>
        public static StatTone LoadTone(double percent) =>
            percent >= 90 ? StatTone.Critical : percent >= 85 ? StatTone.Hot : percent >= 70 ? StatTone.Warm : StatTone.Normal;

        /// <summary>The colour of a temperature, in degrees Celsius.</summary>
        public static StatTone HeatTone(double celsius) =>
            celsius >= 85 ? StatTone.Critical : celsius >= 70 ? StatTone.Hot : celsius >= 60 ? StatTone.Warm : StatTone.Normal;

        public void Show(Column[] columns, params Cell[][] rows)
        {
            _columns = columns;
            _rows = rows;
            Draw(false);
        }

        /// <summary>Hands the widget's light on the taskbar's edge (see TaskbarReflection) to the parts of these lines. On a vertical
        /// bar, where they have none, the light has their colour: the one the fullest meter reaches, or, with no meter, the one of the first
        /// coloured thing (the network's arrow).</summary>
        public void Reflect(FrameworkElement widget, double strength = 1)
        {
            MeterCell fullest = _rows.SelectMany(r => r).OfType<MeterCell>().OrderByDescending(m => m.Percent).FirstOrDefault();
            StatTone tone = fullest != null
                ? SegmentTone(Math.Clamp((int)Math.Ceiling(fullest.Percent * Segments / 100) - 1, 0, Segments - 1))
                : _rows.SelectMany(r => r).OfType<TextCell>().SelectMany(c => c.Parts).Select(p => p.Tone).FirstOrDefault(Colors.ContainsKey);
            TaskbarReflection.SetColor(widget, Colors.TryGetValue(tone, out SolidColorBrush brush) ? brush.Color : null);
            TaskbarReflection.SetStrength(widget, strength);
            TaskbarReflection.SetLitByParts(widget, true);
        }

        /// <summary>The widget's light is as it was again (the colour of its text).</summary>
        public static void StopReflecting(FrameworkElement widget)
        {
            TaskbarReflection.SetColor(widget, null);
            TaskbarReflection.SetStrength(widget, 1);
            TaskbarReflection.SetLitByParts(widget, false);
        }

        private static StatTone SegmentTone(int segment) =>
            segment >= 9 ? StatTone.Critical : segment >= 8 ? StatTone.Hot : segment >= 6 ? StatTone.Warm : StatTone.Down;

        protected override Size MeasureOverride(Size availableSize) => _size;

        protected override void OnRender(DrawingContext drawingContext) => drawingContext.DrawDrawing(_drawing);

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) => Draw(true);

        private void Draw(bool anyway)
        {
            var signature = new StringBuilder();
            signature.Append(Alone).Append('|');
            foreach (Column column in _columns)
            {
                signature.Append(column.Sample).Append('|');
            }

            foreach (Cell[] row in _rows)
            {
                foreach (Cell cell in row)
                {
                    signature.Append(cell switch
                    {
                        TextCell text => string.Join("", text.Parts.Select(p => p.Text + (int)p.Tone)),
                        MeterCell meter => ((int)Math.Round(meter.Percent)).ToString(CultureInfo.InvariantCulture),
                        _ => "",
                    }).Append('|');
                }

                signature.Append('\n');
            }

            string now = signature.ToString();
            if (!anyway && now == _signature)
            {
                return;
            }

            _signature = now;

            double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            double scale = pixelsPerDip * Math.Max(0.1, Settings.Instance.TaskbarScale);
            double Snap(double value) => Math.Round(value * scale) / scale;
            double px = 1 / scale;

            Brush foreground = TryFindResource("ClockForeground") as Brush ?? Brushes.White;
            var family = TryFindResource("WidgetBoldFontFamily") as FontFamily ?? new FontFamily("Segoe UI");
            var regular = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var strong = new Typeface(family, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            TextFormattingMode mode = TextOptions.GetTextFormattingMode(this);

            // The text can be another size on a monitor: "PcStatsText" with a FontSize in monitor-adjustments.json.
            string device = (Window.GetWindow(this) as Taskbar)?.Screen.DeviceName;
            double textSize = Alone
                ? TryFindResource("GlobalFontSize") as double? ?? 12
                : MonitorAdjustments.Get(device, "PcStatsText").FontSize ?? TextSize;

            FormattedText Format(string text, StatTone tone) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                tone == StatTone.Label ? strong : regular, textSize, BrushOf(tone, foreground), null, mode,
                pixelsPerDip);

            double segment = Math.Max(2, Math.Round(2.4 * scale)) * px;
            double capHeight = Snap((Alone ? textSize : TextSize) * CapHeight);
            double pitch = Snap(Alone ? textSize + 3 : RowPitch);

            var widths = new double[_columns.Length];
            double total = 0;
            for (int i = 0; i < _columns.Length; i++)
            {
                Column column = _columns[i];
                widths[i] = column.Drawn == typeof(MeterCell) ? Segments * segment + (Segments - 1) * px
                    : Math.Ceiling(Format(column.Sample ?? "", i == 0 ? StatTone.Label : StatTone.Normal).WidthIncludingTrailingWhitespace * scale) * px;
                total += Snap(column.Gap) + widths[i];
            }

            // Where each thing that is lit is, and its colour, for its light on the taskbar's edge.
            var lights = new List<(Rect Part, Color Color)>();
            Color plain = foreground is SolidColorBrush solid ? solid.Color : System.Windows.Media.Colors.White;
            Color ColorOf(StatTone tone) => Colors.TryGetValue(tone, out SolidColorBrush brush) ? brush.Color : plain;

            using (DrawingContext dc = _drawing.Open())
            {
                for (int r = 0; r < _rows.Length; r++)
                {
                    // The baseline that has the digits in the middle of the row, one screen pixel down. A monitor can move the top row and
                    // the bottom one apart from that: "PcStatsTopRow" and "PcStatsBottomRow" with a Y in monitor-adjustments.json.
                    double nudge = Alone ? 0 : Snap(MonitorAdjustments.Get(device, FirstRow + r == 0 ? "PcStatsTopRow" : "PcStatsBottomRow").Y);
                    double baseline = Snap(r * pitch + (pitch + capHeight) / 2) + px + nudge;
                    double x = 0;
                    for (int i = 0; i < _columns.Length && i < _rows[r].Length; i++)
                    {
                        Column column = _columns[i];
                        x += Snap(column.Gap);
                        switch (_rows[r][i])
                        {
                            case TextCell text:
                                var parts = text.Parts.Select(p => (Formatted: Format(p.Text, p.Tone), p.Tone)).ToList();
                                double at = column.Right ? x + widths[i] - parts.Sum(p => p.Formatted.WidthIncludingTrailingWhitespace) : x;
                                double wide = parts.Sum(p => p.Formatted.WidthIncludingTrailingWhitespace);
                                if (wide > 0)
                                {
                                    Color light = ColorOf(parts[^1].Tone);
                                    if (parts.All(p => p.Tone == StatTone.Dim))
                                    {
                                        light.A = 165;
                                    }

                                    lights.Add((new Rect(at, baseline - capHeight, wide, capHeight), light));
                                }

                                foreach ((FormattedText formatted, StatTone tone) in parts)
                                {
                                    bool dim = tone == StatTone.Dim;
                                    if (dim)
                                    {
                                        dc.PushOpacity(0.65);
                                    }

                                    dc.DrawText(formatted, new Point(Snap(at), Snap(baseline - formatted.Baseline)));
                                    if (dim)
                                    {
                                        dc.Pop();
                                    }

                                    at += formatted.WidthIncludingTrailingWhitespace;
                                }

                                break;

                            case MeterCell meter:
                                DrawMeter(dc, foreground, meter.Percent, x, baseline - capHeight - px, segment, capHeight + px, px);

                                // A light for each colour of what is lit, as long as it is.
                                double lit = Math.Clamp(meter.Percent, 0, 100) * Segments / 100;
                                for (int first = 0; first < Segments && lit - first > 0.05;)
                                {
                                    int next = first + 1;
                                    while (next < Segments && lit - next > 0.05 && SegmentTone(next) == SegmentTone(first))
                                    {
                                        next++;
                                    }

                                    double start = x + first * (segment + px);
                                    double end = x + (next - 1) * (segment + px) + segment * Math.Min(1, lit - (next - 1));
                                    lights.Add((new Rect(start, baseline - capHeight - px, end - start, capHeight + px), ColorOf(SegmentTone(first))));
                                    first = next;
                                }

                                break;
                        }

                        x += widths[i];
                    }
                }
            }

            bool moved = !lights.SequenceEqual(_lights);
            _lights = lights;

            var size = new Size(total, _rows.Length * pitch);
            if (size != _size)
            {
                _size = size;
                InvalidateMeasure();
            }

            if (moved)
            {
                TaskbarReflection.RaisePartsChanged();
            }

            // (A drawing that is filled again is shown as it is; nothing is invalidated.)
        }

        private static void DrawMeter(DrawingContext dc, Brush foreground, double percent, double x, double y, double width, double height, double gap)
        {
            double lit = Math.Clamp(percent, 0, 100) * Segments / 100;
            for (int i = 0; i < Segments; i++)
            {
                var rect = new Rect(x + i * (width + gap), y, width, height);
                var guides = new GuidelineSet(new[] { rect.Left, rect.Right }, new[] { rect.Top, rect.Bottom });
                dc.PushGuidelineSet(guides);
                dc.PushOpacity(0.2);
                dc.DrawRectangle(foreground, null, rect);
                dc.Pop();

                // The segment the load ends in is lit as far as the load goes into it.
                double share = Math.Clamp(lit - i, 0, 1);
                if (share > 0.05)
                {
                    dc.PushOpacity(share);
                    dc.DrawRectangle(BrushOf(SegmentTone(i), foreground), null, rect);
                    dc.Pop();
                }

                dc.Pop();
            }
        }

        private static readonly Dictionary<StatTone, SolidColorBrush> Colors = new()
        {
            [StatTone.Warm] = Frozen(0xF5, 0xD7, 0x6E),
            [StatTone.Hot] = Frozen(0xFF, 0xA9, 0x5C),
            [StatTone.Critical] = Frozen(0xFF, 0x50, 0x40),
            [StatTone.Up] = Frozen(0x6F, 0xC3, 0xFF),
            [StatTone.Down] = Frozen(0x7F, 0xD9, 0x7F),
        };

        private static SolidColorBrush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private static Brush BrushOf(StatTone tone, Brush foreground) => Colors.TryGetValue(tone, out SolidColorBrush brush) ? brush : foreground;
    }
}
