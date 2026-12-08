using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Control;

namespace LiquidNotch.Services;

public enum RepeatKind { Off, All, One }

public sealed record MediaInfo(
    string Title, string Artist, bool IsPlaying,
    TimeSpan Position, TimeSpan Duration,
    BitmapSource? Thumbnail, Color? Accent,
    bool CanSeek, bool CanRepeat, RepeatKind Repeat);

public sealed class MediaService
{
    // set from settings.json ("media.logCapabilities")
    public static bool LogCapabilities = true;

    GlobalSystemMediaTransportControlsSessionManager? _mgr;
    string? _key;
    string? _loggedApp;
    BitmapSource? _thumb;
    Color? _accent;

    public async Task InitAsync() =>
        _mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();

    GlobalSystemMediaTransportControlsSession? Session => _mgr?.GetCurrentSession();

    public async Task<MediaInfo?> PollAsync()
    {
        var s = Session;
        if (s is null) return null;

        var props = await s.TryGetMediaPropertiesAsync();
        string key = $"{props.Artist}|{props.Title}|{props.AlbumTitle}";
        if (key != _key || _thumb is null)
        {
            if (key != _key) { _thumb = null; _accent = null; }
            _key = key;
            await LoadThumbAsync(props);
        }

        var pb = s.GetPlaybackInfo();
        var tl = s.GetTimelineProperties();
        bool playing = pb.PlaybackStatus ==
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

        var dur = tl.EndTime - tl.StartTime;
        var pos = tl.Position;
        if (playing) pos += DateTimeOffset.Now - tl.LastUpdatedTime;
        if (pos > dur) pos = dur;
        if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;

        var ctl = pb.Controls;
        bool canSeek = ctl.IsPlaybackPositionEnabled && dur > TimeSpan.Zero;
        bool canRepeat = ctl.IsRepeatEnabled;
        if (LogCapabilities) LogOnce(s, ctl);

        return new MediaInfo(props.Title, props.Artist, playing, pos, dur, _thumb, _accent,
            canSeek, canRepeat, ToKind(pb.AutoRepeatMode));
    }

    static RepeatKind ToKind(Windows.Media.MediaPlaybackAutoRepeatMode? m) => m switch
    {
        Windows.Media.MediaPlaybackAutoRepeatMode.Track => RepeatKind.One,
        Windows.Media.MediaPlaybackAutoRepeatMode.List => RepeatKind.All,
        _ => RepeatKind.Off
    };

    public async Task PlayPauseAsync() { if (Session is { } s) await s.TryTogglePlayPauseAsync(); }
    public async Task NextAsync()      { if (Session is { } s) await s.TrySkipNextAsync(); }
    public async Task PrevAsync()      { if (Session is { } s) await s.TrySkipPreviousAsync(); }

    // jump to a position in the current track
    public async Task SeekAsync(TimeSpan pos)
    {
        if (Session is not { } s) return;
        var start = s.GetTimelineProperties().StartTime;
        await s.TryChangePlaybackPositionAsync((start + pos).Ticks);
    }

    public async Task SetRepeatAsync(RepeatKind k)
    {
        if (Session is not { } s) return;
        var mode = k switch
        {
            RepeatKind.One => Windows.Media.MediaPlaybackAutoRepeatMode.Track,
            RepeatKind.All => Windows.Media.MediaPlaybackAutoRepeatMode.List,
            _ => Windows.Media.MediaPlaybackAutoRepeatMode.None
        };
        await s.TryChangeAutoRepeatModeAsync(mode);
    }

    // what does this player allow? written once per player to media.log
    void LogOnce(GlobalSystemMediaTransportControlsSession s, GlobalSystemMediaTransportControlsSessionPlaybackControls c)
    {
        var app = s.SourceAppUserModelId ?? "?";
        if (app == _loggedApp) return;
        _loggedApp = app;
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiquidNotch");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "media.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {app}: seek={c.IsPlaybackPositionEnabled} " +
                $"repeat={c.IsRepeatEnabled} shuffle={c.IsShuffleEnabled} next={c.IsNextEnabled} prev={c.IsPreviousEnabled}\n");
        }
        catch { }
    }

    async Task LoadThumbAsync(GlobalSystemMediaTransportControlsSessionMediaProperties props)
    {
        if (props.Thumbnail is null) return;
        try
        {
            using var rs = await props.Thumbnail.OpenReadAsync();
            using var ms = new MemoryStream();
            await rs.AsStreamForRead().CopyToAsync(ms);
            ms.Position = 0;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 160;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();

            _thumb = bmp;
            _accent = Dominant(bmp);
        }
        catch { }
    }

    // Dominant color: weighted average, more saturated and brighter pixels count more
    static Color Dominant(BitmapSource src)
    {
        var bgra = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
        var px = new byte[h * stride];
        bgra.CopyPixels(px, stride, 0);

        double r = 0, g = 0, b = 0, wt = 0;
        for (int i = 0; i + 3 < px.Length; i += 16)
        {
            double B = px[i], G = px[i + 1], R = px[i + 2];
            double max = Math.Max(R, Math.Max(G, B)), min = Math.Min(R, Math.Min(G, B));
            double sat = max == 0 ? 0 : (max - min) / max;
            double weight = 0.05 + sat * sat * (max / 255.0);
            r += R * weight; g += G * weight; b += B * weight; wt += weight;
        }
        if (wt == 0) return Color.FromRgb(90, 90, 110);
        return Color.FromRgb((byte)(r / wt), (byte)(g / wt), (byte)(b / wt));
    }
}