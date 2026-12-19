using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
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
    private readonly DispatcherTimer _timer;
    private bool _isSeeking;
    private bool _isDraggingSlider;

    public MainWindow()
    {
        InitializeComponent();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += async (_, _) => await RefreshPlaybackAsync();
        Loaded += async (_, _) => await InitializeMediaAsync();
    }

    private async Task InitializeMediaAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += async (_, _) =>
                await Dispatcher.InvokeAsync(async () => await AttachCurrentSessionAsync());
            await AttachCurrentSessionAsync();
            _timer.Start();
        }
        catch (Exception ex)
        {
            TrackTitle.Text = "Не удалось подключиться к медиасессии";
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
            ArtistText.Text = "Откройте Spotify, браузер или другой плеер";
            CoverImage.Source = null;
            PlayPauseButton.Content = "▶";
            return;
        }

        _session.MediaPropertiesChanged += Session_MediaPropertiesChanged;
        _session.PlaybackInfoChanged += Session_PlaybackInfoChanged;
        _session.TimelinePropertiesChanged += Session_TimelinePropertiesChanged;
        await RefreshPlaybackAsync();
    }

    private async void Session_MediaPropertiesChanged(
        GlobalSystemMediaTransportControlsSession sender,
        MediaPropertiesChangedEventArgs args) =>
        await Dispatcher.InvokeAsync(async () => await RefreshPlaybackAsync());

    private async void Session_PlaybackInfoChanged(
        GlobalSystemMediaTransportControlsSession sender,
        PlaybackInfoChangedEventArgs args) =>
        await Dispatcher.InvokeAsync(async () => await RefreshPlaybackAsync());

    private async void Session_TimelinePropertiesChanged(
        GlobalSystemMediaTransportControlsSession sender,
        TimelinePropertiesChangedEventArgs args) =>
        await Dispatcher.InvokeAsync(async () => await RefreshPlaybackAsync());

    private async Task RefreshPlaybackAsync()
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
            else
            {
                CoverImage.Source = null;
            }

            var playback = _session.GetPlaybackInfo();
            PlayPauseButton.Content =
                playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                ? "Ⅱ" : "▶";

            var timeline = _session.GetTimelineProperties();
            var duration = timeline.EndTime - timeline.StartTime;
            var position = timeline.Position - timeline.StartTime;
            if (!_isDraggingSlider && duration.TotalMilliseconds > 0)
            {
                ProgressSlider.Maximum = duration.TotalMilliseconds;
                ProgressSlider.Value = Math.Clamp(position.TotalMilliseconds, 0, duration.TotalMilliseconds);
            }
            CurrentTimeText.Text = FormatTime(position);
            DurationText.Text = FormatTime(duration);
        }
        catch
        {
            // Some players temporarily reject metadata requests while changing tracks.
        }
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
        if (_session is not null) await _session.TryTogglePlayPauseAsync();
        await RefreshPlaybackAsync();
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
            await _session.TryChangePlaybackPositionAsync((long)target.Ticks);
            await RefreshPlaybackAsync();
        }
        catch { }
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left &&
            e.OriginalSource is not System.Windows.Controls.Button &&
            e.OriginalSource is not System.Windows.Controls.Slider)
        {
            try { DragMove(); } catch { }
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
