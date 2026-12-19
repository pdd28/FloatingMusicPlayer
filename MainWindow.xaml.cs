using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
    private readonly DispatcherTimer _metadataTimer;
    private bool _isDraggingSlider;
    private bool _isCollapsed;
    private bool _ignoreSizeChanged;
    private bool _isPlaying;
    private TimeSpan _positionAtSync = TimeSpan.Zero;
    private TimeSpan _duration = TimeSpan.Zero;
    private DateTime _syncUtc = DateTime.UtcNow;
    private double _expandedWidth = 390;
    private double _expandedHeight = 154;
    private const double CollapsedSize = 52;

    
public MainWindow()
{
    InitializeComponent();

    _uiTimer = new DispatcherTimer
    {
        Interval = TimeSpan.FromMilliseconds(100)
    };
    _uiTimer.Tick += (_, _) => UpdateClock();

    _metadataTimer = new DispatcherTimer
    {
        Interval = TimeSpan.FromSeconds(1)
    };
    _metadataTimer.Tick += async (_, _) => await RefreshMediaAsync();

    Loaded += MainWindow_Loaded;
}

private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
{
    _uiTimer.Start();
    _metadataTimer.Start();

    TrackTitle.Text = "Подключение музыки...";
    ArtistText.Text = "Ожидание музыкального проигрывателя";

    await InitializeMediaAsync();
}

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
        catch (Exception ex)
        {
            TrackTitle.Text = "Не удалось подключиться";
            ArtistText.Text = ex.Message;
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
        GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) =>
        await Dispatcher.InvokeAsync(async () => await RefreshMediaAsync());

    private async void Session_PlaybackInfoChanged(
        GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) =>
        await Dispatcher.InvokeAsync(async () => await RefreshMediaAsync());

    private async void Session_TimelinePropertiesChanged(
        GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args) =>
        await Dispatcher.InvokeAsync(async () => await SyncTimelineAsync());

    private async Task RefreshMediaAsync()
    {
        if (_session is null) return;
        try
        {
            var props = await _session.TryGetMediaPropertiesAsync();
            TrackTitle.Text = string.IsNullOrWhiteSpace(props.Title) ? "Неизвестный трек" : props.Title;
            ArtistText.Text = string.IsNullOrWhiteSpace(props.Artist) ? "Неизвестный исполнитель" : props.Artist;

            if (props.Thumbnail is not null)
            {
                using IRandomAccessStreamWithContentType stream = await props.Thumbnail.OpenReadAsync();
                using var memory = new MemoryStream();
                await stream.AsStreamForRead().CopyToAsync(memory);
                memory.Position = 0;
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = memory;
                bitmap.EndInit();
                bitmap.Freeze();
                CoverImage.Source = bitmap;
            }

            var playback = _session.GetPlaybackInfo();
            _isPlaying = playback.PlaybackStatus ==
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            PlayPauseButton.Content = _isPlaying ? "Ⅱ" : "▶";
            await SyncTimelineAsync();
        }
        catch
        {
            // Some players briefly reject metadata while switching tracks.
        }
    }

    private async Task SyncTimelineAsync()
    {
        if (_session is null) return;
        try
        {
            var timeline = _session.GetTimelineProperties();
            _duration = timeline.EndTime - timeline.StartTime;
            _positionAtSync = timeline.Position - timeline.StartTime;
            if (_positionAtSync < TimeSpan.Zero) _positionAtSync = TimeSpan.Zero;
            if (_duration > TimeSpan.Zero && _positionAtSync > _duration)
                _positionAtSync = _duration;
            _syncUtc = DateTime.UtcNow;

            var playback = _session.GetPlaybackInfo();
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
        if (position < TimeSpan.Zero) position = TimeSpan.Zero;
        if (_duration > TimeSpan.Zero && position > _duration) position = _duration;
        return position;
    }

    private void UpdateClock()
    {
        var position = CurrentPosition();
        if (!_isDraggingSlider && _duration > TimeSpan.Zero)
        {
            ProgressSlider.Maximum = _duration.TotalMilliseconds;
            ProgressSlider.Value = Math.Clamp(position.TotalMilliseconds, 0, _duration.TotalMilliseconds);
        }
        CurrentTimeText.Text = FormatTime(position);
        DurationText.Text = FormatTime(_duration);
    }

    private static string FormatTime(TimeSpan value)
    {
        if (value < TimeSpan.Zero) value = TimeSpan.Zero;
        return value.TotalHours >= 1 ? value.ToString(@"h\:mm\:ss") : value.ToString(@"m\:ss");
    }

    private async void Previous_Click(object sender, RoutedEventArgs e)
    {
        if (_session is not null) await _session.TrySkipPreviousAsync();
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_session is not null) await _session.TrySkipNextAsync();
    }

    private async void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null) return;
        await _session.TryTogglePlayPauseAsync();
        await RefreshMediaAsync();
    }

    private void Progress_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => _isDraggingSlider = true;

    private async void Progress_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _isDraggingSlider = false;
        if (_session is null) return;
        try
        {
            var timeline = _session.GetTimelineProperties();
            var target = timeline.StartTime + TimeSpan.FromMilliseconds(ProgressSlider.Value);
            await _session.TryChangePlaybackPositionAsync(target.Ticks);
            _positionAtSync = TimeSpan.FromMilliseconds(ProgressSlider.Value);
            _syncUtc = DateTime.UtcNow;
            UpdateClock();
        }
        catch { }
    }

    private void Window_MouseEnter(object sender, MouseEventArgs e)
    {
        if (!_isCollapsed) return;
        _isCollapsed = false;
        _ignoreSizeChanged = true;
        Width = Math.Max(312, _expandedWidth);
        Height = Math.Max(123, _expandedHeight);
        MinWidth = 312;
        MinHeight = 123;
        CoverFrame.Width = 88;
        CoverFrame.Height = 88;
        DetailsPanel.Visibility = Visibility.Visible;
        Card.Padding = new Thickness(9);
        _ignoreSizeChanged = false;
    }

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_isCollapsed) return;
        _expandedWidth = Math.Max(312, Width);
        _expandedHeight = Math.Max(123, Height);
        _isCollapsed = true;
        _ignoreSizeChanged = true;
        DetailsPanel.Visibility = Visibility.Collapsed;
        Card.Padding = new Thickness(4);
        CoverFrame.Width = 44;
        CoverFrame.Height = 44;
        Width = CollapsedSize;
        Height = CollapsedSize;
        MinWidth = CollapsedSize;
        MinHeight = CollapsedSize;
        _ignoreSizeChanged = false;
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_ignoreSizeChanged || _isCollapsed) return;
        _expandedWidth = Math.Max(312, Width);
        _expandedHeight = Math.Max(123, Height);
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left &&
            e.OriginalSource is not Button &&
            e.OriginalSource is not Slider)
        {
            try { DragMove(); } catch { }
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
