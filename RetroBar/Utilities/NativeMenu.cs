using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RetroBar.Utilities
{
    /// <summary>
    /// Shows a WPF ContextMenu as the system's own menu (the one a right click on the desktop opens, drawn by Windows in the theme the user has):
    /// as the WPF menu opens it is hidden, and its items (text, icons, checks, submenus, separators) are made into a popup menu of Windows, which
    /// runs the item that is chosen. The WPF menu stays the description of what the menu holds; nothing of its look is used.
    /// (Settings.NativeMenus; with it off the WPF menu is shown as it was.)
    /// </summary>
    public static class NativeMenu
    {
        private static bool _showing;

        /// <summary>Called as a menu opens: true when the menu is going to be shown by Windows (the WPF one is hidden).</summary>
        public static bool TryTake(ContextMenu menu)
        {
            if (!Settings.Instance.NativeMenus || _showing || menu == null || menu.Items.Count == 0)
            {
                return false;
            }

            // Hidden before its first frame; shown by Windows once the code that fills the menu as it opens has run.
            menu.Opacity = 0;
            menu.IsHitTestVisible = false;
            _showing = true;
            menu.Dispatcher.BeginInvoke(new Action(() => Show(menu)), DispatcherPriority.Loaded);
            return true;
        }

        private static void Show(ContextMenu menu)
        {
            MenuItem chosen = null;
            try
            {
                chosen = Track(menu);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Native menu failed: " + ex);
            }
            finally
            {
                _showing = false;
                if (menu.IsOpen)
                {
                    menu.IsOpen = false;
                }

                // Shown again a moment after it has closed, not as it closes (with its look back the old design showed for a moment while
                // the popup was going away).
                var restore = new DispatcherTimer(DispatcherPriority.Normal, menu.Dispatcher) { Interval = TimeSpan.FromMilliseconds(400) };
                restore.Tick += (s, args) =>
                {
                    restore.Stop();
                    if (!menu.IsOpen && !_showing)
                    {
                        menu.ClearValue(UIElement.OpacityProperty);
                        menu.ClearValue(UIElement.IsHitTestVisibleProperty);
                    }
                };
                restore.Start();
            }

            if (chosen != null)
            {
                // The same as a click on it: the check is toggled, the command run, the Click event raised.
                menu.Dispatcher.BeginInvoke(new Action(() =>
                    typeof(MenuItem).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(chosen, null)), DispatcherPriority.Normal);
            }
        }

        private sealed class Built
        {
            public IntPtr Menu;
            public readonly Dictionary<uint, MenuItem> Items = new Dictionary<uint, MenuItem>();
            public readonly List<IntPtr> Bitmaps = new List<IntPtr>();
            public uint NextId = 1;
        }

        private static MenuItem Track(ContextMenu menu)
        {
            FrameworkElement target = menu.PlacementTarget as FrameworkElement ?? menu.Parent as FrameworkElement;
            IntPtr owner = (target != null ? (HwndSource.FromVisual(target) as HwndSource)?.Handle : null) ?? IntPtr.Zero;
            if (owner == IntPtr.Zero)
            {
                foreach (Window window in Application.Current.Windows)
                {
                    IntPtr handle = new WindowInteropHelper(window).Handle;
                    if (handle != IntPtr.Zero && window.IsVisible)
                    {
                        owner = handle;
                        break;
                    }
                }
            }

            if (owner == IntPtr.Zero)
            {
                return null;
            }

            // Where it opens (in the coordinates this process lives in, which are not pixels on a display that is scaled).
            POINT point;
            uint flags = 0;
            PlacementMode mode = menu.Placement;
            if (target != null && PresentationSource.FromVisual(target) != null && mode != PlacementMode.Mouse && mode != PlacementMode.MousePoint && mode != PlacementMode.Custom)
            {
                Point topLeft = target.PointToScreen(new Point(0, 0));
                Point bottomRight = target.PointToScreen(new Point(target.ActualWidth, target.ActualHeight));
                switch (mode)
                {
                    case PlacementMode.Top:
                        point = new POINT((int)topLeft.X, (int)topLeft.Y); flags = TPM_BOTTOMALIGN | TPM_LEFTALIGN; break;
                    case PlacementMode.Left:
                        point = new POINT((int)topLeft.X, (int)topLeft.Y); flags = TPM_TOPALIGN | TPM_RIGHTALIGN; break;
                    case PlacementMode.Right:
                        point = new POINT((int)bottomRight.X, (int)topLeft.Y); flags = TPM_TOPALIGN | TPM_LEFTALIGN; break;
                    default:
                        point = new POINT((int)topLeft.X, (int)bottomRight.Y); flags = TPM_TOPALIGN | TPM_LEFTALIGN; break;
                }
            }
            else
            {
                GetCursorPos(out point);
                flags = Settings.Instance.Edge switch
                {
                    ManagedShell.AppBar.AppBarEdge.Top => TPM_TOPALIGN | TPM_LEFTALIGN,
                    ManagedShell.AppBar.AppBarEdge.Left => TPM_TOPALIGN | TPM_LEFTALIGN,
                    ManagedShell.AppBar.AppBarEdge.Right => TPM_TOPALIGN | TPM_RIGHTALIGN,
                    _ => TPM_BOTTOMALIGN | TPM_LEFTALIGN,
                };
            }

            // The menu is drawn by Windows at the scale of the display it is on, not stretched from a process that does not know the scale:
            // the point is turned into pixels, and the thread is made aware of the scale while the menu is up.
            POINT pixels = point;
            LogicalToPhysicalPointForPerMonitorDPI(owner, ref pixels);
            IntPtr monitor = MonitorFromPoint(point, 2);
            double scale = 1;
            if (monitor != IntPtr.Zero && GetDpiForMonitor(monitor, 0, out uint dpiX, out _) == 0 && dpiX > 0)
            {
                scale = dpiX / 96.0;
            }

            Built built = new Built();
            IntPtr previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
            try
            {
                built.Menu = CreatePopupMenu();
                Fill(built.Menu, menu.Items, built, scale);
                if (built.Items.Count == 0)
                {
                    return null;
                }

                SetForegroundWindow(owner);
                uint id = TrackPopupMenuEx(built.Menu, flags | TPM_RETURNCMD | TPM_RIGHTBUTTON, pixels.X, pixels.Y, owner, IntPtr.Zero);
                PostMessage(owner, 0, IntPtr.Zero, IntPtr.Zero);
                return id != 0 && built.Items.TryGetValue(id, out MenuItem item) ? item : null;
            }
            finally
            {
                if (previous != IntPtr.Zero)
                {
                    SetThreadDpiAwarenessContext(previous);
                }

                if (built.Menu != IntPtr.Zero)
                {
                    DestroyMenu(built.Menu);
                }

                foreach (IntPtr bitmap in built.Bitmaps)
                {
                    DeleteObject(bitmap);
                }
            }
        }

        private static void Fill(IntPtr hmenu, System.Collections.IEnumerable items, Built built, double scale)
        {
            bool separatorPending = false;
            int count = 0;
            foreach (object entry in items)
            {
                if (entry is Separator separator)
                {
                    // Not first, not twice running; not last (checked as the next item comes).
                    if (separator.Visibility == Visibility.Visible && count > 0)
                    {
                        separatorPending = true;
                    }

                    continue;
                }

                if (entry is not MenuItem item || item.Visibility != Visibility.Visible)
                {
                    continue;
                }

                if (separatorPending)
                {
                    InsertSeparator(hmenu);
                    separatorPending = false;
                }

                var info = new MENUITEMINFO { cbSize = (uint)Marshal.SizeOf<MENUITEMINFO>() };
                string text = Mnemonic(HeaderText(item.Header));
                if (!string.IsNullOrEmpty(item.InputGestureText))
                {
                    text += "\t" + item.InputGestureText;
                }

                info.fMask = MIIM_STRING | MIIM_STATE | MIIM_ID;
                info.dwTypeData = text;
                info.fState = (item.IsEnabled ? 0u : MFS_GRAYED) | (item.IsChecked ? MFS_CHECKED : 0u);
                info.wID = built.NextId++;

                ImageSource icon = IconOf(item.Icon);
                IntPtr bitmap = icon == null ? IntPtr.Zero : ToBitmap(item.Icon, icon, scale);
                if (bitmap != IntPtr.Zero)
                {
                    built.Bitmaps.Add(bitmap);
                    info.fMask |= MIIM_BITMAP;
                    info.hbmpItem = bitmap;
                }

                if (item.HasItems)
                {
                    IntPtr sub = CreatePopupMenu();
                    Fill(sub, item.Items, built, scale);
                    info.fMask |= MIIM_SUBMENU;
                    info.hSubMenu = sub;
                }
                else
                {
                    built.Items[info.wID] = item;
                }

                InsertMenuItem(hmenu, uint.MaxValue, true, ref info);
                count++;
            }
        }

        private static void InsertSeparator(IntPtr hmenu)
        {
            var info = new MENUITEMINFO { cbSize = (uint)Marshal.SizeOf<MENUITEMINFO>(), fMask = MIIM_FTYPE, fType = MFT_SEPARATOR };
            InsertMenuItem(hmenu, uint.MaxValue, true, ref info);
        }

        // The text of a header that may be a string or a few elements (a badge and a name): the words in it, in order.
        private static string HeaderText(object header)
        {
            switch (header)
            {
                case null:
                    return "";
                case string text:
                    return text;
                case DependencyObject element:
                    var words = new List<string>();
                    Collect(element, words);
                    return string.Join("  ", words);
                default:
                    return header.ToString() ?? "";
            }

            static void Collect(DependencyObject node, List<string> into)
            {
                switch (node)
                {
                    case TextBlock block when !string.IsNullOrWhiteSpace(block.Text):
                        into.Add(block.Text);
                        return;
                    case ContentControl content when content.Content is string s && !string.IsNullOrWhiteSpace(s):
                        into.Add(s);
                        return;
                    case AccessText access when !string.IsNullOrWhiteSpace(access.Text):
                        into.Add(access.Text);
                        return;
                }

                foreach (object child in LogicalTreeHelper.GetChildren(node))
                {
                    if (child is DependencyObject next)
                    {
                        Collect(next, into);
                    }
                }
            }
        }

        // WPF's mnemonic is _, Windows' is &: the other way round, a real & is doubled.
        private static string Mnemonic(string text)
        {
            var result = new StringBuilder();
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '&')
                {
                    result.Append("&&");
                }
                else if (c == '_' && i + 1 < text.Length)
                {
                    if (text[i + 1] == '_')
                    {
                        result.Append('_');
                        i++;
                    }
                    else
                    {
                        result.Append('&');
                    }
                }
                else
                {
                    result.Append(c);
                }
            }

            return result.ToString();
        }

        private static ImageSource IconOf(object icon)
        {
            return icon switch
            {
                ImageSource source => source,
                Image image => image.Source,
                _ => null,
            };
        }

        // The icon as a 32-bit bitmap with alpha, 16 DIPs square at the scale of the display (what the menu draws as it is).
        private static IntPtr ToBitmap(object iconElement, ImageSource source, double scale)
        {
            int size = (int)Math.Round(16 * scale);
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.DrawImage(source, new Rect(0, 0, size, size));
            }

            var render = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            render.Render(visual);
            byte[] pixels = new byte[size * size * 4];
            render.CopyPixels(pixels, size * 4, 0);

            var header = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = size,
                biHeight = -size,
                biPlanes = 1,
                biBitCount = 32,
            };
            IntPtr bitmap = CreateDIBSection(IntPtr.Zero, ref header, 0, out IntPtr bits, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero || bits == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            Marshal.Copy(pixels, 0, bits, pixels.Length);
            return bitmap;
        }

        #region Win32
        private const uint MIIM_STATE = 0x1, MIIM_ID = 0x2, MIIM_SUBMENU = 0x4, MIIM_BITMAP = 0x80, MIIM_STRING = 0x40, MIIM_FTYPE = 0x100;
        private const uint MFT_SEPARATOR = 0x800, MFS_GRAYED = 0x3, MFS_CHECKED = 0x8;
        private const uint TPM_LEFTALIGN = 0x0, TPM_RIGHTALIGN = 0x8, TPM_TOPALIGN = 0x0, TPM_BOTTOMALIGN = 0x20, TPM_RETURNCMD = 0x100, TPM_RIGHTBUTTON = 0x2;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X, Y;
            public POINT(int x, int y) { X = x; Y = y; }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MENUITEMINFO
        {
            public uint cbSize, fMask, fType, fState, wID;
            public IntPtr hSubMenu, hbmpChecked, hbmpUnchecked, dwItemData;
            public string dwTypeData;
            public uint cch;
            public IntPtr hbmpItem;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth, biHeight;
            public ushort biPlanes, biBitCount;
            public uint biCompression, biSizeImage;
            public int biXPelsPerMeter, biYPelsPerMeter;
            public uint biClrUsed, biClrImportant;
        }

        [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool InsertMenuItem(IntPtr menu, uint item, bool byPosition, ref MENUITEMINFO info);
        [DllImport("user32.dll")] private static extern uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr owner, IntPtr parameters);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] private static extern bool LogicalToPhysicalPointForPerMonitorDPI(IntPtr window, ref POINT point);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT point, uint flags);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER info, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        #endregion
    }
}
