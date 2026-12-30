using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace RetroBar.Utilities
{
    /// <summary>
    /// The desktop background drawn on the taskbar itself, blurred by Settings.TaskbarBlur (a radius; 0 is none), as the picture of the display the
    /// bar is on (its fit, fill, stretch or center as the desktop has it): by default the strip of it that is behind the bar; with
    /// Settings.TaskbarWallpaperTop the strip at the top of the picture instead (as wide as the bar, as high as the bar), so the bar does not
    /// take the bottom of the picture.
    /// </summary>
    public sealed class TaskbarWallpaper : Grid
    {
        private readonly Rectangle _picture = new Rectangle { IsHitTestVisible = false };
        private readonly ImageBrush _brush = new ImageBrush { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox };
        private Window _window;

        // What the desktop shows on this display (found again when the background or the displays change).
        private string _path;
        private BitmapSource _image;
        private int _position = 4;

        // Windows does not always say that the background changed (a change of virtual desktop, some slideshows and programs): what it has
        // written down about it is looked at as well. A few registry values, no more.
        private readonly DispatcherTimer _watch = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1.5) };
        private string _written;

        public TaskbarWallpaper()
        {
            IsHitTestVisible = false;
            ClipToBounds = true;
            RenderOptions.SetBitmapScalingMode(_picture, BitmapScalingMode.HighQuality);
            _picture.Fill = _brush;
            // The picture does not change while the bar is drawn again every frame (the media text slides, the meter moves): blurred once, shown
            // from a bitmap until the picture or the blur changes (the blur of a bar-sized picture, redone in every frame, held the UI thread
            // for hundreds of milliseconds at a time).
            _picture.CacheMode = new BitmapCache(1.0);
            Children.Add(_picture);
            _picture.Visibility = Visibility.Collapsed;

            _watch.Tick += (s, e) =>
            {
                if (Wanted && Written() != _written)
                {
                    Reload();
                }
            };

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _window = Window.GetWindow(this);
            if (_window != null)
            {
                _window.LocationChanged += OnWindowMoved;
                _window.SizeChanged += OnWindowMoved;
            }

            SystemEvents.UserPreferenceChanged += OnSystemChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
            Settings.Instance.PropertyChanged += OnSettingChanged;
            _watch.Start();
            Reload();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _watch.Stop();
            if (_window != null)
            {
                _window.LocationChanged -= OnWindowMoved;
                _window.SizeChanged -= OnWindowMoved;
                _window = null;
            }

            SystemEvents.UserPreferenceChanged -= OnSystemChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
            Settings.Instance.PropertyChanged -= OnSettingChanged;
        }

        private void OnWindowMoved(object sender, EventArgs e) => Place();

        private void OnSystemChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.Desktop)
            {
                Dispatcher.BeginInvoke(new Action(Reload));
            }
        }

        private void OnDisplaysChanged(object sender, EventArgs e) => Dispatcher.BeginInvoke(new Action(Reload));

        private void OnSettingChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Settings.TaskbarBlur) || e.PropertyName == nameof(Settings.TaskbarWallpaperTop))
            {
                Dispatcher.BeginInvoke(new Action(Place));
            }
        }

        private bool Wanted => Settings.Instance.TaskbarBlur > 0.01 || Settings.Instance.TaskbarWallpaperTop;

        // The picture the desktop has on the display this window is on.
        private int _screenWidth, _screenHeight;

        // What Windows has written down about the background: its file, how it is laid out, and the picture it made for each display.
        private static string Written()
        {
            try
            {
                using RegistryKey desktop = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
                if (desktop == null)
                {
                    return "";
                }

                var written = new System.Text.StringBuilder();
                foreach (string name in desktop.GetValueNames())
                {
                    if (name.StartsWith("TranscodedImageCache", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("WallPaper", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("WallpaperStyle", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("TileWallpaper", StringComparison.OrdinalIgnoreCase))
                    {
                        object value = desktop.GetValue(name);
                        written.Append(name).Append('=').Append(value is byte[] bytes ? Convert.ToBase64String(bytes) : value).Append(';');
                    }
                }

                return written.ToString();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Taskbar wallpaper: " + ex.Message);
                return "";
            }
        }

        private void Reload()
        {
            _written = Written();
            _image = null;
            _path = null;
            try
            {
                IntPtr handle = _window == null ? IntPtr.Zero : new WindowInteropHelper(_window).Handle;
                if (handle != IntPtr.Zero)
                {
                    IntPtr previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
                    try
                    {
                        FindWallpaper(handle);
                    }
                    finally
                    {
                        if (previous != IntPtr.Zero)
                        {
                            SetThreadDpiAwarenessContext(previous);
                        }
                    }
                }

                if (!string.IsNullOrEmpty(_path) && System.IO.File.Exists(_path))
                {
                    _image = Load(_path, DecodeWidth(_path));
                    _brush.ImageSource = _image;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Taskbar wallpaper: " + ex.Message);
                _image = null;
            }

            Place();
        }

        // The pictures that are in use, shared by the taskbars (held weakly: one no bar shows any more goes).
        private static readonly System.Collections.Generic.Dictionary<string, WeakReference<BitmapImage>> Pictures = new();

        private static BitmapImage Load(string path, int decodeWidth)
        {
            string key = $"{path}|{System.IO.File.GetLastWriteTimeUtc(path).Ticks}|{decodeWidth}";
            if (Pictures.TryGetValue(key, out WeakReference<BitmapImage> held) && held.TryGetTarget(out BitmapImage shared))
            {
                return shared;
            }

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bitmap.UriSource = new Uri(path);
            bitmap.DecodePixelWidth = decodeWidth;
            bitmap.EndInit();
            bitmap.Freeze();
            Pictures[key] = new WeakReference<BitmapImage>(bitmap);
            return bitmap;
        }

        // A picture that is stretched over the screen (fill, fit, stretch) and is bigger than it is read at the size it is shown at: a 4K
        // picture is 33 MB, at 2560 wide 15. Where its own pixels set the layout (centred, tiled, spanned) it is read as it is (0).
        private int DecodeWidth(string path)
        {
            if ((_position != 2 && _position != 3 && _position != 4) || _screenWidth <= 0 || _screenHeight <= 0)
            {
                return 0;
            }

            using var stream = System.IO.File.OpenRead(path);
            BitmapFrame frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            double scale = Math.Max((double)_screenWidth / frame.PixelWidth, (double)_screenHeight / frame.PixelHeight);
            return scale < 1 ? (int)Math.Ceiling(frame.PixelWidth * scale) : 0;
        }

        private void FindWallpaper(IntPtr window)
        {
            IntPtr monitor = MonitorFromWindow(window, 2);
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            GetMonitorInfo(monitor, ref info);
            _screenWidth = info.rcMonitor.Right - info.rcMonitor.Left;
            _screenHeight = info.rcMonitor.Bottom - info.rcMonitor.Top;

            var desktop = (IDesktopWallpaper)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")));
            try
            {
                _position = desktop.GetPosition();
                uint count = desktop.GetMonitorDevicePathCount();
                for (uint i = 0; i < count; i++)
                {
                    string id = desktop.GetMonitorDevicePathAt(i);
                    RECT rect = desktop.GetMonitorRECT(id);
                    if (rect.Left == info.rcMonitor.Left && rect.Top == info.rcMonitor.Top && rect.Right == info.rcMonitor.Right && rect.Bottom == info.rcMonitor.Bottom)
                    {
                        _path = desktop.GetWallpaper(id);
                        break;
                    }
                }

                if (string.IsNullOrEmpty(_path))
                {
                    _path = desktop.GetWallpaper(null);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(desktop);
            }

            if (string.IsNullOrEmpty(_path))
            {
                string transcoded = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
                if (System.IO.File.Exists(transcoded))
                {
                    _path = transcoded;
                }
            }
        }

        // Which part of the picture goes behind the bar, and how much it is blurred.
        private void Place()
        {
            double radius = Math.Max(0, Settings.Instance.TaskbarBlur);
            if (!Wanted || _image == null || _window == null || ActualWidth <= 0)
            {
                _picture.Visibility = Visibility.Collapsed;
                return;
            }

            IntPtr handle = new WindowInteropHelper(_window).Handle;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            RECT bar;
            MONITORINFO monitor = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            IntPtr previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
            try
            {
                GetWindowRect(handle, out bar);
                GetMonitorInfo(MonitorFromWindow(handle, 2), ref monitor);
            }
            finally
            {
                if (previous != IntPtr.Zero)
                {
                    SetThreadDpiAwarenessContext(previous);
                }
            }

            double mw = monitor.rcMonitor.Right - monitor.rcMonitor.Left, mh = monitor.rcMonitor.Bottom - monitor.rcMonitor.Top;
            double bx = bar.Left - monitor.rcMonitor.Left, by = bar.Top - monitor.rcMonitor.Top;
            double bw = bar.Right - bar.Left, bh = bar.Bottom - bar.Top;
            if (mw <= 0 || mh <= 0 || bw <= 0 || bh <= 0)
            {
                _picture.Visibility = Visibility.Collapsed;
                return;
            }

            // At the top of the picture: a bar that lies along an edge (wider than high) takes the strip at the top, over its own width.
            if (Settings.Instance.TaskbarWallpaperTop && bw >= bh)
            {
                by = 0;
            }

            // Where the picture is on the display (what the desktop does with it).
            double iw = _image.PixelWidth, ih = _image.PixelHeight, dw, dh;
            switch (_position)
            {
                case 2: // stretch
                    dw = mw; dh = mh; break;
                case 3: // fit
                    { double s = Math.Min(mw / iw, mh / ih); dw = iw * s; dh = ih * s; break; }
                case 0: // center
                case 1: // tile
                    dw = iw; dh = ih; break;
                default: // fill, span
                    { double s = Math.Max(mw / iw, mh / ih); dw = iw * s; dh = ih * s; break; }
            }

            double dx = (mw - dw) / 2, dy = (mh - dh) / 2;

            // The blur is in DIPs of this window, the picture in pixels of the display.
            double scale = bw >= bh ? bw / ActualWidth : bh / ActualHeight;
            double grow = radius * scale;

            double left = (bx - grow - dx) / dw, top = (by - grow - dy) / dh;
            double right = (bx + bw + grow - dx) / dw, bottom = (by + bh + grow - dy) / dh;
            left = Math.Clamp(left, 0, 1);
            top = Math.Clamp(top, 0, 1);
            right = Math.Clamp(right, 0, 1);
            bottom = Math.Clamp(bottom, 0, 1);
            if (right - left < 0.0001 || bottom - top < 0.0001)
            {
                _picture.Visibility = Visibility.Collapsed;
                return;
            }

            // Only what has changed is set: setting the same blur again would draw the picture over (it is kept as a bitmap).
            var viewbox = new Rect(left, top, right - left, bottom - top);
            if (_brush.Viewbox != viewbox)
            {
                _brush.Viewbox = viewbox;
            }

            // Bigger than the bar by the blur, so its edges are not faded into nothing (the bar cuts the rest).
            var margin = new Thickness(-radius);
            if (_picture.Margin != margin)
            {
                _picture.Margin = margin;
            }

            if (radius > 0.01)
            {
                if (_picture.Effect is BlurEffect blur)
                {
                    if (Math.Abs(blur.Radius - radius) > 0.01)
                    {
                        blur.Radius = radius;
                    }
                }
                else
                {
                    _picture.Effect = new BlurEffect { Radius = radius, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Quality };
                }
            }
            else if (_picture.Effect != null)
            {
                _picture.Effect = null;
            }

            _picture.Visibility = Visibility.Visible;
        }

        private Size _placedFor;

        protected override Size ArrangeOverride(Size arrangeSize)
        {
            Size result = base.ArrangeOverride(arrangeSize);
            if (arrangeSize != _placedFor)
            {
                _placedFor = arrangeSize;
                Dispatcher.BeginInvoke(new Action(Place), System.Windows.Threading.DispatcherPriority.Loaded);
            }

            return result;
        }

        #region Win32
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

        [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out RECT rect);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

        [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDesktopWallpaper
        {
            void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorId, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
            [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorId);
            [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint monitorIndex);
            uint GetMonitorDevicePathCount();
            RECT GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorId);
            void SetBackgroundColor(uint color);
            uint GetBackgroundColor();
            void SetPosition(int position);
            int GetPosition();
        }
        #endregion
    }
}
