using ManagedShell.AppBar;
using ManagedShell.Common.Helpers;
using ManagedShell.WindowsTray;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace RetroBar.Utilities
{
    internal class Settings : INotifyPropertyChanged, IMigratableSettings
    {
        private static Settings instance;

        public static Settings Instance
        {
            get
            {
                if (instance == null)
                {
                    instance = _settingsManager.Settings;
                    _isInitializing = false;
                }

                return instance;
            }
        }

        private static string _settingsPath = "settings.json".InLocalAppData();
        private static bool _isInitializing = true;
        private static SettingsManager<Settings> _settingsManager = new(_settingsPath, new Settings());

        private bool _migrationPerformed = false;
        public bool MigrationPerformed { get => _migrationPerformed; }
        public event PropertyChangedEventHandler PropertyChanged;

        // This should not be used directly! Unfortunately it must be public for JsonSerializer.
        public Settings()
        {
            PropertyChanged += Settings_PropertyChanged;
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (_isInitializing)
            {
                return;
            }

            _settingsManager.Settings = this;
        }

        /// <summary>Tells everything that follows the theme to apply it again (the theme's file was changed on disk).</summary>
        public void NotifyThemeChanged()
        {
            OnPropertyChanged(nameof(Theme));
        }

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = "")
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        protected void Set<T>(ref T field, T value, [CallerMemberName] string propertyName = "")
        {
            if (!field.Equals(value))
            {
                field = value;
                OnPropertyChanged(propertyName);
            }
        }

        protected void SetEnum<T>(ref T field, T value, [CallerMemberName] string propertyName = "") where T : Enum
        {
            if (!field.Equals(value))
            {
                if (!Enum.IsDefined(typeof(T), value))
                {
                    return;
                }

                field = value;
                OnPropertyChanged(propertyName);
            }
        }

        #region Properties
        private string _language = "System";
        public string Language
        {
            get => _language;
            set => Set(ref _language, value);
        }

        private string _theme = "Windows 95-98";
        public string Theme
        {
            get => _theme;
            set => Set(ref _theme, value);
        }

        private bool _showInputLanguage = false;
        public bool ShowInputLanguage
        {
            get => _showInputLanguage;
            set => Set(ref _showInputLanguage, value);
        }
        private bool _showMediaPlayer = true;
        public bool ShowMediaPlayer
        {
            get => _showMediaPlayer;
            set => Set(ref _showMediaPlayer, value);
        }

        private bool _showMediaPlayerAlbumArt = true;
        public bool ShowMediaPlayerAlbumArt
        {
            get => _showMediaPlayerAlbumArt;
            set => Set(ref _showMediaPlayerAlbumArt, value);
        }

        private bool _mediaArtFade = true;
        public bool MediaArtFade
        {
            get => _mediaArtFade;
            set => Set(ref _mediaArtFade, value);
        }

        private bool _mediaGlassPane = false;
        public bool MediaGlassPane
        {
            get => _mediaGlassPane;
            set => Set(ref _mediaGlassPane, value);
        }

        // The media part of the bar tinted with the colour of the album art (see MediaGlassPane).
        private bool _mediaGlassTint = true;
        public bool MediaGlassTint
        {
            get => _mediaGlassTint;
            set => Set(ref _mediaGlassTint, value);
        }

        private bool _showMediaPopupLyrics = true;
        public bool ShowMediaPopupLyrics
        {
            get => _showMediaPopupLyrics;
            set => Set(ref _showMediaPopupLyrics, value);
        }

        // Word-by-word lyrics from the Spicy Lyrics API (developers.spicylyrics.org), found through Spotify's search (the client credentials of
        // a free developer app). They are kept in this file only, which is in the user's own profile and is never part of the program.
        private string _spicyLyricsKey = "";
        public string SpicyLyricsKey
        {
            get => _spicyLyricsKey;
            set => Set(ref _spicyLyricsKey, value ?? "");
        }

        private string _spotifyClientId = "";
        public string SpotifyClientId
        {
            get => _spotifyClientId;
            set => Set(ref _spotifyClientId, value ?? "");
        }

        private string _spotifyClientSecret = "";
        public string SpotifyClientSecret
        {
            get => _spotifyClientSecret;
            set => Set(ref _spotifyClientSecret, value ?? "");
        }

        // How many milliseconds before their time the lyrics' lines and words come (the lyrics are ahead of what is heard); negative for
        // after. The default for every song: the right-click menu of the media popup sets one song's own, kept for it (LyricsTiming).
        private int _lyricsLeadMs = 250;
        public int LyricsLeadMs
        {
            get => _lyricsLeadMs;
            set => Set(ref _lyricsLeadMs, Math.Clamp(value, -3000, 3000));
        }

        // How many lines of lyrics the media popup shows.
        private int _lyricLines = 8;
        public int LyricLines
        {
            get => _lyricLines;
            set => Set(ref _lyricLines, Math.Clamp(value, 3, 14));
        }

        // Whether the ends of a track text too long for its room (the taskbar's, and the media popup's title and artist) fade out while it
        // slides; off, the text is cut off sharp at the edges.
        private bool _fadeLongMediaText = true;
        public bool FadeLongMediaText
        {
            get => _fadeLongMediaText;
            set => Set(ref _fadeLongMediaText, value);
        }

        private bool _showVuMeter = true;
        public bool ShowVuMeter
        {
            get => _showVuMeter;
            set => Set(ref _showVuMeter, value);
        }

        private bool _showWeather = true;
        public bool ShowWeather
        {
            get => _showWeather;
            set => Set(ref _showWeather, value);
        }

        private bool _showCpuTemp = true;
        public bool ShowCpuTemp
        {
            get => _showCpuTemp;
            set => Set(ref _showCpuTemp, value);
        }

        // The Windows 11 style: the weather in words after the weather's temperature.
        private bool _widgetDetails;
        public bool WidgetDetails
        {
            get => _widgetDetails;
            set => Set(ref _widgetDetails, value);
        }

        // The Windows 11 style: a small graph to the right of the CPU's temperature, of the memory in use and of the network speed. (Its own option:
        // it was part of WidgetDetails, with the weather in words.)
        private bool _widgetGraphs = true;
        public bool WidgetGraphs
        {
            get => _widgetGraphs;
            set => Set(ref _widgetGraphs, value);
        }

        // The Windows 11 style: the PC's readings in two rows with meters (see Taskbar.Stats.cs); off, the one-row widgets.
        private bool _widgetTwoRows = true;
        public bool WidgetTwoRows
        {
            get => _widgetTwoRows;
            set => Set(ref _widgetTwoRows, value);
        }

        // The speed of the network connection, after the memory (see NetworkDisplay).
        private bool _showNetwork = true;
        public bool ShowNetwork
        {
            get => _showNetwork;
            set => Set(ref _showNetwork, value);
        }

        // The memory in use, after the CPU temperature (see RamDisplay).
        private bool _showRam = true;
        public bool ShowRam
        {
            get => _showRam;
            set => Set(ref _showRam, value);
        }

        // How busy the graphics card is, after the network speed (see LoadDisplay).
        private bool _showGpu = true;
        public bool ShowGpu
        {
            get => _showGpu;
            set => Set(ref _showGpu, value);
        }

        // How busy the disks are, after the graphics card (see LoadDisplay).
        private bool _showDisk = true;
        public bool ShowDisk
        {
            get => _showDisk;
            set => Set(ref _showDisk, value);
        }

        // Which audio device the media player's VU meter listens to, matched against device names
        // (case-insensitive substring), searching recording devices first and then playback devices
        // (loopback). Empty = the Windows default playback device. Needed when the default output
        // is a virtual device that doesn't provide loopback audio (e.g. Voicemeeter's "Voicemeeter
        // Input"): capturing from it returns silence, so point this at the bus that actually
        // carries the sound instead (e.g. "Voicemeeter Out B1").
        private string _vuMeterCaptureDevice = "";
        public string VuMeterCaptureDevice
        {
            get => _vuMeterCaptureDevice;
            set => Set(ref _vuMeterCaptureDevice, value);
        }

        private bool _showClock = true;
        public bool ShowClock
        {
            get => _showClock;
            set => Set(ref _showClock, value);
        }

        private bool _overrideClockFormat = false;
        public bool OverrideClockFormat
        {
            get
            {
                return _overrideClockFormat;
            }
            set
            {
                if (_overrideClockFormat != value)
                {
                    _overrideClockFormat = value;
                    OnPropertyChanged();
                }
            }
        }

        private string _clockFormat = "ddd MMM d  h:mm:ss tt";
        public string ClockFormat
        {
            get
            {
                return _clockFormat;
            }
            set
            {
                if (_clockFormat != value)
                {
                    _clockFormat = value;
                    OnPropertyChanged();
                }
            }
        }

        private bool _overrideAMPMDesignators = false;
        public bool OverrideAMPMDesignators
        {
            get
            {
                return _overrideAMPMDesignators;
            }
            set
            {
                if (_overrideAMPMDesignators != value)
                {
                    _overrideAMPMDesignators = value;
                    OnPropertyChanged();
                }
            }
        }

        private string _amDesignator = "a.m.";
        public string AMDesignator
        {
            get
            {
                return _amDesignator;
            }
            set
            {
                if (_amDesignator != value)
                {
                    _amDesignator = value;
                    OnPropertyChanged();
                }
            }
        }

        private string _pmDesignator = "p.m.";
        public string PMDesignator
        {
            get
            {
                return _pmDesignator;
            }
            set
            {
                if (_pmDesignator != value)
                {
                    _pmDesignator = value;
                    OnPropertyChanged();
                }
            }
        }

        private bool _showDesktopButton = false;
        public bool ShowDesktopButton
        {
            get => _showDesktopButton;
            set => Set(ref _showDesktopButton, value);
        }

        private bool _peekAtDesktop = false;
        public bool PeekAtDesktop
        {
            get => _peekAtDesktop;
            set => Set(ref _peekAtDesktop, value);
        }

        private bool _showMultiMon = false;
        public bool ShowMultiMon
        {
            get => _showMultiMon;
            set => Set(ref _showMultiMon, value);
        }

        private bool _showQuickLaunch = true;
        public bool ShowQuickLaunch
        {
            get => _showQuickLaunch;
            set => Set(ref _showQuickLaunch, value);
        }

        private string _quickLaunchPath = "%appdata%\\Microsoft\\Internet Explorer\\Quick Launch\\User Pinned\\TaskBar";
        public string QuickLaunchPath
        {
            get => _quickLaunchPath;
            set => Set(ref _quickLaunchPath, value);
        }

        private bool _collapseNotifyIcons = false;
        public bool CollapseNotifyIcons
        {
            get => _collapseNotifyIcons;
            set => Set(ref _collapseNotifyIcons, value);
        }

        private List<string> _invertNotifyIcons = new List<string> { NotificationArea.HARDWARE_GUID, NotificationArea.UPDATE_GUID, NotificationArea.MICROPHONE_GUID, NotificationArea.LOCATION_GUID, NotificationArea.MEETNOW_GUID, NotificationArea.NETWORK_GUID, NotificationArea.POWER_GUID, NotificationArea.VOLUME_GUID };
        public List<string> InvertNotifyIcons
        {
            get => _invertNotifyIcons;
            set => Set(ref _invertNotifyIcons, value);
        }

        private List<NotifyIconBehaviorSetting> _notifyIconBehaviors = new List<NotifyIconBehaviorSetting>
        {
            new NotifyIconBehaviorSetting
            {
                Identifier = NotificationArea.HEALTH_GUID,
                Behavior = NotifyIconBehavior.AlwaysShow
            },
            new NotifyIconBehaviorSetting
            {
                Identifier = NotificationArea.POWER_GUID,
                Behavior = NotifyIconBehavior.AlwaysShow
            },
            new NotifyIconBehaviorSetting
            {
                Identifier = NotificationArea.NETWORK_GUID,
                Behavior = NotifyIconBehavior.AlwaysShow
            },
            new NotifyIconBehaviorSetting
            {
                Identifier = NotificationArea.VOLUME_GUID,
                Behavior = NotifyIconBehavior.AlwaysShow
            },
        };
        public List<NotifyIconBehaviorSetting> NotifyIconBehaviors
        {
            get => _notifyIconBehaviors;
            set => Set(ref _notifyIconBehaviors, value);
        }

        private List<string> _notifyIconOrder = new List<string>();
        public List<string> NotifyIconOrder
        {
            get => _notifyIconOrder;
            set => Set(ref _notifyIconOrder, value);
        }

        private bool _allowFontSmoothing = false;
        public bool AllowFontSmoothing
        {
            get => _allowFontSmoothing;
            set => Set(ref _allowFontSmoothing, value);
        }

        private bool _allowFontSmoothingMenu = true;
        public bool AllowFontSmoothingMenu
        {
            get => _allowFontSmoothingMenu;
            set => Set(ref _allowFontSmoothingMenu, value);
        }

        // The menus are the system's own (see NativeMenu), not drawn by RetroBar.
        private bool _nativeMenus = true;
        public bool NativeMenus
        {
            get => _nativeMenus;
            set => Set(ref _nativeMenus, value);
        }

        private bool _useSoftwareRendering = false;
        public bool UseSoftwareRendering
        {
            get => _useSoftwareRendering;
            set => Set(ref _useSoftwareRendering, value);
        }

        private AppBarEdge _edge = AppBarEdge.Bottom;
        public AppBarEdge Edge
        {
            get => _edge;
            set => SetEnum(ref _edge, value);
        }

        private int _rowCount = 1;
        public int RowCount
        {
            get => _rowCount;
            set => Set(ref _rowCount, value);
        }

        private int _rowLimit = 5;
        public int RowLimit
        {
            get => _rowLimit;
            set => Set(ref _rowLimit, value);
        }

        private int _taskbarWidth = 1;
        public int TaskbarWidth
        {
            get => _taskbarWidth;
            set => Set(ref _taskbarWidth, value);
        }

        private int _taskbarWidthLimit = 7;
        public int TaskbarWidthLimit
        {
            get => _taskbarWidthLimit;
            set => Set(ref _taskbarWidthLimit, value);
        }

        // The order of the tabs of the Windows 11 style, pins and the tabs of the programs that are not pinned among them: "pin|<shortcut>"
        // for a pin and "app|<program>" for a program that is not pinned (see TaskList.Pinned.cs). Empty: the pins first, then the other tabs.
        private List<string> _taskOrder = [];
        public List<string> TaskOrder
        {
            get => _taskOrder;
            set => Set(ref _taskOrder, value);
        }

        private List<string> _quickLaunchOrder = [];
        public List<string> QuickLaunchOrder
        {
            get => _quickLaunchOrder;
            set => Set(ref _quickLaunchOrder, value);
        }

        // Per-monitor visual adjustments (MonitorOffset.Tag targets) are no longer stored here -
        // they live in a hand-edited JSON file instead. See Utilities/MonitorAdjustments.cs.

        private bool _weatherUseFahrenheit;
        public bool WeatherUseFahrenheit
        {
            get => _weatherUseFahrenheit;
            set => Set(ref _weatherUseFahrenheit, value);
        }

        // The AppUserModelID of the app whose media should be shown in the media player when several are
        // playing, or "" to follow whatever Windows considers the current media session.
        private string _mediaPreferredApp = "";
        public string MediaPreferredApp
        {
            get => _mediaPreferredApp;
            set => Set(ref _mediaPreferredApp, value ?? "");
        }

        private string _weatherLocation = "Perpignan";
        public string WeatherLocation
        {
            get => _weatherLocation;
            set => Set(ref _weatherLocation, value);
        }

        // One tab per application, however many windows it has open (see TaskList).
        private bool _groupTaskWindows = false;
        public bool GroupTaskWindows
        {
            get => _groupTaskWindows;
            set => Set(ref _groupTaskWindows, value);
        }

        // A tab is labeled with its program's name ("Google Chrome") instead of the title its window has at the moment.
        private bool _showProgramNameOnTabs = false;
        public bool ShowProgramNameOnTabs
        {
            get => _showProgramNameOnTabs;
            set => Set(ref _showProgramNameOnTabs, value);
        }

        private bool _showTaskThumbnails = false;
        public bool ShowTaskThumbnails
        {
            get => _showTaskThumbnails;
            set => Set(ref _showTaskThumbnails, value);
        }

        private MultiMonOption _multiMonMode = MultiMonOption.AllTaskbars;
        public MultiMonOption MultiMonMode
        {
            get => _multiMonMode;
            set => SetEnum(ref _multiMonMode, value);
        }

        private double _taskbarScale = 1.0;
        public double TaskbarScale
        {
            get => _taskbarScale;
            set => Set(ref _taskbarScale, value);
        }

        private bool _debugLogging = false;
        public bool DebugLogging
        {
            get => _debugLogging;
            set => Set(ref _debugLogging, value);
        }

        private bool _autoHide = false;
        public bool AutoHide
        {
            get => _autoHide;
            set => Set(ref _autoHide, value);
        }

        private bool _lockTaskbar = false;
        public bool LockTaskbar
        {
            get => _lockTaskbar;
            set => Set(ref _lockTaskbar, value);
        }

        private InvertIconsOption _invertIconsMode = EnvironmentHelper.IsWindows10OrBetter ? InvertIconsOption.WhenNeededByTheme : InvertIconsOption.Never;
        public InvertIconsOption InvertIconsMode
        {
            get => _invertIconsMode;
            set => SetEnum(ref _invertIconsMode, value);
        }

        // How the taskbar is laid out: as it always was, or in the way of Windows 11 (see Taskbar.Layout.cs): the program tabs, small and
        // showing only their icons, with the pinned programs among them, in the middle with the Start button to their left, and the media
        // player in a box of its own at the left.
        private TaskbarStyleOption _taskbarStyle = TaskbarStyleOption.Classic;
        public TaskbarStyleOption TaskbarStyle
        {
            get => _taskbarStyle;
            set => SetEnum(ref _taskbarStyle, value);
        }

        // How the Start button looks, in either style of the taskbar: with its text (the classic button) or only its logo (on a square button, as
        // the Windows 11 style has it). Automatic: the text in the classic style, only the logo in the Windows 11 style.
        private StartButtonLookOption _startButtonLook = StartButtonLookOption.Automatic;
        public StartButtonLookOption StartButtonLook
        {
            get => _startButtonLook;
            set => SetEnum(ref _startButtonLook, value);
        }

        // A faint reflection over each tab, pinned program, tray icon and widget, along the edge of the taskbar (see TaskbarReflection).
        // The icon of a tab reflected on the glass under it (see TaskButton.UpdateIconReflection).
        private bool _tabIconReflection = true;
        public bool TabIconReflection
        {
            get => _tabIconReflection;
            set => Set(ref _tabIconReflection, value);
        }

        // Big soft shadows behind the text and the icons of the trays (the widgets, the notification icons, the clock): see Taskbar.xaml.
        private bool _traySoftShadows = true;
        public bool TraySoftShadows
        {
            get => _traySoftShadows;
            set => Set(ref _traySoftShadows, value);
        }

        // The icons of the tabs and pinned programs rise as the mouse comes near them, like the macOS dock (see TaskList.HoverLift.cs).
        private bool _tabHoverLift = true;
        public bool TabHoverLift
        {
            get => _tabHoverLift;
            set => Set(ref _tabHoverLift, value);
        }

        // The glass of the taskbar (the Windows XFM Aero theme's): how strong the picture of the glass and its streaks of light are (1 = as the
        // theme has them; the line along the bar's edge is not part of it).
        private double _taskbarGlassTexture = 1.0;
        public double TaskbarGlassTexture
        {
            get => _taskbarGlassTexture;
            set => Set(ref _taskbarGlassTexture, Math.Clamp(value, 0.0, 1.0));
        }

        // How far the glass's streaks of light are moved along the bar on each display (by device name), set in Properties. A display with
        // none has the X of "BarGlassTexture" in monitor-adjustments.json (see SheenOffset).
        private Dictionary<string, double> _glassTextureShift = new();
        public Dictionary<string, double> GlassTextureShift
        {
            get => _glassTextureShift;
            set => Set(ref _glassTextureShift, value ?? new Dictionary<string, double>());
        }

        // A taskbar that is only see-through, with no glass (no blur, no glass picture): the dark tint under it is as strong as the opacity says.
        private bool _transparentTaskbar = false;
        public bool TransparentTaskbar
        {
            get => _transparentTaskbar;
            set => Set(ref _transparentTaskbar, value);
        }

        private double _transparentTaskbarOpacity = 0.0;
        public double TransparentTaskbarOpacity
        {
            get => _transparentTaskbarOpacity;
            set => Set(ref _transparentTaskbarOpacity, Math.Clamp(value, 0.0, 1.0));
        }

        // The desktop background drawn on the taskbar, blurred (the blur radius; 0 is none) - see TaskbarWallpaper.
        private double _taskbarBlur = 0.0;
        public double TaskbarBlur
        {
            get => _taskbarBlur;
            set => Set(ref _taskbarBlur, Math.Clamp(value, 0.0, 40.0));
        }

        // The strip at the top of the desktop background behind the taskbar, instead of the one at the bottom, behind the bar itself.
        private bool _taskbarWallpaperTop = false;
        public bool TaskbarWallpaperTop
        {
            get => _taskbarWallpaperTop;
            set => Set(ref _taskbarWallpaperTop, value);
        }

        private bool _taskbarReflections = true;
        public bool TaskbarReflections
        {
            get => _taskbarReflections;
            set => Set(ref _taskbarReflections, value);
        }

        private bool _showTaskBadges = true;
        public bool ShowTaskBadges
        {
            get => _showTaskBadges;
            set => Set(ref _showTaskBadges, value);
        }

        private TaskMiddleClickOption _taskMiddleClickAction = TaskMiddleClickOption.OpenNewInstance;
        public TaskMiddleClickOption TaskMiddleClickAction
        {
            get => _taskMiddleClickAction;
            set => SetEnum(ref _taskMiddleClickAction, value);
        }

        private TaskWheelActionOption _taskWheelAction = TaskWheelActionOption.DoNothing;
        public TaskWheelActionOption TaskWheelAction
        {
            get => _taskWheelAction;
            set => SetEnum(ref _taskWheelAction, value);
        }

        private ClockClickOption _clockClickAction = EnvironmentHelper.IsWindows10OrBetter ? ClockClickOption.OpenNotificationCenter : ClockClickOption.DoNothing;
        public ClockClickOption ClockClickAction
        {
            get
            {
                // On Windows versions prior to 10, neither the Modern calendar nor the Notification Center is available
                if (!EnvironmentHelper.IsWindows10OrBetter && _clockClickAction > ClockClickOption.OpenAeroCalendar)
                {
                    return ClockClickOption.DoNothing;
                }

                return _clockClickAction;
            }
            set => SetEnum(ref _clockClickAction, value);
        }

        private bool _checkForUpdates = true;
        public bool CheckForUpdates
        {
            get => _checkForUpdates;
            set => Set(ref _checkForUpdates, value);
        }

        private bool _showExitMenuItem = true;
        public bool ShowExitMenuItem
        {
            get => _showExitMenuItem;
            set => Set(ref _showExitMenuItem, value);
        }

        private bool _showEndTaskButton = false;
        public bool ShowEndTaskButton
        {
            get => _showEndTaskButton;
            set => Set(ref _showEndTaskButton, value);
        }

        private bool _showStartButton = true;
        public bool ShowStartButton
        {
            get => _showStartButton;
            set => Set(ref _showStartButton, value);
        }

        private bool _showStartButtonMultiMon = false;
        public bool ShowStartButtonMultiMon
        {
            get => _showStartButtonMultiMon;
            set => Set(ref _showStartButtonMultiMon, value);
        }

        private bool _autoHideTransparent = false;
        public bool AutoHideTransparent
        {
            get => _autoHideTransparent;
            set => Set(ref _autoHideTransparent, value);
        }

        private bool _slideTaskbarButtons = false;
        public bool SlideTaskbarButtons
        {
            get => _slideTaskbarButtons;
            set => Set(ref _slideTaskbarButtons, value);
        }

        private bool _showClockSeconds = false;
        public bool ShowClockSeconds
        {
            get => _showClockSeconds;
            set => Set(ref _showClockSeconds, value);
        }

        private WinNumHotkeysOption _winNumHotkeysAction = WinNumHotkeysOption.WindowsDefault;
        public WinNumHotkeysOption WinNumHotkeysAction
        {
            get => _winNumHotkeysAction;
            set => SetEnum(ref _winNumHotkeysAction, value);
        }

        private bool _allowBlurBehind = true;
        public bool AllowBlurBehind
        {
            get => _allowBlurBehind;
            set => Set(ref _allowBlurBehind, value);
        }
        #endregion

        #region Old Properties
        public bool? MiddleMouseToClose
        {
            get => null;
            set
            {
                // Migrate to TaskMiddleClickAction
                if (value != null)
                {
                    TaskMiddleClickAction = (bool)value ? TaskMiddleClickOption.CloseTask : TaskMiddleClickOption.OpenNewInstance;
                    _migrationPerformed = true;
                }
            }
        }

        public string[] PinnedNotifyIcons
        {
            get => [];
            set
            {
                // Migrate to NotifyIconBehaviors
                if (value.Length > 0)
                {
                    var newSettings = new List<NotifyIconBehaviorSetting>();

                    foreach (var identifier in value)
                    {
                        newSettings.Add(new NotifyIconBehaviorSetting
                        {
                            Identifier = identifier,
                            Behavior = NotifyIconBehavior.AlwaysShow
                        });
                    }

                    NotifyIconBehaviors = newSettings;
                    _migrationPerformed = true;
                }
            }
        }
        #endregion
    }

    #region Enums
    public enum TaskbarStyleOption
    {
        Classic,
        Windows11
    }

    public enum StartButtonLookOption
    {
        Automatic,
        WithText,
        LogoOnly
    }

    public enum InvertIconsOption
    {
        WhenNeededByTheme,
        Always,
        Never
    }

    public enum MultiMonOption
    {
        AllTaskbars,
        SameAsWindow,
        SameAsWindowAndPrimary
    }

    public enum TaskMiddleClickOption
    {
        DoNothing,
        OpenNewInstance,
        CloseTask
    }
    public enum TaskWheelActionOption
    {
        DoNothing,
        ShowHideWindow
    }

    public enum ClockClickOption
    {
        DoNothing,
        OpenAeroCalendar,
        OpenModernCalendar,
        OpenNotificationCenter,
        OpenGadgetCalendar,
        OpenGadgetSidebar,
    }

    public enum WinNumHotkeysOption
    {
        WindowsDefault,
        SwitchTasks,
        InvokeQuickLaunch,
    }

    public enum NotifyIconBehavior
    {
        HideWhenInactive,
        AlwaysHide,
        AlwaysShow,
        Remove
    }
    #endregion

    #region Structs
    public struct NotifyIconBehaviorSetting
    {
        public string Identifier {  get; set; }
        public NotifyIconBehavior Behavior { get; set; }
    }
    #endregion
}