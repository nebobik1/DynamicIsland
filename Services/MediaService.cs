using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace DynamicIsland.Services;

public sealed record MediaState(
    bool HasMedia,
    bool IsPlaying,
    string Title,
    string Artist,
    BitmapImage? Artwork,
    Color AccentColor,
    TimeSpan Position,
    TimeSpan Duration,
    DateTimeOffset LastUpdated);

public sealed class MediaService : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _currentSession;
    private readonly SemaphoreSlim _updateLock = new(1, 1);
    private bool _disposed;

    private static readonly Color DefaultAccent = Color.FromRgb(10, 132, 255);

    public event Action<MediaState>? MediaChanged;

    public MediaState CurrentState { get; private set; } = new(false, false, "", "", null, DefaultAccent, TimeSpan.Zero, TimeSpan.Zero, DateTimeOffset.UtcNow);

    public async Task InitializeAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += OnCurrentSessionChanged;
            _manager.SessionsChanged += OnSessionsChanged;
            AttachSession(_manager.GetCurrentSession());
            await RefreshAsync();
        }
        catch
        {
            PublishState(new MediaState(false, false, "", "", null, DefaultAccent, TimeSpan.Zero, TimeSpan.Zero, DateTimeOffset.UtcNow));
        }
    }

    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
    {
        if (_currentSession == null)
        {
            AttachSession(sender.GetCurrentSession());
        }
        _ = RefreshAsync();
    }

    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        AttachSession(sender.GetCurrentSession());
        _ = RefreshAsync();
    }

    private void AttachSession(GlobalSystemMediaTransportControlsSession? session)
    {
        if (_currentSession != null)
        {
            _currentSession.MediaPropertiesChanged -= OnSessionChanged;
            _currentSession.PlaybackInfoChanged -= OnSessionChanged;
            _currentSession.TimelinePropertiesChanged -= OnSessionChanged;
        }

        _currentSession = session;

        if (_currentSession != null)
        {
            _currentSession.MediaPropertiesChanged += OnSessionChanged;
            _currentSession.PlaybackInfoChanged += OnSessionChanged;
            _currentSession.TimelinePropertiesChanged += OnSessionChanged;
        }
    }

    private void OnSessionChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        _ = RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        if (_disposed) return;
        await _updateLock.WaitAsync();
        try
        {
            var session = _currentSession ?? _manager?.GetCurrentSession();
            if (session == null)
            {
                PublishState(new MediaState(false, false, "", "", null, DefaultAccent, TimeSpan.Zero, TimeSpan.Zero, DateTimeOffset.UtcNow));
                return;
            }

            var playback = session.GetPlaybackInfo();
            bool isPlaying = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            var props = await session.TryGetMediaPropertiesAsync();
            string title = props?.Title?.Trim() ?? "";
            string artist = props?.Artist?.Trim() ?? "";

            if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(artist))
            {
                PublishState(new MediaState(false, false, "", "", null, DefaultAccent, TimeSpan.Zero, TimeSpan.Zero, DateTimeOffset.UtcNow));
                return;
            }

            var tl = session.GetTimelineProperties();
            TimeSpan duration = tl?.EndTime ?? TimeSpan.Zero;
            TimeSpan position = tl?.Position ?? TimeSpan.Zero;
            DateTimeOffset lastUpdated = tl?.LastUpdatedTime ?? DateTimeOffset.UtcNow;

            BitmapImage? artwork = null;
            Color accent = DefaultAccent;
            if (props?.Thumbnail != null)
            {
                artwork = await LoadThumbnailAsync(props.Thumbnail);
                if (artwork != null)
                    accent = ExtractAccentColor(artwork);
            }

            PublishState(new MediaState(true, isPlaying, title, artist, artwork, accent, position, duration, lastUpdated));
        }
        catch
        {
            // Session can disappear mid-query
        }
        finally
        {
            _updateLock.Release();
        }
    }

    private static async Task<BitmapImage?> LoadThumbnailAsync(IRandomAccessStreamReference thumbRef)
    {
        try
        {
            using var stream = await thumbRef.OpenReadAsync();
            using var netStream = stream.AsStreamForRead();
            using var ms = new MemoryStream();
            await netStream.CopyToAsync(ms);
            ms.Position = 0;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 128;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static Color ExtractAccentColor(BitmapImage bmp)
    {
        try
        {
            var scaled = new TransformedBitmap(bmp, new ScaleTransform(16.0 / bmp.PixelWidth, 16.0 / bmp.PixelHeight));
            var fmt = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
            int w = fmt.PixelWidth;
            int h = fmt.PixelHeight;
            byte[] pixels = new byte[w * h * 4];
            fmt.CopyPixels(pixels, w * 4, 0);

            double bestScore = -1;
            Color best = DefaultAccent;

            for (int i = 0; i < pixels.Length; i += 4)
            {
                byte b = pixels[i];
                byte g = pixels[i + 1];
                byte r = pixels[i + 2];
                byte max = Math.Max(r, Math.Max(g, b));
                byte min = Math.Min(r, Math.Min(g, b));
                if (max < 45) continue; // skip near-black

                double sat = (double)(max - min) / max;
                double lum = (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
                double score = sat * 2.0 + (1.0 - Math.Abs(lum - 0.55));
                if (score > bestScore)
                {
                    bestScore = score;
                    // Boost slightly so it glows nicely on dark OLED background
                    double boost = max < 160 ? 160.0 / max : 1.0;
                    best = Color.FromRgb(
                        (byte)Math.Min(255, r * boost),
                        (byte)Math.Min(255, g * boost),
                        (byte)Math.Min(255, b * boost));
                }
            }
            return best;
        }
        catch
        {
            return DefaultAccent;
        }
    }

    private void PublishState(MediaState state)
    {
        CurrentState = state;
        Application.Current?.Dispatcher.BeginInvoke(() => MediaChanged?.Invoke(state));
    }

    public async Task TogglePlayPauseAsync()
    {
        if (_currentSession == null) return;
        try { await _currentSession.TryTogglePlayPauseAsync(); } catch { }
    }

    public async Task NextAsync()
    {
        if (_currentSession == null) return;
        try { await _currentSession.TrySkipNextAsync(); } catch { }
    }

    public async Task PreviousAsync()
    {
        if (_currentSession == null) return;
        try { await _currentSession.TrySkipPreviousAsync(); } catch { }
    }

    public async Task SeekAsync(TimeSpan targetPosition)
    {
        if (_currentSession == null) return;
        try { await _currentSession.TryChangePlaybackPositionAsync(targetPosition.Ticks); } catch { }
    }

    public TimeSpan GetCurrentPosition()
    {
        var s = CurrentState;
        if (!s.HasMedia || s.Duration <= TimeSpan.Zero) return TimeSpan.Zero;
        if (!s.IsPlaying) return ClampTime(s.Position, s.Duration);

        var elapsed = DateTimeOffset.UtcNow - s.LastUpdated;
        if (elapsed < TimeSpan.Zero || elapsed > TimeSpan.FromHours(4)) elapsed = TimeSpan.Zero;
        return ClampTime(s.Position + elapsed, s.Duration);
    }

    private static TimeSpan ClampTime(TimeSpan val, TimeSpan max)
    {
        if (val < TimeSpan.Zero) return TimeSpan.Zero;
        if (val > max) return max;
        return val;
    }

    public void Dispose()
    {
        _disposed = true;
        AttachSession(null);
        if (_manager != null)
        {
            _manager.CurrentSessionChanged -= OnCurrentSessionChanged;
            _manager.SessionsChanged -= OnSessionsChanged;
        }
        _updateLock.Dispose();
    }
}
