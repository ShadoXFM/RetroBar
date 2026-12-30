using RetroBar.Utilities;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace RetroBar
{
    // The two-row look of the PC's readings (on the bar in the Windows 11 style, with Settings.WidgetTwoRows): the processor over the graphics card,
    // the memory over the graphics memory, what goes out over what comes in. Each widget draws its own lines, so its popup opens as before.
    public partial class Taskbar
    {
        private bool _statsApplied;
        private readonly Dictionary<FrameworkElement, BindingBase> _statsTags = new();

        private void ApplyStatsLook(bool compact)
        {
            if (compact == _statsApplied)
            {
                return;
            }

            _statsApplied = compact;
            ProcessorStats.Orientation = compact ? Orientation.Vertical : Orientation.Horizontal;
            // The two rows start at the same place whatever their widths.
            CpuTempDisplayControl.HorizontalAlignment = GpuDisplayControl.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;

            // The widgets' places on each monitor were tuned for the one-row look; in this one they have tags of their own.
            SetStatsTag(CpuTempDisplayControl, compact ? "PcStatsCpu" : null);
            SetStatsTag(RamDisplayControl, compact ? "PcStatsMemory" : null);
            SetStatsTag(NetworkDisplayControl, compact ? "PcStatsNetwork" : null);

            // The lines between the readings are this look's alone.
            StatsSeparatorMemory.Tag = StatsSeparatorNetwork.Tag = compact ? "" : null;

            CpuTempDisplayControl.Compact = compact;
            GpuDisplayControl.Compact = compact;
            RamDisplayControl.Compact = compact;
            NetworkDisplayControl.Compact = compact;
        }

        private void SetStatsTag(FrameworkElement widget, string tag)
        {
            if (tag != null)
            {
                _statsTags[widget] = BindingOperations.GetBindingBase(widget, MonitorOffset.TagProperty);
                BindingOperations.ClearBinding(widget, MonitorOffset.TagProperty);
                MonitorOffset.SetTag(widget, tag);
            }
            else
            {
                widget.ClearValue(MonitorOffset.TagProperty);
                if (_statsTags.TryGetValue(widget, out BindingBase binding) && binding != null)
                {
                    widget.SetBinding(MonitorOffset.TagProperty, binding);
                }
            }
        }
    }
}
