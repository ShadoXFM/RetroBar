using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ManagedShell.WindowsTasks;

namespace RetroBar.Utilities
{
    /// <summary>
    /// The badges (overlay icons) of the tabs, kept in a file: Windows doesn't keep them, an app sets one when its count changes and that is
    /// all, so when RetroBar is started again every tab would be without its badge until the app sets it again (some apps never do, until the
    /// next message). A badge is put back for the same window of the same process; the app taking it away (or setting another) is seen as always.
    /// </summary>
    internal static class BadgeMemory
    {
        private sealed class Entry
        {
            public long Handle { get; set; }
            public uint Process { get; set; }
            public string Png { get; set; } = "";
            public string Description { get; set; } = "";
        }

        private static readonly object Lock = new object();
        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RetroBar", "badges.json");
        private static Dictionary<long, Entry> _entries;

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        private static Dictionary<long, Entry> Load()
        {
            if (_entries != null)
            {
                return _entries;
            }

            _entries = new Dictionary<long, Entry>();
            try
            {
                if (File.Exists(FilePath))
                {
                    var list = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(FilePath));
                    if (list != null)
                    {
                        foreach (Entry entry in list)
                        {
                            _entries[entry.Handle] = entry;
                        }
                    }
                }
            }
            catch
            {
                // A file that can't be read is a memory with nothing in it.
            }

            return _entries;
        }

        private static void Save(Dictionary<long, Entry> entries)
        {
            try
            {
                // The windows that are gone have no badge to keep.
                foreach (long handle in new List<long>(entries.Keys))
                {
                    if (!IsWindow((IntPtr)handle))
                    {
                        entries.Remove(handle);
                    }
                }

                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, JsonSerializer.Serialize(new List<Entry>(entries.Values)));
            }
            catch
            {
            }
        }

        /// <summary>Called when the badge of a window changed (an icon, or null when the app took it away).</summary>
        public static void Remember(ApplicationWindow window)
        {
            if (window == null)
            {
                return;
            }

            lock (Lock)
            {
                Dictionary<long, Entry> entries = Load();
                long handle = (long)window.Handle;
                ImageSource icon = window.OverlayIcon;
                ManagedShell.Common.Logging.ShellLogger.Info($"[badge] {window.Title} hwnd={handle} badge={(icon == null ? "none" : icon.GetType().Name)}");
                if (icon is BitmapSource bitmap)
                {
                    try
                    {
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(bitmap));
                        using var stream = new MemoryStream();
                        encoder.Save(stream);
                        GetWindowThreadProcessId(window.Handle, out uint process);
                        entries[handle] = new Entry
                        {
                            Handle = handle,
                            Process = process,
                            Png = Convert.ToBase64String(stream.ToArray()),
                            Description = window.OverlayIconDescription ?? "",
                        };
                        Save(entries);
                    }
                    catch
                    {
                    }

                    return;
                }

                if (entries.Remove(handle))
                {
                    Save(entries);
                }
            }
        }

        /// <summary>Puts back the badge a window had before RetroBar was started again, if it has none now and it is the same window.</summary>
        public static void Restore(ApplicationWindow window)
        {
            if (window == null || window.OverlayIcon != null)
            {
                return;
            }

            lock (Lock)
            {
                if (!Load().TryGetValue((long)window.Handle, out Entry entry))
                {
                    return;
                }

                GetWindowThreadProcessId(window.Handle, out uint process);
                if (process != entry.Process)
                {
                    return;
                }

                try
                {
                    var image = new BitmapImage();
                    using (var stream = new MemoryStream(Convert.FromBase64String(entry.Png)))
                    {
                        image.BeginInit();
                        image.CacheOption = BitmapCacheOption.OnLoad;
                        image.StreamSource = stream;
                        image.EndInit();
                    }

                    image.Freeze();
                    // The setters of the window are not open to us, only the shell's messages set them: the same thing, from here.
                    typeof(ApplicationWindow).GetProperty("OverlayIconDescription")?.GetSetMethod(true)?.Invoke(window, new object[] { entry.Description });
                    typeof(ApplicationWindow).GetProperty("OverlayIcon")?.GetSetMethod(true)?.Invoke(window, new object[] { image });
                }
                catch
                {
                }
            }
        }
    }
}
