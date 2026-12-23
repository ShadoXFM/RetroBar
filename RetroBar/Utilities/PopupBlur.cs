using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace RetroBar.Utilities
{
    /// <summary>
    /// The blur Windows gives the glass behind a window (the taskbar's own, asked for in the same way: the accent of the window), for the
    /// popups (a tab's preview, the weather's forecast, the media popup, a menu), whose frames are see-through.
    ///
    /// A popup's window is a layered one, and the blur of such a window fills the whole of it whatever is drawn in it and whatever region it is
    /// cut to (the window has room round its frame for its shadow, so the blur was a box bigger than the frame). So the blur is a window of its
    /// own: the size of the frame, just under the popup in the stacking order, which follows it (the popup keeps its shadow).
    /// </summary>
    internal static class PopupBlur
    {
        private const string ClassName = "RetroBarPopupBackdrop";

        private const uint WsPopup = 0x80000000;
        private const uint WsExTopmost = 0x8, WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;
        private const uint SwpNoActivate = 0x10, SwpNoOwnerZOrder = 0x200, SwpNoSize = 0x1, SwpNoMove = 0x2;
        private const int SwShowNoActivate = 4, SwHide = 0;
        private const uint GwHwndNext = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;
            public int GradientColor;
            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WndClassEx
        {
            public int Size;
            public uint Style;
            public IntPtr WndProc;
            public int ClsExtra;
            public int WndExtra;
            public IntPtr Instance;
            public IntPtr Icon;
            public IntPtr Cursor;
            public IntPtr Background;
            public string MenuName;
            public string ClassName;
            public IntPtr IconSmall;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern ushort RegisterClassEx(ref WndClassEx wndClass);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWindowEx(uint exStyle, string className, string windowName, uint style, int x, int y, int width, int height,
            IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hwnd, int command);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hwnd, uint command);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [StructLayout(LayoutKind.Sequential)]
        private struct DwmBlurBehind
        {
            public int Flags;
            public bool Enable;
            public IntPtr Region;
            public bool TransitionOnMaximized;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmEnableBlurBehindWindow(IntPtr hwnd, ref DwmBlurBehind blurBehind);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr obj);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int widthEllipse, int heightEllipse);

        [DllImport("user32.dll")]
        private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool SetPropW(IntPtr hwnd, string name, IntPtr data);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hwnd);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string module);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

        [DllImport("gdi32.dll")]
        private static extern IntPtr GetStockObject(int index);

        private static bool _classRegistered;

        // The window of each popup's shadow control that has one (the control is what knows where the popup's frame is).
        private sealed class Backdrop
        {
            public IntPtr Handle;
            public (int, int, int, int) Place;
            public (int, int, int, int) LastSeen;
            public (int, int, int, int) Clip;
            public long LastChange;
            public int PreviousTop;
            public long PreviousTicks;
            public bool Shown;
            public (int, int) RoundedFor;
            public int Kind;
        }

        private static readonly ConditionalWeakTable<FrameworkElement, Backdrop> Backdrops = new();

        // A popup can say when it is to have the blur window (the media popup: only when it is a window of its own, moved or on top; attached to
        // the taskbar and sliding, a blur window the system draws a few frames late was never right, and the glass there is a darker tint).
        // The gate is on an element of the popup (its root); a popup with none has the blur as the theme asks.
        private static readonly ConditionalWeakTable<FrameworkElement, Func<bool>> Gates = new();

        // A popup whose frame changes size for a few frames (the preview of a tab, when a window of it comes or goes) can have the blur held at a
        // rectangle (in the popup control's own space) instead of following the frame: the system's blur is made again at each size it is asked
        // for, which took longer than a frame, and the motion stood still now and then.
        private sealed class HeldFrame
        {
            public Rect Rect;
        }

        private static readonly ConditionalWeakTable<FrameworkElement, HeldFrame> HeldFrames = new();

        public static void Hold(FrameworkElement element, Rect frame)
        {
            HeldFrames.Remove(element);
            HeldFrames.Add(element, new HeldFrame { Rect = frame });
        }

        public static void Release(FrameworkElement element) => HeldFrames.Remove(element);

        // A popup whose content is hidden for a moment (a preview, while a window of its own draws its motion) can have the blur kept on, which is
        // off below DirectMinOpacity.
        private static readonly ConditionalWeakTable<FrameworkElement, object> ForcedOn = new();

        // A popup whose glass is to be out of the way for a moment, without being turned off: turned on again, the system first draws it over the
        // whole window for a few frames (a bright halo round the frame). The region is one pixel instead, and is the frame's again when it ends.
        private static readonly ConditionalWeakTable<FrameworkElement, object> Shrunk = new();

        public static void Shrink(FrameworkElement element, bool on)
        {
            Shrunk.Remove(element);
            if (on)
            {
                Shrunk.Add(element, new object());
            }
        }

        public static void Force(FrameworkElement element, bool on)
        {
            ForcedOn.Remove(element);
            if (on)
            {
                ForcedOn.Add(element, new object());
            }
        }

        // ---- Windows' own blur, for a popup that is to have none of OpenGlass's glass (its streaks of reflection come with the glass, and there is no
        // way to be without them for one window): a plain window under the popup, in the shape of its frame, with the blur of the accent policy -
        // which OpenGlass is told to leave as it is, on this window (OpenGlass.NoAccentOverride). No blur is asked of the popup's own window.
        private static readonly ConditionalWeakTable<FrameworkElement, object> Native = new();

        public static void UseNative(FrameworkElement element, bool on)
        {
            Native.Remove(element);
            if (on)
            {
                Native.Add(element, new object());
            }
        }

        /// <summary>True for a popup that has Windows' own blur (see UseNative).</summary>
        public static bool IsNative(FrameworkElement element) => element != null && Native.TryGetValue(element, out _);

        /// <summary>The window of the blur of a popup that has Windows' own, or zero if it has none yet.</summary>
        public static IntPtr NativeHandle(FrameworkElement element) => Backdrops.TryGetValue(element, out Backdrop backdrop) ? backdrop.Handle : IntPtr.Zero;

        private const int NativeKind = 3; // ACCENT_ENABLE_BLURBEHIND

        private static IntPtr MakeNativeWindow()
        {
            EnsureClass();
            IntPtr handle = CreateWindowEx(WsExToolWindow | WsExNoActivate | WsExTopmost | WsExTransparent, ClassName, "", WsPopup,
                0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            if (handle != IntPtr.Zero)
            {
                // (Before the first blur is asked of it.)
                SetPropW(handle, "OpenGlass.NoAccentOverride", new IntPtr(1));
                AskForBlur(handle, NativeKind);
            }

            return handle;
        }

        /// <summary>Puts the blur window of a popup under it, the size and place given (screen pixels), in the shape of a rounded frame. Callable
        /// from any thread: the motion of a preview does it on every frame.</summary>
        public static void PlaceNative(IntPtr backdrop, IntPtr popup, int left, int top, int width, int height)
        {
            if (backdrop == IntPtr.Zero || width <= 0 || height <= 0)
            {
                return;
            }

            SetWindowPos(backdrop, popup, left, top, width, height, SwpNoActivate | SwpNoOwnerZOrder);
            SetWindowRgn(backdrop, CreateRoundRectRgn(0, 0, width + 1, height + 1, 19, 19), true);
            // (The blur takes the region it is asked for after it.)
            AskForBlur(backdrop, NativeKind);
        }

        private static void UpdateNative(FrameworkElement element, IntPtr popup, Point frameTopLeft, Point frameBottomRight, bool on)
        {
            int left = (int)Math.Round(frameTopLeft.X), top = (int)Math.Round(frameTopLeft.Y);
            int right = (int)Math.Round(frameBottomRight.X), bottom = (int)Math.Round(frameBottomRight.Y);
            if (!on || right <= left || bottom <= top)
            {
                Hide(element);
                return;
            }

            Backdrop backdrop = Backdrops.GetOrCreateValue(element);
            if (backdrop.Handle == IntPtr.Zero)
            {
                backdrop.Handle = MakeNativeWindow();
                if (backdrop.Handle == IntPtr.Zero)
                {
                    return;
                }

                backdrop.Kind = NativeKind;
            }

            var place = (left, top, right - left, bottom - top);
            bool underPopup = GetWindow(popup, GwHwndNext) == backdrop.Handle;
            if (!backdrop.Shown || place != backdrop.Place || !underPopup)
            {
                PlaceNative(backdrop.Handle, popup, place.Item1, place.Item2, place.Item3, place.Item4);
                backdrop.Place = place;
            }

            if (!backdrop.Shown)
            {
                backdrop.Shown = true;
                ShowWindow(backdrop.Handle, SwShowNoActivate);
                SetWindowPos(backdrop.Handle, popup, 0, 0, 0, 0, SwpNoActivate | SwpNoOwnerZOrder | SwpNoMove | SwpNoSize);
            }
        }

        // A popup whose glass is to have no reflection (the streaks) and no corner glare: the window is marked for OpenGlass (the fork's
        // OpenGlass.NoReflection property, read where it makes the glass), before the blur is asked of it. A stock OpenGlass ignores the mark.
        private static readonly ConditionalWeakTable<FrameworkElement, object> NoReflectionElements = new();

        public static void NoReflection(FrameworkElement element, bool on)
        {
            NoReflectionElements.Remove(element);
            if (on)
            {
                NoReflectionElements.Add(element, new object());
            }
        }

        public static void SetGate(FrameworkElement root, Func<bool> gate)
        {
            Gates.Remove(root);
            Gates.Add(root, gate);
        }

        private static bool Allowed(FrameworkElement element)
        {
            for (DependencyObject current = element; current != null; current = VisualTreeHelper.GetParent(current))
            {
                if (current is FrameworkElement fe && Gates.TryGetValue(fe, out Func<bool> gate))
                {
                    // (Called for what it does when the blur is made by the system: see DirectAvailable.)
                    bool allowed = gate();
                    return allowed || DirectAvailable;
                }
            }

            return true;
        }

        // ---- The blur made by the system itself (OpenGlass, in the desktop window manager) ----
        // A glass tool that draws the blur in the compositor (OpenGlass) takes the shape of the blur from DwmEnableBlurBehindWindow, on any window
        // - a layered popup too, which the blur of the accent policy fills whole (a black box with OpenGlass). Asked of the popup's own window,
        // the blur is drawn in the same frame the window is moved in (no second window a few frames behind it), is cut with the window's region
        // when it slides over the taskbar, and needs no gate, no darker glass while it moves, nor fade-in. Measured with a test window of the same
        // kind: the blur in the frame's rounded shape, over a cut, and over a move. Without such a tool the old way (below) is what there is.
        private static long _directCheckedAt;
        private static bool _directAvailable;

        /// <summary>True when the system draws a blur for DwmEnableBlurBehindWindow (OpenGlass is running).</summary>
        internal static bool DirectAvailable
        {
            get
            {
                long now = Environment.TickCount64;
                if (now - _directCheckedAt > 5000)
                {
                    _directCheckedAt = now;
                    try
                    {
                        var hosts = System.Diagnostics.Process.GetProcessesByName("OpenGlassHost");
                        _directAvailable = hosts.Length > 0;
                        foreach (var host in hosts)
                        {
                            host.Dispose();
                        }
                    }
                    catch (Exception)
                    {
                        _directAvailable = false;
                    }
                }

                return _directAvailable;
            }
        }

        private static readonly System.Collections.Generic.Dictionary<IntPtr, (int, int, int, int, int)> DirectApplied = new();

        // Below this opacity (a preview fading in or away) the system's blur is off: it is drawn at full strength whatever the popup's opacity,
        // a grey box with nothing on it while the frame was still transparent.
        private const double DirectMinOpacity = 0.85;

        private static void ApplyDirect(IntPtr popup, RECT window, Point frameTopLeft, Point frameBottomRight, double radius, double dpi, bool on = true)
        {
            if (!on)
            {
                var off = (-1, -1, -1, -1, -1);
                bool known = DirectApplied.TryGetValue(popup, out var was);
                if (known && was == off)
                {
                    return;
                }

                DirectApplied[popup] = off;
                if (!known)
                {
                    // Blur was never asked of this window: nothing to turn off. (Asking for "off" first - a preview that fades in is below
                    // DirectMinOpacity at first - and then for the blur was not honoured by the system: the preview of a tab had no glass,
                    // while one that was asked for it at once had.)
                    return;
                }

                var none = new DwmBlurBehind { Flags = 1 /* DWM_BB_ENABLE */, Enable = false, Region = IntPtr.Zero };
                DwmEnableBlurBehindWindow(popup, ref none);
                return;
            }

            int width = window.Right - window.Left, height = window.Bottom - window.Top;
            // The frame as it is, not cut to the window: a frame that has an edge or two outside the window (the sidebar's, whose top, right and
            // bottom are out of it) has the corners of those out of it too; cut to the window, the region was rounded at the window's own corners.
            int l = (int)Math.Round(frameTopLeft.X) - window.Left;
            int t = (int)Math.Round(frameTopLeft.Y) - window.Top;
            int r = (int)Math.Round(frameBottomRight.X) - window.Left;
            int b = (int)Math.Round(frameBottomRight.Y) - window.Top;
            if (Math.Min(width, r) <= Math.Max(0, l) || Math.Min(height, b) <= Math.Max(0, t))
            {
                return;
            }

            // The corners of the frame's image (the visual style's own, see the frame images in the theme) are 8 device pixels in radius whatever the
            // scale (it is drawn pixel for pixel): the blur is cut to those, not to the radius in DIPs the old way's window was rounded by (which at
            // 125% is not whole pixels: the blur showed round of the frame at each corner, and not alike, with the pixels of the region and of the
            // image falling differently at each). A smaller cut than the frame's corner leaves the blur in the gap outside it, as a light arc.
            // (A little more than the frame's own 16: the region has no smoothing, and a pixel of it that the smoothed edge of the outline only half covers
            // showed the blur outside the dark line, as a bright dot at each corner.)
            int diameter = 19;
            var key = (l, t, r, b, diameter);
            if (DirectApplied.TryGetValue(popup, out var applied) && applied == key)
            {
                return;
            }

            DirectApplied[popup] = key;
            if (DirectApplied.Count > 64)
            {
                DirectApplied.Clear();
                DirectApplied[popup] = key;
            }

            IntPtr region = diameter > 0 ? CreateRoundRectRgn(l, t, r + 1, b + 1, diameter, diameter) : CreateRectRgn(l, t, r, b);
            var blur = new DwmBlurBehind { Flags = 3 /* DWM_BB_ENABLE | DWM_BB_BLURREGION */, Enable = true, Region = region };
            DwmEnableBlurBehindWindow(popup, ref blur);
            DeleteObject(region);
        }

        // While a popup's window slides over the taskbar (see PopupSlide), what is below the taskbar's edge is not shown: nor may the blur be, or
        // it blurs the bar's own content. The edge is in screen pixels, by the popup's window.
        private static readonly System.Collections.Generic.Dictionary<IntPtr, int> Edges = new();
        private static readonly System.Collections.Generic.Dictionary<IntPtr, (FrameworkElement Element, Thickness Room)> LastUpdated = new();

        // A popup that is sliding away has no blur under it: the blur window was a few frames behind it, a grey block where the popup had been.
        private static readonly System.Collections.Generic.HashSet<IntPtr> Suppressed = new();

        public static void Suppress(IntPtr popup, bool suppress)
        {
            if (suppress)
            {
                Suppressed.Add(popup);
            }
            else
            {
                Suppressed.Remove(popup);
            }
        }

        public static void SetEdge(IntPtr popup, int? edge)
        {
            if (edge is int e)
            {
                Edges[popup] = e;
            }
            else
            {
                Edges.Remove(popup);
            }
        }

        /// <summary>Puts the blur where the popup's frame is now (for a popup whose window was moved).</summary>
        public static void Refresh(IntPtr popup)
        {
            if (LastUpdated.TryGetValue(popup, out var last))
            {
                UpdateInner(last.Element, last.Room);
            }
        }

        /// <summary>True when the theme asks for it: its glass blurs what is behind (AllowsBlurBehind), and its popups' frames are see-through.
        /// (Not the "allow blur behind transparent taskbar" setting: that one is for the taskbar's own glass.)</summary>
        private static bool Wanted(FrameworkElement element) =>
            element.TryFindResource("AllowsBlurBehind") is true &&
            element.TryFindResource("PopupBlurBehind") is true;

        private static void EnsureClass()
        {
            if (_classRegistered)
            {
                return;
            }

            _classRegistered = true;
            // A window that draws nothing of its own (black is no colour to the blur): the default window procedure, a black background.
            var wndClass = new WndClassEx
            {
                Size = Marshal.SizeOf<WndClassEx>(),
                WndProc = GetProcAddress(GetModuleHandle("user32.dll"), "DefWindowProcW"),
                Instance = GetModuleHandle(null),
                Background = GetStockObject(4 /* BLACK_BRUSH */),
                ClassName = ClassName,
            };
            RegisterClassEx(ref wndClass);
        }

        private static void AskForBlur(IntPtr hwnd, int kind)
        {
            var accent = new AccentPolicy { AccentState = kind };
            int size = Marshal.SizeOf(accent);
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, buffer, false);
                var data = new WindowCompositionAttributeData { Attribute = 19 /* WCA_ACCENT_POLICY */, SizeOfData = size, Data = buffer };
                SetWindowCompositionAttribute(hwnd, ref data);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        /// <summary>How opaque the element is on the screen (its own opacity and its parents', a tooltip's included).</summary>
        private static double EffectiveOpacity(DependencyObject element)
        {
            double opacity = 1;
            for (DependencyObject current = element; current != null; current = current is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
            {
                if (current is UIElement ui)
                {
                    opacity *= ui.Opacity;
                }
            }

            return opacity;
        }

        /// <summary>Puts the blur window under the popup's frame (made when it is needed), or takes it away when the popup is not to be seen.</summary>
        // How long the frame has to have stayed where it is before the blur is put under it (milliseconds): a popup slides in and away, and a
        // blur that followed it was a few frames behind (a strip of it was seen below the popup), and took time of every frame it moved.
        private const long RestMilliseconds = 80;

        // How far ahead of the popup's picture the blur is, in milliseconds of the popup's travel.
        private const double LeadMilliseconds = 16;

        // The same going down (the popup sliding away).
        private const double DownLeadMilliseconds = 16;

        public static void Update(FrameworkElement element, Thickness room) => UpdateInner(element, room);

        private static void UpdateInner(FrameworkElement element, Thickness room)
        {
            if (!Wanted(element) || !Allowed(element) || !element.IsLoaded || element.ActualWidth <= 0 || element.ActualHeight <= 0 ||
                PresentationSource.FromVisual(element) is not HwndSource source || source.Handle == IntPtr.Zero ||
                source.RootVisual is not Visual root || source.CompositionTarget == null)
            {
                Hide(element);
                return;
            }

            try
            {
                IntPtr popup = source.Handle;
                LastUpdated[popup] = (element, room);
                bool direct = DirectAvailable;
                if (Suppressed.Contains(popup) && !direct)
                {
                    Hide(element);
                    return;
                }

                if (!IsWindowVisible(popup) || !GetWindowRect(popup, out RECT window))
                {
                    Hide(element);
                    return;
                }

                // The frame on the screen (what of it is in the popup's window): the window is at its own top left, in device pixels.
                // The frame on the screen, from the border it draws (the frame control has a margin inside its template, so its own box is bigger
                // than what is seen: the blur was a pixel or two off the frame's edges, and its square corners showed outside the rounded ones).
                Matrix toDevice = source.CompositionTarget.TransformToDevice;
                FrameworkElement drawn = DrawnFrame(element);
                Point elementOrigin = element.PointToScreen(new Point(0, 0));
                Point frameTopLeft, frameBottomRight;
                if (drawn != null)
                {
                    frameTopLeft = drawn.PointToScreen(new Point(0, 0));
                    frameBottomRight = drawn.PointToScreen(new Point(drawn.ActualWidth, drawn.ActualHeight));
                }
                else
                {
                    Rect byRoom = new Rect(room.Left, room.Top,
                        Math.Max(0, element.ActualWidth - room.Left - room.Right),
                        Math.Max(0, element.ActualHeight - room.Top - room.Bottom));
                    frameTopLeft = element.PointToScreen(byRoom.TopLeft);
                    frameBottomRight = element.PointToScreen(byRoom.BottomRight);
                }

                if (HeldFrames.TryGetValue(element, out HeldFrame held))
                {
                    frameTopLeft = element.PointToScreen(held.Rect.TopLeft);
                    frameBottomRight = element.PointToScreen(held.Rect.BottomRight);
                }

                if (Native.TryGetValue(element, out _))
                {
                    UpdateNative(element, popup, frameTopLeft, frameBottomRight, EffectiveOpacity(element) >= DirectMinOpacity || ForcedOn.TryGetValue(element, out _));
                    return;
                }

                if (direct && Shrunk.TryGetValue(element, out _))
                {
                    ApplyDirect(popup, window, new Point(window.Left, window.Top), new Point(window.Left + 1, window.Top + 1), 0, toDevice.M11, true);
                    Hide(element);
                    return;
                }

                if (direct)
                {
                    if (NoReflectionElements.TryGetValue(element, out _))
                    {
                        SetPropW(popup, "OpenGlass.NoReflection", new IntPtr(1));
                    }

                    // The system draws the blur in the popup's own window, in the shape of the frame (a slide over the taskbar cuts it with the
                    // window's region, as it cuts the popup); the blur window of the old way is not wanted.
                    ApplyDirect(popup, window, frameTopLeft, frameBottomRight,
                        element.TryFindResource("PopupBlurCornerRadius") is double cornerRadius ? cornerRadius : 0, toDevice.M11,
                        EffectiveOpacity(element) >= DirectMinOpacity || ForcedOn.TryGetValue(element, out _));
                    Hide(element);
                    return;
                }

                int left = Math.Max(window.Left, (int)Math.Round(frameTopLeft.X));
                int top = Math.Max(window.Top, (int)Math.Round(frameTopLeft.Y));
                int right = Math.Min(window.Right, (int)Math.Round(frameBottomRight.X));
                int bottom = Math.Min(window.Bottom, (int)Math.Round(frameBottomRight.Y));
                if (Edges.TryGetValue(popup, out int edge))
                {
                    bottom = Math.Min(bottom, edge);
                }

                if (right <= left || bottom <= top)
                {
                    Hide(element);
                    return;
                }

                var place = (left, top, right - left, bottom - top);
                Backdrop backdrop = Backdrops.GetOrCreateValue(element);
                long now = Environment.TickCount64;

                // A popup whose control fills its window (they do: the room round the frame is for the shadow) has its frame where the window
                // is, less that room, once it has slid in. The blur window is that size and place, and stays (a window that is resized or
                // made again every frame is slow, and its blur is seen late): what changes while the popup slides is the part of it that shows.
                double dpiX = toDevice.M11, dpiY = toDevice.M22;
                bool fills = Math.Abs(element.ActualWidth * dpiX - (window.Right - window.Left)) < 2 &&
                             Math.Abs(element.ActualHeight * dpiY - (window.Bottom - window.Top)) < 2;
                if (fills && EffectiveOpacity(element) >= 0.9)
                {
                    double slideX = elementOrigin.X - window.Left, slideY = elementOrigin.Y - window.Top;
                    int restLeft = (int)Math.Round(frameTopLeft.X - slideX);
                    int restTop = (int)Math.Round(frameTopLeft.Y - slideY);
                    int restRight = (int)Math.Round(frameBottomRight.X - slideX);
                    int restBottom = (int)Math.Round(frameBottomRight.Y - slideY);
                    FollowSlide(element, backdrop, popup, (restLeft, restTop, restRight - restLeft, restBottom - restTop), place, dpiX);
                    return;
                }

                // Moving (sliding in or away) or fading: no blur until it is still.
                if (place != backdrop.LastSeen)
                {
                    backdrop.LastSeen = place;
                    backdrop.LastChange = now;
                    Hide(element);
                    return;
                }

                if (now - backdrop.LastChange < RestMilliseconds || EffectiveOpacity(element) < 0.95)
                {
                    Hide(element);
                    return;
                }

                if (backdrop.Handle == IntPtr.Zero)
                {
                    EnsureClass();
                    backdrop.Handle = CreateWindowEx(WsExToolWindow | WsExNoActivate | WsExTopmost | WsExTransparent, ClassName, "", WsPopup,
                        0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
                    if (backdrop.Handle == IntPtr.Zero)
                    {
                        return;
                    }

                    int kind = element.TryFindResource("BlurBehindKind") is int theme && theme != 4 ? theme : 3;
                    AskForBlur(backdrop.Handle, kind);
                }

                // Just under the popup: put there again when the popup was moved up over it or the frame has moved or changed size.
                bool underPopup = GetWindow(popup, GwHwndNext) == backdrop.Handle;
                if (!backdrop.Shown || place != backdrop.Place || !underPopup)
                {
                    SetWindowPos(backdrop.Handle, popup, place.Item1, place.Item2, place.Item3, place.Item4, SwpNoActivate | SwpNoOwnerZOrder);
                    if (place.Item3 != backdrop.Place.Item3 || place.Item4 != backdrop.Place.Item4)
                    {
                        // The corners are the frame's (the blur is not seen outside its rounded corners): this window is a plain one, which a region cuts.
                        double radius = element.TryFindResource("PopupBlurCornerRadius") is double r ? r : 0;
                        int diameter = (int)Math.Round(2 * radius * toDevice.M11);
                        SetWindowRgn(backdrop.Handle, diameter > 0
                            ? CreateRoundRectRgn(0, 0, place.Item3 + 1, place.Item4 + 1, diameter, diameter)
                            : IntPtr.Zero, true);
                    }

                    backdrop.Place = place;
                }

                if (!backdrop.Shown)
                {
                    backdrop.Shown = true;
                    ShowWindow(backdrop.Handle, SwShowNoActivate);
                    // (Shown, it is put under the popup again: showing a window can bring it up.)
                    SetWindowPos(backdrop.Handle, popup, 0, 0, 0, 0, SwpNoActivate | SwpNoOwnerZOrder | SwpNoMove | SwpNoSize);
                }
            }
            catch (InvalidOperationException)
            {
            }
        }

        /// <summary>
        /// The blur window the size and place of what of the frame is in view (the frame slides in and away inside the popup's window, or with
        /// it): a region cut from a window that is the size of the whole frame was not taken by the blur for the first frames, which showed a box
        /// of it over the popup's resting place while the popup was still coming in. The corners are the frame's once it is all in view.
        /// </summary>
        private static void FollowSlide(FrameworkElement element, Backdrop backdrop, IntPtr popup, (int, int, int, int) rest, (int, int, int, int) visible, double dpi)
        {
            if (backdrop.Handle == IntPtr.Zero)
            {
                EnsureClass();
                backdrop.Handle = CreateWindowEx(WsExToolWindow | WsExNoActivate | WsExTopmost | WsExTransparent, ClassName, "", WsPopup,
                    0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
                if (backdrop.Handle == IntPtr.Zero)
                {
                    return;
                }

                int kind = element.TryFindResource("BlurBehindKind") is int theme && theme != 4 ? theme : 3;
                backdrop.Kind = kind;
                AskForBlur(backdrop.Handle, kind);

                // The corners are rounded by the system (the blur is cut to them, which a region on this window was not: the frame's rounded
                // corners had square blur behind them).
                int corners = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(backdrop.Handle, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref corners, sizeof(int));
            }

            bool whole = visible.Item3 >= rest.Item3 - 1 && visible.Item4 >= rest.Item4 - 1;

            // The blur is a few milliseconds ahead of the popup's picture (which WPF hands on a frame later): while the popup comes up fast
            // its top edge was a gray band above the popup. The top is held back by what the popup moves in that time.
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            int rawTop = visible.Item2;
            // (A window that is moved by the slide has its picture at once: the blur is not ahead of it, and is behind it by the system's own delay.)
            double leadMs = LeadMilliseconds;
            if (backdrop.PreviousTicks != 0 && rawTop != backdrop.PreviousTop && !whole && leadMs != 0)
            {
                double elapsedMs = (now - backdrop.PreviousTicks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (elapsedMs > 0 && elapsedMs < 100)
                {
                    // Up: its top is held back by what the popup moves in that time. Down (the popup going away): the same, the other way, or a band
                    // of blur stayed above the popup where it had been.
                    double speed = Math.Abs(backdrop.PreviousTop - rawTop) / elapsedMs;
                    int hold = (int)Math.Min(visible.Item4 - 1, Math.Round(speed * (rawTop < backdrop.PreviousTop ? leadMs : DownLeadMilliseconds)));
                    if (hold > 0)
                    {
                        visible = (visible.Item1, visible.Item2 + hold, visible.Item3, visible.Item4 - hold);
                    }
                }
            }

            backdrop.PreviousTop = rawTop;
            backdrop.PreviousTicks = now;
            bool underPopup = GetWindow(popup, GwHwndNext) == backdrop.Handle;
            if (visible != backdrop.Place || !underPopup)
            {
                SetWindowPos(backdrop.Handle, popup, visible.Item1, visible.Item2, visible.Item3, visible.Item4, SwpNoActivate | SwpNoOwnerZOrder);
                backdrop.Place = visible;
            }

            // The system's rounding of the window is not always there (a theme or a glass tool can switch it off, and the blur then showed
            // square corners behind the frame's rounded ones): the window's own region rounds it too, once the frame is all in view.
            (int, int) roundedFor = whole ? (visible.Item3, visible.Item4) : (0, 0);
            if (roundedFor != backdrop.RoundedFor)
            {
                backdrop.RoundedFor = roundedFor;
                double radius = element.TryFindResource("PopupBlurCornerRadius") is double r ? r : 0;
                int diameter = (int)Math.Round(2 * radius * dpi);
                SetWindowRgn(backdrop.Handle, whole && diameter > 0
                    ? CreateRoundRectRgn(0, 0, visible.Item3 + 1, visible.Item4 + 1, diameter, diameter)
                    : IntPtr.Zero, true);
                // (The blur takes the region it is asked for after it: a region set later was not cut to.)
                AskForBlur(backdrop.Handle, whole && diameter > 0 ? 0 : backdrop.Kind);
                if (whole && diameter > 0)
                {
                    // Glass tools that draw the blur themselves take its shape from this call, not from the window's region.
                    var blur = new DwmBlurBehind
                    {
                        Flags = 3, // DWM_BB_ENABLE | DWM_BB_BLURREGION
                        Enable = true,
                        Region = CreateRoundRectRgn(0, 0, visible.Item3 + 1, visible.Item4 + 1, diameter, diameter),
                    };
                    DwmEnableBlurBehindWindow(backdrop.Handle, ref blur);
                    DeleteObject(blur.Region);
                }
            }

            if (!backdrop.Shown)
            {
                backdrop.Shown = true;
                ShowWindow(backdrop.Handle, SwShowNoActivate);
                SetWindowPos(backdrop.Handle, popup, 0, 0, 0, 0, SwpNoActivate | SwpNoOwnerZOrder | SwpNoMove | SwpNoSize);
            }
        }

        /// <summary>The element that draws the frame: the outermost border of the template of the control that comes after the shadow in its grid
        /// (the frame is what the shadow is put behind); null when there is none to be found.</summary>
        /// <summary>The element that draws the frame the shadow control is put behind (null when there is none to be found).</summary>
        internal static FrameworkElement FrameOf(FrameworkElement shadow) => DrawnFrame(shadow);

        private static FrameworkElement DrawnFrame(FrameworkElement element)
        {
            if (VisualTreeHelper.GetParent(element) is Panel panel)
            {
                int index = panel.Children.IndexOf(element);
                for (int i = index + 1; index >= 0 && i < panel.Children.Count; i++)
                {
                    if (panel.Children[i] is FrameworkElement sibling && sibling.IsVisible && sibling.ActualWidth > 0 && sibling.ActualHeight > 0)
                    {
                        if (sibling is Control && VisualTreeHelper.GetChildrenCount(sibling) > 0 && VisualTreeHelper.GetChild(sibling, 0) is FrameworkElement frame &&
                            (frame is Border || frame is Panel) && frame.ActualWidth > 0 && frame.ActualHeight > 0)
                        {
                            return frame;
                        }

                        return sibling;
                    }
                }
            }

            return null;
        }

        private static void Hide(FrameworkElement element)
        {
            if (Backdrops.TryGetValue(element, out Backdrop backdrop) && backdrop.Shown)
            {
                backdrop.Shown = false;
                ShowWindow(backdrop.Handle, SwHide);
            }
        }

        /// <summary>Takes the blur window away when the popup is gone.</summary>
        public static void Remove(FrameworkElement element)
        {
            if (Backdrops.TryGetValue(element, out Backdrop backdrop))
            {
                if (backdrop.Handle != IntPtr.Zero)
                {
                    DestroyWindow(backdrop.Handle);
                }

                Backdrops.Remove(element);
            }

            foreach (IntPtr key in new System.Collections.Generic.List<IntPtr>(LastUpdated.Keys))
            {
                if (LastUpdated[key].Element == element)
                {
                    LastUpdated.Remove(key);
                    Edges.Remove(key);
                }
            }
        }
    }
}
