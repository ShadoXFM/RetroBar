using ManagedShell.AppBar;
using ManagedShell.WindowsTasks;
using ManagedShell.Common.Helpers;
using RetroBar.Utilities;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace RetroBar.Controls
{
    /// <summary>
    /// Interaction logic for TaskList.xaml
    /// </summary>
    public partial class TaskList : UserControl
    {
        private bool isLoaded;
        private bool isScrollable;
        private double DefaultButtonWidth;
        private double TaskButtonLeftMargin;
        private double TaskButtonRightMargin;
        private double TaskButtonTopMargin;
        private double TaskButtonBottomMargin;
        private ICollectionView taskbarItems;

        public static DependencyProperty ButtonWidthProperty = DependencyProperty.Register(nameof(ButtonWidth), typeof(double), typeof(TaskList), new PropertyMetadata(new double()));

        public double ButtonWidth
        {
            get { return (double)GetValue(ButtonWidthProperty); }
            set { SetValue(ButtonWidthProperty, value); }
        }

        // In the Windows 11 style of the taskbar the tabs are small and show only their icons (see Taskbar.Layout.cs), and the list is as wide as
        // they are, in the middle; AvailableWidth is the room it has.
        public static DependencyProperty IconOnlyProperty = DependencyProperty.Register(nameof(IconOnly), typeof(bool), typeof(TaskList),
            new PropertyMetadata(false, (d, e) => ((TaskList)d).IconOnlyChanged()));

        public bool IconOnly
        {
            get { return (bool)GetValue(IconOnlyProperty); }
            set { SetValue(IconOnlyProperty, value); }
        }

        public static DependencyProperty AvailableWidthProperty = DependencyProperty.Register(nameof(AvailableWidth), typeof(double), typeof(TaskList),
            new PropertyMetadata(0d, (d, e) => ((TaskList)d).SetTaskButtonWidth()));

        public double AvailableWidth
        {
            get { return (double)GetValue(AvailableWidthProperty); }
            set { SetValue(AvailableWidthProperty, value); }
        }

        // The windows of an app are one tab when the setting says so, and always in the Windows 11 style (where an app is one icon).
        private bool CombinesWindows => Settings.Instance.GroupTaskWindows || IconOnly;

        private (double ButtonWidth, double ButtonHeight, double SlotWidth)? _lastTabMeasure;

        // Once the tabs are the size they should be, what was measured stands until the sizes can have changed (the theme, the style, the
        // height of the row, the DPI): measured again from whichever tab is at rest, it came out a pixel different from one tab to another
        // (they are not all at the same fraction of a pixel), and the pins and the tabs changed size with the window that was in use.
        private bool _measureLocked;
        private (double Height, double Step) _measureKey;

        // The size of the button of the first tab (a window's, not a launcher's) and of the slot it is in, or null before there is one. A tab
        // that is in use (the active window's, or with its menu open) is another size in some themes, and measured, made every tab larger when
        // it was the first: only the tabs at rest are measured, and the last measure stands while there is none.
        private (double ButtonWidth, double ButtonHeight, double SlotWidth)? MeasureTabButton()
        {
            if (_measureLocked && _lastTabMeasure != null && _measureKey == (ActualHeight, PixelStep))
            {
                return _lastTabMeasure;
            }

            // While a tab is pressed what was measured stands: the pressed tab is not at rest and is left out, so the first tab at rest is another
            // one, a pixel different, and every tab changed width (all of them moved) as a tab was pressed.
            if (_lastTabMeasure != null && AnyTabPressed())
            {
                return _lastTabMeasure;
            }

            _measureLocked = false;
            for (int i = 0; i < TasksList.Items.Count; i++)
            {
                if (TasksList.ItemContainerGenerator.ContainerFromIndex(i) is DependencyObject container &&
                    FindTabButton(container) is TaskButton tab && tab.AppButton.ActualHeight > 0 && tab.AppButton.ActualWidth > 0 &&
                    !tab.IsInUse &&
                    // (A tab with a stack has a narrower face, and one that is animating a face that is scaled: measured, every tab came out as
                    // much wider as the stack is, whenever it was the first one.)
                    TaskStack.GetLayers(tab.AppButton) == 0 && !TaskStack.IsAnimating(tab.AppButton))
                {
                    // The frame that is drawn (the theme's outer border), which is smaller than the button's own box; the box if there is none.
                    var frame = tab.AppButton.Template?.FindName("ButtonOuterBottomBorder", tab.AppButton) as FrameworkElement;
                    if (frame == null || frame.ActualHeight <= 0 || frame.ActualWidth <= 0)
                    {
                        // A tab that has just been made has no frame yet (its template is not in): its whole button is bigger, and was taken for the
                        // frame, which made every pin that size for a moment. Once there is a frame measured, that stands until a tab has one.
                        if (_frameWidth > 0 && _frameHeight > 0)
                        {
                            continue;
                        }

                        frame = tab.AppButton;
                    }

                    // A button measured while the bar is still being made (at the start of the PC, with the windows coming up one after the other)
                    // can be a fraction of what a tab is: 14 where it is 27, and every tab was that size, kept (it was taken as the truth, and a
                    // measure that is a square agrees with itself). A tab much smaller than the bar's room for it is not measured.
                    if (!PlausibleTabHeight(frame.ActualHeight, exact: true))
                    {
                        continue;
                    }

                    try
                    {
                        // Where the frame is in its slot: the room it leaves at the left less the room at the right (the theme's margins are not even).
                        Rect bounds = frame.TransformToAncestor(tab).TransformBounds(new Rect(0, 0, frame.ActualWidth, frame.ActualHeight));
                        // A frame measured while the tab is still being laid out (a tab just made) is a little off, and the pins were made its
                        // size: when it comes to be another size the pins are lined up with it again.
                        // (The first frame measured counts as a change too: the pins were made before there was one, from the margins, and are
                        // lined up with the frame when there is. When a button measured too small is left out - see PlausibleTabHeight - the
                        // first frame is the real one, and with no change taken from it the pins stayed where the margins had put them: off
                        // centre on a bar whose frame has an offset of its own.)
                        bool changed = !(_frameWidth > 0 && _frameHeight > 0) ||
                            Math.Abs(bounds.Width - _frameWidth) >= PixelStep * 0.5 || Math.Abs(bounds.Height - _frameHeight) >= PixelStep * 0.5;
                        _frameShift = bounds.Left - (tab.ActualWidth - bounds.Right);
                        _frameLeft = bounds.Left;
                        _frameTop = bounds.Top;
                        _frameWidth = bounds.Width;
                        _frameHeight = bounds.Height;
                        if (changed)
                        {
                            _launchersAligned = false;
                            _alignChecks = 0;
                            ApplyLauncherMargin();
                        }
                    }
                    catch (InvalidOperationException)
                    {
                    }

                    _lastTabMeasure = (frame.ActualWidth, frame.ActualHeight, tab.ActualWidth);
                    return _lastTabMeasure;
                }
            }

            return _lastTabMeasure;
        }

        // Whether a measured frame is about as tall as the room the bar has for a tab (the bar's height less the margins the theme gives a tab).
        private bool PlausibleTabHeight(double frameHeight, bool exact = false)
        {
            // (The bar's own height when it has one: the list can be as short as the tabs themselves while the bar is being made, and a tab
            // measured against that was always plausible.)
            double barHeight = Host != null && Host.BarHeight > 0 ? Host.BarHeight : ActualHeight;
            double room = barHeight - TaskButtonTopMargin - TaskButtonBottomMargin;
            // A theme whose tab frame is as tall as the room the bar has for it (TaskFrameFillsBar) has no other height to be: a frame measured
            // while the tab is still being laid out (a pixel or two short) was taken as the size of every tab, and kept (the tabs on the second
            // display came out narrower and shorter than on every start of RetroBar by hand).
            if (exact && room > 0 && Application.Current.TryFindResource("TaskFrameFillsBar") is true)
            {
                return Math.Abs(frameHeight - room) < PixelStep * 0.5;
            }

            return room <= 0 || frameHeight >= room * 0.6;
        }

        private bool AnyTabPressed()
        {
            for (int i = 0; i < TasksList.Items.Count; i++)
            {
                if (TasksList.ItemContainerGenerator.ContainerFromIndex(i) is DependencyObject container && FindTabButton(container) is TaskButton tab && tab.IsBeingPressed)
                {
                    return true;
                }
            }

            return false;
        }

        private static TaskButton FindTabButton(DependencyObject parent)
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                if (child is TaskButton tab)
                {
                    return tab;
                }

                if (FindTabButton(child) is TaskButton found)
                {
                    return found;
                }
            }

            return null;
        }

        // The tab's button is this much wider than it is tall (and what the monitor's TabWidthAdjustment adds).
        private double TabExtraWidth => 2 + MonitorAdjustments.GetTabWidthAdjustment(Host?.Screen?.DeviceName);

        private int _squareChecks;
        private double _loggedTabWidth;

        // Once the tabs have their size, the button is measured and the width set again if it is not a square (a few times at most).
        private DateTime _lastTargetUpdate = DateTime.MinValue;
        private bool _targetUpdateQueued;

        private void CheckSquare()
        {
            // Reading the pixels of a tab is not cheap, and this is called in every frame of a slide: at most every 250 ms, and once more when
            // things have come to rest.
            if (DateTime.UtcNow - _lastTargetUpdate > TimeSpan.FromMilliseconds(250))
            {
                _lastTargetUpdate = DateTime.UtcNow;
                UpdateLauncherIconTarget();
            }
            else if (!_targetUpdateQueued)
            {
                _targetUpdateQueued = true;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _targetUpdateQueued = false;
                    _lastTargetUpdate = DateTime.UtcNow;
                    UpdateLauncherIconTarget();
                }), DispatcherPriority.ApplicationIdle);
            }

            AlignLauncherIcons();
            if (!IconOnly || _squareChecks > 6 || MeasureTabButton() is not (double w, double h, double _))
            {
                return;
            }

            if (Math.Abs(w - (h + TabExtraWidth)) > PixelStep * 0.6)
            {
                _squareChecks++;
                Dispatcher.BeginInvoke(new Action(SetTaskButtonWidth), DispatcherPriority.Background);
            }
            else
            {
                _squareChecks = 0;
                // Kept as it is only once the tabs have had a moment to settle: a measure of tabs just made was kept, a pixel short.
                if (DateTime.UtcNow - _iconOnlySince > TimeSpan.FromMilliseconds(800))
                {
                    _measureLocked = true;
                    _measureKey = (ActualHeight, PixelStep);
                }
            }
        }

        // The width of a launcher (a pinned program that is not running) in the Windows 11 style: its icon with a little room each side. It
        // has no frame, so being as wide as a tab only looked like a lot of empty room round it.
        public static DependencyProperty LauncherWidthProperty = DependencyProperty.Register(nameof(LauncherWidth), typeof(double), typeof(TaskList), new PropertyMetadata(22d));

        public double LauncherWidth
        {
            get { return (double)GetValue(LauncherWidthProperty); }
            set { SetValue(LauncherWidthProperty, value); }
        }

        // The width of the button of a launcher: the least that shows its icon whole (the button has a border and a padding of 3 either side of it).
        private const double LauncherButtonWidth = 24;

        // How far the frame of a tab is to the right in its slot (the room at its left less the room at its right), and the margin that puts a
        // launcher's icon in the middle of the free room between the frames of the tabs either side of it, as far from the one as the other.
        private double _frameShift;
        private double _frameLeft;
        private double _frameTop;
        private double _frameWidth;
        private double _frameHeight;

        public static DependencyProperty LauncherHeightProperty = DependencyProperty.Register(nameof(LauncherHeight), typeof(double), typeof(TaskList), new PropertyMetadata(double.NaN));

        public double LauncherHeight
        {
            get { return (double)GetValue(LauncherHeightProperty); }
            set { SetValue(LauncherHeightProperty, value); }
        }

        // Where the middle of the picture of a tab's icon is in the frame of the tab, which the launchers put their icons at (see ToolbarButton.IconTarget).
        public static DependencyProperty LauncherIconTargetProperty = DependencyProperty.Register(nameof(LauncherIconTarget), typeof(Vector), typeof(TaskList), new PropertyMetadata(new Vector(double.NaN, double.NaN)));

        public Vector LauncherIconTarget
        {
            get { return (Vector)GetValue(LauncherIconTargetProperty); }
            set { SetValue(LauncherIconTargetProperty, value); }
        }

        // Where the middle of the frame of a tab at rest is, in device pixels from the top left of the tab: a tab with no frame to read (an
        // active one, in some themes) puts its icon there, so it does not move when the tab is or is not active.
        internal Vector IconTabTarget = new(double.NaN, double.NaN);

        // Read from the first tab that is at rest, and again when it differs by a pixel.
        private void UpdateLauncherIconTarget()
        {
            if (!IconOnly)
            {
                return;
            }

            if (AnyTabPressed())
            {
                return;
            }

            for (int i = 0; i < TasksList.Items.Count; i++)
            {
                if (TasksList.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement container && FindTabButton(container) is TaskButton tab)
                {
                    if (tab.FrameCenterAtRest() is (double x, double y, double frameLeft, double frameTop))
                    {
                        if (double.IsNaN(IconTabTarget.X) || Math.Abs(IconTabTarget.X - x) >= 0.5 || Math.Abs(IconTabTarget.Y - y) >= 0.5)
                        {
                            IconTabTarget = new Vector(x, y);
                        }

                        // The launchers' boxes are the size and place of a tab's frame: the same place in them, from the top left of the box.
                        Vector current = LauncherIconTarget;
                        double targetX = x - frameLeft + _iconTargetDx + PinIconShiftX, targetY = y - frameTop + _iconTargetDy;
                        if (double.IsNaN(current.X) || Math.Abs(current.X - targetX) >= 0.5 || Math.Abs(current.Y - targetY) >= 0.5)
                        {
                            LauncherIconTarget = new Vector(targetX, targetY);
                        }

                        return;
                    }
                }
            }
        }

        public static DependencyProperty LauncherIconMarginProperty = DependencyProperty.Register(nameof(LauncherIconMargin), typeof(Thickness), typeof(TaskList), new PropertyMetadata(new Thickness()));

        public Thickness LauncherIconMargin
        {
            get { return (Thickness)GetValue(LauncherIconMarginProperty); }
            set { SetValue(LauncherIconMarginProperty, value); }
        }

        // What the box of a pin is off the frame of a tab (as measured) and what its icon is off the place a tab's icon has in its frame, taken up
        // in the size and margins of the button and in the margin of the icon.
        private double _boxDx, _boxDy, _boxDw, _boxDh, _iconDx, _iconDy;
        // Device pixels the pins' icons are sent off the place worked out from a tab's frame, found by looking at where they land.
        private double _iconTargetDx, _iconTargetDy;

        // The pins' icons, placed by the rule the tabs' icons are (the middle of the frame, whole pixels), land a pixel to the right of the tabs'
        // on a display with a scale that is not a whole number (measured at 125%: the icon moved a pixel left when its program opened). They had been
        // brought back by a nudge that was worked out once and lost with a pin made later; this is taken off the place instead. On a display at
        // 100% (or 200%) the rule puts them where the tabs' are, and taking a pixel off there put them a pixel too far left (measured on a second
        // monitor at 100%: the framed icons 1 px left of the middle of their slot, the pins' 2 px).
        private double PinIconShiftX
        {
            get
            {
                double scale = 1 / PixelStep;
                return Math.Abs(scale - Math.Round(scale)) < 0.01 ? -0.5 : -1;
            }
        }

        // A tab of the Windows 11 style overlaps the next one by this much (a pixel) of the empty margin the theme gives its button: the gap
        // between the frames is that much less.
        public static DependencyProperty TabMarginProperty = DependencyProperty.Register(nameof(TabMargin), typeof(Thickness), typeof(TaskList), new PropertyMetadata(new Thickness()));

        public Thickness TabMargin
        {
            get { return (Thickness)GetValue(TabMarginProperty); }
            set { SetValue(TabMarginProperty, value); }
        }

        // While the tabs slide after one has closed, the list is wider than its tabs by this much each side (they are put at its middle, so
        // they are where they would be): the tab that is farthest out slides in from beyond the list's new edge, and was cut by it.
        private double _slideSlack;

        // True while a tab is carried (see LiveTabDrag): the list is made as wide as its room, for the tab to be taken beyond the row.
        private bool _dragRoom;

        internal void SetDragRoom(bool on)
        {
            if (_dragRoom == on)
            {
                return;
            }

            _dragRoom = on;
            SetTaskButtonWidth();
            UpdateLayout();
        }
        private double _pitch;
        private DispatcherTimer _slackTimer;

        private void BeginSlideSlack()
        {
            _slideSlack = _pitch + PixelStep;
            _slackTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _slackTimer.Stop();
            _slackTimer.Tick -= SlackTimer_Tick;
            _slackTimer.Tick += SlackTimer_Tick;
            _slackTimer.Start();
        }

        private void SlackTimer_Tick(object sender, EventArgs e)
        {
            _slackTimer.Stop();
            _slideSlack = 0;
            SetTaskButtonWidth();
        }

        private double _launcherShift;
        private double _launcherLift;
        private double _launcherTop;
        private double _launcherLeft;
        private double _launcherRight;
        private int _alignChecks;

        // The panel that lays the tabs and the pins out gives each of them the height of the tallest in the row, so the row was as tall as a pin
        // (which stands out of the tabs' height a little on the second display) while there was one, and the tabs stretched to it. The height is
        // set on the panel instead, whether or not a pin is there.
        private void ApplyRowHeight(double height)
        {
            if (FindItemsPanel(TasksList) is System.Windows.Controls.WrapPanel panel)
            {
                if (double.IsNaN(height))
                {
                    panel.ClearValue(System.Windows.Controls.WrapPanel.ItemHeightProperty);
                }
                else if (Math.Abs(panel.ItemHeight - height) > 0.01 || double.IsNaN(panel.ItemHeight))
                {
                    panel.ItemHeight = height;
                }
            }
        }

        private static System.Windows.Controls.Panel FindItemsPanel(DependencyObject parent)
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                if (child is System.Windows.Controls.Panel panel && panel.IsItemsHost)
                {
                    return panel;
                }

                if (FindItemsPanel(child) is System.Windows.Controls.Panel found)
                {
                    return found;
                }
            }

            return null;
        }

        private double _rowHeightKey;

        // While a pin is in the row the row has the height it has: it is kept as it is (as the panel's item height) when the last pin goes, so
        // the tabs do not change height as one starts.
        // Not until the monitor's adjustments have been read again after the start (see RefreshAdjustmentsOnce): the row is another height after.
        private bool _rowLockAllowed;

        private void LockRowHeight()
        {
            if (!_rowLockAllowed || !IconOnly || FindItemsPanel(TasksList) is not System.Windows.Controls.WrapPanel panel)
            {
                return;
            }

            if (!double.IsNaN(panel.ItemHeight) && (Math.Abs(_rowHeightKey - ActualHeight) > 0.5 || !PlausibleTabHeight(panel.ItemHeight)))
            {
                // The bar was made another height (a theme, a DPI): measured again. So is a height that is a fraction of what a row is (see below).
                panel.ClearValue(System.Windows.Controls.WrapPanel.ItemHeightProperty);
            }

            if (!double.IsNaN(panel.ItemHeight))
            {
                return;
            }

            for (int i = 0; i < TasksList.Items.Count; i++)
            {
                // (A pin measured while the bar is still being made, at the start of the PC, can be a fraction of a tab's height - 14 where it is
                // 27, the room of its icon alone - and kept as the height of the row every tab was drawn at half its height, frames and all, until
                // the bar's height changed. Only a height about the bar's room for a tab is taken.)
                if (TasksList.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement container && FindLauncherButton(container) != null && container.ActualHeight > 8 &&
                    PlausibleTabHeight(container.ActualHeight))
                {
                    // The row is as tall as the bar is (what it came to on every start of RetroBar by hand): not as tall as the pin was when it was
                    // looked at, which at the start of the PC was a pixel less on the second display (29 where the bar is 30), and every tab was
                    // that much smaller, and narrower, until RetroBar was started again.
                    panel.ItemHeight = Host != null && Host.BarHeight > 0 && Math.Abs(Host.BarHeight - container.ActualHeight) <= 3 ? Host.BarHeight : container.ActualHeight;
                    _rowHeightKey = ActualHeight;
                    return;
                }
            }
        }

        private void ApplyLauncherMargin()
        {
            // The side margins keep the slot as wide as it was; the top and bottom ones, equal and opposite, move the icon without changing the button's size.
            if (_frameWidth > 0 && _frameHeight > 0)
            {
                LauncherWidth = Math.Max(PixelStep, Math.Round(_frameWidth / PixelStep) * PixelStep + _boxDw);
                LauncherHeight = Math.Max(PixelStep, Math.Round(_frameHeight / PixelStep) * PixelStep + _boxDh);
                _launcherTop = Math.Round(_frameTop / PixelStep) * PixelStep + _boxDy;
                _launcherLeft = Math.Round(_frameLeft / PixelStep) * PixelStep + _boxDx;
                _launcherRight = _pitch - LauncherWidth - _launcherLeft;
                LauncherMargin = new Thickness(_launcherLeft, _launcherTop, _launcherRight, 0);
                // The row is as tall as a pin's slot, with or without a pin in it: the tabs stretch to the row, and when the last pin was taken by a
                // program that started (the pin becomes a tab) the row was only as tall as a tab by itself, and every tab on the second display got
                // two pixels shorter as it opened.
                // An image in the middle of its button moves by half its margin on the other side.
                LauncherIconMargin = new Thickness(Math.Max(0, 2 * _iconDx), Math.Max(0, 2 * _iconDy), Math.Max(0, -2 * _iconDx), Math.Max(0, -2 * _iconDy));
            }
            else
            {
                LauncherMargin = new Thickness(_launcherLeft, _launcherLift, _launcherRight, -_launcherLift);
                LauncherIconMargin = new Thickness();
            }
        }

        // The icon of a launcher is put at the height of the icon of a tab (the button of a launcher has its own offsets, so it sat lower): the
        // two are measured and the difference taken up in the margin, a few times at most.
        private bool _launchersAligned;
        private bool _alignPending;

        // After a correction the layout event comes several times before the new margins are in the layout: the next measure waits for it.
        private void HoldAlignment()
        {
            _alignPending = true;
            Dispatcher.BeginInvoke(new Action(() => _alignPending = false), DispatcherPriority.Loaded);
        }

        private void AlignLauncherIcons()
        {
            LockRowHeight();

            // Once, until the sizes are worked out again: a pressed launcher has its icon nudged by the theme (down and to the right), and
            // measuring that took the nudge for a place to correct, which moved all the pins up.
            if (!IconOnly || _alignChecks > 6 || _launchersAligned || _alignPending || _liftRendering)
            {
                return;
            }

            ToolbarButton launcher = null;
            TaskButton tab = null;
            FrameworkElement launcherSlot = null;
            FrameworkElement tabSlot = null;
            for (int i = 0; i < TasksList.Items.Count && (launcher == null || tab == null); i++)
            {
                if (TasksList.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement container)
                {
                    if (tab == null && FindTabButton(container) is TaskButton foundTab)
                    {
                        tab = foundTab;
                        tabSlot = container;
                    }

                    if (launcher == null && FindLauncherButton(container) is ToolbarButton foundLauncher)
                    {
                        launcher = foundLauncher;
                        launcherSlot = container;
                    }
                }
            }

            if (launcher == null || tab == null || !tab.IconOnlyImage.IsVisible || launcher.ToolbarIcon.ActualHeight <= 0 || tab.IconOnlyImage.ActualHeight <= 0 ||
                launcher.IsMouseOver || launcher.IsMouseCaptureWithin || Mouse.LeftButton == MouseButtonState.Pressed)
            {
                return;
            }

            try
            {
                // Each icon where it is in its own slot (the two are not in the same place in the row).
                Rect tabIcon = tab.IconOnlyImage.TransformToAncestor(tabSlot).TransformBounds(new Rect(0, 0, tab.IconOnlyImage.ActualWidth, tab.IconOnlyImage.ActualHeight));
                Rect launcherIcon = launcher.ToolbarIcon.TransformToAncestor(launcherSlot).TransformBounds(new Rect(0, 0, launcher.ToolbarIcon.ActualWidth, launcher.ToolbarIcon.ActualHeight));

                if (_frameWidth > 0 && _frameHeight > 0)
                {
                    // The box (the drawn frame of the button, which has its own padding and borders) is made the frame of a tab; the icon is put
                    // where a tab's icon is in its frame by the launcher itself (ToolbarButton.CenterIcon).
                    var box = launcher.LauncherButton.Template?.FindName("ButtonRightBottomBorder", launcher.LauncherButton) as FrameworkElement;
                    if (box == null || box.ActualWidth <= 0)
                    {
                        // A theme whose pin button has no such frame to measure: the pin is moved until its icon is where the tab's icon is in
                        // its own slot (the pins sat a few pixels to the left of where the tabs' icons are).
                        double iconDx = (tabIcon.Left + tabIcon.Width / 2) - (launcherIcon.Left + launcherIcon.Width / 2);
                        double iconDy = (tabIcon.Top + tabIcon.Height / 2) - (launcherIcon.Top + launcherIcon.Height / 2);
                        if (Math.Max(Math.Abs(iconDx), Math.Abs(iconDy)) >= PixelStep * 0.75)
                        {
                            _alignChecks++;
                            HoldAlignment();
                            _boxDx += Math.Round(iconDx / PixelStep) * PixelStep;
                            _boxDy += Math.Round(iconDy / PixelStep) * PixelStep;
                            ApplyLauncherMargin();
                            return;
                        }

                        _launchersAligned = true;
                        return;
                    }

                    Rect boxRect = box.TransformToAncestor(launcherSlot).TransformBounds(new Rect(0, 0, box.ActualWidth, box.ActualHeight));
                    double dl = _frameLeft - boxRect.Left, dt = _frameTop - boxRect.Top, dw = _frameWidth - boxRect.Width, dh = _frameHeight - boxRect.Height;
                    if (Math.Max(Math.Max(Math.Abs(dl), Math.Abs(dt)), Math.Max(Math.Abs(dw), Math.Abs(dh))) >= PixelStep * 0.75)
                    {
                        _alignChecks++;
                        HoldAlignment();
                        _boxDx += Math.Round(dl / PixelStep) * PixelStep;
                        _boxDy += Math.Round(dt / PixelStep) * PixelStep;
                        _boxDw += Math.Round(dw / PixelStep) * PixelStep;
                        _boxDh += Math.Round(dh / PixelStep) * PixelStep;
                        ApplyLauncherMargin();
                        return;
                    }

                    // The box is where the tab's frame is: now the picture of the icon in each pin (the middle of what is seen, as a pin places
                    // it itself) against the tab's, each in its own slot; what is left is taken up by that pin alone (the icons are not all the
                    // same picture, and one pin was a few pixels off where the next was right).
                    double dpiScale = 1 / PixelStep;
                    (double tabArtX, double tabArtY) = TaskButton.ArtCenterOffset(tab.IconOnlyImage.Source, tab.IconOnlyImage.ActualWidth * dpiScale, tab.IconOnlyImage.ActualHeight * dpiScale);
                    double tabCenterX = (tabIcon.Left + tabIcon.Width / 2) * dpiScale + tabArtX;
                    // Where the tab's icon is on the screen (device pixels), not in its slot: on the second display the slot of a pin and the slot of a
                    // tab are not always the same height (a pixel less, at the start of the PC), and compared slot by slot the pin was left a pixel
                    // off the tab's icon on the screen, some starts and not others.
                    double tabCenterY = tab.IconOnlyImage.PointToScreen(new Point(0, 0)).Y + tab.IconOnlyImage.ActualHeight * dpiScale / 2 + tabArtY;
                    bool nudged = false;
                    for (int i = 0; i < TasksList.Items.Count; i++)
                    {
                        if (TasksList.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement slot && FindLauncherButton(slot) is ToolbarButton pin &&
                            pin.ToolbarIcon.Source != null && pin.ToolbarIcon.ActualHeight > 0 && pin.ToolbarIcon.IsVisible && !pin.IsMouseOver)
                        {
                            Rect pinIcon = pin.ToolbarIcon.TransformToAncestor(slot).TransformBounds(new Rect(0, 0, pin.ToolbarIcon.ActualWidth, pin.ToolbarIcon.ActualHeight));
                            (double pinArtX, double pinArtY) = TaskButton.ArtCenterOffset(pin.ToolbarIcon.Source, pin.ToolbarIcon.ActualWidth * dpiScale, pin.ToolbarIcon.ActualHeight * dpiScale);
                            double errY = tabCenterY - (pin.ToolbarIcon.PointToScreen(new Point(0, 0)).Y + pin.ToolbarIcon.ActualHeight * dpiScale / 2 + pinArtY);

                            // Only up and down: across, the pin puts its icon where its tab puts it (the middle of the frame, whole pixels,
                            // the same rule), and a nudge added to that came and went with the layout, leaving the icon a pixel to the right of
                            // where the tab has it some of the time, which was seen as the icon jumping when the program opened.
                            if (Math.Abs(errY) >= 0.75)
                            {
                                pin.NudgeIcon(0, Math.Round(errY));
                                nudged = true;
                            }
                        }
                    }

                    if (nudged)
                    {
                        _alignChecks++;
                        HoldAlignment();
                        return;
                    }

                    _launchersAligned = true;
                    return;
                }

                double delta = (tabIcon.Top + tabIcon.Height / 2) - (launcherIcon.Top + launcherIcon.Height / 2);
                if (Math.Abs(delta) >= PixelStep * 0.75)
                {
                    _alignChecks++;
                    _launcherLift += Math.Round(delta / PixelStep) * PixelStep;
                    ApplyLauncherMargin();
                }
                else
                {
                    _launchersAligned = true;
                }
            }
            catch (InvalidOperationException)
            {
            }
        }

        private static ToolbarButton FindLauncherButton(DependencyObject parent)
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                if (child is ToolbarButton button)
                {
                    return button;
                }

                if (FindLauncherButton(child) is ToolbarButton found)
                {
                    return found;
                }
            }

            return null;
        }

        public static DependencyProperty LauncherMarginProperty = DependencyProperty.Register(nameof(LauncherMargin), typeof(Thickness), typeof(TaskList), new PropertyMetadata(new Thickness()));

        public Thickness LauncherMargin
        {
            get { return (Thickness)GetValue(LauncherMarginProperty); }
            set { SetValue(LauncherMarginProperty, value); }
        }

        // How many of the items are launchers (and not tabs).
        private int LauncherCount => _mergedItems?.Count(item => item is ManagedShell.ShellFolders.ShellFile) ?? 0;

        private DateTime _iconOnlySince = DateTime.UtcNow;

        private void IconOnlyChanged()
        {
            _iconOnlySince = DateTime.UtcNow;
            // The grip along the tabs, which the taskbar shows when it is unlocked, has nothing to move in the Windows 11 style.
            TasksGrip.Visibility = IconOnly ? Visibility.Collapsed : Visibility.Visible;
            _squareChecks = 0;
            _measureLocked = false;
            // The overlap of the tabs is theirs from the first layout: without it the row was a pixel a tab wider than it comes to be, and
            // was centered so, and the tabs moved to the right a moment after (by half of the sum of the pixels).
            double dpiStep = 1 / Math.Max(0.5, System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX);
            TabMargin = IconOnly ? new Thickness(0, 0, -dpiStep, 0) : new Thickness();
            TasksList.Margin = new Thickness();
            _slideSlack = 0;
            _alignChecks = 0;
            _launcherLift = 0;
            // What was worked out of the pins' boxes (kept: it is the same until the theme changes, see ThemeChanged) is what they are
            // made with when the style comes back, so they are not seen moving to it a moment after.
            TasksList.LayoutUpdated -= TasksList_LayoutUpdatedForSquare;
            if (IconOnly)
            {
                TasksList.LayoutUpdated += TasksList_LayoutUpdatedForSquare;
            }

            if (!IconOnly)
            {
                ClearValue(WidthProperty);
                ApplyRowHeight(double.NaN);
            }

            ScheduleGroupSync();
            ApplyPinnedMerge();
            SetTaskButtonWidth();

            // The pins' boxes as they were worked out (the size of a tab's frame), at once: the pins were made with the size their buttons have
            // by themselves, and took the right one a moment after, with their icons a pixel or two higher.
            if (IconOnly && _frameWidth > 0 && _frameHeight > 0 && _pitch > 0)
            {
                ApplyLauncherMargin();
            }
        }

        public static DependencyProperty ButtonsPerRowProperty = DependencyProperty.Register(nameof(ButtonsPerRow), typeof(int), typeof(TaskList), new PropertyMetadata(0));

        public int ButtonsPerRow
        {
            get { return (int)GetValue(ButtonsPerRowProperty); }
            set { SetValue(ButtonsPerRowProperty, value); }
        }

        // Number of columns in a full row that get one extra pixel, so the row fills the
        // taskbar exactly instead of leaving the floored remainder empty.
        public static DependencyProperty ExtraWidthCountProperty = DependencyProperty.Register(nameof(ExtraWidthCount), typeof(int), typeof(TaskList), new PropertyMetadata(0));

        public int ExtraWidthCount
        {
            get { return (int)GetValue(ExtraWidthCountProperty); }
            set { SetValue(ExtraWidthCountProperty, value); }
        }

        // The DIP size of one physical device pixel on whatever monitor this taskbar is
        // currently on (e.g. 0.8 at 125% scale, 1 at 100%). ButtonWidth is snapped to a multiple
        // of this so every button's width is exactly representable in physical pixels - without
        // that, identical buttons that all share the same non-grid-aligned DIP width (e.g. 118 at
        // 125% scale, where 118*1.25=147.5 isn't a whole pixel) can each drift the same direction
        // when WPF's layout rounding snaps them, and that drift accumulates across a whole row of
        // buttons until it's enough to wrap the last one into a row the taskbar's fixed height
        // has no room for - which looked like a tab just disappearing.
        public static DependencyProperty PixelStepProperty = DependencyProperty.Register(nameof(PixelStep), typeof(double), typeof(TaskList), new PropertyMetadata(1d));

        public double PixelStep
        {
            get { return (double)GetValue(PixelStepProperty); }
            set { SetValue(PixelStepProperty, value); }
        }

        public static DependencyProperty TasksProperty = DependencyProperty.Register(nameof(Tasks), typeof(Tasks), typeof(TaskList), new PropertyMetadata(TasksChangedCallback));

        public Tasks Tasks
        {
            get { return (Tasks)GetValue(TasksProperty); }
            set { SetValue(TasksProperty, value); }
        }

        public static DependencyProperty HostProperty = DependencyProperty.Register(nameof(Host), typeof(Taskbar), typeof(TaskList), new PropertyMetadata(TasksChangedCallback));

        public Taskbar Host
        {
            get { return (Taskbar)GetValue(HostProperty); }
            set { SetValue(HostProperty, value); }
        }

        public TaskList()
        {
            InitializeComponent();        }

        private void SetStyles()
        {
            DefaultButtonWidth = Application.Current.FindResource("TaskButtonWidth") as double? ?? 0;
            Thickness buttonMargin;

            if (Settings.Instance.Edge == AppBarEdge.Left || Settings.Instance.Edge == AppBarEdge.Right)
            {
                buttonMargin = Application.Current.FindResource("TaskButtonVerticalMargin") as Thickness? ?? new Thickness();
            }
            else
            {
                buttonMargin = Application.Current.FindResource("TaskButtonMargin") as Thickness? ?? new Thickness();
            }

            TaskButtonLeftMargin = buttonMargin.Left;
            TaskButtonRightMargin = buttonMargin.Right;
            TaskButtonTopMargin = buttonMargin.Top;
            TaskButtonBottomMargin = buttonMargin.Bottom;
        }

        // The tabs of a display start out the size they have before the monitor's adjustments have all taken (on the second display the pin was 38 high
        // and the tabs 39, and every one of them 40 once the adjustments were read again - which is what opening a program did, with the tabs of it
        // being made again): they are read again once the bar has settled.
        private bool _adjustmentsRefreshed;

        private void RefreshAdjustmentsOnce()
        {
            if (_adjustmentsRefreshed)
            {
                return;
            }

            _adjustmentsRefreshed = true;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(3000) };
            timer.Tick += (s, args) =>
            {
                timer.Stop();
                MonitorAdjustments.Refresh();
                // (The sizes that come of it are in once the layout that follows is done.)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    ApplyRowHeight(double.NaN);
                    _rowLockAllowed = true;
                }), DispatcherPriority.ApplicationIdle);

                // What the tabs measure, written to the log as the bar settles (the tabs of the second display came out a pixel or two smaller after
                // the start of the PC than when RetroBar is started on a computer at rest; the log says what was different).
                foreach (int seconds in new[] { 9, 37 })
                {
                    var again = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
                    again.Tick += (s2, a2) =>
                    {
                        again.Stop();
                        LogTabSizes();
                    };
                    again.Start();
                }
            };
            timer.Start();
        }

        private void LogTabSizes()
        {
            try
            {
                var row = FindItemsPanel(TasksList) as System.Windows.Controls.WrapPanel;
                string tabs = "";
                for (int i = 0; i < TasksList.Items.Count && i < 3; i++)
                {
                    if (TasksList.ItemContainerGenerator.ContainerFromIndex(i) is DependencyObject container && FindTabButton(container) is TaskButton tab)
                    {
                        var frame = tab.AppButton.Template?.FindName("ButtonOuterBottomBorder", tab.AppButton) as FrameworkElement;
                        tabs += $" [{tab.AppButton.ActualWidth:F1}x{tab.AppButton.ActualHeight:F1} margin {tab.AppButton.Margin.Left:F1},{tab.AppButton.Margin.Top:F1},{tab.AppButton.Margin.Right:F1},{tab.AppButton.Margin.Bottom:F1} frame {frame?.ActualWidth:F1}x{frame?.ActualHeight:F1} tag {Utilities.MonitorOffset.GetTag(tab.AppButton)}]";
                    }
                }

                ManagedShell.Common.Logging.ShellLogger.Info(
                    $"TaskList sizes ({Host?.Screen?.DeviceName}, {(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalSeconds:F0}s after the start): " +
                    $"list {ActualWidth:F1}x{ActualHeight:F1}, bar {Host?.BarHeight:F1}, row item height {row?.ItemHeight:F1}, measured frame {_frameWidth:F1}x{_frameHeight:F1} locked {_measureLocked}, ButtonWidth {ButtonWidth:F1}, LauncherHeight {LauncherHeight:F1}, tabs{tabs}");
            }
            catch (Exception ex) when (ex is InvalidOperationException or NullReferenceException)
            {
            }
        }

        private void TaskList_OnLoaded(object sender, RoutedEventArgs e)
        {
            RefreshAdjustmentsOnce();
            SetStyles();
            SetTasksCollection();
            HookHoverLift();
        }

        private void SetTasksCollection()
        {
            if (!isLoaded && Tasks != null && Host != null)
            {
                taskbarItems = Tasks.CreateGroupedWindowsCollection();
                if (taskbarItems != null)
                {
                    // Tabs start out with the pinned programs' first, in the order of the pins (see TaskOpenOrderComparer).
                    if (taskbarItems is ListCollectionView listView && listView.SourceCollection is ObservableCollection<ApplicationWindow> source)
                    {
                        startupSortSource = source;
                        ScheduleStartupSort();
                    }

                    taskbarItems.CollectionChanged += GroupedWindows_CollectionChanged;
                    taskbarItems.Filter = Tasks_Filter;

                    if (startupSortSource != null)
                    {
                        startupSortSource.CollectionChanged += SourceWindows_CollectionChanged;
                    }
                }

                TasksList.ItemsSource = taskbarItems;

                // Drag-to-rearrange: see TaskListDropHandler (and, in the Windows 11 style, TaskList.Pinned.cs, which replaces it).
                GongSolutions.Wpf.DragDrop.DragDrop.SetDropHandler(TasksList, new TaskListDropHandler(TasksList));
                ApplyPinnedMerge();

                Settings.Instance.PropertyChanged += Settings_PropertyChanged;
                MonitorAdjustments.Changed += MonitorAdjustments_Changed;
                Host.hotkeyManager.TaskbarHotkeyPressed += TaskList_TaskbarHotkeyPressed;

                isLoaded = true;
            }
        }

        private static void TasksChangedCallback(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        {
            if (sender is TaskList taskList && e.OldValue == null && e.NewValue != null)
            {
                taskList.SetTasksCollection();
            }
        }

        // A theme has other margins, frames and icon places: what was measured of the tabs, and the corrections made to the pins and the icons
        // for it, are dropped and worked out again once the new theme is in.
        private void ThemeChanged()
        {
            _lastTabMeasure = null;
            _measureLocked = false;
            _frameShift = _frameLeft = _frameTop = _frameWidth = _frameHeight = 0;
            _boxDx = _boxDy = _boxDw = _boxDh = _iconDx = _iconDy = _iconTargetDx = _iconTargetDy = 0;
            _launcherLift = 0;
            _launchersAligned = false;
            _alignChecks = 0;
            _squareChecks = 0;
            SetStyles();
            if (IconOnly)
            {
                // The button of a pin is the one of the new theme, whose size is the tag's, until it is measured against a tab again.
                LauncherHeight = double.NaN;
                Dispatcher.BeginInvoke(new Action(SetTaskButtonWidth), DispatcherPriority.Loaded);
            }
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Settings.Theme))
            {
                Dispatcher.BeginInvoke(new Action(ThemeChanged), DispatcherPriority.Loaded);
            }
            else if (e.PropertyName == nameof(Settings.GroupTaskWindows))
            {
                ScheduleGroupSync();
            }
            else if (e.PropertyName == nameof(Settings.QuickLaunchOrder) || e.PropertyName == nameof(Settings.TaskOrder) || e.PropertyName == nameof(Settings.QuickLaunchPath))
            {
                if (_mergedItems != null)
                {
                    Dispatcher.BeginInvoke(new Action(RebuildMerged));
                }
            }
            else if (e.PropertyName == nameof(Settings.MultiMonMode))
            {
                taskbarItems?.Refresh();
            }
            else if (e.PropertyName == nameof(Settings.ShowMultiMon))
            {
                if (Settings.Instance.MultiMonMode != MultiMonOption.AllTaskbars)
                {
                    taskbarItems?.Refresh();
                }
            }
        }
        private void TaskList_TaskbarHotkeyPressed(object sender, HotkeyManager.TaskbarHotkeyEventArgs e)
        {
            if (Settings.Instance.WinNumHotkeysAction == WinNumHotkeysOption.SwitchTasks && Host.Screen.Primary)
            {
                try
                {
                    bool exists = taskbarItems.MoveCurrentToPosition(e.index);

                    if (exists)
                    {
                        ApplicationWindow window = taskbarItems.CurrentItem as ApplicationWindow;

                        if (e.isShiftPressed)
                        {
                            // Open new instance when Shift is pressed
                            ShellHelper.StartProcess(window.IsUWP ? "appx:" + window.AppUserModelID : window.WinFileName);
                        }
                        else
                        {
                            // Normal behavior - switch to existing window
                            if (window.State == ApplicationWindow.WindowState.Active && window.CanMinimize)
                            {
                                window.Minimize();
                            }
                            else
                            {
                                window.BringToFront();
                            }
                        }
                    }

                }
                catch (ArgumentOutOfRangeException) { }
            }
        }

        /// <summary>
        /// Raised when the set of windows combined under each tab may have changed (a window opened or
        /// closed, or the setting was switched), so the tabs can refresh their counts and previews.
        /// </summary>
        public event EventHandler GroupsChanged;

        /// <summary>
        /// The windows that share this window's tab, in tab order (the window itself first). Just the
        /// window, unless Settings.GroupTaskWindows is on.
        /// </summary>
        public List<ApplicationWindow> GetGroupWindows(ApplicationWindow window)
        {
            var group = new List<ApplicationWindow>();

            if (window != null && CombinesWindows && startupSortSource != null)
            {
                string app = TaskOpenOrderComparer.AppKey(window);

                foreach (ApplicationWindow other in startupSortSource)
                {
                    if (TaskOpenOrderComparer.AppKey(other) == app && PassesBaseFilter(other))
                    {
                        group.Add(other);
                    }
                }
            }

            if (window != null && !group.Contains(window))
            {
                group.Insert(0, window);
            }

            return group;
        }

        // The tab is shown for the first window of each app, in list order, and the rest are hidden behind it.
        private bool IsShownWindow(ApplicationWindow window)
        {
            if (!PassesBaseFilter(window))
            {
                return false;
            }

            if (!CombinesWindows || startupSortSource == null)
            {
                return true;
            }

            string app = TaskOpenOrderComparer.AppKey(window);

            foreach (ApplicationWindow other in startupSortSource)
            {
                if (ReferenceEquals(other, window))
                {
                    return true;
                }

                if (TaskOpenOrderComparer.AppKey(other) == app && PassesBaseFilter(other))
                {
                    return false;
                }
            }

            return true;
        }

        private void TasksList_LayoutUpdatedForSquare(object sender, EventArgs e) => CheckSquare();

        private bool groupSyncPending;

        private void SourceWindows_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            // A window of a program that already has a tab (the combined tab shows one window of an app) raises nothing on the view, so
            // nothing sorted it: it stayed where the list had added it, on the right, and the tab that took over from the window
            // that closed (Discord's loading window, then its main window) came up there instead of in its pin's place.
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add)
            {
                ScheduleStartupSort();
                Dispatcher.BeginInvoke(new Action(() => TaskOpenOrderComparer.SortSource(startupSortSource)), DispatcherPriority.Normal);
            }

            ScheduleGroupSync();
        }

        // The view only filters an item as it is added, so when a window closes (or the setting changes)
        // the window that should now be shown for its app has to be re-checked by hand. Re-checking just
        // those items keeps the other tabs as they are; refreshing the whole view would recreate them all.
        private void ScheduleGroupSync()
        {
            if (groupSyncPending)
            {
                return;
            }

            groupSyncPending = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                groupSyncPending = false;
                SyncGroupMembership();
                GroupsChanged?.Invoke(this, EventArgs.Empty);
            }), DispatcherPriority.Background);
        }

        private void SyncGroupMembership()
        {
            if (taskbarItems == null || startupSortSource == null || taskbarItems is not IEditableCollectionView editable)
            {
                return;
            }

            foreach (ApplicationWindow window in startupSortSource.ToArray())
            {
                if (Tasks_Filter(window) == taskbarItems.Contains(window))
                {
                    continue;
                }

                try
                {
                    if (!taskbarItems.Contains(window))
                    {
                        // A window that was held back (another window of its app had the tab) and now has to be shown: the view cannot take
                        // it by an edit (CommitEdit throws, and refreshing the whole view after that rebuilt every tab). Taken out of the
                        // list and put back at the same place, it comes to the view as a new item, which the filter now lets in.
                        int index = startupSortSource.IndexOf(window);
                        startupSortSource.RemoveAt(index);
                        startupSortSource.Insert(index, window);
                    }
                    else
                    {
                        editable.EditItem(window);
                        editable.CommitEdit();
                    }
                }
                catch (Exception)
                {
                    taskbarItems.Refresh();
                    return;
                }
            }
        }

        private bool Tasks_Filter(object obj)
        {
            return obj is not ApplicationWindow window || IsShownWindow(window);
        }

        private bool PassesBaseFilter(ApplicationWindow window)
        {
            if (window != null)
            {
                if (!window.ShowInTaskbar)
                {
                    return false;
                }

                if (!Settings.Instance.ShowMultiMon || Settings.Instance.MultiMonMode == MultiMonOption.AllTaskbars)
                {
                    return true;
                }

                if (Settings.Instance.MultiMonMode == MultiMonOption.SameAsWindowAndPrimary && Host.Screen.Primary)
                {
                    return true;
                }

                IntPtr hMonitor = window.HMonitor;
                if (Host.Screen.Primary && !Host.windowManager.IsValidHMonitor(hMonitor))
                {
                    return true;
                }

                if (hMonitor != Host.Screen.HMonitor)
                {
                    return false;
                }
            }

            return true;
        }

        private void TaskList_OnUnloaded(object sender, RoutedEventArgs e)
        {
            // The list of tabs and pins is made again when the list is loaded again (the Windows 11 style moves it, and changing the style
            // back and forth unloads and loads it): a merged list kept from before was not subscribed to the new view of the windows, and
            // showed a tab only after a pin changed - the program open had no tab, and closed it had.
            ReleasePinnedMerge();
            UnhookHoverLift();

            if (taskbarItems != null)
            {
                taskbarItems.CollectionChanged -= GroupedWindows_CollectionChanged;
                taskbarItems.Filter = null;

                if (startupSortSource != null)
                {
                    startupSortSource.CollectionChanged -= SourceWindows_CollectionChanged;
                }
            }

            if (Host != null)
            {
                Host.hotkeyManager.TaskbarHotkeyPressed -= TaskList_TaskbarHotkeyPressed;
            }

            MonitorAdjustments.Changed -= MonitorAdjustments_Changed;
            Settings.Instance.PropertyChanged -= Settings_PropertyChanged;

            isLoaded = false;
        }

        // The windows that have just come into the list. A tab of the Windows 11 style is also made again when it is moved (a pinned program
        // that starts goes from the end of the list to the place of its pin, and the tabs after it are made again): only a window that is
        // new comes in with the opening animation.
        private readonly Dictionary<ApplicationWindow, DateTime> _openedAt = new();

        // For a while after RetroBar starts (at the logon, with the windows of what starts with the PC coming up one after the other, on a
        // machine that is busy) every window is new: none of them comes in with the opening animation, which then showed the tabs half
        // grown for seconds.
        // Nothing slides or grows while the windows of a log-on are coming in (they take the first minute, and every tab would have moved in
        // front of the user): only then. RetroBar started again by hand on a computer that has been on for a while has its animations after a
        // few seconds, not after a minute.
        // A program the user starts from a pin is not one of the windows of the log-on, however soon after the start it is: its tab comes in with
        // the animations (it never had them in the first minute after the PC was started, which is when it is most often opened).
        internal static DateTime UserLaunchedUtc = DateTime.MinValue;

        private static bool InStartup =>
            DateTime.UtcNow - UserLaunchedUtc > TimeSpan.FromSeconds(120) &&
            DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime < (TimeSpan.FromMilliseconds(Environment.TickCount64) < TimeSpan.FromMinutes(10) ? TimeSpan.FromSeconds(60) : TimeSpan.FromSeconds(8));

        // The glass frame of each open tab as it was last drawn (where it is in the list, and its picture), kept so that it can be faded away
        // when the tab's window closes: the tab goes with the window, and the frame went all at once.
        private readonly System.Collections.Generic.Dictionary<ApplicationWindow, FrameGhost.Snapshot> _frameSnapshots = new();

        internal ItemsControl ListElement => TasksList;

        internal void RememberFrame(ApplicationWindow window, NineSlice slice)
        {
            FrameGhost.Snapshot snapshot = FrameGhost.Take(slice, TasksList);
            // (Not while the tab is still growing in: a window that opens and closes in a moment left the ghost of a frame a pixel or two wide, which
            // faded as a bright line at the end of the list.)
            if (window != null && snapshot != null && snapshot.Bounds.Width >= slice.ActualWidth * 0.9)
            {
                _frameSnapshots[window] = snapshot;
            }
        }

        /// <summary>For the glass a tab comes up with: a window added a while ago still counts (a program that starts slowly, or a computer that
        /// is busy, builds the tab's button some seconds after the window is added, and the glass was not seen at all).</summary>
        public bool JustOpenedForGlass(ApplicationWindow window) =>
            window != null && !InStartup && _openedAt.TryGetValue(window, out DateTime at) && DateTime.UtcNow - at < TimeSpan.FromSeconds(6);

        public bool JustOpened(ApplicationWindow window) =>
            window != null && !InStartup && _openedAt.TryGetValue(window, out DateTime at) && DateTime.UtcNow - at < TimeSpan.FromSeconds(2);

        private void GroupedWindows_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            // (Not for a pinned program that closes: its pin takes its place, nothing is left to slide into, and the room made for the slide
            // moved all the tabs by a little, for a moment, on a display where the list is not measured exactly.)
            if (IconOnly && e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove && !InStartup &&
                Settings.Instance.SlideTaskbarButtons && DateTime.UtcNow > TaskButton.SuppressSlideInUntilUtc &&
                !(e.OldItems != null && e.OldItems.OfType<ApplicationWindow>().Any() &&
                  e.OldItems.OfType<ApplicationWindow>().All(w => PinnedApps.IndexOf(w, PinnedApps.Get()) >= 0)))
            {
                BeginSlideSlack();
            }

            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add && e.NewItems != null)
            {
                DateTime now = DateTime.UtcNow;
                foreach (ApplicationWindow old in _openedAt.Where(p => now - p.Value > TimeSpan.FromSeconds(10)).Select(p => p.Key).ToList())
                {
                    _openedAt.Remove(old);
                }

                foreach (ApplicationWindow added in e.NewItems.OfType<ApplicationWindow>())
                {
                    _openedAt[added] = now;
                }
            }

            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove && e.OldItems != null)
            {
                foreach (ApplicationWindow gone in e.OldItems.OfType<ApplicationWindow>())
                {
                    if (_frameSnapshots.TryGetValue(gone, out FrameGhost.Snapshot snapshot))
                    {
                        _frameSnapshots.Remove(gone);
                        // (Not at the start, nor for a tab that is only moved by a drag and drop.)
                        if (IconOnly && !InStartup && DateTime.UtcNow > TaskButton.SuppressSlideInUntilUtc)
                        {
                            FrameGhost.Fade(TasksList, snapshot, TimeSpan.FromMilliseconds(150));
                        }

                    }
                }
            }

            SetTaskButtonWidth();

            // A tab that closes: the ones after it slide left into the gap (their containers are still where they were
            // until the layout pass that follows). A tab removed by a drag-and-drop slides on its own (TaskListDropHandler).
            // In the Windows 11 style the tabs are centered, so one that opens moves the others too (they slide as the list is made, and the
            // new one comes in as it appears); in the classic style the new tab grows from nothing and pushes the others (TaskButton.Animate).
            if ((e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove ||
                 (IconOnly && e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add)) && !InStartup &&
                Settings.Instance.SlideTaskbarButtons && Host?.Orientation == Orientation.Horizontal &&
                DateTime.UtcNow > TaskButton.SuppressSlideInUntilUtc)
            {
                ItemSlideAnimation.Play(TasksList, ItemSlideAnimation.Capture(TasksList));
            }

            // Windows trickle in while RetroBar is starting, and new ones appear later: the pinned programs' go in the order of the pins,
            // the others on the right.
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add)
            {
                ScheduleStartupSort();

                // A window goes to its place at once (before the next frame is drawn), instead of showing up on the right and
                // jumping there when the debounce above ends.
                Dispatcher.BeginInvoke(new Action(() => TaskOpenOrderComparer.SortSource(startupSortSource)), DispatcherPriority.Normal);
            }
        }

        private ObservableCollection<ApplicationWindow> startupSortSource;
        private DispatcherTimer startupSortTimer;

        // Debounced: sorts 600ms after the last window was added.
        private void ScheduleStartupSort()
        {
            if (startupSortSource == null)
            {
                return;
            }

            if (startupSortTimer == null)
            {
                startupSortTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                startupSortTimer.Tick += (s, args) =>
                {
                    startupSortTimer.Stop();
                    TaskOpenOrderComparer.SortSource(startupSortSource);
                };
            }

            startupSortTimer.Stop();
            startupSortTimer.Start();
        }

        private void TaskList_OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            SetTaskButtonWidth();
        }

        // The monitor's TabWidthAdjustment is part of the tabs' width (this is on the file watcher's thread).
        private void MonitorAdjustments_Changed(object sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _measureLocked = false;
                _squareChecks = 0;
                // The adjustments may have changed the height of the row: it is measured again.
                ApplyRowHeight(double.NaN);
                SetTaskButtonWidth();
            }));
        }

        private int _alignedForCount = -1;
        private DispatcherTimer _recheckPinsTimer;

        private void RecheckPinsTimer_Tick(object sender, EventArgs e)
        {
            _recheckPinsTimer.Stop();
            _launchersAligned = false;
            _alignChecks = 0;
        }

        private void SetTaskButtonWidth()
        {
            if (Host is null)
                return; // The state is trashed, but presumably it's just a transition

            // While a tab is carried nothing about the row is worked out again - a number that grows a digit beside it (the network speed, the
            // temperature) changes the room the tabs have and, with it, their width and margin, which moved the tabs under the carried one. It is
            // worked out again once the tab has settled (see LiveTabDrag.MarginsReleased).
            if (_liveDrag?.HoldsListMargin == true)
                return;

            if (Settings.Instance.Edge == AppBarEdge.Left || Settings.Instance.Edge == AppBarEdge.Right)
            {
                ExtraWidthCount = 0;
                ButtonWidth = ActualWidth;
                SetScrollable(true); // while technically not always scrollable, we don't run into DPI-specific issues with it enabled while vertical
                return;
            }

            double height = ActualHeight;
            int rows = Host.Rows;

            int taskCount = TasksList.Items.Count;
            TasksList.AlternationCount = taskCount; // keep in sync for correct AlternationIndex

            // A pin that has just been made (a program closed) is looked at again once its layout is done, for where its icon is.
            if (taskCount != _alignedForCount)
            {
                _alignedForCount = taskCount;
                _recheckPinsTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
                _recheckPinsTimer.Stop();
                _recheckPinsTimer.Tick -= RecheckPinsTimer_Tick;
                _recheckPinsTimer.Tick += RecheckPinsTimer_Tick;
                _recheckPinsTimer.Start();
            }

            double dpiScale = System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX;
            PixelStep = dpiScale > 0 ? 1.0 / dpiScale : 1.0;

            if (IconOnly && Settings.Instance.Edge != AppBarEdge.Left && Settings.Instance.Edge != AppBarEdge.Right)
            {
                // One row of small tabs: the height of the taskbar wide, or narrower if they do not all fit.
                ButtonsPerRow = Math.Max(1, taskCount);
                ExtraWidthCount = 0;
                // The button itself (inside the margins the theme gives it) is a square: as wide as it is tall. What a tab's button measures
                // is the truth (its style may have margins and borders of its own), so it is measured; before there is a tab, from the margins.
                // When the taskbar starts its window is as tall as the screen for a moment, and so is this list: never a tab taller than the bar
                // is (they came out as wide as the screen was tall, until the bar was placed, and some stayed so).
                double barHeight = Host.BarHeight > 0 ? Math.Min(ActualHeight, Host.BarHeight) : ActualHeight;
                double side = Math.Max(16, barHeight - TaskButtonTopMargin - TaskButtonBottomMargin);
                double overhead = TaskButtonLeftMargin + TaskButtonRightMargin;
                if (MeasureTabButton() is (double buttonWidth, double buttonHeight, double slotWidth) && buttonHeight > 8 && buttonHeight <= barHeight + PixelStep)
                {
                    side = buttonHeight;
                    overhead = slotWidth - buttonWidth;
                }

                double iconWidth = Math.Round((side + overhead + TabExtraWidth) / PixelStep) * PixelStep;
                if (Math.Abs(iconWidth - _loggedTabWidth) > PixelStep)
                {
                    _loggedTabWidth = iconWidth;
                    ManagedShell.Common.Logging.ShellLogger.Info($"TaskList: tabs {iconWidth:F1} wide (side {side:F1}, overhead {overhead:F1}, list {ActualWidth:F0}x{ActualHeight:F1}, {taskCount} tabs, room {AvailableWidth:F0})");
                }

                // What a tab takes in the row: its width less the pixel it overlaps the next by.
                double pitch = iconWidth - PixelStep;
                double room = AvailableWidth > 0 ? AvailableWidth : pitch * ButtonsPerRow;
                int launchers = Math.Min(LauncherCount, ButtonsPerRow);
                if (pitch * ButtonsPerRow > room)
                {
                    pitch = Math.Max(PixelStep, Math.Floor(room / Math.Max(1, ButtonsPerRow) / PixelStep) * PixelStep);
                    iconWidth = pitch + PixelStep;
                }

                TabMargin = new Thickness(0, 0, -PixelStep, 0);
                // The pins are lined up with the tabs again only when the size of the tabs has changed: after every opening or closing they were,
                // from whichever pin was first at that moment (one that had just been made, with its layout half done), which moved the box of all
                // of them by a pixel and back, and their icons with it.
                bool pitchChanged = Math.Abs(_pitch - pitch) > 0.01;
                _pitch = pitch;
                if (pitchChanged)
                {
                    _launchersAligned = false;
                    _alignChecks = 0;
                }

                // What the list has beside its tabs is measured with the margin they had (the slack of the slide that is ending is still in the
                // list's size until the next layout), not the one they are given now.
                double slackBefore = TasksList.Margin.Left + TasksList.Margin.Right;

                // While a tab is carried the list is as wide as the room it has (the tabs stay where they are, in the middle of it), so the tab can be
                // taken as far as the room goes at each side; the list cuts what is drawn outside it.
                double slack = _slideSlack;
                if (_dragRoom && AvailableWidth > 0)
                {
                    double besideNow = ActualWidth > 0 && TasksList.ActualWidth > 0 ? Math.Max(0, ActualWidth - TasksList.ActualWidth - slackBefore) : 6;
                    double content = pitch * ButtonsPerRow + besideNow + 2 * PixelStep;
                    slack = Math.Max(slack, Math.Max(0, Math.Floor((AvailableWidth - content) / 2 / PixelStep - 1) * PixelStep));
                }

                // (Not while a tab is carried: the margin is the carry's then, and the tabs, which stay where they are in the middle of the room it
                // makes, went to its left edge when this put it back to what it works out; it is worked out again when the carry has put its own back.)
                if (_liveDrag?.HoldsListMargin != true)
                {
                    TasksList.Margin = new Thickness(slack, 0, slack, 0);
                }

                // A pinned program that is not running takes the room of a tab, so the row does not change size when it starts (and the pins
                // are no closer together than the tabs are). Its button keeps the width its icon needs, with margins to make up the slot and
                // to put the icon in the middle of the frame a tab has in the same place.
                double launcherWidth = pitch;
                if (_frameWidth > 0 && _frameHeight > 0)
                {
                    // Once there is a tab to measure, the button of a pin is as big as the frame of a tab, in the same place in its slot, so
                    // it can be hovered and pressed all over the frame a tab has (see ApplyLauncherMargin and AlignLauncherIcons).
                }
                else
                {
                    double launcherButton = Math.Round(LauncherButtonWidth / PixelStep) * PixelStep;
                    // (A tab's frame is in the middle of the width it has, which reaches a pixel past its place in the row.)
                    _launcherShift = Math.Round((_frameShift + PixelStep) / PixelStep) * PixelStep;
                    _launcherLeft = Math.Round((launcherWidth - launcherButton + _launcherShift) / 2 / PixelStep) * PixelStep;
                    _launcherRight = launcherWidth - launcherButton - _launcherLeft;
                    _launcherTop = 0;
                    LauncherWidth = launcherButton;
                    LauncherHeight = double.NaN;
                }

                ApplyLauncherMargin();

                ButtonWidth = iconWidth;
                // Over what they need by what the list has beside its tabs (the grip at its left): the row wraps, and its last tab is out of
                // sight, when it is short.
                double beside = ActualWidth > 0 && TasksList.ActualWidth > 0 ? Math.Max(0, ActualWidth - TasksList.ActualWidth - slackBefore) : 6;
                Width = pitch * ButtonsPerRow + beside + 2 * PixelStep + 2 * slack;
                SetScrollable(false);
                return;
            }

            double margin = TaskButtonLeftMargin + TaskButtonRightMargin;
            ButtonsPerRow = Math.Max(1, (int)Math.Ceiling((double)taskCount / rows));
            double maxWidth = TasksList.ActualWidth / ButtonsPerRow;
            double defaultWidth = DefaultButtonWidth + margin;

            if (maxWidth > defaultWidth)
            {
                // Room to spare: keep the default width (snapped to a multiple of PixelStep, same
                // reasoning as the shrink-to-fit branch below) and leave the trailing gap. Without
                // this snap, defaultWidth's own fractional-PixelStep remainder (e.g. 123 DIPs at
                // 125% scale, where 123/0.8 = 153.75 isn't a whole number of physical pixels)
                // accumulates identically across every button's slot, drifting a little further
                // off the physical pixel grid each time until it crosses a whole device pixel -
                // at which point WPF's per-element layout rounding snaps that one button's edge
                // the other way, showing up as an inconsistent (sometimes 1px narrower) gap on a
                // non-100%-scale monitor.
                ExtraWidthCount = 0;
                ButtonWidth = Math.Round(defaultWidth / PixelStep) * PixelStep;
                SetScrollable(false);
            }
            else
            {
                // Shrink every button to fit exactly ButtonsPerRow columns x rows rows - even
                // below the "MinButtonWidth" design target, if there are enough windows open to
                // force it - so a button is always visible (if cramped) instead of disappearing.
                // This used to special-case going below that minimum by setting ButtonWidth to a
                // fixed defaultWidth/2, decoupled from ButtonsPerRow/maxWidth entirely; that let
                // the WrapPanel wrap into more rows than the taskbar's fixed height (from
                // Host.Rows) could show, and the scroll viewer's tiny paging buttons didn't
                // reliably surface the overflow - tabs past that point just vanished.
                //
                // ButtonWidth is snapped down to a multiple of PixelStep (not just floored to a
                // whole DIP) so it's exactly representable in physical pixels on this monitor -
                // otherwise every button sharing the same non-grid-aligned width can drift the
                // same direction under layout rounding, and that drift accumulates across a row
                // until it's enough to push the last button into an unplanned extra row on a
                // non-100%-scale monitor. The "extra 1 DIP" per-column bonus becomes "extra one
                // PixelStep" for the same reason (see TaskButtonWidthConverter).
                double baseWidth = Math.Floor(maxWidth / PixelStep) * PixelStep;
                ButtonWidth = baseWidth;
                double totalGridSafeWidth = Math.Floor(TasksList.ActualWidth / PixelStep) * PixelStep;
                ExtraWidthCount = Math.Max(0, (int)Math.Round((totalGridSafeWidth - baseWidth * ButtonsPerRow) / PixelStep));
                SetScrollable(false);
            }
        }

        private void SetScrollable(bool canScroll)
        {
            if (canScroll == isScrollable) return;

            if (canScroll)
            {
                TasksScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            }
            else
            {
                TasksScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            }

            isScrollable = canScroll;
        }

        private void TasksScrollViewer_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            if (!isScrollable && Settings.Instance.TaskWheelAction == TaskWheelActionOption.DoNothing)
            {
                e.Handled = true;
            }
        }
    }
}