using RetroBar.Utilities;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.Devices.Radios;

namespace RetroBar.Controls
{
    /// <summary>
    /// The quick settings, above the clock's calendar: tiles for the Wi-Fi, the Bluetooth and the airplane mode (the push buttons of the visual
    /// style, pressed while on, as in Windows 11) with an arrow beside the first two for a menu, and the brightness and the volume as sliders (the
    /// volume has an arrow for the sound outputs). What it shows is read when it comes into view (the flyout opening) and every two seconds while
    /// it is there.
    /// </summary>
    public partial class QuickSettingsPanel : UserControl
    {
        /// <summary>True while one of the panel's menus is open: a click on it is not a click outside the flyout (see Clock.Flyout.cs).</summary>
        public static bool MenuOpen { get; private set; }

        private DispatcherTimer _timer;
        private DispatcherTimer _brightnessTimer;
        private bool _updatingBrightness;
        private RadioSwitches.State _radios;
        private bool _radiosBusy;
        private int _pendingBrightness = -1;

        public QuickSettingsPanel()
        {
            InitializeComponent();

            Wire(WifiTile, WifiFace, WifiOverlay, () => _radios is { HasWifi: true, WifiOn: true }, () => _radios is { HasWifi: true },
                async () => await RadioSwitches.SetKindAsync(RadioKind.WiFi, !(_radios?.WifiOn ?? false)));
            Wire(BluetoothTile, BluetoothFace, BluetoothOverlay, () => _radios is { HasBluetooth: true, BluetoothOn: true }, () => _radios is { HasBluetooth: true },
                async () => await RadioSwitches.SetKindAsync(RadioKind.Bluetooth, !(_radios?.BluetoothOn ?? false)));
            Wire(AirplaneTile, AirplaneFace, AirplaneOverlay, () => _radios is { AirplaneOn: true }, () => _radios is { HasAny: true },
                async () => await RadioSwitches.ToggleAirplaneAsync());

            WirePush(WifiChevron, WifiChevronFace, () =>
            {
                if (!ClosedJustNow(WifiChevron))
                {
                    _ = ShowWifiMenuAsync();
                }
            });
            WirePush(BluetoothChevron, BluetoothChevronFace, () =>
            {
                if (!ClosedJustNow(BluetoothChevron))
                {
                    _ = ShowBluetoothMenuAsync();
                }
            });
            WireArrow();

            bool muteDown = false;
            MuteButton.MouseLeftButtonDown += (s, e) =>
            {
                muteDown = true;
                MuteButton.CaptureMouse();
                e.Handled = true;
            };
            MuteButton.MouseLeftButtonUp += (s, e) =>
            {
                bool inside = PointerIn(MuteButton, e);
                bool wasDown = muteDown;
                muteDown = false;
                MuteButton.ReleaseMouseCapture();
                if (inside && wasDown && SystemVolume.TryGet(out _, out bool muted))
                {
                    SystemVolume.SetMuted(!muted);
                    UpdateVolume();
                }

                e.Handled = true;
            };
            MouseWheel += (s, e) =>
            {
                if (SystemVolume.TryGet(out float level, out _))
                {
                    SystemVolume.SetLevelAsync(level + (e.Delta > 0 ? 0.02f : -0.02f));
                }

                e.Handled = true;
            };
        }

        private void QuickSettingsPanel_OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (IsVisible)
            {
                UpdateVolume();
                _ = RefreshRadiosAsync();
                _ = RefreshBrightnessAsync();
                _timer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                _timer.Tick -= Timer_OnTick;
                _timer.Tick += Timer_OnTick;
                _timer.Start();
            }
            else
            {
                _timer?.Stop();
            }
        }

        private void Timer_OnTick(object sender, EventArgs e)
        {
            UpdateVolume();
            _ = RefreshRadiosAsync();
        }

        // ---- The volume ----

        private void UpdateVolume()
        {
            if (!SystemVolume.TryGet(out float level, out bool muted))
            {
                return;
            }

            // (The glyphs: the speaker with no wave, one, two, three waves, and with a cross when it is muted.)
            bool silent = muted || level <= 0.001f;
            VolumeGlyph.Text = silent ? "" : level < 0.34f ? "" : level < 0.67f ? "" : "";
        }

        // ---- The brightness ----

