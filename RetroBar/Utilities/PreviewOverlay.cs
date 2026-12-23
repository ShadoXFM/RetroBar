using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RetroBar.Utilities
{
    /// <summary>A picture of a piece of the preview, with the alpha already in its colors (what the window of an overlay is made of).</summary>
    internal sealed class OverlaySprite
    {
        public int Width;
        public int Height;
        public uint[] Pixels;

        /// <summary>A part of the element (a rectangle in its own space, in DIPs) as it is drawn now. For a block of a row of them: drawn as part of the row
        /// it comes out right where drawn on its own, with the gap before it, it came out blank.</summary>
        public static OverlaySprite RenderRegion(FrameworkElement source, Rect region, double pixelsPerDip)
        {
            int pw = Math.Max(1, (int)Math.Round(region.Width * pixelsPerDip));
            int ph = Math.Max(1, (int)Math.Round(region.Height * pixelsPerDip));
            var brush = new VisualBrush(source)
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = region,
                Stretch = Stretch.Fill,
            };
            var drawing = new DrawingVisual();
            using (DrawingContext dc = drawing.RenderOpen())
            {
                dc.DrawRectangle(brush, null, new Rect(0, 0, region.Width, region.Height));
            }

            var bitmap = new RenderTargetBitmap(pw, ph, 96 * pixelsPerDip, 96 * pixelsPerDip, PixelFormats.Pbgra32);
            bitmap.Render(drawing);
            var pixels = new uint[pw * ph];
            bitmap.CopyPixels(pixels, pw * 4, 0);
            return new OverlaySprite { Width = pw, Height = ph, Pixels = pixels };
        }

        /// <summary>The element as it is drawn now, at the screen's own pixels (it is drawn over nothing, so what is not covered is see-through).</summary>
        public static OverlaySprite Render(FrameworkElement element, double pixelsPerDip)
        {
            double width = element.ActualWidth, height = element.ActualHeight;
            int pw = Math.Max(1, (int)Math.Round(width * pixelsPerDip));
            int ph = Math.Max(1, (int)Math.Round(height * pixelsPerDip));
            var brush = new VisualBrush(element)
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, 0, width, height),
                Stretch = Stretch.Fill,
            };
            var drawing = new DrawingVisual();
            using (DrawingContext dc = drawing.RenderOpen())
            {
                dc.DrawRectangle(brush, null, new Rect(0, 0, width, height));
            }

            var bitmap = new RenderTargetBitmap(pw, ph, 96 * pixelsPerDip, 96 * pixelsPerDip, PixelFormats.Pbgra32);
            bitmap.Render(drawing);
            var pixels = new uint[pw * ph];
            bitmap.CopyPixels(pixels, pw * 4, 0);
            return new OverlaySprite { Width = pw, Height = ph, Pixels = pixels };
        }
    }

    /// <summary>
    /// The motion of a preview whose windows come and go (see TaskButton.PreviewOverlay.cs), drawn by a window of its own, on a thread of its own, one
    /// picture to the screen's every refresh. WPF hands a see-through window to the screen at about half the refresh and not evenly, whatever it is
    /// doing, and a thread that does nothing but put a finished picture in a window needs none of that: the pieces (the frame, which is stretched
    /// from its two ends and its middle, and a picture of each block) are put together here, in a bitmap, and given to the system with
    /// UpdateLayeredWindow, then it waits for the next frame of the compositor (DwmFlush).
    /// </summary>
    internal sealed class PreviewOverlay
    {
        public sealed class Layer
        {
            public OverlaySprite Sprite;

            /// <summary>Where the layer is, from the left of the frame (in the pixels of the screen), before the motion and after it.</summary>
            public double X0, X1;

            public int Y;

            /// <summary>It is seen at FadeFrom until FadeStart (ms), at FadeTo from FadeEnd, and in between it goes from one to the other.</summary>
            public double FadeFrom = 1, FadeTo = 1, FadeStart, FadeEnd;

            /// <summary>The system's own live pictures of the windows, drawn by the compositor over this layer (the sprite has a hole where each is):
            /// they are put where the layer is, on every frame, from here, on this thread, not by WPF.</summary>
            public List<Thumb> Thumbs = new();

            internal int CurX;
            internal double CurAlpha;
        }

        /// <summary>A live picture of a window: where it is in its layer's sprite, in pixels.</summary>
        public sealed class Thumb
        {
            public IntPtr Source;
            public int DX, DY, Width, Height;
            internal IntPtr Handle;
            internal (int, int, int, int, byte, bool) Applied;
        }

        private readonly int _left, _top, _width, _height;
        private OverlaySprite _chrome;
        private int _cap;
        private List<Layer> _layers;
        private readonly ManualResetEventSlim _content = new(false);
        private readonly Action<bool> _ready;
        private readonly Action _done;
        private readonly Thread _thread;
        private readonly ManualResetEventSlim _go = new(false);
        private readonly ManualResetEventSlim _close = new(false);
        private volatile bool _dismissed;
        private volatile bool _blurOn = true;
        private volatile bool _chromeOn;
        private volatile bool _layersOn;
        private volatile bool _chromeDirty;
        private (int, int, int, int) _blurApplied = (-1, -1, -1, -1);

        /// <summary>The frame's edges inside the picture of it (left, top, right, bottom, in pixels), if the window is to have the system's blur
        /// under it, cut to the frame's shape as it goes; null for none.</summary>
        public int[] BlurInsets;

        /// <summary>The preview's own window, which the overlay stays centered over (the tab it belongs to changes size and goes on moving after
        /// the windows have changed, and the preview with it).</summary>
        public IntPtr TrackWindow;

        /// <summary>The blur window of a popup that has Windows' own blur (see PopupBlur.UseNative): moved with the frame on every frame, in place
        /// of the glass of the preview's window. NoGlass: the popup has it, but its window is not made yet (nothing is done to the glass).</summary>
        public IntPtr NativeGlass;
        public bool NoGlass;
        private (int, int, int, int) _nativeApplied;
        private volatile int _fadeOutMs;
        private volatile int _constantAlpha = 255;
        private int _chromeAfterWidth;
        private double _glideStart, _glideMs;
        private IntPtr _hwnd, _memDc, _bitmap, _oldBitmap, _bits;
        private readonly List<float> _log = new();
        private readonly List<string> _frames = new();
        private int _lastCw, _lastCl;
        private int _curWidth;
        private int _placedX = int.MinValue, _placedY = int.MinValue, _placedWidth = -1;

        // The window is made, on its thread, while the pictures for it are still being drawn (Provide gives it them).
        public PreviewOverlay(int left, int top, int width, int height, Action<bool> ready, Action done)
        {
            _left = left;
            _top = top;
            _width = width;
            _height = height;
            _ready = ready;
            _done = done;
            _thread = new Thread(Run) { IsBackground = true, Name = "PreviewOverlay", Priority = ThreadPriority.AboveNormal };
        }

        public void Start() => _thread.Start();

        /// <summary>The preview's own window, which is taken off the screen by this window's thread in the very moment the frame is put on (two calls
        /// one after the other, so the system sees them in one frame): with a timer on the other thread between them, the two frames, one over the other,
        /// were seen together for a frame, everything translucent in them lighter, and that was the flash.</summary>
        public IntPtr HideOnPresent;
        private volatile bool _realHidden;

        private const uint SwpNoSize = 0x0001, SwpNoMove = 0x0002, SwpNoZOrder = 0x0004, SwpNoActivate = 0x0010, SwpShowWindow = 0x0040, SwpHideWindow = 0x0080, SwpAsyncWindowPos = 0x4000;

        // The preview's window is not hidden (the glass under the frame is its own: a window that is hidden has none) but given a picture of nothing,
        // by this thread, right after the frame is put on: the preview draws itself again when the motion is over.
        private void HideRealNow()
        {
            if (HideOnPresent == IntPtr.Zero || _realHidden || !IsWindow(HideOnPresent) || !GetWindowRect(HideOnPresent, out Rect32 real))
            {
                return;
            }

            _realHidden = true;
            int width = real.Right - real.Left, height = real.Bottom - real.Top;
            if (width <= 0 || height <= 0)
            {
                return;
            }

            var info = new BitmapInfoHeader { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
            IntPtr dc = CreateCompatibleDC(IntPtr.Zero);
            IntPtr bitmap = CreateDIBSection(IntPtr.Zero, ref info, 0, out _, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero)
            {
                DeleteDC(dc);
                return;
            }

            IntPtr old = SelectObject(dc, bitmap);
            var size = new Size32 { Width = width, Height = height };
            var from = new Point32();
            var blend = new BlendFunction { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            UpdateLayeredWindowKeepPlace(HideOnPresent, IntPtr.Zero, IntPtr.Zero, ref size, dc, ref from, 0, ref blend, 2 /* ULW_ALPHA */);
            SelectObject(dc, old);
            DeleteObject(bitmap);
            DeleteDC(dc);
        }

        /// <summary>The preview's window has been told to draw itself (nothing to undo here: what it draws is its own).</summary>
        public void ShowReal()
        {
            _realHidden = false;
        }

        [DllImport("user32.dll", EntryPoint = "UpdateLayeredWindow", SetLastError = true)]
        private static extern bool UpdateLayeredWindowKeepPlace(IntPtr hWnd, IntPtr hdcDst, IntPtr pptDst, ref Size32 psize, IntPtr hdcSrc, ref Point32 pptSrc, uint crKey, ref BlendFunction blend, uint flags);

        public void Provide(OverlaySprite chrome, int capPixels, List<Layer> layers)
        {
            _chrome = chrome;
            _cap = capPixels;
            _layers = layers;
            _chromeAfterWidth = chrome.Width;
            _content.Set();
        }

        /// <summary>The frame is drawn from now on (the overlay starts with the blocks only: over the preview that is still under it, a frame was a second
        /// frame, a second shadow, and everything round the preview was darker for a few frames).</summary>
        public void ShowChrome()
        {
            _chromeOn = true;
            _layersOn = true;
            _chromeDirty = true;
        }

        /// <summary>Everything is taken out of the window at once (it is left clear: the preview under it is what is seen).</summary>
        public void Clear()
        {
            _chromeOn = false;
            _layersOn = false;
            _chromeDirty = true;
        }

        /// <summary>Starts the motion (the window is up and there is nothing to wait for): the frame goes to the given width (in pixels, the whole
        /// of the picture of it) from glideStart (ms) over glideMs; the layers have their own fades.</summary>
        public void Go(int chromeAfterWidth, double glideStart, double glideMs)
        {
            _chromeAfterWidth = chromeAfterWidth;
            _glideStart = glideStart;
            _glideMs = glideMs;
            _go.Set();
        }

        /// <summary>The blur under the window is taken away (it can be called from any thread).</summary>
        public void BlurOff()
        {
            _blurOn = false;
        }

        // The glass under the frame is the preview's own window's (the overlay has none of its own: two glasses one over the other tinted the backdrop
        // twice, and one that was turned off and on again was drawn over the whole window for a few frames): its region is made the shape of the frame
        // as it moves, which only changes a region and never turns anything on or off.
        private void ApplyGlass(Point32 position)
        {
            if (NoGlass || NativeGlass != IntPtr.Zero)
            {
                if (NativeGlass != IntPtr.Zero && BlurInsets != null && _blurOn)
                {
                    int left = position.X + _lastCl + BlurInsets[0];
                    int top = position.Y + BlurInsets[1];
                    int width = _lastCw - BlurInsets[0] - BlurInsets[2];
                    int height = _height - BlurInsets[1] - BlurInsets[3];
                    var place = (left, top, width, height);
                    if (place != _nativeApplied && width > 0 && height > 0)
                    {
                        _nativeApplied = place;
                        PopupBlur.PlaceNative(NativeGlass, TrackWindow, left, top, width, height);
                    }
                }

                return;
            }

            if (BlurInsets == null || TrackWindow == IntPtr.Zero || !_blurOn || !GetWindowRect(TrackWindow, out Rect32 popup))
            {
                return;
            }

            int l = Math.Max(0, position.X + _lastCl + BlurInsets[0] - popup.Left);
            int r = Math.Min(popup.Right - popup.Left, position.X + _lastCl + _lastCw - BlurInsets[2] - popup.Left);
            int t = Math.Max(0, position.Y + BlurInsets[1] - popup.Top);
            int b = Math.Min(popup.Bottom - popup.Top, position.Y + _height - BlurInsets[3] - popup.Top);
            var key = (l, t, r, b);
            if (key == _blurApplied || r <= l || b <= t)
            {
                return;
            }

            _blurApplied = key;
            IntPtr region = CreateRoundRectRgn(l, t, r + 1, b + 1, 19, 19);
            var blur = new BlurBehind { Flags = 3, Enable = 1, Region = region };
            DwmEnableBlurBehindWindow(TrackWindow, ref blur);
            DeleteObject(region);
        }

        /// <summary>Lets the window go over the given time (it goes on being seen, less and less, over what is under it).</summary>
        public void FadeOut(int ms)
        {
            _fadeOutMs = ms;
            _close.Set();
        }

        /// <summary>Takes the window away, at once if the motion is still going.</summary>
        public void Dismiss()
        {
            ShowReal();
            _dismissed = true;
            _content.Set();
            _go.Set();
            _close.Set();
            if (Thread.CurrentThread != _thread)
            {
                _thread.Join(200);
            }
        }

        private void Run()
        {
            bool ok = false;
            try
            {
                Create();
                _content.Wait();
                if (_dismissed)
                {
                    Destroy();
                    return;
                }

                RegisterThumbs();
                Compose(0);
                Present();
                ShowWindow(_hwnd, 4 /* SW_SHOWNOACTIVATE */);
                SetWindowPos(_hwnd, new IntPtr(-1) /* HWND_TOPMOST */, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 /* NOSIZE | NOMOVE | NOACTIVATE */);
                DwmFlush();
                DwmFlush();
                ok = true;
            }
            catch (Exception e)
            {
                Log("create failed: " + e);
            }

            _ready(ok);
            if (ok)
            {
                // (While it waits it puts the frame in as soon as it is asked.)
                while (!_go.Wait(2))
                {
                    if (_chromeDirty && !_dismissed)
                    {
                        _chromeDirty = false;
                        Compose(0);
                        Present();
                        if (_chromeOn)
                        {
                            HideRealNow();
                        }
                    }
                }
                if (!_dismissed)
                {
                    double total = _glideStart + _glideMs;
                    var clock = Stopwatch.StartNew();
                    double last = 0;
                    while (!_dismissed)
                    {
                        double ms = clock.Elapsed.TotalMilliseconds;
                        bool end = ms >= total;
                        Compose(end ? total : ms);
                        Present();
                        HideRealNow();
                        _log.Add((float)ms);
                        if (Logging && TrackWindow != IntPtr.Zero && GetWindowRect(TrackWindow, out Rect32 popup))
                        {
                            _frames.Add(ms.ToString("F0") + ":" + popup.Left + "-" + popup.Right + "/cw" + _lastCw + "@" + _lastCl);
                        }
                        if (end)
                        {
                            break;
                        }

                        DwmFlush();
                        double now = clock.Elapsed.TotalMilliseconds;
                        if (now - last < 2)
                        {
                            Thread.Sleep(1);
                        }

                        last = now;
                    }

                    if (!_dismissed)
                    {
                        WriteLog();
                        _done();
                    }
                }

                while (!_close.Wait(2))
                {
                    if (_chromeDirty && !_dismissed)
                    {
                        _chromeDirty = false;
                        Compose(_glideStart + _glideMs);
                        Present();
                    }
                }

                if (_fadeOutMs > 0 && !_dismissed)
                {
                    var fade = Stopwatch.StartNew();
                    while (!_dismissed)
                    {
                        double f = fade.Elapsed.TotalMilliseconds / _fadeOutMs;
                        if (f >= 1)
                        {
                            break;
                        }

                        _constantAlpha = (int)Math.Round(255 * (1 - f));
                        Present();
                        DwmFlush();
                    }
                }
            }

            Destroy();
        }

        private void WriteLog()
        {
            if (!Logging)
            {
                return;
            }

            try
            {
                var text = new System.Text.StringBuilder();
                text.AppendLine("overlay " + _width + "x" + _height + " frames=" + _log.Count + " at " + Clock.ElapsedMilliseconds + "ms");
                text.AppendLine("track " + string.Join(" ", _frames));
                float previous = 0;
                foreach (float ms in _log)
                {
                    text.AppendLine(ms.ToString("F1") + " d=" + (ms - previous).ToString("F1"));
                    previous = ms;
                }

                File.AppendAllText(Path.Combine(Path.GetTempPath(), "retrobar_overlay.log"), text.ToString());
            }
            catch
            {
            }
        }

        /// <summary>A log of each run (timings, in %TEMP%\retrobar_overlay.log) is kept only when the environment has RETROBAR_OVERLAY_LOG=1.</summary>
        public static readonly bool Logging = Environment.GetEnvironmentVariable("RETROBAR_OVERLAY_LOG") == "1";

        public static readonly Stopwatch Clock = Stopwatch.StartNew();

        public static void Note(string text) => Log(Clock.ElapsedMilliseconds + "ms " + text);

        private static void Log(string text)
        {
            if (!Logging)
            {
                return;
            }

            try
            {
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "retrobar_overlay.log"), text + Environment.NewLine);
            }
            catch
            {
            }
        }

        private void Create()
        {
            EnsureClass();
            _hwnd = CreateWindowEx(0x00080000 | 0x00000080 | 0x08000000 | 0x00000020 | 0x00000008 /* LAYERED | TOOLWINDOW | NOACTIVATE | TRANSPARENT | TOPMOST */,
                ClassName, "", 0x80000000 /* WS_POPUP */, _left, _top, _width, _height, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            if (_hwnd == IntPtr.Zero)
            {
                throw new InvalidOperationException("CreateWindowEx " + Marshal.GetLastWin32Error());
            }

            int exclude = 1;
            DwmSetWindowAttribute(_hwnd, 12 /* DWMWA_EXCLUDED_FROM_PEEK */, ref exclude, sizeof(int));
            var info = new BitmapInfoHeader { Size = 40, Width = _width, Height = -_height, Planes = 1, BitCount = 32 };
            _memDc = CreateCompatibleDC(IntPtr.Zero);
            _bitmap = CreateDIBSection(IntPtr.Zero, ref info, 0, out _bits, IntPtr.Zero, 0);
            if (_bitmap == IntPtr.Zero || _bits == IntPtr.Zero)
            {
                throw new InvalidOperationException("CreateDIBSection");
            }

            _oldBitmap = SelectObject(_memDc, _bitmap);
        }

        // ---- the live pictures

        private void RegisterThumbs()
        {
            foreach (Layer layer in _layers)
            {
                foreach (Thumb thumb in layer.Thumbs)
                {
                    if (thumb.Source != IntPtr.Zero && ManagedShell.Interop.NativeMethods.DwmRegisterThumbnail(_hwnd, thumb.Source, out IntPtr handle) == 0)
                    {
                        thumb.Handle = handle;
                        var props = new ManagedShell.Interop.NativeMethods.DWM_THUMBNAIL_PROPERTIES
                        {
                            dwFlags = ManagedShell.Interop.NativeMethods.DWM_TNP_SOURCECLIENTAREAONLY | ManagedShell.Interop.NativeMethods.DWM_TNP_VISIBLE,
                            fSourceClientAreaOnly = true,
                            fVisible = false,
                        };
                        ManagedShell.Interop.NativeMethods.DwmUpdateThumbnailProperties(handle, ref props);
                    }
                }
            }
        }

        // Each picture goes where its layer is now and is as strong as the layer is (the system takes the properties together with the window's
        // picture, which was given to it just before, on the same frame of the screen).
        private void ApplyThumbs()
        {
            if (_layers == null)
            {
                return;
            }

            foreach (Layer layer in _layers)
            {
                foreach (Thumb thumb in layer.Thumbs)
                {
                    if (thumb.Handle == IntPtr.Zero)
                    {
                        continue;
                    }

                    bool visible = _layersOn && layer.CurAlpha > 0;
                    byte opacity = (byte)Math.Round(255 * Math.Min(1, layer.CurAlpha) * _constantAlpha / 255.0);
                    int left = layer.CurX + thumb.DX, top = layer.Y + thumb.DY;
                    var key = (left, top, left + thumb.Width, top + thumb.Height, opacity, visible);
                    if (key == thumb.Applied)
                    {
                        continue;
                    }

                    thumb.Applied = key;
                    var props = new ManagedShell.Interop.NativeMethods.DWM_THUMBNAIL_PROPERTIES
                    {
                        dwFlags = ManagedShell.Interop.NativeMethods.DWM_TNP_VISIBLE | ManagedShell.Interop.NativeMethods.DWM_TNP_RECTDESTINATION | ManagedShell.Interop.NativeMethods.DWM_TNP_OPACITY,
                        fVisible = visible,
                        rcDestination = new ManagedShell.Interop.NativeMethods.Rect(left, top, left + thumb.Width, top + thumb.Height),
                        opacity = opacity,
                    };
                    ManagedShell.Interop.NativeMethods.DwmUpdateThumbnailProperties(thumb.Handle, ref props);
                }
            }
        }

        private void Destroy()
        {
            try
            {
                if (_layers != null)
                {
                    foreach (Layer layer in _layers)
                    {
                        foreach (Thumb thumb in layer.Thumbs)
                        {
                            if (thumb.Handle != IntPtr.Zero)
                            {
                                ManagedShell.Interop.NativeMethods.DwmUnregisterThumbnail(thumb.Handle);
                                thumb.Handle = IntPtr.Zero;
                            }
                        }
                    }
                }

                if (_hwnd != IntPtr.Zero)
                {
                    DestroyWindow(_hwnd);
                }

                if (_memDc != IntPtr.Zero)
                {
                    SelectObject(_memDc, _oldBitmap);
                    DeleteDC(_memDc);
                }

                if (_bitmap != IntPtr.Zero)
                {
                    DeleteObject(_bitmap);
                }
            }
            catch
            {
            }
        }

        private void Present()
        {
            var size = new Size32 { Width = _width, Height = _height };
            var source = new Point32();
            var position = new Point32 { X = _left, Y = _top };
            if (TrackWindow != IntPtr.Zero && GetWindowRect(TrackWindow, out Rect32 tracked) && tracked.Right > tracked.Left)
            {
                position.X = tracked.Left + (tracked.Right - tracked.Left - _width) / 2;
                position.Y = tracked.Top;
            }

            ApplyGlass(position);

            var blend = new BlendFunction { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = (byte)_constantAlpha, AlphaFormat = 1 };
            UpdateLayeredWindow(_hwnd, IntPtr.Zero, ref position, ref size, _memDc, ref source, 0, ref blend, 2 /* ULW_ALPHA */);
            ApplyThumbs();

            // The glass is the preview's window's, which blurs what is under it: this window has to stay over it (the preview's window comes to the top
            // of the topmost ones now and then, and then it blurred all that is drawn here).
            if (TrackWindow != IntPtr.Zero && !IsAbove(_hwnd, TrackWindow))
            {
                SetWindowPos(_hwnd, new IntPtr(-1) /* HWND_TOPMOST */, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 /* NOSIZE | NOMOVE | NOACTIVATE */);
            }
        }

        private static bool IsAbove(IntPtr window, IntPtr other)
        {
            for (IntPtr w = GetWindow(other, 3 /* GW_HWNDPREV */); w != IntPtr.Zero; w = GetWindow(w, 3))
            {
                if (w == window)
                {
                    return true;
                }
            }

            return false;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint command);

        // One picture: the frame at its width at this time (its two ends and its middle), then the layers over it.
        private unsafe void Compose(double ms)
        {
            double p = _glideMs <= 0 ? 1 : Math.Clamp((ms - _glideStart) / _glideMs, 0, 1);
            double q = 1 - p;
            // (Slows down toward the end, but not to a crawl: the last fifth of the time still covers a tenth of the way.)
            double e = 1 - Math.Pow(q, 1.5);
            int cw = _chrome.Width + (int)Math.Round((_chromeAfterWidth - _chrome.Width) * e);
            int cl = (_width - cw) / 2;
            _curWidth = _width;
            _lastCw = cw;
            _lastCl = cl;
            uint* dst = (uint*)_bits;
            new Span<uint>(dst, _width * _height).Clear();
            if (_chromeOn)
            {
                DrawChrome(dst, cl, cw);
            }

            foreach (Layer layer in _layers)
            {
                layer.CurAlpha = 0;
            }

            foreach (Layer layer in _layers)
            {
                if (!_layersOn)
                {
                    break;
                }

                double alpha = layer.FadeFrom;
                if (layer.FadeEnd > layer.FadeStart)
                {
                    alpha = layer.FadeFrom + (layer.FadeTo - layer.FadeFrom) * Math.Clamp((ms - layer.FadeStart) / (layer.FadeEnd - layer.FadeStart), 0, 1);
                }
                else if (ms >= layer.FadeEnd && layer.FadeEnd > 0)
                {
                    alpha = layer.FadeTo;
                }

                int a = (int)Math.Round(alpha * 256);
                if (a <= 0)
                {
                    continue;
                }

                layer.CurX = cl + (int)Math.Round(layer.X0 + (layer.X1 - layer.X0) * e);
                layer.CurAlpha = Math.Min(a, 256) / 256.0;
                Blend(dst, layer.Sprite, layer.CurX, layer.Y, Math.Min(a, 256));
            }
        }

        private unsafe void DrawChrome(uint* dst, int left, int width)
        {
            int sw = _chrome.Width;
            int rows = Math.Min(_height, _chrome.Height);
            int cap = Math.Min(_cap, Math.Min(width / 2 - 1, sw / 2 - 1));
            if (left < 0 || left + width > _width || cap < 1)
            {
                return;
            }

            fixed (uint* source = _chrome.Pixels)
            {
                for (int y = 0; y < rows; y++)
                {
                    uint* s = source + (long)y * sw;
                    uint* d = dst + (long)y * _width + left;
                    for (int i = 0; i < cap; i++)
                    {
                        d[i] = s[i];
                    }

                    uint middle = s[sw / 2];
                    for (int i = cap; i < width - cap; i++)
                    {
                        d[i] = middle;
                    }

                    for (int i = 0; i < cap; i++)
                    {
                        d[width - cap + i] = s[sw - cap + i];
                    }
                }
            }
        }

        // The sprite over what is there (both with the alpha in their colors), at a strength of alpha/256.
        private unsafe void Blend(uint* dst, OverlaySprite sprite, int x, int y, int alpha)
        {
            int x0 = Math.Max(0, x), x1 = Math.Min(_width, x + sprite.Width);
            int y0 = Math.Max(0, y), y1 = Math.Min(_height, y + sprite.Height);
            if (x0 >= x1 || y0 >= y1)
            {
                return;
            }

            fixed (uint* source = sprite.Pixels)
            {
                for (int row = y0; row < y1; row++)
                {
                    uint* s = source + (long)(row - y) * sprite.Width + (x0 - x);
                    uint* d = dst + (long)row * _width + x0;
                    for (int i = 0, n = x1 - x0; i < n; i++)
                    {
                        uint p = s[i];
                        if (p == 0)
                        {
                            continue;
                        }

                        uint a = p >> 24, r = (p >> 16) & 255, g = (p >> 8) & 255, b = p & 255;
                        if (alpha < 256)
                        {
                            a = (a * (uint)alpha) >> 8;
                            r = (r * (uint)alpha) >> 8;
                            g = (g * (uint)alpha) >> 8;
                            b = (b * (uint)alpha) >> 8;
                        }

                        if (a >= 255)
                        {
                            d[i] = (a << 24) | (r << 16) | (g << 8) | b;
                            continue;
                        }

                        uint under = d[i];
                        uint inverse = 255 - a;
                        uint ua = ((under >> 24) * inverse + 127) / 255 + a;
                        uint ur = (((under >> 16) & 255) * inverse + 127) / 255 + r;
                        uint ug = (((under >> 8) & 255) * inverse + 127) / 255 + g;
                        uint ub = ((under & 255) * inverse + 127) / 255 + b;
                        d[i] = (Math.Min(ua, 255u) << 24) | (Math.Min(ur, 255u) << 16) | (Math.Min(ug, 255u) << 8) | Math.Min(ub, 255u);
                    }
                }
            }
        }

        // ---- the window

        private const string ClassName = "RetroBarPreviewOverlay";
        private static bool _classMade;
        private static readonly object ClassLock = new();
        private static readonly WindowProc Proc = DefWindowProc;

        private static void EnsureClass()
        {
            lock (ClassLock)
            {
                if (_classMade)
                {
                    return;
                }

                var wc = new WindowClass
                {
                    Size = Marshal.SizeOf<WindowClass>(),
                    WindowProc = Marshal.GetFunctionPointerForDelegate(Proc),
                    Instance = GetModuleHandle(null),
                    ClassName = ClassName,
                };
                RegisterClassEx(ref wc);
                _classMade = true;
            }
        }

        private delegate IntPtr WindowProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WindowClass
        {
            public int Size;
            public uint Style;
            public IntPtr WindowProc;
            public int ClassExtra;
            public int WindowExtra;
            public IntPtr Instance;
            public IntPtr Icon;
            public IntPtr Cursor;
            public IntPtr Background;
            public string MenuName;
            public string ClassName;
            public IntPtr IconSmall;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfoHeader
        {
            public int Size;
            public int Width;
            public int Height;
            public short Planes;
            public short BitCount;
            public int Compression;
            public int SizeImage;
            public int XPelsPerMeter;
            public int YPelsPerMeter;
            public int ColorsUsed;
            public int ColorsImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect32
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out Rect32 rect);

        [StructLayout(LayoutKind.Sequential)]
        private struct Point32
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Size32
        {
            public int Width;
            public int Height;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BlendFunction
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
        private static extern IntPtr DefWindowProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern ushort RegisterClassEx(ref WindowClass wc);

        [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int command);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr hWnd, IntPtr hdcDst, ref Point32 pptDst, ref Size32 psize, IntPtr hdcSrc, ref Point32 pptSrc, uint crKey, ref BlendFunction blend, uint flags);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BitmapInfoHeader info, uint usage, out IntPtr bits, IntPtr section, uint offset);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr obj);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string name);

        [StructLayout(LayoutKind.Sequential)]
        private struct BlurBehind
        {
            public uint Flags;
            public int Enable;
            public IntPtr Region;
            public int TransitionOnMaximized;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmEnableBlurBehindWindow(IntPtr hwnd, ref BlurBehind blurBehind);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int widthEllipse, int heightEllipse);

        [DllImport("dwmapi.dll")]
        private static extern int DwmFlush();

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
}
