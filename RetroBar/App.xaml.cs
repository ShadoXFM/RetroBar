using System;
using ManagedShell;
using RetroBar.Utilities;
using System.Windows;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using Application = System.Windows.Application;
using System.Windows.Interop;
using System.Windows.Media;
using ManagedShell.Common.Enums;
using System.Diagnostics;
using System.Reflection;
using ManagedShell.Common.Logging;
using System.Linq;

namespace RetroBar
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private bool _errorVisible;
        private ManagedShellLogger _logger;
        private WindowManager _windowManager;

        private readonly DictionaryManager _dictionaryManager;
        private readonly ExplorerMonitor _explorerMonitor;
        private readonly ShellManager _shellManager;
        private readonly StartMenuMonitor _startMenuMonitor;
        private readonly Updater _updater;
        private readonly HotkeyManager _hotkeyManager;

        public App()
        {
            AnimationFrameRate.Apply();
            _shellManager = SetupManagedShell();

            _explorerMonitor = new ExplorerMonitor();
            _startMenuMonitor = new StartMenuMonitor(new AppVisibilityHelper(false));
            _dictionaryManager = new DictionaryManager();
            _updater = new Updater();
            _hotkeyManager = new HotkeyManager();

            Settings.Instance.PropertyChanged += Settings_PropertyChanged;
        }

        public void ExitGracefully()
        {
            _shellManager.AppBarManager.SignalGracefulShutdown();
            Current.Shutdown();
        }

        private void App_OnStartup(object sender, StartupEventArgs e)
        {
            if (Settings.Instance.UseSoftwareRendering)
            {
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            }

            // Every context menu draws its text the way "Allow font smoothing in menus" says (some menus bind it themselves).
            EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ContextMenu), FrameworkElement.LoadedEvent, new RoutedEventHandler(ContextMenu_OnLoaded));
            EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ContextMenu), System.Windows.Controls.ContextMenu.OpenedEvent, new RoutedEventHandler(ContextMenu_OnOpened));

            ToastHostWorkaround.Start();

            _dictionaryManager.SetLanguageFromSettings();
            loadTheme();
            _windowManager = new WindowManager(_dictionaryManager, _explorerMonitor, _shellManager, _startMenuMonitor, _updater, _hotkeyManager);
        }

        // As the menu opens, before its first frame is drawn.
        private static void ContextMenu_OnOpened(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.ContextMenu menu)
            {
                // Hidden, and made into the system's menu a moment later (once what fills the menu as it opens has run).
                NativeMenu.TryTake(menu);
                BindMenuTextRendering(menu);
                MenuSeparator.Apply(menu);
                MenuItemStyle.Apply(menu);
                MenuSeparator.Tidy(menu);

                // Again once the menu's own code has had its say (it shows and hides items as the menu opens).
                menu.Dispatcher.BeginInvoke(new Action(() => MenuSeparator.Tidy(menu)), System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }

        private static void ContextMenu_OnLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.ContextMenu separated)
            {
                MenuSeparator.Apply(separated);
                MenuItemStyle.Apply(separated);
                MenuSeparator.Tidy(separated);
            }

            if (sender is System.Windows.Controls.ContextMenu loaded)
            {
                BindMenuTextRendering(loaded);
            }
        }

        // The menus made in code take the text rendering the setting says too, not the one of whatever they are opened from (which is the
        // taskbar's own smoothing setting): a menu that is not bound to it yet gets bound as it opens.
        private static void BindMenuTextRendering(System.Windows.Controls.ContextMenu menu)
        {
            if (menu.ReadLocalValue(TextOptions.TextRenderingModeProperty) == DependencyProperty.UnsetValue)
            {
                menu.SetBinding(TextOptions.TextRenderingModeProperty, new System.Windows.Data.Binding(nameof(Settings.AllowFontSmoothingMenu))
                {
                    Source = Settings.Instance,
                    Converter = new RetroBar.Converters.BoolToTextRenderingModeConverter(),
                });
            }
        }

        private void App_OnExit(object sender, ExitEventArgs e)
        {
            ExitApp();
        }

        private void App_OnSessionEnding(object sender, SessionEndingCancelEventArgs e)
        {
            ExitApp();
        }

        private void Settings_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Settings.UseSoftwareRendering))
            {
                if (Settings.Instance.UseSoftwareRendering)
                {
                    RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
                }
                else
                {
                    RenderOptions.ProcessRenderMode = RenderMode.Default;
                }
            }
            else if (e.PropertyName == nameof(Settings.Theme) || e.PropertyName == nameof(Settings.TaskbarScale))
            {
                setTaskIconSize();
            }
        }

        private void loadTheme()
        {
            _dictionaryManager.SetThemeFromSettings();
            setTaskIconSize();
        }

        private void setTaskIconSize()
        {
            // Always request the larger (typically 32x32) icon from the shell's icon
            // cache and let the Image element's HighQuality scaling downsample it to
            // the 16x16 we display. A big source icon downsampled looks noticeably
            // crisper than a native 16x16 icon stretched up under DPI scaling, and
            // most apps ship a purpose-drawn 32x32 rather than just a scaled 16x16.
            // This is a source-resolution request only; it doesn't change the
            // on-screen icon size, which stays fixed by the TaskIcon style.
            if (_shellManager.TasksService.TaskIconSize != IconSize.Large)
            {
                _shellManager.TasksService.TaskIconSize = IconSize.Large;
            }
        }

        private ShellManager SetupManagedShell()
        {
            EnvironmentHelper.IsAppRunningAsShell = NativeMethods.GetShellWindow() == IntPtr.Zero;

            _logger = new ManagedShellLogger();

            ShellConfig config = ShellManager.DefaultShellConfig;
            config.PinnedNotifyIcons = Settings.Instance.NotifyIconBehaviors.Where(setting => setting.Behavior == NotifyIconBehavior.AlwaysShow).Select(setting => setting.Identifier).ToArray();

            return new ShellManager(config);
        }

        public void RestartApp()
        {
            try
            {
                // run the program again
                Process current = new Process();
                current.StartInfo.FileName = ExePath.GetExecutablePath();
                current.Start();

                // close this instance
                ExitGracefully();
            }
            catch
            { }
        }

        private void ExitApp()
        {
            Settings.Instance.PropertyChanged -= Settings_PropertyChanged;

            // The Open Shell menu is no longer told it is in the Windows 11 style.
            OpenShellHint.SetWindows11Style(false);

            _explorerMonitor.Dispose();
            _windowManager.Dispose();
            _dictionaryManager.Dispose();
            _shellManager.Dispose();
            _startMenuMonitor.Dispose();
            _updater.Dispose();
            _hotkeyManager.Dispose();
            _logger.Dispose();
        }

        private void App_DispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(assembly.Location);
            string version = fvi.FileVersion;

            string inner = "";
            if (e.Exception.InnerException != null)
                inner = "\r\n\r\nInner exception:\r\nMessage: " + e.Exception.InnerException.Message + "\r\nTarget Site: " + e.Exception.InnerException.TargetSite + "\r\n\r\n" + e.Exception.InnerException.StackTrace;

            string msg = "Would you like to restart RetroBar?\r\n\r\nPlease submit a bug report with a screenshot of this error. Thanks! \r\nMessage: " + e.Exception.Message + "\r\nTarget Site: " + e.Exception.TargetSite + "\r\nVersion: " + version + "\r\n\r\n" + e.Exception.StackTrace + inner;

            ShellLogger.Error(msg, e.Exception);

            string dMsg;

            if (msg.Length > 1000)
                dMsg = msg.Substring(0, 999) + "...";
            else
                dMsg = msg;

            try
            {
                if (!_errorVisible)
                {
                    _errorVisible = true;

                    // Automatically restart for known render thread failure messages.
                    if (e.Exception.Message.StartsWith("UCEERR_RENDERTHREADFAILURE"))
                    {
                        RestartApp();
                        Environment.FailFast("Automatically restarted RetroBar due to a render thread failure.");
                    }
                    else
                    {
                        if (MessageBox.Show(dMsg, "RetroBar Error", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
                        {
                            // it's like getting a morning coffee.
                            RestartApp();
                            Environment.FailFast("User restarted RetroBar due to an exception.");
                        }
                    }

                    _errorVisible = false;
                }
            }
            catch
            {
                // If this fails we're probably up the creek. Abandon ship!
                ExitGracefully();
            }

            e.Handled = true;
        }
    }
}