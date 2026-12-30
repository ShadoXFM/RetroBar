using ManagedShell.Common.Logging;
using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RetroBar.Utilities
{
    /// <summary>
    /// Per-monitor visual adjustments (see MonitorOffset.cs / MonitorOffsetValue.cs), loaded from
    /// a hand-editable JSON file instead of a Properties window tab. This lives in its own file
    /// rather than inside settings.json, because settings.json is rewritten wholesale by
    /// SettingsManager on every unrelated setting change, which makes it a bad place for
    /// something meant to be hand-edited in a text editor - an edit could get clobbered by an
    /// unrelated setting changing a moment later.
    ///
    /// File location: %LocalAppData%\RetroBar\monitor-adjustments.json (created automatically,
    /// with a documentation-only template, the first time RetroBar starts without one).
    ///
    /// Format:
    /// {
    ///   "\\\\.\\DISPLAY1": {
    ///     "RowCount": 2,
    ///     "TaskIcon": { "Y": 1 },
    ///     "MediaGlyphPrevious": { "Scale": 1.1, "TextRendering": "ClearType" }
    ///   }
    /// }
    ///
    /// The outer key is a monitor's AppBarScreen.DeviceName (Windows' internal display name,
    /// typically \.\DISPLAY1, \.\DISPLAY2, etc. - JSON-escaped that's "\\\\.\\DISPLAY1" since
    /// each backslash needs doubling; if you're not sure which is which, just try one and see
    /// whether the adjustment shows up on the monitor you expected).
    ///
    /// "RowCount" is optional and overrides Settings.RowCount (the global row-count setting) on
    /// just this one monitor - useful since that setting is otherwise shared across every
    /// monitor, but how many task buttons fit before they start getting silently dropped (see
    /// TaskList.SetTaskButtonWidth) depends on that monitor's own available width in DIPs, which
    /// a higher-DPI monitor has less of even at the same physical resolution.
    ///
    /// "HeightAdjustment" is optional and adds this many DIPs (can be negative) to the taskbar's
    /// own overall AppBar height on just this one monitor (see Taskbar.xaml.cs's own
    /// SetPosition), on top of whatever Settings.TaskbarScale and the active theme's own
    /// TaskbarHeight resource already compute - useful for nudging the taskbar a physical pixel
    /// or two taller/shorter on one specific monitor without a full per-monitor Height override
    /// mechanism (unlike RowCount, an unrelated per-monitor concern above, there wasn't already
    /// one for this).
    ///
    /// "MonitorId" is optional: the hardware id of the monitor the entry is for (the second part of its device id, such as "DEL4239" for a
    /// Dell S2722DGM). Windows numbers the connections (DISPLAY1, DISPLAY2) by which of them have a monitor on, so with one of two monitors
    /// off the one that is on can be DISPLAY2 and everything tuned for another monitor was applied to it. An entry with a MonitorId is for
    /// that monitor wherever it is connected (and for no other); one without is for whatever monitor is on that connection, unless another
    /// entry has that monitor's id.
    ///
    /// "Theme" is optional: the theme (Settings.Theme, such as "Windows XFM") that everything else at the top of the entry was tuned for. A
    /// monitor's adjustments are positions and sizes measured against one theme's own buttons, so on another theme they land on elements of a
    /// different size (a Start button of a fixed height squashed to another's) and make it look wrong: with a "Theme", the top of the entry
    /// applies to that theme only, and the others are left as their own design. Without one it applies to every theme, as it always did.
    ///
    /// "Themes" is optional: tuning for other themes, as {"<theme name>": { ...the same fields and tags as an entry... }}. For the theme in use
    /// its section is laid over the top of the entry (where that applies, see "Theme"): a tag or a field the section has wins, the rest comes
    /// from the top.
    ///
    /// "TabWidthAdjustment" is optional and adds this many DIPs (can be negative) to how much wider a
    /// tab's button is than it is tall in the Windows 11 style (see TaskList.TabExtraWidth), on just
    /// this one monitor.
    ///
    /// Every other key is whatever string an element's utilities:MonitorOffset.Tag="..."
    /// attribute uses in the app's XAML (TaskButton, TaskButtonActive - the whole tab itself,
    /// not just its content, e.g. "TaskButton": { "Width": 150 } - TaskIcon, TaskIconActive,
    /// TaskLabel, TaskLabelActive, TaskOverlayIcon, TaskOverlayIconActive, MediaButtonPrevious,
    /// MediaButtonPlayPause,
    /// MediaButtonNext (the whole button, not just its glyph), MediaGlyphPrevious,
    /// MediaGlyphPlayPause, MediaGlyphNext (the seek popup's own back/play-pause/forward glyphs
    /// share these same three tags, not separate ones, so any per-monitor Geometry override
    /// applies identically to both the main taskbar row and the popup), MediaAlbumArt,
    /// MediaTrackText, MediaSeekButtonBack, MediaSeekButtonPlayPause, MediaSeekButtonForward,
    /// MediaSeekSlider, MediaSeekTimeText (the seek popup's own buttons/slider/time text, separate
    /// from the main taskbar's),
    /// TrayToggleButton, TrayToggleButtonTop, TrayToggleButtonLeft, TrayToggleButtonBottom,
    /// TrayToggleButtonRight (its four independent 1px bevel-line Rectangles, tunable separately
    /// to close a fractional-DPI gap at any one edge without affecting the others),
    /// TrayToggleButtonArrow (the StackPanel wrapping the "^" glyph, not the glyph itself - the
    /// glyph has its own IsChecked-triggered RotateTransform, and a MonitorOffset X/Y/Scale on
    /// the same element would permanently override it, since a code-set RenderTransform is a
    /// local value and always beats a ControlTemplate trigger's Setter in WPF's precedence
    /// order), Clock,
    /// WeatherPanel (the StackPanel wrapping the icon+text pair as a whole),
    /// WeatherTaskGap (WeatherTaskGapNoCpuTemp instead, while Taskbar.IsCpuTempShown is false -
    /// an invisible, zero-margin-by-default spacer between weather and the task buttons, in
    /// Taskbar.xaml - set its Margin to grow/shrink that specific gap without shifting
    /// WeatherPanel's own content the way changing WeatherPanel's own Margin would),
    /// WeatherIcon, WeatherTemp (WeatherIconNoCpuTemp/WeatherTempNoCpuTemp instead, while
    /// Taskbar.IsCpuTempShown is false - lets weather's own position differ when there's no CPU
    /// temp display next to it, same pattern TrayBoxBevel/TrayBoxBevelPlaying use below), CpuTemp
    /// (the "NN°C" text and its separator - only present at all while RetroBar.CpuTempHelper.exe
    /// is running and writing fresh readings, see CpuTempDisplay.xaml.cs), CpuTempSeparator,
    /// StartIcon, StartLabel, TrayIcon,
    /// TrayBox (the whole tray GroupBox as one rigid unit - media player, tray icons and clock
    /// move together), TrayBoxBevel (the inner Border that actually draws TrayBox's own visible
    /// bevel line - grow its Padding to grow the visible box itself without reflowing neighbors
    /// the way growing TrayBox's own Width/Margin would, and without shifting its content either:
    /// the content's own inset from the bevel's edge grows by the same amount the bevel's own
    /// edge moves outward by, so the two cancel out and the content stays exactly where it was),
    /// TrayBoxBevelPlaying (the same Border, but used instead of TrayBoxBevel while media is
    /// actively playing - see System.xaml's TrayBoxBevel tag Binding and Taskbar.IsMediaPlaying),
    /// or a new one you tag yourself), and every field on
    /// MonitorOffsetValue is optional - X, Y, Width, Height, Scale, TextRendering, BitmapScaling,
    /// Bold, FontSize, FontFamily, Margin, Padding, Background, Blur (radius), Geometry (Path mini-language
    /// Figures, only meaningful on a Path - e.g. one of the MediaGlyph* tags - to replace its
    /// vector shape entirely per monitor) - omit whatever you don't want to change.
    ///
    /// The file is re-read automatically whenever it changes on disk (save it in any editor
    /// while RetroBar is running and the change applies immediately - no restart needed).
    /// Comments and trailing commas are allowed when reading, even though that's not strictly
    /// valid JSON, since this file is meant to be hand-edited.
    /// </summary>
    public static class MonitorAdjustments
    {
        /// <summary>Raised (on a background thread) whenever the file is reloaded after changing on disk.</summary>
        public static event EventHandler Changed;

        /// <summary>Reads the file again and makes everything that is adjusted read its adjustments again, as it does when the file changes (on the thread it is called on).</summary>
        public static void Refresh()
        {
            _monitors = Load();
            Changed?.Invoke(null, EventArgs.Empty);
        }

        private static readonly string FilePath = "monitor-adjustments.json".InLocalAppData();

        private static readonly JsonSerializerOptions ReadOptions = new()
        {
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };

        private const string Template =
            "{\n" +
            "  // Per-monitor visual adjustments for RetroBar. See MonitorAdjustments.cs for the\n" +
            "  // full format, or use this example (uncomment/edit it, and remove the outer braces\n" +
            "  // duplication if you paste it in):\n" +
            "  //\n" +
            "  // \"\\\\\\\\.\\\\DISPLAY1\": {\n" +
            "  //   \"RowCount\": 2,\n" +
            "  //   \"TaskIcon\": { \"Y\": 1 },\n" +
            "  //   \"MediaGlyphPrevious\": { \"Scale\": 1.1, \"TextRendering\": \"ClearType\" }\n" +
            "  // }\n" +
            "  //\n" +
            "  // Adjustments are measured against one theme's buttons: \"Theme\" says which theme the\n" +
            "  // top of an entry is for, and \"Themes\" holds the tuning of the others:\n" +
            "  //\n" +
            "  // \"\\\\.\\DISPLAY1\": {\n" +
            "  //   \"Theme\": \"Windows XFM\",\n" +
            "  //   \"TaskIcon\": { \"Y\": 1 },\n" +
            "  //   \"Themes\": { \"Windows Vista Aero\": { \"StartButtonBox\": { \"Y\": -1 } } }\n" +
            "  // }\n" +
            "}\n";

        /// <summary>One monitor's entry: an optional RowCount and HeightAdjustment, plus every
        /// other (tag-keyed) field captured by JsonExtensionData rather than a fixed set of named
        /// properties.</summary>
        private class MonitorEntry
        {
            public string MonitorId { get; set; }
            public string Theme { get; set; }
            public Dictionary<string, MonitorEntry> Themes { get; set; }
            public int? RowCount { get; set; }
            public double? HeightAdjustment { get; set; }
            public double? TabWidthAdjustment { get; set; }

            [JsonExtensionData]
            public Dictionary<string, JsonElement> Tags { get; set; }
        }

        /// <summary>What is wrong with the file as it was read last (each also in the log): a field or a tag that is not known, a value of
        /// the wrong type, or the file itself not being valid JSON. Empty when it is fine.</summary>
        public static IReadOnlyList<string> Problems { get; private set; } = Array.Empty<string>();

        private static readonly HashSet<string> ValidFields = new(
            typeof(MonitorOffsetValue).GetProperties().Select(property => property.Name), StringComparer.Ordinal);

        private static Dictionary<string, MonitorEntry> _monitors;
        private static FileSystemWatcher _watcher;

        static MonitorAdjustments()
        {
            EnsureFileExists();
            _monitors = Load();
            _watcher = CreateWatcher();
            Settings.Instance.PropertyChanged += (s, e) =>
            {
                // What applies depends on the theme: every element that is adjusted reads its value again, once the theme's own resources are in.
                if (e.PropertyName == nameof(Settings.Theme) && System.Windows.Application.Current is System.Windows.Application app)
                {
                    app.Dispatcher.BeginInvoke(new Action(() => Changed?.Invoke(null, EventArgs.Empty)), System.Windows.Threading.DispatcherPriority.Loaded);
                }
            };
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (s, e) =>
            {
                lock (_ids)
                {
                    _ids.Clear();
                }
            };
        }

        // The hardware ids of the monitors that are on, by connection (kept until the displays change).
        private static readonly Dictionary<string, string> _ids = new(StringComparer.OrdinalIgnoreCase);

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private struct DisplayDevice
        {
            public int Size;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;
            public int StateFlags;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceId;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern bool EnumDisplayDevices(string device, uint index, ref DisplayDevice displayDevice, uint flags);

        // The hardware id of the monitor on a connection ("DEL4239" of "MONITOR\DEL4239\{...}\0002"), or null when it is not known.
        private static string IdOf(string deviceName)
        {
            lock (_ids)
            {
                if (_ids.TryGetValue(deviceName, out string known))
                {
                    return known;
                }

                string id = null;
                try
                {
                    var device = new DisplayDevice { Size = System.Runtime.InteropServices.Marshal.SizeOf<DisplayDevice>() };
                    if (EnumDisplayDevices(deviceName, 0, ref device, 0))
                    {
                        string[] parts = (device.DeviceId ?? "").Split('\\');
                        id = parts.Length > 1 && parts[0].Equals("MONITOR", StringComparison.OrdinalIgnoreCase) ? parts[1] : null;
                    }
                }
                catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or System.ComponentModel.Win32Exception)
                {
                }

                _ids[deviceName] = id;
                return id;
            }
        }

        // The entry for the monitor on a connection: the one that has the monitor's own id, else the one of the connection when it has no id
        // of another monitor (and no other entry has this monitor's id).
        private static MonitorEntry EntryFor(string deviceName)
        {
            if (string.IsNullOrEmpty(deviceName))
            {
                return null;
            }

            string id = IdOf(deviceName);
            if (id != null)
            {
                foreach (MonitorEntry other in _monitors.Values)
                {
                    if (other != null && string.Equals(other.MonitorId, id, StringComparison.OrdinalIgnoreCase))
                    {
                        return other;
                    }
                }
            }

            if (_monitors.TryGetValue(deviceName, out MonitorEntry entry) && entry != null &&
                (string.IsNullOrEmpty(entry.MonitorId) || id == null))
            {
                return entry;
            }

            // A monitor that no entry names, on a connection whose entry is for another monitor: the one entry that is for no monitor in
            // particular is its (the two monitors can be on the connections the other way round).
            if (id != null)
            {
                MonitorEntry unclaimed = null;
                foreach (MonitorEntry other in _monitors.Values)
                {
                    if (other != null && string.IsNullOrEmpty(other.MonitorId))
                    {
                        if (unclaimed != null)
                        {
                            return null;
                        }

                        unclaimed = other;
                    }
                }

                return unclaimed;
            }

            return null;
        }

        // What applies to a monitor for the theme in use: the entry itself (unless it is for another theme) and the theme's own section of it, which
        // wins over the entry for whatever it has.
        private static (MonitorEntry Entry, MonitorEntry Section) ResolveFor(string deviceName)
        {
            MonitorEntry entry = EntryFor(deviceName);
            if (entry == null)
            {
                return (null, null);
            }

            string theme = Settings.Instance.Theme;
            MonitorEntry section = null;
            if (entry.Themes != null && !string.IsNullOrEmpty(theme))
            {
                foreach ((string name, MonitorEntry candidate) in entry.Themes)
                {
                    if (candidate != null && string.Equals(name, theme, StringComparison.OrdinalIgnoreCase))
                    {
                        section = candidate;
                        break;
                    }
                }
            }

            bool entryApplies = string.IsNullOrEmpty(entry.Theme) || string.Equals(entry.Theme, theme, StringComparison.OrdinalIgnoreCase);
            return (entryApplies ? entry : null, section);
        }

        private static T? Pick<T>(string deviceName, Func<MonitorEntry, T?> field) where T : struct
        {
            (MonitorEntry entry, MonitorEntry section) = ResolveFor(deviceName);
            return (section != null ? field(section) : null) ?? (entry != null ? field(entry) : null);
        }

        public static MonitorOffsetValue Get(string deviceName, string tag)
        {
            JsonElement element = default;
            (MonitorEntry entry, MonitorEntry section) = string.IsNullOrEmpty(deviceName) || string.IsNullOrEmpty(tag) ? (null, null) : ResolveFor(deviceName);
            if ((section?.Tags != null && section.Tags.TryGetValue(tag, out element))
                || (entry?.Tags != null && entry.Tags.TryGetValue(tag, out element)))
            {
                try
                {
                    return element.Deserialize<MonitorOffsetValue>() ?? new MonitorOffsetValue();
                }
                catch (JsonException ex)
                {
                    ShellLogger.Error($"MonitorAdjustments: Error reading '{tag}' for '{deviceName}', ignoring it until it's fixed: {ex.Message}");
                }
            }

            return new MonitorOffsetValue();
        }

        /// <summary>The RowCount override for this monitor, or null if it has none (meaning: use
        /// the global Settings.RowCount instead, same as before this override existed).</summary>
        public static int? GetRowCount(string deviceName)
        {
            return Pick(deviceName, entry => entry.RowCount);
        }

        /// <summary>DIPs (can be negative) to add to this monitor's own computed taskbar AppBar
        /// height, or 0 if it has none.</summary>
        public static double GetHeightAdjustment(string deviceName)
        {
            return Pick(deviceName, entry => entry.HeightAdjustment) ?? 0;
        }

        /// <summary>DIPs (can be negative) to add to how much wider a tab is than it is tall in the Windows 11 style on this monitor, or 0.</summary>
        public static double GetTabWidthAdjustment(string deviceName)
        {
            return Pick(deviceName, entry => entry.TabWidthAdjustment) ?? 0;
        }

        private static void EnsureFileExists()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    return;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(FilePath) ?? string.Empty);
                File.WriteAllText(FilePath, Template);
            }
            catch (Exception ex)
            {
                ShellLogger.Warning($"MonitorAdjustments: Unable to create {FilePath}: {ex.Message}");
            }
        }

        private static Dictionary<string, MonitorEntry> Load()
        {
            try
            {
                if (!File.Exists(FilePath))
                {
                    SetProblems(new List<string>());
                    return new Dictionary<string, MonitorEntry>();
                }

                string json = File.ReadAllText(FilePath);
                if (string.IsNullOrWhiteSpace(json))
                {
                    SetProblems(new List<string>());
                    return new Dictionary<string, MonitorEntry>();
                }

                var loaded = JsonSerializer.Deserialize<Dictionary<string, MonitorEntry>>(json, ReadOptions);
                SetProblems(Validate(loaded));
                return loaded ?? new Dictionary<string, MonitorEntry>();
            }
            catch (Exception ex)
            {
                ShellLogger.Error($"MonitorAdjustments: Error reading {FilePath}, ignoring it until it's fixed: {ex.Message}");
                SetProblems(new List<string> { $"The file is not valid JSON: {ex.Message}" });
                return new Dictionary<string, MonitorEntry>();
            }
        }

        private static void SetProblems(List<string> problems)
        {
            Problems = problems;
            foreach (string problem in problems)
            {
                ShellLogger.Warning($"MonitorAdjustments: {problem}");
            }
        }

        // Typos are what goes wrong in a hand-edited file, and nothing says so: a field or a tag with a wrong letter is just not found. Only what
        // is certainly a mistake is reported - a field that does not exist, a value of the wrong type, and a tag that is a letter or two off a
        // real one (a tag nothing like any is allowed: an element can be tagged by hand).
        private static List<string> Validate(Dictionary<string, MonitorEntry> monitors)
        {
            var problems = new List<string>();
            if (monitors == null)
            {
                return problems;
            }

            foreach ((string device, MonitorEntry monitor) in monitors)
            {
                ValidateEntry(device, monitor, problems);
                if (monitor?.Themes != null)
                {
                    foreach ((string theme, MonitorEntry section) in monitor.Themes)
                    {
                        ValidateEntry($"{device}/{theme}", section, problems);
                    }
                }
            }

            return problems;
        }

        private static void ValidateEntry(string device, MonitorEntry entry, List<string> problems)
        {
            if (entry?.Tags == null)
            {
                return;
            }

            foreach ((string tag, JsonElement value) in entry.Tags)
            {
                if (!KnownMonitorTags.Names.Contains(tag) && Closest(tag, KnownMonitorTags.Names) is string near)
                {
                    problems.Add($"{device}: no element has the tag '{tag}' (did you mean '{near}'?)");
                }

                if (value.ValueKind != JsonValueKind.Object)
                {
                    problems.Add($"{device}/{tag}: expected an object of fields, like {{ \"X\": 1 }}");
                    continue;
                }

                foreach (JsonProperty field in value.EnumerateObject())
                {
                    if (!ValidFields.Contains(field.Name))
                    {
                        string hint = Closest(field.Name, ValidFields) is string like ? $" (did you mean '{like}'?)" : string.Empty;
                        problems.Add($"{device}/{tag}: unknown field '{field.Name}'{hint}");
                    }
                }

                try
                {
                    value.Deserialize<MonitorOffsetValue>(ReadOptions);
                }
                catch (JsonException ex)
                {
                    problems.Add($"{device}/{tag}: {ex.Message}");
                }
            }
        }

        // The known name that is a letter or two off (or only in its case), if any.
        internal static string Closest(string name, IEnumerable<string> known)
        {
            string best = null;
            int bestDistance = 3;
            foreach (string candidate in known)
            {
                if (Math.Abs(candidate.Length - name.Length) >= bestDistance)
                {
                    continue;
                }

                int distance = string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase) ? 0 : EditDistance(candidate, name);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = candidate;
                }
            }

            return best;
        }

        internal static int EditDistance(string a, string b)
        {
            var previous = new int[b.Length + 1];
            var current = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++)
            {
                previous[j] = j;
            }

            for (int i = 1; i <= a.Length; i++)
            {
                current[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                }

                (previous, current) = (current, previous);
            }

            return previous[b.Length];
        }

        private static FileSystemWatcher CreateWatcher()
        {
            try
            {
                string dir = Path.GetDirectoryName(FilePath);
                Directory.CreateDirectory(dir ?? string.Empty);

                var watcher = new FileSystemWatcher(dir, Path.GetFileName(FilePath))
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                    EnableRaisingEvents = true
                };

                watcher.Changed += OnFileChanged;
                watcher.Created += OnFileChanged;
                watcher.Renamed += OnFileChanged;

                return watcher;
            }
            catch (Exception ex)
            {
                ShellLogger.Warning($"MonitorAdjustments: Unable to watch {FilePath} for changes: {ex.Message}");
                return null;
            }
        }

        private static void OnFileChanged(object sender, FileSystemEventArgs e)
        {
            // Whatever just saved the file may still be mid-write; give it a moment so a
            // half-written file isn't read as empty or invalid.
            System.Threading.Thread.Sleep(150);
            _monitors = Load();

            // (This is the file watcher's thread: what listens draws the bar again, on the bar's own.)
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => Changed?.Invoke(null, EventArgs.Empty)));
        }
    }
}
