using ManagedShell.Common.Logging;
using RetroBar.Utilities;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace RetroBar.Controls
{
    // The icons of the tabs and pinned programs rise as the mouse comes near them, like the macOS dock (after the Windhawk mod "Taskbar Dock
    // Animation"): the icon under the mouse the most, those next to it less, with a cosine falloff over the distance along the bar; the
    // rise is smoothed from frame to frame. Only the icons move (the glass of the tab stays where it is).
    public partial class TaskList
    {
        // How far (DIPs) from the mouse, along the bar, an icon is still raised.
        private const double LiftRadius = 30;
        private const double LiftRate = 16; // per second: how fast the rise follows its target

        private bool _liftHooked;
        private bool _liftRendering;
        private double _liftMouseX = double.NaN;
        private readonly Dictionary<FrameworkElement, double> _liftTargets = new Dictionary<FrameworkElement, double>();
        private readonly Dictionary<FrameworkElement, double> _liftCurrent = new Dictionary<FrameworkElement, double>();
        private readonly Stopwatch _liftClock = new Stopwatch();
        private TimeSpan _liftLast;

        private void HookHoverLift()
        {
            if (_liftHooked)
            {
                return;
            }

            _liftHooked = true;
            PreviewMouseMove += HoverLift_OnMouseMove;
            MouseLeave += HoverLift_OnMouseLeave;
            Settings.Instance.PropertyChanged += HoverLift_OnSettingChanged;
        }

        private void UnhookHoverLift()
        {
            if (!_liftHooked)
            {
                return;
            }

            _liftHooked = false;
            PreviewMouseMove -= HoverLift_OnMouseMove;
            MouseLeave -= HoverLift_OnMouseLeave;
            Settings.Instance.PropertyChanged -= HoverLift_OnSettingChanged;
            StopLiftRendering();
            foreach (FrameworkElement element in new List<FrameworkElement>(_liftCurrent.Keys))
            {
                SetLift(element, 0);
            }

            _liftCurrent.Clear();
            _liftTargets.Clear();
        }

        private void HoverLift_OnSettingChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Settings.TabHoverLift))
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _liftMouseX = double.NaN;
                    UpdateLiftTargets();
                }));
            }
        }

        private void HoverLift_OnMouseMove(object sender, MouseEventArgs e)
        {
            _liftMouseX = e.GetPosition(this).X;
            UpdateLiftTargets();
        }

        private void HoverLift_OnMouseLeave(object sender, MouseEventArgs e)
        {
            _liftMouseX = double.NaN;
            UpdateLiftTargets();
        }

        private void UpdateLiftTargets()
        {
            // A tab being dragged is not raised, and nothing is while a mouse button is held down anywhere else on the list.
            bool active = Settings.Instance.TabHoverLift && !double.IsNaN(_liftMouseX) && Mouse.LeftButton != MouseButtonState.Pressed;

            _liftTargets.Clear();
            for (int i = 0; i < TasksList.Items.Count; i++)
            {
                if (TasksList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement container)
                {
                    continue;
                }

                FrameworkElement target = (FindTabButton(container) as FrameworkElement) ?? FindLauncherButton(container);
                if (target == null)
                {
                    continue;
                }

                double factor = 0;
                if (active && target.IsVisible && target.ActualWidth > 0)
                {
                    try
                    {
                        double center = target.TransformToAncestor(this).Transform(new Point(target.ActualWidth / 2, 0)).X;
                        double distance = Math.Abs(_liftMouseX - center);
                        if (distance < LiftRadius)
                        {
                            factor = (Math.Cos(distance / LiftRadius * Math.PI) + 1) / 2;
                        }
                    }
                    catch (InvalidOperationException)
                    {
                        // Not in the same visual tree (yet).
                    }
                }

                _liftTargets[target] = factor;
                if (!_liftCurrent.ContainsKey(target))
                {
                    _liftCurrent[target] = 0;
                }
            }

            if (!_liftRendering)
            {
                bool anything = false;
                foreach (var pair in _liftTargets)
                {
                    if (pair.Value > 0.001 || _liftCurrent[pair.Key] > 0.001)
                    {
                        anything = true;
                        break;
                    }
                }

                if (anything)
                {
                    _liftLast = TimeSpan.Zero;
                    _liftClock.Restart();
                    _liftRendering = true;
                    CompositionTarget.Rendering += HoverLift_OnRendering;
                }
            }
        }

        private void StopLiftRendering()
        {
            if (_liftRendering)
            {
                _liftRendering = false;
                CompositionTarget.Rendering -= HoverLift_OnRendering;
                _liftClock.Stop();
            }
        }

        private void HoverLift_OnRendering(object sender, EventArgs e)
        {
            TimeSpan now = _liftClock.Elapsed;
            double dt = Math.Min(0.05, (now - _liftLast).TotalSeconds);
            _liftLast = now;
            if (dt <= 0)
            {
                return;
            }

            double alpha = 1 - Math.Exp(-LiftRate * dt);
            bool moving = false;

            foreach (FrameworkElement element in new List<FrameworkElement>(_liftCurrent.Keys))
            {
                double target = _liftTargets.TryGetValue(element, out double t) ? t : 0;
                double current = _liftCurrent[element];
                current += (target - current) * alpha;
                if (Math.Abs(target - current) < 0.004)
                {
                    current = target;
                }
                else
                {
                    moving = true;
                }

                _liftCurrent[element] = current;
                SetLift(element, current);
                if (current == 0 && !_liftTargets.ContainsKey(element))
                {
                    _liftCurrent.Remove(element);
                }
            }

            if (!moving)
            {
                StopLiftRendering();
            }
        }

        private static void SetLift(FrameworkElement element, double factor)
        {
            try
            {
                if (element is TaskButton tab)
                {
                    tab.SetIconLift(factor);
                }
                else if (element is ToolbarButton launcher)
                {
                    launcher.SetIconLift(factor);
                }
            }
            catch (Exception ex)
            {
                ShellLogger.Debug("TaskList: icon lift: " + ex.Message);
            }
        }
    }
}
