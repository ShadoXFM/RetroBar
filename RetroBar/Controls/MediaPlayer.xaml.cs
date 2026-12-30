using ManagedShell;
using ManagedShell.Common.Logging;
using ManagedShell.WindowsTasks;
using RetroBar.Converters;
using RetroBar.Utilities;
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace RetroBar.Controls
{
    /// <summary>
    /// Interaction logic for MediaPlayer.xaml
    /// A compact "now playing" widget with play/pause/skip controls, driven by
    /// whatever app currently owns the System Media Transport Controls session
    /// (Spotify, browsers, Groove/Media Player, etc).
    /// </summary>
    public partial class MediaPlayer : UserControl
    {
        // The speed and the pause at each end in use: this monitor's ("ScrollSpeed" and "ScrollPause" of the "MediaTrackText" tag in
        // monitor-adjustments.json), the defaults above if it has none. The taskbar's text and the popup's lines slide at the same ones.
        private double _marqueeSpeed = MarqueePixelsPerSecond;

        private double _marqueePause = MarqueeEndPauseSeconds;

        private MediaSessionManager _sessionManager;

        private bool _isLoaded;

        private bool _marqueeRunning;

        private double _marqueeOverflow;

        private UIElementAdorner _albumArtAdorner;

        private Border _albumArtContainer;

        private Rectangle _albumArtVisual;

        private ImageBrush _albumArtBrush;

        private double _vuMeterMaxWidth;
        private readonly ScaleTransform _vuLeftScale = new(0, 1);
        private readonly ScaleTransform _vuRightScale = new(0, 1);

        private UIElementAdorner _previousButtonAdorner;

        private UIElementAdorner _playPauseButtonAdorner;

        private UIElementAdorner _nextButtonAdorner;

        private Button _previousButton;

        private Button _playPauseButton;

        private Button _nextButton;

        private SmoothPath _playPauseGlyph;

        // Lives on the button's Adorner, NOT the button itself, since MonitorOffset already owns
        // the button's own RenderTransform for per-monitor X/Y nudges (see MonitorOffset.Apply,
        // which unconditionally overwrites RenderTransform) - a second transform on the same
        // property would fight that the next time monitor-adjustments.json is reloaded. The
        // Adorner is a separate FrameworkElement with its own independent RenderTransform, so
        // this never collides. No longer animated (the old hover-triggered slide/swap with an
        // in-place visualizer is gone - see AttachTransportButtonAdorner's own remarks), but the
        // wrapper Grid built there still needs a RenderTransform target to exist.
        private TranslateTransform _previousButtonSlide;

        private TranslateTransform _playPauseButtonSlide;

        private TranslateTransform _nextButtonSlide;

        private DispatcherTimer _seekPopupTimer;

        private bool _seekSliderDragging;

        // Tracks album-art-click toggle state ourselves rather than reading the window's live
        // Active/foreground state at click time - clicking anywhere in RetroBar's own window
        // (including the album art itself) can make RetroBar the foreground app before our own
        // click handler runs, so the target app's window would never actually read back as
        // "Active" and the toggle would always just re-activate, never minimize. Reset whenever
        // the source app itself changes, so a new track/app always starts at "click to show".
        private bool _sourceAppShown;

        private string _lastSourceAumid;

        // Bound from Taskbar.xaml as "{Binding}" - Taskbar's own DataContext is already the
        // ShellManager instance (see Taskbar.xaml.cs), so this just captures it explicitly
        // rather than relying on every consumer knowing to reach into an inherited DataContext.
        public static readonly DependencyProperty ShellManagerProperty = DependencyProperty.Register(
            nameof(ShellManager), typeof(ShellManager), typeof(MediaPlayer));

        public ShellManager ShellManager
        {
            get => (ShellManager)GetValue(ShellManagerProperty);
            set => SetValue(ShellManagerProperty, value);
        }

        public MediaPlayer()
        {
            InitializeComponent();
            TaskbarReflection.SetColorSource(this, AlbumArtImage);

            // The bars of the VU meter are as wide as the meter all the time and show a part of it by their scale (their width changed in every
            // frame, which laid the taskbar out sixty times a second: every handler of every button's layout ran in each, and the bar lagged).
            VuMeterFillLeft.Scale = _vuLeftScale;
            VuMeterFillRight.Scale = _vuRightScale;
            InitializeSpotifyLinks();
            SeekSlider.MouseMove += SeekSlider_OnMouseMove;
            SeekSlider.MouseLeave += SeekSlider_OnMouseLeave;
            InitializeSeekSlide();

            // The popup is part of this control's logical tree, so the track text's tooltip (this control's own) would show for
            // anything the mouse rests on in it, and then stay up when the mouse leaves. The popup shows the same text itself.
            ToolTipOpening += (s, e) =>
            {
                if (SeekPopup.IsOpen && ReferenceEquals(e.OriginalSource, this))
                {
                    e.Handled = true;
                }
            };
        }

        private async void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            if (_isLoaded)
            {
                return;
            }

            _isLoaded = true;
            if (!Players.Contains(this))
            {
                Players.Add(this);
            }

            AttachBarWheel();

            InitializeVuMeterAccentBrush();

            Settings.Instance.PropertyChanged += Settings_PropertyChanged;
            MonitorAdjustments.Changed += MonitorAdjustments_Changed;
            PopupSlide.WindowSlideChanged += OnWindowSlideChanged;

            if (!Settings.Instance.ShowMediaPlayer)
            {
                Visibility = Visibility.Collapsed;
                return;
            }

            await StartAsync();
        }

        private void InitializeVuMeterAccentBrush()
        {
            if (Resources["VuMeterAccentBrush"] is not SolidColorBrush brush)
            {
                return;
            }

            brush.Color = DesaturateColor(SystemColors.HighlightColor, VuMeterAccentDesaturation);
        }

        // factor 0 = original color, 1 = fully gray. Blends each channel toward the color's own
        // perceptual luminance (standard luma weights) rather than a fixed neutral gray, so
        // brightness stays roughly the same and only how colorful it looks changes.
        private static Color DesaturateColor(Color color, double factor)
        {
            double luminance = 0.299 * color.R + 0.587 * color.G + 0.114 * color.B;

            byte Blend(byte channel) => (byte)Math.Clamp(channel + (luminance - channel) * factor, 0, 255);

            return Color.FromRgb(Blend(color.R), Blend(color.G), Blend(color.B));
        }

        private async System.Threading.Tasks.Task StartAsync()
        {
            // GlobalSystemMediaTransportControlsSessionManager requires Windows 10 1809 (build 17763) or later.
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
            {
                // Media session APIs aren't available on this version of Windows; stay hidden.
                Visibility = Visibility.Collapsed;
                return;
            }

            // Guards against orphaning a previous instance (and its own background poll timer,
            // which would otherwise keep running forever with nothing left reading from it) if
            // this is ever called again while one's already active - confirmed happening via two
            // independent, interleaved RefreshPlaybackState poll sequences in the log.
            if (_sessionManager != null)
            {
                _sessionManager.MediaChanged -= SessionManager_MediaChanged;
                MediaSessionManager.Release(_sessionManager);
                _sessionManager = null;
            }

            try
            {
                // The manager is shared with every other monitor's media player (see
                // MediaSessionManager.AcquireAsync), so they all read the same state.
                MediaSessionManager manager = await MediaSessionManager.AcquireAsync();

                if (!_isLoaded || !Settings.Instance.ShowMediaPlayer)
                {
                    // Unloaded / turned off while the manager was starting.
                    MediaSessionManager.Release(manager);
                    return;
                }

                _sessionManager = manager;
                _sessionManager.MediaChanged += SessionManager_MediaChanged;

                // The shared manager may already know the current track and play state (another
                // monitor's player started it first) and won't raise a change for it - show it now
                // rather than waiting for the next one.
                UpdateFromSession();
            }
            catch (Exception ex)
            {
                ShellLogger.Debug($"MediaPlayer: Media session APIs unavailable, hiding widget: {ex.Message}");
                _sessionManager = null;
                Visibility = Visibility.Collapsed;
            }
        }

        private void Stop()
        {
            if (_sessionManager != null)
            {
                _sessionManager.MediaChanged -= SessionManager_MediaChanged;
                MediaSessionManager.Release(_sessionManager);
                _sessionManager = null;
            }

            SeekPopup.IsOpen = false;
            StopMarquee();
            AlbumArtImage.Source = null;
            AlbumArtImage.Visibility = Visibility.Collapsed;
            RemoveAlbumArtAdorner();
            RemoveTransportButtonAdorners();
            StopVisualizer();
            SetIsMediaPlaying(false);
            UpdateVisualizerActiveState(false);

            Visibility = Visibility.Collapsed;
        }

        private void SetIsMediaPlaying(bool isPlaying)
        {
            if (Window.GetWindow(this) is Taskbar taskbar)
            {
                taskbar.IsMediaPlaying = isPlaying;
            }
        }

        // Unlike SetIsMediaPlaying above (which really means "has a session", not literally
        // playing), isPlaying here tracks actual PlaybackState - the VU meter behind the track
        // text shouldn't show for a paused/silent track.
        private void UpdateVisualizerActiveState(bool isPlaying)
        {
            bool show = isPlaying && Settings.Instance.ShowVuMeter;
            if (show)
            {
                // Coming back from nothing (not from a fade that was not done): the bars grow in, as they slid to nothing (see VisualizerFrame).
                bool fromNothing = VuMeterContainer.Visibility != Visibility.Visible && !_vuMeterFading;
                CancelVuMeterFade();
                VuMeterContainer.Visibility = Visibility.Visible;
                if (fromNothing)
                {
                    StartVuMeterRise();
                }

                return;
            }

            // The bars slide to nothing, not stop at once, when it is paused or ends.
            if (_vuMeterFading)
            {
                return;
            }

            if (VuMeterContainer.Visibility == Visibility.Visible && IsVisible && (_vuLeftScale.ScaleX > 0 || _vuRightScale.ScaleX > 0))
            {
                FadeOutVuMeter();
                return;
            }

            HideVuMeter();
        }

        private static readonly Duration VuMeterFadeTime = new(TimeSpan.FromMilliseconds(500));
        private bool _vuMeterFading;

        // The two bars go from the width they have to nothing in half a second, and the meter goes after that.
        private void FadeOutVuMeter()
        {
            _vuMeterFading = true;
            foreach (ScaleTransform bar in new[] { _vuLeftScale, _vuRightScale })
            {
                var slide = new System.Windows.Media.Animation.DoubleAnimation(bar.ScaleX, 0, VuMeterFadeTime)
                {
                    EasingFunction = new System.Windows.Media.Animation.QuadraticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut },
                };
                if (bar == _vuLeftScale)
                {
                    slide.Completed += (s, e) =>
                    {
                        if (_vuMeterFading)
                        {
                            CancelVuMeterFade();
                            HideVuMeter();
                        }
                    };
                }

                bar.BeginAnimation(ScaleTransform.ScaleXProperty, slide);
            }
        }

        private void CancelVuMeterFade()
        {
            _vuMeterFading = false;
            _vuLeftScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _vuRightScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        }

        private void HideVuMeter()
        {
            VuMeterContainer.Visibility = Visibility.Collapsed;

            // So the next time it reappears, it doesn't flash whatever width either bar last
            // had before VisualizerCapture_OnLevelUpdated's own next update arrives.
            _vuLeftScale.ScaleX = 0;
            _vuRightScale.ScaleX = 0;
        }

        private void Settings_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Settings.MediaArtFade))
            {
                UpdatePopupArtFade();
                if (_albumArtAdorner != null)
                {
                    UpdateAlbumArtAdorner();
                }

                UpdateVuMeterOffset();
            }

            if (e.PropertyName == nameof(Settings.ShowMediaPlayerAlbumArt))
            {
                UpdateAlbumArt();
                return;
            }

            if (e.PropertyName == nameof(Settings.ShowMediaPopupLyrics))
            {
                Dispatcher.BeginInvoke(new Action(ApplyLyricsSetting));
                return;
            }

            if (e.PropertyName == nameof(Settings.LyricLines))
            {
                Dispatcher.BeginInvoke(new Action(ApplyLyricsSetting));
                return;
            }

            if (e.PropertyName == nameof(Settings.FadeLongMediaText))
            {
                Dispatcher.BeginInvoke(new Action(ApplyFadeSetting));
                return;
            }

            if (e.PropertyName == nameof(Settings.ShowVuMeter))
            {
                Dispatcher.BeginInvoke(new Action(ApplyVuMeterSetting));
                return;
            }

            if (e.PropertyName == nameof(Settings.VuMeterCaptureDevice))
            {
                // Settings can change on a non-UI thread; only restart capture if it was running
                // (i.e. there's an active session) - otherwise the next session start picks the
                // new device up on its own.
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_visualizerCapture != null)
                    {
                        StopVisualizer();
                        StartVisualizer();
                    }
                }));
                return;
            }

            if (e.PropertyName != nameof(Settings.ShowMediaPlayer))
            {
                return;
            }

            if (Settings.Instance.ShowMediaPlayer)
            {
                _ = StartAsync();
            }
            else
            {
                Stop();
            }
        }

        private void SessionManager_MediaChanged(object sender, EventArgs e)
        {
            // The SMTC events can fire on a non-UI thread.
            Dispatcher.BeginInvoke(new Action(UpdateFromSession));
        }

        private void UpdateFromSession()
        {
            if (_sessionManager == null || !Settings.Instance.ShowMediaPlayer)
            {
                Visibility = Visibility.Collapsed;
                StopMarquee();
                StopVisualizer();
                SetIsMediaPlaying(false);
                UpdateVisualizerActiveState(false);
                return;
            }

            if (!_sessionManager.HasSession || string.IsNullOrEmpty(_sessionManager.Title))
            {
                Visibility = Visibility.Collapsed;
                StopMarquee();
                AlbumArtImage.Source = null;
                AlbumArtImage.Visibility = Visibility.Collapsed;
                RemoveAlbumArtAdorner();
                RemoveTransportButtonAdorners();
                StopVisualizer();
                SetIsMediaPlaying(false);
                UpdateVisualizerActiveState(false);
                return;
            }

            Visibility = Visibility.Visible;
            SetIsMediaPlaying(true);
            PrefetchLyrics();
            PrefetchSpotifyLinks();
            bool isPlaying = _sessionManager.PlaybackState == MediaPlaybackState.Playing;
            UpdateVisualizerActiveState(isPlaying);

            if (_previousButton == null)
            {
                Dispatcher.BeginInvoke(new Action(InitializeTransportButtonAdorners), DispatcherPriority.Loaded);
            }

            // The audio is only captured (and analysed) while something plays (and a little after it stops) and the meter or the popup
            // shows it: a paused track has nothing to show.
            UpdateVisualizerCapture(isPlaying);

            string currentAumid = _sessionManager.SourceAppUserModelId;
            if (!string.Equals(currentAumid, _lastSourceAumid, StringComparison.OrdinalIgnoreCase))
            {
                _lastSourceAumid = currentAumid;
                _sourceAppShown = false;
            }

            // The taskbar shows the title only; the artist is in the popup and in the tooltip.
            string tooltipText = string.IsNullOrEmpty(_sessionManager.Artist)
                ? _sessionManager.Title
                : $"{_sessionManager.Title} \u2014 {_sessionManager.Artist}";
            string trackText = _sessionManager.Title;

            if (TrackText.Text != trackText)
            {
                TrackText.Text = trackText;
            }

            SeekTitleText.Text = _sessionManager.Title;
            SeekArtistText.Text = _sessionManager.Artist;
            SeekArtistClip.Visibility = string.IsNullOrEmpty(_sessionManager.Artist)
                ? Visibility.Collapsed
                : Visibility.Visible;

            // Measurement has to happen after the text has been laid out. This also
            // covers becoming visible again with a track we were already showing.
            Dispatcher.BeginInvoke(new Action(UpdateMarquee), System.Windows.Threading.DispatcherPriority.Loaded);

            // Same reasoning - needs post-layout ActualWidth/TransformToVisual reads.
            Dispatcher.BeginInvoke(new Action(UpdateVuMeterOffset), System.Windows.Threading.DispatcherPriority.Loaded);

            ToolTip = tooltipText;

            Geometry playPauseGlyph = GetGlyph(_sessionManager.PlaybackState == MediaPlaybackState.Playing
                ? "MediaPlayerPauseGeometry"
                : "MediaPlayerPlayGeometry");
            if (_playPauseGlyph != null)
            {
                _playPauseGlyph.Data = playPauseGlyph;
            }
            SeekPlayPauseGlyph.Data = playPauseGlyph;
            ApplySeekGlyphs();

            UpdateAlbumArt();
        }

        private Geometry GetGlyph(string resourceKey)
        {
            // The play and pause glyphs can be given a Geometry of their own per monitor ("MediaGlyphPlay" and
            // "MediaGlyphPause" in monitor-adjustments.json) - one drawn for that monitor's scale, so its pixels come out evenly.
            string overrideTag = resourceKey switch
            {
                "MediaPlayerPlayGeometry" => "MediaGlyphPlay",
                "MediaPlayerPauseGeometry" => "MediaGlyphPause",
                _ => null,
            };
            if (overrideTag != null)
            {
                string deviceName = (Window.GetWindow(this) as Taskbar)?.Screen.DeviceName;
                string figures = MonitorAdjustments.Get(deviceName, overrideTag).Geometry;
                if (!string.IsNullOrWhiteSpace(figures))
                {
                    try
                    {
                        Geometry custom = Geometry.Parse(figures);
                        custom.Freeze();
                        return custom;
                    }
                    catch (Exception ex) when (ex is FormatException or InvalidOperationException)
                    {
                        // An invalid one is ignored, as for every other Geometry in that file.
                    }
                }
            }

            if (TryFindResource(resourceKey) is Geometry geometry)
            {
                return geometry;
            }

            return Geometry.Empty;
        }

        private bool _albumArtIsAppIcon;

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ImageSource, object> LogoImages = new();

        // A cover is opaque; a logo has a good part of it clear (a tenth of its pixels, at the least).
        private static bool IsTransparentLogo(ImageSource image)
        {
            if (image is not System.Windows.Media.Imaging.BitmapSource bitmap)
            {
                return false;
            }

            if (LogoImages.TryGetValue(bitmap, out object known))
            {
                return known != null;
            }

            bool logo = false;
            try
            {
                var converted = new System.Windows.Media.Imaging.FormatConvertedBitmap(bitmap, PixelFormats.Pbgra32, null, 0);
                int width = converted.PixelWidth;
                int height = converted.PixelHeight;
                if (width > 0 && height > 0 && width * height <= 512 * 512)
                {
                    var pixels = new byte[width * height * 4];
                    converted.CopyPixels(pixels, width * 4, 0);
                    int clear = 0;
                    for (int i = 3; i < pixels.Length; i += 4)
                    {
                        if (pixels[i] < 200)
                        {
                            clear++;
                        }
                    }

                    logo = clear * 10 >= width * height;
                }
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException)
            {
                // Taken as a cover.
            }

            LogoImages.Add(bitmap, logo ? new object() : null);
            return logo;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ImageSource, object> BlankImages = new();

        // The image, or null if it has nothing to see (all its pixels clear).
        private static ImageSource Visible(ImageSource image)
        {
            if (image is not System.Windows.Media.Imaging.BitmapSource bitmap)
            {
                return image;
            }

            if (BlankImages.TryGetValue(bitmap, out object blank))
            {
                return blank == null ? image : null;
            }

            bool hasPixels = true;
            try
            {
                var converted = new System.Windows.Media.Imaging.FormatConvertedBitmap(bitmap, PixelFormats.Pbgra32, null, 0);
                int width = converted.PixelWidth;
                int height = converted.PixelHeight;
                if (width > 0 && height > 0 && width * height <= 512 * 512)
                {
                    var pixels = new byte[width * height * 4];
                    converted.CopyPixels(pixels, width * 4, 0);
                    hasPixels = false;
                    for (int i = 3; i < pixels.Length; i += 4)
                    {
                        if (pixels[i] > 8)
                        {
                            hasPixels = true;
                            break;
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException)
            {
                // Taken as art.
            }

            BlankImages.Add(bitmap, hasPixels ? null : new object());
            return hasPixels ? image : null;
        }

        private bool _seekArtWidthHooked;

        // The slider takes what the width of the art (or of what it would be) leaves of the row: that less the buttons, the time and 12.8
        // (what the binding it was gave: RemainingWidthConverter with "12.8,30").
        private System.Windows.Data.MultiBinding _sliderWidthBinding;

        // With a picture the slider's width is the XAML's binding, as it always was. With none it is set here (replacing the binding, which is
        // put back when there is a picture again): there is no picture to line the row up with, and it left a gap at each end, so the row is
        // as wide as the popup's room and the slider takes the rest.
        private void UpdateSeekSliderWidth()
        {
            if (_sliderWidthBinding == null)
            {
                _sliderWidthBinding = System.Windows.Data.BindingOperations.GetMultiBinding(SeekSlider, FrameworkElement.WidthProperty);
            }

            if (SeekAlbumArtImage.Visibility == Visibility.Visible)
            {
                if (_sliderWidthBinding != null && System.Windows.Data.BindingOperations.GetMultiBindingExpression(SeekSlider, FrameworkElement.WidthProperty) == null)
                {
                    System.Windows.Data.BindingOperations.SetBinding(SeekSlider, FrameworkElement.WidthProperty, _sliderWidthBinding);
                }

                return;
            }

            double total = SeekArtWidthRef.ActualWidth > 0 ? SeekArtWidthRef.ActualWidth : SeekArtWidthRef.Width;
            if (double.IsNaN(total) || total <= 0 || SeekControlsRow.ActualWidth <= 0 || SeekSlider.ActualWidth <= 0)
            {
                return;
            }

            double width = Math.Max(30, total - (SeekControlsRow.ActualWidth - SeekSlider.ActualWidth));
            if (double.IsNaN(SeekSlider.Width) || Math.Abs(SeekSlider.Width - width) > 0.01)
            {
                SeekSlider.Width = width;
            }
        }

        // The popup is as wide as its art is, whatever the track: with no art the art's width is what it would be (its height is worked out
        // from the buttons and the time whether there is a picture or not), so the slider and the popup do not shrink to nothing.
        private void UpdateSeekArtWidthRef()
        {
            if (!_seekArtWidthHooked)
            {
                _seekArtWidthHooked = true;
                SeekAlbumArtImage.SizeChanged += (s, e) => UpdateSeekArtWidthRef();
                SeekFrame.LayoutUpdated += (s, e) =>
                {
                    if (SeekPopup.IsOpen)
                    {
                        UpdateSeekSliderWidth();
                        UpdatePopupArtFade();
                    }
                };
                UpdateSeekSliderWidth();
                System.ComponentModel.DependencyPropertyDescriptor.FromProperty(FrameworkElement.HeightProperty, typeof(System.Windows.Controls.Image))
                    ?.AddValueChanged(SeekAlbumArtImage, (s, e) => UpdateSeekArtWidthRef());
            }

            // With a picture the popup is as wide as the picture and this has no width at all, so nothing is changed from how it was.
            double width = 0;
            if (SeekAlbumArtImage.Visibility != Visibility.Visible)
            {
                double height = SeekAlbumArtImage.Height;
                // The width the art would have, and what its margins (8.4 each side) hold between the row and the frame less the 2 this has
                // (with a picture the row is that much wider than the picture, so the gap to the frame is the picture's margin less that).
                width = double.IsNaN(height) || height <= 0 ? 0 : Math.Min(height, SeekAlbumArtImage.MaxHeight) + 12.8;
            }

            if (double.IsNaN(SeekArtWidthRef.Width) || Math.Abs(SeekArtWidthRef.Width - width) > 0.01)
            {
                SeekArtWidthRef.Width = width;
            }

            UpdateSeekSliderWidth();
            UpdatePopupArtFade();
        }

        private void UpdateAlbumArt()
        {
            // Falls back to the source app's own taskbar icon (e.g. foobar2000's) when the track
            // itself has no embedded/reported cover art, instead of showing nothing - any player,
            // not just one specific app. FindSourceAppWindow does a small linear search, so it's
            // looked up once and reused for both images below rather than twice.
            ApplicationWindow sourceWindow = Settings.Instance.ShowMediaPlayerAlbumArt ? FindSourceAppWindow() : null;

            // An image with nothing in it (a source that has no cover, and an icon the system gives blank) is no art: it left an empty
            // gap where the art would be.
            ImageSource cover = Settings.Instance.ShowMediaPlayerAlbumArt ? Visible(_sessionManager?.Thumbnail) : null;
            ImageSource art = cover ?? (Settings.Instance.ShowMediaPlayerAlbumArt ? Visible(sourceWindow?.Icon) : null);

            // The app's icon in place of a cover, or a logo the player gives as the cover (VLC's cone, foobar2000's logo): it has clear parts,
            // which the VU meter shows behind.
            _albumArtIsAppIcon = art != null && (cover == null || IsTransparentLogo(cover));

            AlbumArtImage.Source = art;
            // Hidden, not Visible/Collapsed: it still reserves its normal layout slot (used
            // to anchor the Adorner's base position/size) but is never actually painted -
            // the Adorner-hosted copy is what's shown. See UpdateAlbumArtAdorner.
            AlbumArtImage.Visibility = art == null ? Visibility.Collapsed : Visibility.Hidden;

            // The seek popup's own copy - a plain Image (Stretch="Uniform", see the XAML's own
            // remarks), so it paints directly and just needs an ordinary Visible/Collapsed
            // toggle. Uses LargeThumbnail, not the same (deliberately icon-sized) Thumbnail the
            // taskbar row uses, since the popup shows it much bigger - the app icon fallback has
            // no separate large version, so it's reused as-is here too (a small icon, upscaled by
            // the popup's own Image, beats nothing).
            ImageSource largeArt = Settings.Instance.ShowMediaPlayerAlbumArt ? Visible(_sessionManager?.LargeThumbnail) ?? Visible(sourceWindow?.Icon) : null;
            SeekAlbumArtImage.Source = largeArt;
            SeekAlbumArtImage.Visibility = largeArt == null ? Visibility.Collapsed : Visibility.Visible;
            UpdateSeekArtWidthRef();
            UpdateSeekAccent(largeArt ?? art);

            if (art == null)
            {
                RemoveAlbumArtAdorner();
            }
            else
            {
                // AlbumArtImage.ActualWidth/Height (used below) isn't accurate until layout
                // has run at least once after the Visibility change above, so defer.
                Dispatcher.BeginInvoke(new Action(UpdateAlbumArtAdorner), System.Windows.Threading.DispatcherPriority.Loaded);
            }

            // Album art appearing/disappearing changes how much space TrackTextHost is pushed
            // over by, which is exactly what the VU meter's own left edge is measured from - see
            // UpdateVuMeterOffset. Deferred for the same reason as UpdateAlbumArtAdorner above.
            Dispatcher.BeginInvoke(new Action(UpdateVuMeterOffset), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        /// <summary>
        /// Creates (on first use) or refreshes the Adorner-hosted copy of AlbumArtImage that's
        /// actually shown on screen. Rendering through an Adorner - rather than AlbumArtImage
        /// itself - means a per-monitor MonitorAdjustments offset can push the art outside
        /// AlbumArtImage's own layout bounds without the Tray GroupBox's Padding/
        /// BorderThickness (or any other ancestor's) clipping it. See
        /// Utilities/UIElementAdorner.cs for why an Adorner specifically achieves that.
        /// </summary>
        private void UpdateAlbumArtAdorner()
        {
            if (AlbumArtImage.Source == null)
            {
                RemoveAlbumArtAdorner();
                return;
            }

            AdornerLayer layer = AdornerLayer.GetAdornerLayer(AlbumArtImage);
            if (layer == null)
            {
                return;
            }

            if (_albumArtAdorner == null)
            {
                // A Rectangle filled with an ImageBrush, not an Image element - an Image with
                // Stretch="UniformToFill" can both report a DesiredSize larger than its own
                // explicit Width/Height when the source's aspect ratio doesn't match the box
                // (e.g. a browser's widescreen video-frame thumbnail vs. square album art), and
                // anchor its crop to that inflated size instead of the actually-arranged one -
                // showing an off-center sliver of the source instead of a centered crop. A Brush
                // isn't a FrameworkElement with its own Measure/Arrange pass, so it has neither
                // problem: it simply paints, UniformToFill-cropped and centered (ImageBrush's
                // default AlignmentX/Y), within whatever area it's given. Same technique already
                // used for the weather icon (see WeatherDisplay.xaml's Rectangle/OpacityMask).
                _albumArtBrush = new ImageBrush { Stretch = Stretch.UniformToFill };
                _albumArtVisual = new Rectangle
                {
                    Fill = _albumArtBrush,
                    SnapsToDevicePixels = true,
                    UseLayoutRounding = true,
                    Cursor = Cursors.Hand,
                };
                RenderOptions.SetBitmapScalingMode(_albumArtVisual, BitmapScalingMode.HighQuality);
                _albumArtVisual.MouseLeftButtonUp += ActivateSourceApp;
                _albumArtVisual.MouseWheel += MediaPlayer_OnMouseWheel;

                // The explicit size lives on this wrapping Border - a plain Rectangle sizes
                // itself from whatever space it's arranged into, so the Border is what actually
                // establishes (and, via ClipToBounds, enforces) the fixed square box.
                _albumArtContainer = new Border
                {
                    ClipToBounds = true,
                    Child = _albumArtVisual,
                };

                _albumArtAdorner = new UIElementAdorner(AlbumArtImage, _albumArtContainer, isHitTestVisible: true);
                layer.Add(_albumArtAdorner);
            }

            string deviceName = (Window.GetWindow(this) as Taskbar)?.Screen.DeviceName;
            MonitorOffsetValue offset = MonitorAdjustments.Get(deviceName, "MediaAlbumArt");

            // AlbumArtImage.Width/Height (the style-set explicit value), not ActualWidth/
            // ActualHeight - ActualWidth inherits the exact same Image+UniformToFill inflation
            // this whole fix is working around, so it can't be trusted as a fallback either.
            double width = offset.Width ?? AlbumArtImage.Width;
            double height = offset.Height ?? AlbumArtImage.Height;

            // Faded, the box is wider: a way out on each side of the art, which is where it was (see MediaPlayer.ArtFade.cs).
            bool fades = ArtFades;
            double tail = fades ? width * ArtTail : 0;
            _albumArtContainer.Width = width + 2 * tail;
            _albumArtContainer.Height = height;
            _albumArtBrush.Stretch = fades ? Stretch.Fill : Stretch.UniformToFill;
            _albumArtBrush.ImageSource = fades
                ? FadedArt(AlbumArtImage.Source, width, height, VisualTreeHelper.GetDpi(this).DpiScaleX * (offset.Scale ?? 1))
                : AlbumArtImage.Source;

            // On the container, not _albumArtVisual: the Image now sits inside a fixed-size
            // clipped Border (see above), so a transform on the Image itself shifts its content
            // within that fixed clip window - cropping it off-center - instead of moving the
            // whole box the way this offset is meant to. Transforming the container moves/scales
            // the box (clip window and all) as a single unit, leaving the image centered and
            // cleanly UniformToFill-cropped inside it.
            bool hasScale = offset.Scale.HasValue && offset.Scale.Value != 1;
            if (offset.X != 0 || offset.Y != 0 || hasScale || fades)
            {
                var group = new TransformGroup();

                if (hasScale)
                {
                    // About the middle of the art itself, not of the box with its way out.
                    group.Children.Add(new ScaleTransform(offset.Scale.Value, offset.Scale.Value, tail + width / 2, height / 2));
                }

                group.Children.Add(new TranslateTransform(offset.X - tail, offset.Y));
                _albumArtContainer.RenderTransform = group;
            }
            else
            {
                _albumArtContainer.RenderTransform = null;
            }

            if (offset.BitmapScaling != null && Enum.TryParse(offset.BitmapScaling, out BitmapScalingMode scalingMode))
            {
                RenderOptions.SetBitmapScalingMode(_albumArtVisual, scalingMode);
            }

            _albumArtAdorner.InvalidateMeasure();
        }

        /// <summary>The album art as it is shown (null without any): see MediaGlassPane.</summary>
        internal FrameworkElement ArtFrame => _albumArtContainer;

        private void RemoveAlbumArtAdorner()
        {
            if (_albumArtAdorner == null)
            {
                return;
            }

            AdornerLayer.GetAdornerLayer(AlbumArtImage)?.Remove(_albumArtAdorner);
            _albumArtAdorner = null;
            _albumArtContainer = null;
            _albumArtVisual = null;
            _albumArtBrush = null;
        }

        // How far in from its left end the VU meter comes up, for a player that is not Spotify.
        private const double VuMeterSoftEnd = 14;

        private void UpdateVuMeterOffset()
        {
            // Reads the same per-monitor "VuMeterContainer" tag this element is itself tagged
            // with in XAML - not applied automatically via MonitorOffset.Apply because X/Y here
            // mean an ADDITIONAL nudge on top of the left-shift computed below, and Width/Height
            // need the "or fall back to the natural layout-derived value" logic MonitorOffset.
            // Apply doesn't have, the same way UpdateAlbumArtAdorner reads "MediaAlbumArt" for
            // _albumArtContainer instead of relying on AlbumArtImage's own automatic tag.
            string deviceName = (Window.GetWindow(this) as Taskbar)?.Screen.DeviceName;
            MonitorOffsetValue offset = MonitorAdjustments.Get(deviceName, "VuMeterContainer");

            // TrackTextHost's own top-left relative to MediaPlayerRoot - already accounts for
            // the album art's reserved width (zero when collapsed, its full box+margin when
            // shown) and any per-monitor MonitorAdjustments margin/offset on either element,
            // without duplicating that math here. VuMeterContainer's own untransformed position
            // already starts here too (it's TrackTextHost's own first child) - shifting it left
            // by exactly this amount moves its start back to the tray box's own left edge.
            Point trackTextHostOrigin = TrackTextHost.TransformToVisual(MediaPlayerRoot).Transform(new Point(0, 0));

            // The album art and the transport buttons come before the text, and the meter starts at the art, the first of them.
            double leftOffset = Math.Max(0, trackTextHostOrigin.X);

            // TrackText's own ActualWidth capped by TrackTextHost's own MaxWidth (its Style's
            // fixed 150, not its dynamic ActualWidth) - the actual glyph width for short text,
            // or the marquee's own visible-width ceiling for a long/scrolling title. Deliberately
            // NOT TrackTextHost.ActualWidth: VuMeterContainer is now a plain sibling INSIDE
            // TrackTextHost's own Grid (see MediaPlayer.xaml), so before UpdateMarquee has
            // explicitly pinned TrackTextHost's own Width for the current track, Grid falls back
            // to auto-sizing itself from the MAX of its children's own DesiredSize - which would
            // include VuMeterContainer's own (possibly still-stale, from the previous track)
            // large Width, inflating TrackTextHost.ActualWidth right back into whatever the bar
            // last reached, in a feedback loop that never actually shrinks down to the real text.
            // MaxWidth is a fixed Style constant, immune to that. Measured from the tray box's
            // own left edge instead of from TrackTextHost's, so a bar can grow past
            // TrackTextHost's own left edge and behind the album art before it starts covering
            // any of the actual text. offset.Width, when set, overrides this outright, same as
            // every other MonitorOffset-tagged Width.
            double textWidth = Math.Min(TrackText.ActualWidth, GetTrackTextMaxWidth());
            double naturalWidth = leftOffset + Math.Max(0, textWidth);
            // X nudges the meter's left edge only: the width absorbs it, so the right edge stays on the end of the text. It is tuned for the album
            // art, which the meter starts behind; without art there is nothing to nudge past (the meter starts at the first button), so X is
            // 0 unless "VuMeterContainerNoArt" says otherwise.
            // A transparent logo (the app's icon, where there is no cover) is not something the meter starts behind: it starts at the tray box's
            // edge, as it does with no art, and shows through the logo.
            bool coverShown = Settings.Instance.ShowMediaPlayerAlbumArt && AlbumArtImage.Source != null && !_albumArtIsAppIcon;
            double nudgeX = coverShown ? offset.X : MonitorAdjustments.Get(deviceName, "VuMeterContainerNoArt").X;
            _vuMeterMaxWidth = offset.Width ?? Math.Max(0, naturalWidth - nudgeX);

            VuMeterContainer.Width = _vuMeterMaxWidth;
            VuMeterFillLeft.Width = _vuMeterMaxWidth;
            VuMeterFillRight.Width = _vuMeterMaxWidth;

            // Centered vertically in the row (what a Grid cell did before the meter moved into a Canvas -
            // see its remarks in MediaPlayer.xaml), at whatever height was asked for.
            double rowHeight = TrackTextHost.ActualHeight;
            double meterHeight = offset.Height ?? rowHeight;
            VuMeterContainer.Height = meterHeight;
            // The meter's left end. With any player but Spotify it blurs away over a short way; Spotify's (in the cover's colour) only
            // comes in with the art it is behind, where that blurs away, or its end would show through there.
            VuMeterContainer.OpacityMask = !IsSpotifySource ? ArtRamp(0, VuMeterSoftEnd)
                : coverShown && ArtFades && _albumArtContainer != null ? ArtRamp(0, _albumArtContainer.Height * ArtSoftEdge) : null;
            Canvas.SetLeft(VuMeterContainer, 0);
            Canvas.SetTop(VuMeterContainer, (rowHeight - meterHeight) / 2);
            VuMeterContainer.RenderTransform = new TranslateTransform(nudgeX - leftOffset, offset.Y);
        }

        /// <summary>
        /// Builds the three transport buttons in code (rather than XAML) and hosts each in its
        /// own Adorner anchored to a same-styled, always-Hidden spacer left behind in the
        /// StackPanel (see MediaPlayer.xaml) to reserve their layout slot. Needed for the same
        /// reason MediaAlbumArt uses an Adorner: a per-monitor MonitorAdjustments Margin/X large
        /// enough to close the gap to the tray box's edge pushes the button past the Tray
        /// GroupBox's own Padding/BorderThickness-driven clip (see Taskbar.xaml's
        /// AdornerDecorator comment) - rendering through the Adorner escapes that clip
        /// entirely, the same way it already does for the album art. The existing
        /// utilities:MonitorOffset.Tag system still applies to these buttons exactly as before,
        /// since it just tracks the live element - it doesn't care which visual parent hosts it.
        /// </summary>
        private void InitializeTransportButtonAdorners()
        {
            if (_previousButton != null)
            {
                return;
            }

            _previousButton = CreateTransportButton("MediaButtonPrevious", "MediaGlyphPrevious", "MediaPlayerPreviousGeometry", "media_previous", PreviousButton_OnClick, out _);
            _previousButton.MouseWheel += MediaPlayer_OnMouseWheel;
            _previousButtonSlide = AttachTransportButtonAdorner(PreviousButtonSpacer, _previousButton, ref _previousButtonAdorner);

            _playPauseButton = CreateTransportButton("MediaButtonPlayPause", "MediaGlyphPlayPause", "MediaPlayerPlayGeometry", "media_play_pause", PlayPauseButton_OnClick, out _playPauseGlyph);
            _playPauseButton.MouseWheel += MediaPlayer_OnMouseWheel;
            _playPauseButtonSlide = AttachTransportButtonAdorner(PlayPauseButtonSpacer, _playPauseButton, ref _playPauseButtonAdorner);

            _nextButton = CreateTransportButton("MediaButtonNext", "MediaGlyphNext", "MediaPlayerNextGeometry", "media_next", NextButton_OnClick, out _);
            _nextButton.MouseWheel += MediaPlayer_OnMouseWheel;
            _nextButtonSlide = AttachTransportButtonAdorner(NextButtonSpacer, _nextButton, ref _nextButtonAdorner);

            if (_sessionManager != null)
            {
                _playPauseGlyph.Data = GetGlyph(_sessionManager.PlaybackState == MediaPlaybackState.Playing
                    ? "MediaPlayerPauseGeometry"
                    : "MediaPlayerPlayGeometry");

                // The monitor's own glyphs (see GetGlyph) need the window this is in, which may not be known yet: again
                // once the control is laid out.
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_playPauseGlyph != null && _sessionManager != null)
                    {
                        _playPauseGlyph.Data = GetGlyph(_sessionManager.PlaybackState == MediaPlaybackState.Playing
                            ? "MediaPlayerPauseGeometry"
                            : "MediaPlayerPlayGeometry");
                    }
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            }

            // Freshly (re)created buttons default to visible - the transport buttons are always
            // shown now (the old hover-triggered swap with an in-place visualizer is gone), so
            // nothing further to fold in here.
            if (_previousButton != null)
            {
                _previousButton.Visibility = Visibility.Visible;
            }
            if (_playPauseButton != null)
            {
                _playPauseButton.Visibility = Visibility.Visible;
            }
            if (_nextButton != null)
            {
                _nextButton.Visibility = Visibility.Visible;
            }
        }

        private static Button CreateTransportButton(string buttonTag, string glyphTag, string geometryResourceKey, string tooltipResourceKey, RoutedEventHandler onClick, out SmoothPath glyph)
        {
            glyph = new SmoothPath();
            glyph.SetResourceReference(StyleProperty, "MediaPlayerGlyphStyle");
            glyph.SetResourceReference(SmoothPath.DataProperty, geometryResourceKey);
            MonitorOffset.SetTag(glyph, glyphTag);

            var button = new Button { Content = glyph };
            button.SetResourceReference(StyleProperty, "MediaPlayerButtonStyle");
            button.SetResourceReference(ToolTipProperty, tooltipResourceKey);
            button.Click += onClick;
            MonitorOffset.SetTag(button, buttonTag);

            return button;
        }

        private static TranslateTransform AttachTransportButtonAdorner(FrameworkElement spacer, FrameworkElement button, ref UIElementAdorner adorner)
        {
            AdornerLayer layer = AdornerLayer.GetAdornerLayer(spacer);
            if (layer == null)
            {
                return null;
            }

            // The slide transform goes on a plain Grid wrapping the button, not on the Adorner
            // itself - see UIElementAdorner's own remarks on why a RenderTransform set directly on
            // an Adorner doesn't work. Stretch (overriding MediaPlayerButtonStyle's own
            // VerticalAlignment="Center") instead of leaving the button Center-aligned inside this
            // wrapper: the wrapper is always arranged at exactly the button's own DesiredSize (see
            // UIElementAdorner.ArrangeOverride), so there's never really any leftover space to
            // center within, but Center still runs its (available-desired)/2 offset arithmetic
            // even when that's expected to land on exactly 0 - and at a fractional DPI scale that
            // computation landed a device pixel off often enough to visibly rest the buttons
            // 1-2px too high. Stretch skips that arithmetic entirely instead of relying on it to
            // round to zero.
            button.VerticalAlignment = VerticalAlignment.Stretch;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;

            var wrapper = new Grid();
            // Top, not the Grid default of Stretch: clipContainer below is deliberately made a
            // few px taller than the button (see ClipBottomSlack), and if wrapper were left to
            // Stretch into that extra height, the button's own explicit Height would win the
            // sizing fight but the leftover space would then split into equal top/bottom slack
            // (WPF centers a fixed-size element within a Stretch slot it can't actually fill) -
            // quietly shifting the button ~half the slack lower than its real resting position.
            // Top anchors wrapper (and so the button) flush with the top of clipContainer, exactly
            // as before slack existed, leaving 100% of the added room at the bottom where it's
            // actually needed.
            wrapper.VerticalAlignment = VerticalAlignment.Top;
            wrapper.Children.Add(button);
            var slide = new TranslateTransform();
            wrapper.RenderTransform = slide;

            // Wraps the slide wrapper in an outer container that clips to its own bounds - which
            // UIElementAdorner.ArrangeOverride would otherwise size to exactly the button's own
            // natural DesiredSize (Stretch above means that's never inflated by any centering
            // slop). Since Clip is evaluated in this container's own LOCAL space, BEFORE the
            // wrapper's RenderTransform is applied to what's inside it, the clip rect itself stays
            // fixed at that resting position while the button slides within/past it - so sliding
            // down visibly sinks the button below a hard edge and gets it swallowed there, instead
            // of just floating freely past the tray box with nothing to cut it off.
            //
            // ClipBottomSlack extends that clip window a few px past the button's own bare height
            // - a per-monitor MonitorOffset Y nudge on the button (e.g. the current +2ish DIPs
            // used to align it against the tray box) is a RenderTransform on the button itself,
            // applied entirely independently of this clip container's own size, so without this
            // slack the clip window (sized to the button's UN-nudged height) would permanently
            // slice off the bottom of the nudged-down button's own outline even at rest. Bound to
            // the real BUTTON's own ActualHeight, not the spacer's - the spacer's own tag
            // (MediaButtonPreviousSpacer/etc., separate from the button's own MediaButtonPrevious/
            // etc.) is only ever given Width/Margin overrides, never Height, so a per-monitor
            // custom Height (e.g. "MediaButtonPrevious": {"Height": 19}) only ever lands on the
            // button, never the spacer; binding to the spacer here previously ignored that
            // override entirely and re-derived a height from the spacer's own default, unrelated
            // size instead - which is why a requested 19 could never actually render as 19. Safe
            // from feedback: Height is explicit on the button (not Stretch-derived), so
            // button.ActualHeight never depends on how much room this container itself ends up
            // giving it.
            const double clipBottomSlack = 4;
            var clipContainer = new Grid { ClipToBounds = true };
            var clipHeightBinding = new MultiBinding { Converter = new SumWidthsConverter(), ConverterParameter = clipBottomSlack.ToString(System.Globalization.CultureInfo.InvariantCulture) };
            clipHeightBinding.Bindings.Add(new Binding(nameof(ActualHeight)) { Source = button });
            clipContainer.SetBinding(FrameworkElement.HeightProperty, clipHeightBinding);
            // A few DIPs wider than the button as well: the nudge of the monitor's tag moves the button right inside this box, and its right edge
            // (the line of the glass under the pointer) was cut by it.
            var clipWidthBinding = new MultiBinding { Converter = new SumWidthsConverter(), ConverterParameter = "4" };
            clipWidthBinding.Bindings.Add(new Binding(nameof(ActualWidth)) { Source = button });
            clipContainer.SetBinding(FrameworkElement.WidthProperty, clipWidthBinding);
            wrapper.HorizontalAlignment = HorizontalAlignment.Left;
            clipContainer.Children.Add(wrapper);

            // The soft shadow of the button's glyph behind it, outside the clip (a shadow is wider than the button).
            var shadowed = new Grid();
            shadowed.Children.Add(new SoftShadowLayer { Source = clipContainer });
            shadowed.Children.Add(clipContainer);
            adorner = new UIElementAdorner(spacer, shadowed, isHitTestVisible: true);
            layer.Add(adorner);
            return slide;
        }

        private void RemoveTransportButtonAdorners()
        {
            RemoveTransportButtonAdorner(PreviousButtonSpacer, ref _previousButtonAdorner);
            RemoveTransportButtonAdorner(PlayPauseButtonSpacer, ref _playPauseButtonAdorner);
            RemoveTransportButtonAdorner(NextButtonSpacer, ref _nextButtonAdorner);

            _previousButton = null;
            _playPauseButton = null;
            _nextButton = null;
            _playPauseGlyph = null;
            _previousButtonSlide = null;
            _playPauseButtonSlide = null;
            _nextButtonSlide = null;
        }

        private static void RemoveTransportButtonAdorner(FrameworkElement spacer, ref UIElementAdorner adorner)
        {
            if (adorner == null)
            {
                return;
            }

            AdornerLayer.GetAdornerLayer(spacer)?.Remove(adorner);
            adorner = null;
        }

        /// <summary>
        /// Finds the taskbar's own ApplicationWindow for the current media session's source app -
        /// shared by ActivateSourceApp (click-to-activate) and UpdateAlbumArt (icon fallback when
        /// there's no album art).
        ///
        /// SMTC's SourceAppUserModelId is a real AppUserModelID for UWP apps, matching
        /// ApplicationWindow.AppUserModelID directly - but for a classic desktop app that never
        /// explicitly registered one (foobar2000, Spotify, Discord, ...; empirically most of
        /// them), it falls back to "{exe filename}.exe", which ManagedShell's AppUserModelID
        /// never populates (it stays "") - so that case is matched against the executable
        /// filename portion of WinFileName instead, which is populated for every window.
        /// </summary>
        private ApplicationWindow FindSourceAppWindow()
        {
            return FindAppWindow(_sessionManager?.SourceAppUserModelId);
        }

        // A browser's media session has an opaque AppUserModelID that no window carries, but the browser
        // puts the playing page's title in its window title - good enough to tell which app it is.
        private ApplicationWindow FindWindowByTitle(string mediaTitle)
        {
            if (string.IsNullOrWhiteSpace(mediaTitle) || mediaTitle.Length < 6 || ShellManager?.Tasks?.GroupedWindows == null)
            {
                return null;
            }

            foreach (object item in ShellManager.Tasks.GroupedWindows)
            {
                if (item is ApplicationWindow window && window.Title != null &&
                    window.Title.Contains(mediaTitle, StringComparison.OrdinalIgnoreCase))
                {
                    return window;
                }
            }

            return null;
        }

        // "Helium" (from "Helium.BRVOO...") -> a window of the app with that name, for its icon.
        private ApplicationWindow FindWindowByAppName(string appName)
        {
            if (string.IsNullOrWhiteSpace(appName) || ShellManager?.Tasks?.GroupedWindows == null)
            {
                return null;
            }

            foreach (object item in ShellManager.Tasks.GroupedWindows)
            {
                if (item is ApplicationWindow window &&
                    (string.Equals(window.WinFileDescription, appName, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(System.IO.Path.GetFileNameWithoutExtension(window.WinFileName), appName, StringComparison.OrdinalIgnoreCase) ||
                     // a browser window's title ends with the browser's name: "New tab - Helium"
                     (window.Title != null && window.Title.EndsWith(" " + appName, StringComparison.OrdinalIgnoreCase))))
                {
                    return window;
                }
            }

            return null;
        }

        // A browser's AppUserModelID is a machine-generated hash ("BRVOONR7XJLVKDHZURXJZLAJOM"), not a name.
        private static bool IsOpaqueAppId(string aumid)
        {
            if (string.IsNullOrEmpty(aumid) || aumid.Length < 16)
            {
                return false;
            }

            foreach (char c in aumid)
            {
                if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')))
                {
                    return false;
                }
            }

            return true;
        }

        // For such an opaque ID, when the playing tab isn't the one its window's title shows: the browser
        // window itself still gives the name and icon. A Chromium window's title ends with the browser's
        // name ("New tab - Helium"), which tells browsers from other Chromium-based apps; only trusted
        // when exactly one browser is running, since nothing links the ID to a particular one.
        private ApplicationWindow FindBrowserWindow(string aumid)
        {
            if (!IsOpaqueAppId(aumid) || ShellManager?.Tasks?.GroupedWindows == null)
            {
                return null;
            }

            ApplicationWindow found = null;

            foreach (object item in ShellManager.Tasks.GroupedWindows)
            {
                if (item is not ApplicationWindow window || window.ClassName != "Chrome_WidgetWin_1" ||
                    string.IsNullOrWhiteSpace(window.WinFileDescription) || string.IsNullOrEmpty(window.Title) ||
                    !window.Title.EndsWith(window.WinFileDescription, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (found != null && !string.Equals(found.WinFileName, window.WinFileName, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                found ??= window;
            }

            return found;
        }

        private ApplicationWindow FindAppWindow(string aumid)
        {
            if (string.IsNullOrEmpty(aumid) || ShellManager?.Tasks?.GroupedWindows == null)
            {
                return null;
            }

            foreach (object item in ShellManager.Tasks.GroupedWindows)
            {
                if (item is not ApplicationWindow window)
                {
                    continue;
                }

                bool isMatch = (!string.IsNullOrEmpty(window.AppUserModelID)
                        && string.Equals(window.AppUserModelID, aumid, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrEmpty(window.WinFileName)
                        && string.Equals(System.IO.Path.GetFileName(window.WinFileName), aumid, StringComparison.OrdinalIgnoreCase));

                if (isMatch)
                {
                    return window;
                }
            }

            return null;
        }

        /// <summary>
        /// Toggles the current media session's app window - the same thing clicking its taskbar
        /// button would do: brings it to the foreground if it isn't already active, or minimizes
        /// it if it is (so clicking the album art a second time puts the app back out of the way
        /// instead of doing nothing).
        /// </summary>
        private void ActivateSourceApp(object sender, MouseButtonEventArgs e)
        {
            ApplicationWindow window = FindSourceAppWindow();
            if (window == null)
            {
                return;
            }

            if (_sourceAppShown && !window.IsMinimized)
            {
                window.Minimize();
                _sourceAppShown = false;
            }
            else
            {
                window.BringToFront();
                _sourceAppShown = true;
            }
        }

        private async void PreviousButton_OnClick(object sender, RoutedEventArgs e)
        {
            if (_sessionManager != null)
            {
                await _sessionManager.SkipPreviousAsync();
            }
        }

        private async void PlayPauseButton_OnClick(object sender, RoutedEventArgs e)
        {
            if (_sessionManager != null)
            {
                await _sessionManager.TogglePlayPauseAsync();
            }
        }

        private async void NextButton_OnClick(object sender, RoutedEventArgs e)
        {
            if (_sessionManager != null)
            {
                await _sessionManager.SkipNextAsync();
            }
        }

        private void UserControl_Unloaded(object sender, RoutedEventArgs e)
        {
            Settings.Instance.PropertyChanged -= Settings_PropertyChanged;
            MonitorAdjustments.Changed -= MonitorAdjustments_Changed;
            PopupSlide.WindowSlideChanged -= OnWindowSlideChanged;
            DetachBarWheel();
            Stop();
            _isLoaded = false;
            Players.Remove(this);
        }

        // The control itself is a few pixels taller than the tray box's inner area on some taskbar heights;
        // WPF would clip it (and so the VU meter) to that area - see UnclippedStackPanel.
        protected override Geometry GetLayoutClip(Size layoutSlotSize) => null;

        private void MonitorAdjustments_Changed(object sender, EventArgs e)
        {
            // Fires on a background (file-watcher) thread.
            Dispatcher.BeginInvoke(new Action(UpdateAlbumArtAdorner));
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (LoadMarqueeSettings())
                {
                    SyncMarquees();
                }
            }));
            Dispatcher.BeginInvoke(new Action(UpdateMarquee));
            Dispatcher.BeginInvoke(new Action(UpdateVuMeterOffset));
        }
    }
}
