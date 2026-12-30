using RetroBar.Utilities;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace RetroBar.Controls
{
    /// <summary>
    /// One more graph of the last five minutes in a widget's popup, under the popup's own (see UsageBlock.xaml): its header, the graph of a
    /// UsageHistory, and the minimum, average and maximum of it, in percent.
    /// </summary>
    public partial class UsageBlock : UserControl
    {
        public UsageBlock()
        {
            InitializeComponent();
            Graph.CollectingText = TryFindResource("cpu_temp_graph_collecting") as string ?? "Collecting readings…";
        }

        public void Show(string brand, string header, UsageHistory history)
        {
            Logo.Brand = brand;
            Header.Text = header;
            Graph.History = history;
            Graph.Refresh();

            UsageHistory.Sample[] samples = history.Last();
            string Reading(double value) => $"{Math.Round(value)}%";

            // Each its own text, to be spread across the width: the word in the theme's font, the number in the widgets' bold one.
            void Stat(TextBlock block, string key, string fallback, double? value)
            {
                string reading = value == null ? null : (TryFindResource(key) as string ?? fallback) + Reading(value.Value);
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
                block.Inlines.Add(new Run(parts[0]));
                block.Inlines.Add(new Run(Reading(value.Value))
                {
                    FontFamily = TryFindResource("WidgetBoldFontFamily") as FontFamily ?? new FontFamily("Tahoma"),
                    FontWeight = TryFindResource("WidgetFontWeight") is FontWeight weight ? weight : FontWeights.Bold,
                });
                if (parts.Length > 1 && parts[1].Length > 0)
                {
                    block.Inlines.Add(new Run(parts[1]));
                }
            }

            Stat(Min, "cpu_temp_graph_min", "Min {0}", samples.Length == 0 ? null : samples.Min(s => s.Value));
            Stat(Average, "cpu_temp_graph_average", "Average {0}", samples.Length == 0 ? null : samples.Average(s => s.Value));
            Stat(Max, "cpu_temp_graph_max", "Max {0}", samples.Length == 0 ? null : samples.Max(s => s.Value));
        }
    }
}
