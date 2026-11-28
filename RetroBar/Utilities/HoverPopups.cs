using System;
using System.Collections.Generic;

namespace RetroBar.Utilities
{
    /// <summary>
    /// The popups that open when the pointer rests on a widget (the weather's forecast, the CPU temperature's graph): one at a time. When one
    /// is asked for while another is open, the other slides away first, and the one asked for slides in when it has gone - not both at once,
    /// one over the other.
    /// </summary>
    public static class HoverPopups
    {
        private static PopupSlide _open;
        private static (PopupSlide Slide, Action Show)? _waiting;
        private static PopupSlide _waitingFor;
        private static readonly HashSet<PopupSlide> Known = new();

        /// <summary>The delay before a popup opens when another one is open: the pointer went from one widget to the other, so it is quick.</summary>
        public static readonly TimeSpan SwitchDelay = TimeSpan.FromMilliseconds(30);

        /// <summary>True while one of the popups is open (sliding in or away included).</summary>
        public static bool AnyOpen => _open != null && _open.IsOpen;

        /// <summary>Opens the popup of a slide (show does it: places it and calls Show), after the one that is open has slid away.</summary>
        public static void Open(PopupSlide slide, Action show)
        {
            // Not while the Start menu is open, or opening: they are not over it.
            if (StartMenuMonitor.IsStartMenuVisible || Environment.TickCount64 < _startMenuOpeningUntil)
            {
                // The pointer rests on a widget while the menu is up (a click on the widget closes it): the popup opens when the menu has gone,
                // if the pointer is still there (show checks), and not only when the pointer leaves and comes back.
                _blocked = (slide, show);
                _blockedSince = Environment.TickCount64;
                RetryBlocked();
                return;
            }

            _blocked = null;

            if (Known.Add(slide))
            {
                slide.Closed += () => OnClosed(slide);
            }

            if (_open != null && _open != slide && _open.IsOpen)
            {
                // The last one asked for is the one that opens when the other has gone.
                _waiting = (slide, show);
                _waitingFor = _open;
                _open.Hide();
                return;
            }

            _waiting = null;
            _open = slide;
            show();
        }

        /// <summary>The Start menu has gone. A widget with the pointer on it opens its popup again: no enter came while the menu was up (and the pointer
        /// has not moved off the widget and back), so the widget would wait for one.</summary>
        public static event Action StartMenuClosed;

        public static void RaiseStartMenuClosed() => StartMenuClosed?.Invoke();

        private static long _startMenuOpeningUntil;

        private static (PopupSlide Slide, Action Show)? _blocked;
        private static long _blockedSince;
        private static System.Windows.Threading.DispatcherTimer _retry;

        private static void RetryBlocked()
        {
            if (_retry == null)
            {
                _retry = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
                _retry.Tick += (s, e) =>
                {
                    if (_blocked is not { } blocked || Environment.TickCount64 - _blockedSince > 20000)
                    {
                        _blocked = null;
                        _retry.Stop();
                        return;
                    }

                    if (StartMenuMonitor.IsStartMenuVisible || Environment.TickCount64 < _startMenuOpeningUntil)
                    {
                        return;
                    }

                    _retry.Stop();
                    _blocked = null;
                    Open(blocked.Slide, blocked.Show);
                };
            }

            if (!_retry.IsEnabled)
            {
                _retry.Start();
            }
        }

        /// <summary>The Start menu is about to open (a click on its button, or the key): no popup of these opens for a moment, and the one that is open
        /// goes at once - one that slides away was over the menu as it came up.</summary>
        public static void StartMenuIsOpening()
        {
            _startMenuOpeningUntil = Environment.TickCount64 + 1500;
            CloseForStartMenu();
        }

        /// <summary>Closes the popup that is open, at once, and forgets the one that was waiting to open.</summary>
        public static void CloseForStartMenu()
        {
            _waiting = null;
            _waitingFor = null;
            if (_open != null && _open.IsOpen)
            {
                _open.CloseNow();
            }
        }

        /// <summary>Slides away the popup that is open, if any, and forgets the one that was waiting to open.</summary>
        public static void HideOpen(bool quickly = false)
        {
            _waiting = null;
            _waitingFor = null;
            if (_open != null && _open.IsOpen)
            {
                if (quickly)
                {
                    _open.Hide(PopupSlide.QuickHideTime);
                }
                else
                {
                    _open.Hide();
                }
            }
        }

        /// <summary>
        /// For a popup that is not one of these (the media popup, opened by a click): if one of them is open it slides away first, and show
        /// runs when it has gone, so they are not over one another.
        /// </summary>
        public static void CloseThen(Action show)
        {
            if (_open != null && _open.IsOpen)
            {
                _waiting = (null, show);
                _waitingFor = _open;
                _open.Hide(PopupSlide.QuickHideTime);
                return;
            }

            show();
        }

        private static void OnClosed(PopupSlide closed)
        {
            if (_open == closed)
            {
                _open = null;
            }

            if (_waiting is { } next && _waitingFor == closed)
            {
                _waiting = null;
                _waitingFor = null;
                _open = next.Slide;
                next.Show();
            }
        }
    }
}
