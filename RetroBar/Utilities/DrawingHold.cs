using System;
using System.Runtime.InteropServices;

namespace RetroBar.Utilities
{
    /// <summary>
    /// Holds WPF's drawing of a layered window still while the window is moved (a popup that slides, or is dragged), until disposed.
    ///
    /// WPF puts a layered window where it believes it is each time it draws it. So, each time one is moved, it stops drawing, waits
    /// for its drawing thread, lets the move happen, and waits again: 3 ms a step on average and over 10 at worst, where a window
    /// like File Explorer's costs nothing, and more than a frame has on a fast screen. Left not knowing of the move, it draws the
    /// window back where it was. So it is told of the first step only, which stops the drawing, and of none after it; what is in the
    /// window stands still until the hold is disposed of, and is then drawn where the window is.
    /// </summary>
    internal sealed class DrawingHold : IDisposable
    {
        private delegate IntPtr SubclassProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, IntPtr id, IntPtr data);

        [DllImport("comctl32.dll")]
        private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc proc, IntPtr id, IntPtr data);

        [DllImport("comctl32.dll")]
        private static extern bool RemoveWindowSubclass(IntPtr hwnd, SubclassProc proc, IntPtr id);

        [DllImport("comctl32.dll")]
        private static extern IntPtr DefSubclassProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
        private static extern IntPtr DefWindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegisterWindowMessage(string name);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowPos
        {
            public IntPtr Window, InsertAfter;
            public int X, Y, Width, Height;
            public uint Flags;
        }

        private const int WM_WINDOWPOSCHANGING = 0x0046, WM_WINDOWPOSCHANGED = 0x0047, WM_NCDESTROY = 0x0082;
        private const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002;

        // (The message WPF posts to itself to start drawing again after a window of its has moved.)
        private static readonly int WpfUpdateWindowSettings = RegisterWindowMessage("UpdateWindowSettings");

        private static readonly IntPtr Id = new(0x52424448);

        private readonly IntPtr _window;
        private readonly Func<(int X, int Y)?> _keepAt;
        private readonly SubclassProc _proc;
        private (int Width, int Height) _size;
        private bool _stopped;
        private bool _disposed;

        /// <param name="keepAt">Where the window is to be while it is held, should WPF try to place it again (null: anywhere).</param>
        public DrawingHold(IntPtr window, Func<(int X, int Y)?> keepAt = null)
        {
            _window = window;
            _keepAt = keepAt;
            _size = GetWindowRect(window, out Rect r) ? (r.Right - r.Left, r.Bottom - r.Top) : default;
            _proc = Proc;
            SetWindowSubclass(window, _proc, Id, IntPtr.Zero);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            RemoveWindowSubclass(_window, _proc, Id);
            if (_stopped)
            {
                _stopped = false;
                PostMessage(_window, WpfUpdateWindowSettings, IntPtr.Zero, IntPtr.Zero);
            }
        }

        // Ahead of WPF for as long as the hold lasts.
        private IntPtr Proc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, IntPtr id, IntPtr data)
        {
            if (msg == WM_NCDESTROY)
            {
                _stopped = false;
                RemoveWindowSubclass(_window, _proc, Id);
            }

            if (msg == WpfUpdateWindowSettings && _stopped)
            {
                return IntPtr.Zero;
            }

            if (msg != WM_WINDOWPOSCHANGING && msg != WM_WINDOWPOSCHANGED)
            {
                return DefSubclassProc(hwnd, msg, wParam, lParam);
            }

            WindowPos position = Marshal.PtrToStructure<WindowPos>(lParam);

            // A change of size is for WPF to know of (it draws again): the next step stops it once more.
            if ((position.Flags & SWP_NOSIZE) == 0 && (position.Width, position.Height) != _size)
            {
                _size = (position.Width, position.Height);
                _stopped = false;
                return DefSubclassProc(hwnd, msg, wParam, lParam);
            }

            if (!_stopped)
            {
                // (WPF stops drawing when it is told of a move to somewhere else than where the window is, not otherwise.)
                bool moves = msg == WM_WINDOWPOSCHANGING && (position.Flags & SWP_NOMOVE) == 0 &&
                             GetWindowRect(hwnd, out Rect now) && (now.Left != position.X || now.Top != position.Y);
                IntPtr result = DefSubclassProc(hwnd, msg, wParam, lParam);
                _stopped = moves;
                return result;
            }

            // Stopped: neither moves nor a new cut of the window reach WPF (either would start it drawing again).
            if (msg == WM_WINDOWPOSCHANGING && (position.Flags & SWP_NOMOVE) == 0 && _keepAt?.Invoke() is (int x, int y) && (position.X != x || position.Y != y))
            {
                position.X = x;
                position.Y = y;
                Marshal.StructureToPtr(position, lParam, false);
            }

            return DefWindowProc(hwnd, msg, wParam, lParam);
        }
    }
}