        private IntPtr WindowHandle => PresentationSource.FromVisual(this) is HwndSource source ? source.Handle : IntPtr.Zero;

        private async Task RefreshBrightnessAsync()
        {
            IntPtr window = WindowHandle;
            if (window == IntPtr.Zero)
            {
                return;
            }

            int? brightness = await Task.Run(() => MonitorBrightness.Get(window));
            // (Hidden keeps its room until the monitor has said it has none, which takes the room away: the volume row has the height of the speaker.)
            BrightnessRow.Visibility = brightness == null ? Visibility.Collapsed : Visibility.Visible;
            if (brightness != null && !BrightnessSlider.IsMouseCaptureWithin)
            {
                _updatingBrightness = true;
                BrightnessSlider.Value = brightness.Value;
                _updatingBrightness = false;
            }
        }

        // The monitor is told when the slider has been still for a moment, not at each step of a drag (each is a talk with the monitor).
        private void BrightnessSlider_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_updatingBrightness)
            {
                return;
            }

            _pendingBrightness = (int)Math.Round(e.NewValue);
            _brightnessTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _brightnessTimer.Tick -= BrightnessTimer_OnTick;
            _brightnessTimer.Tick += BrightnessTimer_OnTick;
            _brightnessTimer.Stop();
            _brightnessTimer.Start();
        }

        private void BrightnessTimer_OnTick(object sender, EventArgs e)
        {
            _brightnessTimer.Stop();
            int value = _pendingBrightness;
            IntPtr window = WindowHandle;
            if (value >= 0 && window != IntPtr.Zero)
            {
                _ = Task.Run(() => MonitorBrightness.Set(window, value));
            }
        }

        // ---- The tiles ----

        // While the button is held the mouse is taken by it, and WPF goes on saying the pointer is over it wherever it is: the place is looked at.
        private static bool PointerIn(FrameworkElement element, MouseEventArgs e)
        {
            Point position = e.GetPosition(element);
            return position.X >= 0 && position.Y >= 0 && position.X < element.ActualWidth && position.Y < element.ActualHeight;
        }

        // A tile: the push button of the visual style, lit (its hot look, which has the blue) while it is on, the same size in every state: the
        // glow of the default button comes over it under the pointer, and the pressed look while the button is down; a click flips it.
        private void Wire(Border area, NineSlice face, NineSlice overlay, Func<bool> isOn, Func<bool> isAvailable, Func<Task> click)
        {
            bool hot = false;
            bool down = false;
            bool pointerIn = false;
            void Look()
            {
                bool available = isAvailable();
                bool pressedNow = down && pointerIn;
                face.State = !available ? 3 : isOn() ? 1 : 0;
                overlay.State = pressedNow ? 2 : 4;
                overlay.Opacity = !available ? 0 : pressedNow ? 1 : hot && !down ? 0.55 : 0;
                area.Opacity = available ? 1 : 0.6;
            }

            area.Tag = (Action)Look;
            Look();
            area.MouseEnter += (s, e) =>
            {
                hot = true;
                pointerIn = true;
                Look();
            };
            area.MouseLeave += (s, e) =>
            {
                hot = false;
                pointerIn = false;
                Look();
            };
            area.MouseMove += (s, e) =>
            {
                if (down)
                {
                    pointerIn = PointerIn(area, e);
                    Look();
                }
            };
            area.MouseLeftButtonDown += (s, e) =>
            {
                if (isAvailable())
                {
                    down = true;
                    pointerIn = true;
                    area.CaptureMouse();
                    Look();
                }

                e.Handled = true;
            };
            area.MouseLeftButtonUp += async (s, e) =>
            {
                e.Handled = true;
                bool inside = PointerIn(area, e);
                bool wasDown = down;
                down = false;
                pointerIn = inside;
                area.ReleaseMouseCapture();
                Look();
                if (!wasDown || !inside || !isAvailable() || _radiosBusy)
                {
                    return;
                }

                _radiosBusy = true;
                try
                {
                    await click();
                }
                finally
                {
                    _radiosBusy = false;
                }

                // (Windows flips it a moment after it is asked: the next read has it.)
                await Task.Delay(300);
                await RefreshRadiosAsync();
            };
        }

        // A button for a single action: normal, hot, pressed (the push button's own three states); the action is done when it is let go over it.
        private static void WirePush(Border area, NineSlice face, Action click)
        {
            bool pressed = false;
            face.State = 0;
            area.MouseEnter += (s, e) => face.State = area.IsMouseCaptured ? 2 : 1;
            area.MouseLeave += (s, e) => face.State = area.IsMouseCaptured ? 1 : 0;
            area.MouseLeftButtonDown += (s, e) =>
            {
                pressed = true;
                face.State = 2;
                area.CaptureMouse();
                e.Handled = true;
            };
            area.MouseMove += (s, e) =>
            {
                if (pressed)
                {
                    face.State = PointerIn(area, e) ? 2 : 0;
                }
            };
            area.MouseLeftButtonUp += (s, e) =>
            {
                bool inside = PointerIn(area, e);
                bool wasPressed = pressed;
                pressed = false;
                area.ReleaseMouseCapture();
                face.State = inside ? 1 : 0;
                if (inside && wasPressed)
                {
                    click();
                }

                e.Handled = true;
            };
        }

        private async Task RefreshRadiosAsync()
        {
            _radios = await RadioSwitches.ReadAsync();

            // The Wi-Fi tile names the network it is on.
            NetworkMonitor.Poll();
            string ssid = NetworkMonitor.Current?.IsWireless == true ? NetworkMonitor.Current.Ssid : null;
            WifiLabel.Text = _radios.WifiOn && !string.IsNullOrEmpty(ssid) ? ssid : (TryFindResource("quick_settings_wifi") as string ?? "Wi-Fi");

            foreach (Border tile in new[] { WifiTile, BluetoothTile, AirplaneTile })
            {
                (tile.Tag as Action)?.Invoke();
            }
        }

        // The sound's arrow is the tray's "show hidden icons" one (a picture of the visual style, three states, and the other while the menu is open).
        private bool _soundMenuOpen;

        private void WireArrow()
        {
            double dpi = 1;
            void Look(int state)
            {
                bool scaled = dpi > 1.1;
                SoundArrow.Source = (ImageSource)TryFindResource(_soundMenuOpen ? (scaled ? "Win7TrayArrowOpen125Image" : "Win7TrayArrowOpenImage")
                                                                             : (scaled ? "Win7TrayArrow125Image" : "Win7TrayArrowImage"));
                SoundChevron.Width = scaled ? 20 : 21;
                SoundChevron.Height = scaled ? 19.2 : 20;
                SoundArrow.State = state;
            }

            Loaded += (s, e) =>
            {
                dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
                Look(0);
            };
            SoundChevron.MouseEnter += (s, e) => Look(SoundChevron.IsMouseCaptured ? 2 : 1);
            SoundChevron.MouseLeave += (s, e) => Look(SoundChevron.IsMouseCaptured ? 1 : 0);
            bool pressed = false;
            SoundChevron.MouseLeftButtonDown += (s, e) =>
            {
                pressed = true;
                Look(2);
                SoundChevron.CaptureMouse();
                e.Handled = true;
            };
            SoundChevron.MouseMove += (s, e) =>
            {
                if (pressed)
                {
                    Look(PointerIn(SoundChevron, e) ? 2 : 0);
                }
            };
            SoundChevron.MouseLeftButtonUp += (s, e) =>
            {
                bool inside = PointerIn(SoundChevron, e);
                bool wasPressed = pressed;
                pressed = false;
                SoundChevron.ReleaseMouseCapture();
                Look(inside ? 1 : 0);
                if (inside && wasPressed && !ClosedJustNow(SoundChevron))
                {
                    ShowSoundMenu(() =>
                    {
                        _soundMenuOpen = false;
                        Look(SoundChevron.IsMouseOver ? 1 : 0);
                    }, () =>
                    {
                        _soundMenuOpen = true;
                        Look(1);
                    });
                }

                e.Handled = true;
            };
        }

        // ---- The menus of the arrows ----

        private string Text(string key, string fallback) => TryFindResource(key) as string ?? fallback;

        // A menu that has an arrow to open it is closed by a click on that arrow: the click comes in two parts, the press (which closes the menu, as
        // a click outside it) and the release (which would open it again), and the release is not an opening while it is soon after the close.
        private readonly Dictionary<FrameworkElement, DateTime> _menuClosedAt = new();

        private bool ClosedJustNow(FrameworkElement arrow) => _menuClosedAt.TryGetValue(arrow, out DateTime at) && (DateTime.UtcNow - at).TotalMilliseconds < 400;

        private ContextMenu NewMenu(FrameworkElement target)
        {
            var menu = new ContextMenu { PlacementTarget = target, Placement = PlacementMode.Left, StaysOpen = false };
            menu.Opened += (s, e) => MenuOpen = true;
            // (The click that closes the menu comes before it has closed, and is not a click outside the flyout.)
            menu.Closed += (s, e) =>
            {
                _menuClosedAt[target] = DateTime.UtcNow;
                Dispatcher.BeginInvoke(new Action(() => MenuOpen = false), DispatcherPriority.Background);
            };
            return menu;
        }

        private static MenuItem Item(string header, bool isChecked, Action click, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsChecked = isChecked, IsEnabled = enabled };
            item.Click += (s, e) => click();
            return item;
        }

        private static void OpenSettings(string uri)
        {
            try
            {
                Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
            }
        }

        private async Task ShowWifiMenuAsync()
        {
            Mouse.OverrideCursor = Cursors.Wait;
            List<string> networks;
            List<string> known;
            try
            {
                networks = await NearbyDevices.WifiNetworksAsync();
                known = await NearbyDevices.KnownWifiProfilesAsync();
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }

            string current = NetworkMonitor.Current?.IsWireless == true ? NetworkMonitor.Current.Ssid : null;

            async void Connect(string network)
            {
                if (!await NearbyDevices.ConnectWifiAsync(network))
                {
                    // No profile for it (a network the computer has not been on): Windows' own page asks for the password.
                    OpenSettings("ms-settings:network-wifi");
                }
            }

            ContextMenu menu = NewMenu(WifiChevron);
            // The networks in range; when a scan shows none (it is not allowed without the location), the ones the computer has been on.
            List<string> shown = networks.Count > 0 ? networks : known;
            foreach (string name in shown)
            {
                string network = name;
                menu.Items.Add(Item(network, !string.IsNullOrEmpty(current) && string.Equals(network.Trim(), current.Trim('\0', ' '), StringComparison.OrdinalIgnoreCase), () => Connect(network)));
            }

            if (shown.Count == 0)
            {
                menu.Items.Add(Item(Text("quick_settings_none", "Nothing found"), false, () => { }, false));
            }

            menu.Items.Add(new Separator());
            menu.Items.Add(Item(Text("quick_settings_network_settings", "Network settings"), false, () => OpenSettings("ms-settings:network-wifi")));
            menu.IsOpen = true;
        }

        private async Task ShowBluetoothMenuAsync()
        {
            Mouse.OverrideCursor = Cursors.Wait;
            List<NearbyDevices.PairedDevice> devices;
            try
            {
                devices = await NearbyDevices.PairedBluetoothAsync();
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }

            ContextMenu menu = NewMenu(BluetoothChevron);
            foreach (NearbyDevices.PairedDevice device in devices)
            {
                // (A device is connected from its own side or from Windows' settings, which a program cannot do for it: the entry opens them.)
                menu.Items.Add(Item(device.Name, device.Connected, () => OpenSettings("ms-settings:bluetooth")));
            }

            if (devices.Count == 0)
            {
                menu.Items.Add(Item(Text("quick_settings_none", "Nothing found"), false, () => { }, false));
            }

            menu.Items.Add(new Separator());
            menu.Items.Add(Item(Text("quick_settings_bluetooth_settings", "Bluetooth settings"), false, () => OpenSettings("ms-settings:bluetooth")));
            menu.IsOpen = true;
        }

        private void ShowSoundMenu(Action closed, Action opened)
        {
            ContextMenu menu = NewMenu(SoundChevron);
            menu.Opened += (s, e) => opened();
            menu.Closed += (s, e) => closed();
            foreach (AudioDevices.Output output in AudioDevices.Outputs())
            {
                string id = output.Id;
                menu.Items.Add(Item(output.Name, output.IsDefault, () =>
                {
                    if (!AudioDevices.SetDefault(id))
                    {
                        OpenSettings("ms-settings:sound");
                    }

                    UpdateVolume();
                }));
            }

            menu.Items.Add(new Separator());
            menu.Items.Add(Item(Text("quick_settings_sound_settings", "Sound settings"), false, () => OpenSettings("ms-settings:sound")));
            menu.IsOpen = true;
        }
    }
}
