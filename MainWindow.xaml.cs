using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace FloatingMusicPlayer;

public partial class MainWindow : Window
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;

    private readonly DispatcherTimer _uiTimer;
    private readonly DispatcherTimer _visualTimer;
    private readonly LinearGradientBrush _rgbGradient;

    private bool _isDraggingSlider;
    private bool _isCollapsed;
    private bool _isAnimating;
    private bool _isPlaying;
    private bool _autoCollapseEnabled = true;
    private bool _anchorRight;
    private bool _anchorBottom;

    private TimeSpan _positionAtSync = TimeSpan.Zero;
    private TimeSpan _duration = TimeSpan.Zero;
    private DateTime _syncUtc = DateTime.UtcNow;

    private double _expandedLeft;
    private double _expandedTop;
    private double _animationFromLeft;
    private double _animationFromTop;
    private double _animationFromWidth;
    private double _animationFromHeight;
    private double _animationToLeft;
    private double _animationToTop;
    private double _animationToWidth;
    private double _animationToHeight;

    private DateTime _animationStarted;
    private double _rgbAngle;
    private string _lastTitle = "";
    private string _lastArtist = "";
    private long _mediaRefreshVersion;

    private const double ExpandedWidth = 390;
    private const double ExpandedHeight = 154;
    private const double CompactSize = 93; // 50% larger than the previous 62px compact mode
    private const double AnimationDurationMs = 520;

    public MainWindow()
    {
        InitializeComponent();
        _rgbGradient = (LinearGradientBrush)FindResource("RgbGradient");

        _uiTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        _uiTimer.Tick += (_, _) => UpdateClock();

        _visualTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _visualTimer.Tick += VisualTimer_Tick;

        Loaded += MainWindow_Loaded;
        LocationChanged += MainWindow_LocationChanged;
        Closed += (_, _) =>
        {
            _uiTimer.Stop();
            _visualTimer.Stop();
        };
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _expandedLeft = Left;
        _expandedTop = Top;

        _uiTimer.Start();
        _visualTimer.Start();

        TrackTitle.Text = "Подключение музыки...";
        ArtistText.Text = "Ожидание музыкального проигрывателя";

        // The window is shown first; media-session initialization happens afterward.
        await InitializeMediaAsync();
    }

    private void MainWindow_LocationChanged(object? sender, EventArgs e)
    {
        if (!_isCollapsed && !_isAnimating && IsLoaded)
        {
            _expandedLeft = Left;
            _expandedTop = Top;
        }
    }

    private void VisualTimer_Tick(object? sender, EventArgs e)
    {
        // Rotate the RGB gradient to create a continuously moving spectrum.
        _rgbAngle = (_rgbAngle + 0.85) % 360.0;
        double radians = _rgbAngle * Math.PI / 180.0;
        double dx = Math.Cos(radians) * 0.5;
        double dy = Math.Sin(radians) * 0.5;
        _rgbGradient.StartPoint = new Point(0.5 - dx, 0.5 - dy);
        _rgbGradient.EndPoint = new Point(0.5 + dx, 0.5 + dy);

        if (!_isAnimating)
            return;

        double elapsed = (DateTime.UtcNow - _animationStarted).TotalMilliseconds;
        double t = Math.Clamp(elapsed / AnimationDurationMs, 0.0, 1.0);
        // Quintic ease-in-out: a gentler start and finish for a more fluid motion.
        double eased = t * t * t * (t * (t * 6.0 - 15.0) + 10.0);

        Left = Lerp(_animationFromLeft, _animationToLeft, eased);
        Top = Lerp(_animationFromTop, _animationToTop, eased);
        Width = Lerp(_animationFromWidth, _animationToWidth, eased);
        Height = Lerp(_animationFromHeight, _animationToHeight, eased);

        if (t >= 1.0)
        {
            Left = _animationToLeft;
            Top = _animationToTop;
            Width = _animationToWidth;
            Height = _animationToHeight;
            _isAnimating = false;
        }
    }

    private static double Lerp(double from, double to, double amount)
        => from + (to - from) * amount;

    private void StartWindowAnimation(double targetLeft, double targetTop,
                                      double targetWidth, double targetHeight)
    {
        _animationFromLeft = Left;
        _animationFromTop = Top;
        _animationFromWidth = Width;
        _animationFromHeight = Height;

        _animationToLeft = targetLeft;
        _animationToTop = targetTop;
        _animationToWidth = targetWidth;
        _animationToHeight = targetHeight;

        _animationStarted = DateTime.UtcNow;
        _isAnimating = true;
    }

    private void Window_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_isAnimating || !_isCollapsed)
            return;

        _isCollapsed = false;

        // Expand away from the selected corner so the full widget stays on-screen.
        Rect work = SystemParameters.WorkArea;
        double targetLeft = _anchorRight ? Left + CompactSize - ExpandedWidth : Left;
        double targetTop = _anchorBottom ? Top + CompactSize - ExpandedHeight : Top;
        targetLeft = Math.Clamp(targetLeft, work.Left, work.Right - ExpandedWidth);
        targetTop = Math.Clamp(targetTop, work.Top, work.Bottom - ExpandedHeight);

        CoverColumn.Width = new GridLength(92);
        CoverFrame.Width = 88;
        CoverFrame.Height = 88;
        DetailsPanel.Visibility = Visibility.Visible;
        Card.Padding = new Thickness(9);

        _expandedLeft = targetLeft;
        _expandedTop = targetTop;
        StartWindowAnimation(targetLeft, targetTop, ExpandedWidth, ExpandedHeight);
    }

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_isAnimating || _isCollapsed || !_autoCollapseEnabled)
            return;

        Rect work = SystemParameters.WorkArea;
        double centerX = Left + Width / 2.0;
        double centerY = Top + Height / 2.0;

        _anchorRight = centerX >= work.Left + work.Width / 2.0;
        _anchorBottom = centerY >= work.Top + work.Height / 2.0;

        double targetLeft = _anchorRight ? work.Right - CompactSize : work.Left;
        double targetTop = _anchorBottom ? work.Bottom - CompactSize : work.Top;

        // Remember the expanded position aligned to the same corner.
        _expandedLeft = _anchorRight ? work.Right - ExpandedWidth : work.Left;
        _expandedTop = _anchorBottom ? work.Bottom - ExpandedHeight : work.Top;

        _isCollapsed = true;

        DetailsPanel.Visibility = Visibility.Collapsed;
        CoverColumn.Width = new GridLength(78);
        CoverFrame.Width = 72;
        CoverFrame.Height = 72;
        Card.Padding = new Thickness(3);

        StartWindowAnimation(targetLeft, targetTop, CompactSize, CompactSize);
    }

    private async Task InitializeMediaAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += (_, _) =>
                Dispatcher.InvokeAsync(async () => await AttachCurrentSessionAsync());
            await AttachCurrentSessionAsync();
        }
        catch
        {
            TrackTitle.Text = "Нет доступа к музыке";
            ArtistText.Text = "Проверьте музыкальный проигрыватель";
        }
    }

    private async Task AttachCurrentSessionAsync()
    {
        if (_session is not null)
        {
            _session.MediaPropertiesChanged -= Session_MediaPropertiesChanged;
            _session.PlaybackInfoChanged -= Session_PlaybackInfoChanged;
            _session.TimelinePropertiesChanged -= Session_TimelinePropertiesChanged;
        }

        _session = _manager?.GetCurrentSession();
        _mediaRefreshVersion++;
        _lastTitle = "";
        _lastArtist = "";

        if (_session is null)
        {
            TrackTitle.Text = "Нет воспроизведения";
            ArtistText.Text = "Откройте Spotify или браузер";
            CoverImage.Source = null;
            _isPlaying = false;
            UpdateClock();
            return;
        }

        _session.MediaPropertiesChanged += Session_MediaPropertiesChanged;
        _session.PlaybackInfoChanged += Session_PlaybackInfoChanged;
        _session.TimelinePropertiesChanged += Session_TimelinePropertiesChanged;
        await RefreshMediaAsync();
    }

    private async void Session_MediaPropertiesChanged(
        GlobalSystemMediaTransportControlsSession sender,
        MediaPropertiesChangedEventArgs args)
    {
        await Dispatcher.InvokeAsync(async () => await RefreshMediaAsync());
    }

    private async void Session_PlaybackInfoChanged(
        GlobalSystemMediaTransportControlsSession sender,
        PlaybackInfoChangedEventArgs args)
    {
        await Dispatcher.InvokeAsync(async () => await RefreshMediaAsync());
    }

    private async void Session_TimelinePropertiesChanged(
        GlobalSystemMediaTransportControlsSession sender,
        TimelinePropertiesChangedEventArgs args)
    {
        await Dispatcher.InvokeAsync(async () => await SyncTimelineAsync());
    }

    private async Task RefreshMediaAsync()
    {
        var currentSession = _session;
        if (currentSession is null)
            return;

        // Only the newest metadata request is allowed to update the cover.
        long requestVersion = ++_mediaRefreshVersion;

        try
        {
            var props = await currentSession.TryGetMediaPropertiesAsync();
            if (currentSession != _session || requestVersion != _mediaRefreshVersion)
                return;

            string title = string.IsNullOrWhiteSpace(props.Title)
                ? "Неизвестный трек" : props.Title;
            string artist = string.IsNullOrWhiteSpace(props.Artist)
                ? "Неизвестный исполнитель" : props.Artist;

            TrackTitle.Text = title;
            ArtistText.Text = artist;

            bool trackChanged = title != _lastTitle || artist != _lastArtist;

            if (trackChanged)
            {
                // Don't leave the previous track's artwork visible while the new one loads.
                CoverImage.Source = null;
            }

            if (props.Thumbnail is not null && (trackChanged || CoverImage.Source is null))
            {
                using IRandomAccessStreamWithContentType stream =
                    await props.Thumbnail.OpenReadAsync();
                using var memory = new MemoryStream();
                await stream.AsStreamForRead().CopyToAsync(memory);
                memory.Position = 0;

                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = memory;
                bitmap.EndInit();
                bitmap.Freeze();

                // A newer track may have arrived while the thumbnail was decoding.
                if (currentSession != _session || requestVersion != _mediaRefreshVersion)
                    return;

                CoverImage.Source = bitmap;
                ApplyAlbumColor(bitmap);
            }
            else if (props.Thumbnail is null && trackChanged)
            {
                CoverImage.Source = null;
            }

            if (currentSession == _session && requestVersion == _mediaRefreshVersion)
            {
                _lastTitle = title;
                _lastArtist = artist;

                var playback = currentSession.GetPlaybackInfo();
                _isPlaying = playback.PlaybackStatus ==
                    GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                PlayPauseButton.Content = _isPlaying ? "Ⅱ" : "▶";

                await SyncTimelineAsync();
            }
        }
        catch
        {
            // Some players briefly reject metadata while switching tracks.
        }
    }

    private void ApplyAlbumColor(BitmapSource source)
    {
        try
        {
            var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int width = converted.PixelWidth;
            int height = converted.PixelHeight;
            if (width <= 0 || height <= 0)
                return;

            int stride = width * 4;
            byte[] pixels = new byte[stride * height];
            converted.CopyPixels(pixels, stride, 0);

            double red = 0, green = 0, blue = 0, totalWeight = 0;
            int stepX = Math.Max(1, width / 32);
            int stepY = Math.Max(1, height / 32);

            for (int y = 0; y < height; y += stepY)
            {
                for (int x = 0; x < width; x += stepX)
                {
                    int i = y * stride + x * 4;
                    double b = pixels[i];
                    double g = pixels[i + 1];
                    double r = pixels[i + 2];
                    double max = Math.Max(r, Math.Max(g, b));
                    double min = Math.Min(r, Math.Min(g, b));
                    double saturation = max <= 0 ? 0 : (max - min) / max;
                    double weight = 0.35 + saturation;

                    red += r * weight;
                    green += g * weight;
                    blue += b * weight;
                    totalWeight += weight;
                }
            }

            if (totalWeight <= 0)
                return;

            // Darken the sampled dominant tone while keeping the card translucent.
            byte finalR = (byte)Math.Clamp((red / totalWeight) * 0.34, 8, 105);
            byte finalG = (byte)Math.Clamp((green / totalWeight) * 0.34, 8, 105);
            byte finalB = (byte)Math.Clamp((blue / totalWeight) * 0.34, 8, 105);

            Card.Background = new SolidColorBrush(
                Color.FromArgb(224, finalR, finalG, finalB));
        }
        catch
        {
            // Keep the previous background if an image format cannot be sampled.
        }
    }

    private async Task SyncTimelineAsync()
    {
        var currentSession = _session;
        if (currentSession is null)
            return;

        try
        {
            var timeline = currentSession.GetTimelineProperties();
            _duration = timeline.EndTime - timeline.StartTime;
            _positionAtSync = timeline.Position - timeline.StartTime;

            if (_positionAtSync < TimeSpan.Zero)
                _positionAtSync = TimeSpan.Zero;
            if (_duration > TimeSpan.Zero && _positionAtSync > _duration)
                _positionAtSync = _duration;

            _syncUtc = DateTime.UtcNow;

            var playback = currentSession.GetPlaybackInfo();
            _isPlaying = playback.PlaybackStatus ==
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            PlayPauseButton.Content = _isPlaying ? "Ⅱ" : "▶";

            UpdateClock();
        }
        catch { }

        await Task.CompletedTask;
    }

    private TimeSpan CurrentPosition()
    {
        var position = _positionAtSync;
        if (_isPlaying)
            position += DateTime.UtcNow - _syncUtc;

        if (position < TimeSpan.Zero)
            position = TimeSpan.Zero;
        if (_duration > TimeSpan.Zero && position > _duration)
            position = _duration;

        return position;
    }

    private void UpdateClock()
    {
        var position = CurrentPosition();

        if (!_isDraggingSlider && _duration > TimeSpan.Zero)
        {
            ProgressSlider.Maximum = _duration.TotalMilliseconds;
            ProgressSlider.Value = Math.Clamp(
                position.TotalMilliseconds, 0, _duration.TotalMilliseconds);
        }

        CurrentTimeText.Text = FormatTime(position);
        DurationText.Text = FormatTime(_duration);
    }

    private static string FormatTime(TimeSpan value)
    {
        if (value < TimeSpan.Zero)
            value = TimeSpan.Zero;

        return value.TotalHours >= 1
            ? value.ToString(@"h\:mm\:ss")
            : value.ToString(@"m\:ss");
    }

    private async void Previous_Click(object sender, RoutedEventArgs e)
    {
        if (_session is not null)
            await _session.TrySkipPreviousAsync();
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_session is not null)
            await _session.TrySkipNextAsync();
    }

    private async void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null)
            return;

        await _session.TryTogglePlayPauseAsync();
        await RefreshMediaAsync();
    }

    private void Progress_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isDraggingSlider = true;
    }

    private async void Progress_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _isDraggingSlider = false;
        if (_session is null)
            return;

        try
        {
            var timeline = _session.GetTimelineProperties();
            var target = timeline.StartTime +
                TimeSpan.FromMilliseconds(ProgressSlider.Value);

            await _session.TryChangePlaybackPositionAsync(target.Ticks);
            _positionAtSync = TimeSpan.FromMilliseconds(ProgressSlider.Value);
            _syncUtc = DateTime.UtcNow;
            UpdateClock();
        }
        catch { }
    }

    private void AutoCollapse_Click(object sender, RoutedEventArgs e)
    {
        _autoCollapseEnabled = !_autoCollapseEnabled;

        AutoCollapseButton.Content = _autoCollapseEnabled ? "📌" : "📍";
        AutoCollapseButton.ToolTip = _autoCollapseEnabled
            ? "Автосворачивание включено"
            : "Оставлять виджет раскрытым";
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left &&
            e.OriginalSource is not Button &&
            e.OriginalSource is not Slider)
        {
            try { DragMove(); }
            catch { }
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
