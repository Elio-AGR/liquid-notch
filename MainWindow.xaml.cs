using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using LiquidNotch.Services;

namespace LiquidNotch;

public partial class MainWindow : Window
{
    // everything configurable lives in %APPDATA%\LiquidNotch\settings.json
    readonly AppSettings S;
    DateTime _settingsStamp, _settingsPending;
    string? _toast;              // short message shown in the collapsed notch
    DateTime _toastUntil;

    const double SparkW = 220, SparkH = 34;
    const double FlyW = 150;                              // width of the flying track (matches FlyView in XAML)

    static readonly CultureInfo En = CultureInfo.InvariantCulture;

    static readonly Brush Dim = Frozen(Color.FromArgb(0x55, 255, 255, 255));
    static readonly Brush Placeholder = Frozen(Color.FromArgb(0x22, 255, 255, 255));
    static readonly Brush HeaderFg = Frozen(Color.FromArgb(0x80, 255, 255, 255));
    static readonly Brush DimFg = Frozen(Color.FromArgb(0x40, 255, 255, 255));
    static readonly Brush RingBrush = Frozen(Color.FromArgb(0x99, 255, 255, 255));
    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    // built-in sprites (14x9). '#' = white, '+' = dim. Your own can go in settings.json ("fly").
    static readonly string[] RocketA =
    {
        "..............",
        "..#...........",
        "..##..........",
        "...#########..",
        ".++####++#####",
        "...#########..",
        "..##..........",
        "..#...........",
        ".............."
    };
    static readonly string[] RocketB =
    {
        "..............",
        "..#...........",
        "..##..........",
        "..+#########..",
        "+++####++#####",
        "..+#########..",
        "..##..........",
        "..#...........",
        ".............."
    };
    static readonly string[] UfoA =
    {
        "..............",
        ".....####.....",
        "....#+####....",
        "...########...",
        "##############",
        ".#+#+#+#+#+#+.",
        "...########...",
        ".....+..+.....",
        ".............."
    };
    static readonly string[] UfoB =
    {
        "..............",
        ".....####.....",
        "....#+####....",
        "...########...",
        "##############",
        ".+#+#+#+#+#+#.",
        "...########...",
        ".....+..+.....",
        ".............."
    };

        enum IdleScene { Clock, Eyes, Fly, Nudge }

    readonly SystemStats _sys = new();
    readonly MediaService _media = new();
    readonly CavaService _cava = new();
    readonly EventService _events = new();
    readonly ShelfService _shelf = new();
    readonly ServerService? _server = ServerService.TryCreate();

    readonly DispatcherTimer _tick, _collapseDelay, _cavaTimer, _armTimer, _guard, _dragEnd, _eyeTimer, _peekEnd;

    readonly Queue<double> _cpuHist = new(), _ramHist = new();
    readonly Rectangle[] _bars = new Rectangle[CavaService.Bars];
    readonly float[] _lv = new float[CavaService.Bars];
    readonly Random _rng = new();

    // flying sprite parts
    readonly Canvas _flyer = new();
    readonly TranslateTransform _bob = new();
    readonly Image _bugImg = new();
    readonly List<Ellipse> _nodes = new();
    readonly List<ScaleTransform> _nodeScale = new();
    readonly List<double> _nodeX = new();
    DrawingImage _bugA = null!, _bugB = null!;
    double _flyerW = 48, _spriteCx = 34;

    // peek picture
    BitmapSource? _peekImg;
    bool _peeking, _willPeek, _peeked;
    DateTime _peekAt;

    bool _expanded, _busy, _srvBusy, _cavaOn, _online, _hidden;
    bool _dragging, _dropped, _dragOut;
    int _n, _guardN, _trimIn = 10, _fsStreak;
    double _cw;
    string _srvKey = "";
    IdleScene _scene = IdleScene.Clock;
    DateTime? _idleSince;
    MediaInfo? _info;
    ImageSource? _lastThumb;
    Color? _lastAccent;
    Button? _armed;

    // seek bar / repeat
    bool _seeking;
    TimeSpan _seekTarget;
    DateTime _seekAt, _seekHoldUntil, _repeatHoldUntil;
    RepeatKind? _repeatLocal;

    // marquee for a long title in the collapsed notch
    const double MarqueePad = 10;  // space left and right of the text while it rests
    const double MarqueeFade = 8;  // width of the soft fade on both edges (keep it below MarqueePad)
    readonly DispatcherTimer _marqueeDebounce = new() { Interval = TimeSpan.FromMilliseconds(150) };
    DateTime _calMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    DateTime _calSel = DateTime.Today;
    DateTime _calBuiltFor;

    // shelf tile drag-out state
    Point _tileStart;
    ShelfItem? _tileItem;
    bool _tileDragged;

    DayOfWeek FirstDay => S.Look.FirstDayOfWeek == "sunday" ? DayOfWeek.Sunday : DayOfWeek.Monday;

    public MainWindow()
    {
        S = SettingsStore.Load();
        _settingsStamp = File.GetLastWriteTimeUtc(SettingsStore.FilePath);
        ApplyStaticSettings();

        _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(S.General.TickMs) };
        _collapseDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(S.Layout.HoverCollapseDelayMs) };
        _cavaTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _armTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(S.Server.ConfirmSec) };
        _guard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(S.Fullscreen.GuardMs) };
        _dragEnd = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _eyeTimer = new DispatcherTimer();
        _peekEnd = new DispatcherTimer();

        InitializeComponent();

        // window + notch geometry from settings
        Topmost = S.Fullscreen.KeepOnTop;
        Left = (SystemParameters.PrimaryScreenWidth - Width) / 2 + S.Layout.HorizontalOffset;
        Top = 0;

        Notch.Margin = new Thickness(0, S.Layout.TopGap, 0, 0);
        Notch.Width = S.Layout.IdleWidth;
        Notch.Height = S.Layout.CollapsedHeight;
        Compact.Height = S.Layout.CollapsedHeight;
        _cw = S.Layout.IdleWidth;

        TintTop.Color = Tint(null, S.Look.TintTopGray, 0, 0);
        TintBottom.Color = Tint(null, S.Look.TintBottomGray, 0, 0);

        if (S.Look.Shadow)
            Notch.Effect = new DropShadowEffect
            {
                Color = Colors.Black, BlurRadius = 20, ShadowDepth = 4, Direction = 270, Opacity = 0.5
            };

        // peek picture box
        var pk = S.Peek;
        PeekImg.Width = PeekImg.Height = pk.Size;
        PeekImg.Margin = new Thickness(pk.Left, pk.Top, 0, 0);
        PeekMove.X = -(pk.Size - 4);
        PeekMove.Y = pk.Size + 2;

        BuildCavaBars();
        BuildFly();
        BuildCalendar();
        ApplyTabs();
        InitFeatures();

        ShelfList.ItemsSource = _shelf.Items;
        _shelf.Items.CollectionChanged += OnShelfChanged;
        RefreshShelf();

        Notch.SizeChanged += OnNotchSizeChanged;
        _collapseDelay.Tick += (_, _) => { _collapseDelay.Stop(); if (_typing || _pinned) return; Animate(false); };
        _cavaTimer.Tick += CavaTick;
        _armTimer.Tick += (_, _) => DisarmPower();
        _dragEnd.Tick += (_, _) => DragFinished();
        _eyeTimer.Tick += (_, _) => EyeAction();
        _peekEnd.Tick += (_, _) => EndPeek();
        _marqueeDebounce.Tick += (_, _) => { _marqueeDebounce.Stop(); UpdateMarquee(); };
        _tick.Tick += async (_, _) => await TickAsync();
        _tick.Start();

        _guard.Tick += (_, _) => Guard();
        _guard.Start();
    }

    // settings that live in other classes
    void ApplyStaticSettings()
    {
        var c = S.Cava;
        CavaService.FloorDb = c.FloorDb;
        CavaService.RangeDb = c.RangeDb;
        CavaService.TiltDbPerBar = c.TiltDbPerBar;
        CavaService.FMin = c.MinHz;
        CavaService.FMax = c.MaxHz;

        var f = S.Fullscreen;
        Win32.UseShellState = f.UseShellState;
        Win32.UseGeometry = f.UseGeometry;
        Win32.IgnoreProcesses = f.IgnoreProcesses.ToArray();
        MediaService.LogCapabilities = S.Media.LogCapabilities;
    }

    // which tabs exist, and which one is open at start
    // which tabs exist, and which one is open at start
    void ApplyTabs()
    {
        var t = S.Tabs;
        (string Name, RadioButton Btn, bool Show)[] tabs =
        {
            ("media", TabMedia, t.ShowMedia),
            ("lists", TabLists, t.ShowLists && S.Lists.Enabled),
            ("shelf", TabShelf, t.ShowShelf),
            ("system", TabSystem, t.ShowSystem),
            ("server", TabServer, t.ShowServer),
            ("calendar", TabCalendar, t.ShowCalendar)
        };
        foreach (var x in tabs) x.Btn.Visibility = x.Show ? Visibility.Visible : Visibility.Collapsed;

        var start = tabs.FirstOrDefault(x => x.Show && x.Name == t.Start);
        if (start.Btn is null) start = tabs.First(x => x.Show);
        start.Btn.IsChecked = true;
    }

    int Every(double sec) => Math.Max(1, (int)Math.Round(sec * 1000.0 / S.General.TickMs));
    int GuardTicks(double sec) => Math.Max(1, (int)Math.Round(sec * 1000.0 / S.Fullscreen.GuardMs));

    protected override async void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Win32.HideFromSwitcher(this);
        if (S.Fullscreen.KeepOnTop) Win32.KeepOnTop(this);
        SetupHotkeys();
        try { await _media.InitAsync(); } catch { }
        _ = PingAsync();
        await TickAsync();
    }

    protected override void OnClosed(EventArgs e)
    {
        _cava.Dispose();
        DisposeFeatures();
        _server?.Dispose();
        base.OnClosed(e);
    }

    // ---------- settings.json changed -> restart ----------
    // short message in the collapsed notch (replaces the clock text for a few seconds)
    void Toast(string text, double sec = 6)
    {
        _toast = text;
        _toastUntil = DateTime.Now.AddSeconds(sec);
        ResetIdle();
        RenderCompact();
    }

    void CheckSettingsFile()
    {
        if (!S.General.AutoRestartOnChange) return;

        var t = File.GetLastWriteTimeUtc(SettingsStore.FilePath);
        if (t == _settingsStamp) { _settingsPending = default; return; }

        // wait until the file stops changing (editors save in several steps)
        if (t != _settingsPending) { _settingsPending = t; return; }

        _settingsStamp = t;
        var err = SettingsStore.Validate();
        if (err is not null)
        {
            // syntax error: keep running with the current values and say where the problem is
            SettingsStore.Note("changed but invalid, NOT restarting: " + err);
            Toast(err.StartsWith("line ", StringComparison.Ordinal)
                ? "JSON error · " + err.Split(':')[0]
                : "settings.json: JSON error");
            return;
        }

        SettingsStore.Note("changed, restarting");
        Toast("settings reloaded", 3);
        RestartSelf();
    }

    void RestartSelf()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is null) { SettingsStore.Note("restart failed: no process path"); return; }

            var psi = new ProcessStartInfo(exe) { UseShellExecute = true };
            if (System.IO.Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            {
                // started as "dotnet LiquidNotch.dll" (e.g. dotnet run): relaunch the same way
                var dll = System.Reflection.Assembly.GetEntryAssembly()?.Location;
                if (string.IsNullOrEmpty(dll)) { SettingsStore.Note("restart failed: unknown entry assembly"); return; }
                psi.Arguments = $"\"{dll}\"";
            }
            Process.Start(psi);
        }
        catch (Exception ex) { SettingsStore.Note("restart failed: " + ex.Message); return; }

        Application.Current.Shutdown();
    }

    // ---------- keep in front of YASB, hide on fullscreen, trim memory ----------
    void Guard()
    {
        _guardN++;
        if (_guardN % 4 == 0) CheckSettingsFile();

        bool raw = S.Fullscreen.Hide && Win32.IsFullscreenActive();
        _fsStreak = raw ? _fsStreak + 1 : 0;
        // hide only after N checks in a row (ignores brief popups); show again right away
        bool fs = _hidden ? raw : _fsStreak >= S.Fullscreen.DebounceChecks;

        if (fs != _hidden)
        {
            _hidden = fs;
            LogFullscreen(fs ? "HIDE  " + Win32.LastReason : "SHOW");

            if (fs)
            {
                _collapseDelay.Stop();
                ResetIdle();
                if (_expanded) Animate(false);
                UpdateCava();                       // stops audio capture while hidden
                StopMarquee();
                Win32.SetVisible(this, false);
                if (S.Memory.Trim) Win32.TrimMemory();
            }
            else
            {
                Win32.SetVisible(this, true);
                _marqueeDebounce.Stop(); _marqueeDebounce.Start();
                if (S.Fullscreen.KeepOnTop) Win32.KeepOnTop(this);
                _ = TickAsync();                    // refresh right away
            }
            return;
        }

        if (_hidden) return;
        if (S.Fullscreen.KeepOnTop && _quick is null) Win32.KeepOnTop(this);

        // release memory: shortly after collapsing, and periodically while collapsed
        if (S.Memory.Trim && !_expanded)
        {
            if (_trimIn > 0 && --_trimIn == 0) Win32.TrimMemory();
            else if (_guardN % GuardTicks(S.Memory.TrimEverySec) == 0) Win32.TrimMemory();
        }

        // safety net: after a file drop Windows doesn't send a normal "mouse left" event,
        // so collapse if the cursor is gone and nothing is going on
        if (_pinned)
        {
            // opened by a hotkey: stays open until you press it again, or the cursor stays away for a while
            if (CursorInsideNotch() || _typing) _pinSeen = DateTime.Now;
            else if (S.Hotkeys.AutoCollapseSec > 0 &&
                     (DateTime.Now - _pinSeen).TotalSeconds >= S.Hotkeys.AutoCollapseSec)
                Animate(false);
        }
        else if (_expanded && !_dragging && !_dragOut && !_seeking && !_typing &&
                 !_collapseDelay.IsEnabled && !CursorInsideNotch())
            Animate(false);
    }

    static void LogFullscreen(string line)
    {
        try
        {
            var dir = SettingsStore.Dir;
            Directory.CreateDirectory(dir);
            File.AppendAllText(System.IO.Path.Combine(dir, "fullscreen.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}\n");
        }
        catch { }
    }

    bool CursorInsideNotch()
    {
        var p = Mouse.GetPosition(Notch);
        return p.X >= 0 && p.Y >= 0 && p.X <= Notch.ActualWidth && p.Y <= Notch.ActualHeight;
    }

    // ---------- hover & animation ----------
    void Notch_MouseEnter(object s, MouseEventArgs e)
    {
        _collapseDelay.Stop();
        if (!_expanded) Animate(true);
    }

    void Notch_MouseLeave(object s, MouseEventArgs e)
    {
        if (!_dragOut && !_seeking && !_pinned && !_typing) _collapseDelay.Start();
    }

    void Notch_RightClick(object s, MouseButtonEventArgs e) => Application.Current.Shutdown();

    double CollapsedWidth() => _info is { IsPlaying: true } ? S.Layout.PlayingWidth : S.Layout.IdleWidth;

    void Animate(bool expand)
    {
        var L = S.Layout;
        _expanded = expand;
        if (!expand) { _pinned = false; CloseListInput(false); }
        ResetIdle();
        if (expand) StopMarquee();
        else { _marqueeDebounce.Stop(); _marqueeDebounce.Start(); }
        if (!expand) { _cw = CollapsedWidth(); _trimIn = GuardTicks(S.Memory.TrimAfterCollapseSec); }
        else RenderHeader();

        IEasingFunction ease = expand && L.Bounce > 0
            ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = L.Bounce }
            : new CubicEase { EasingMode = expand ? EasingMode.EaseOut : EasingMode.EaseInOut };
        var dur = TimeSpan.FromMilliseconds(expand ? L.ExpandMs : L.CollapseMs);

        Notch.BeginAnimation(WidthProperty,
            new DoubleAnimation(expand ? L.ExpandedWidth : _cw, dur) { EasingFunction = ease });
        Notch.BeginAnimation(HeightProperty,
            new DoubleAnimation(expand ? L.ExpandedHeight : L.CollapsedHeight, dur) { EasingFunction = ease });

        Expanded.BeginAnimation(OpacityProperty,
            new DoubleAnimation(expand ? 1 : 0, TimeSpan.FromMilliseconds(expand ? 280 : 110))
            { BeginTime = expand ? TimeSpan.FromMilliseconds(Math.Min(130, L.ExpandMs / 3)) : TimeSpan.Zero });
        Compact.BeginAnimation(OpacityProperty,
            new DoubleAnimation(expand ? 0 : 1, TimeSpan.FromMilliseconds(150)));

        UpdateCava();
    }

    // when collapsed and playback state changes, the notch width follows
    void ApplyCollapsedWidth()
    {
        if (_expanded) return;
        double target = CollapsedWidth();
        if (target == _cw) return;
        _cw = target;
        Notch.BeginAnimation(WidthProperty,
            new DoubleAnimation(target, TimeSpan.FromMilliseconds(350))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    // all corners follow the height (pill when small, rounded card when expanded)
    void OnNotchSizeChanged(object s, SizeChangedEventArgs e)
    {
        double r = Math.Round(Math.Min(S.Layout.MaxCornerRadius, Notch.ActualHeight / 2));
        if (Notch.CornerRadius.TopLeft != r) Notch.CornerRadius = new CornerRadius(r);

        // keep the ripple and the peek picture inside the rounded shape
        double w = Math.Max(0, Notch.ActualWidth - 2), h = Math.Max(0, Notch.ActualHeight - 2);
        var clip = new RectangleGeometry(new Rect(0, 0, w, h), r, r);
        RippleHost.Clip = clip;
        PeekHost.Clip = clip.Clone();
        FxHost.Clip = clip.Clone();
    }

    // ---------- tabs ----------
    void Tab_Checked(object s, RoutedEventArgs e)
    {
        if (MediaPage is null || ListsPage is null || ShelfPage is null || SystemPage is null ||
            ServerPage is null || CalendarPage is null || TabMedia is null || TabLists is null ||
            TabShelf is null || TabSystem is null || TabServer is null || TabCalendar is null) return;

        MediaPage.Visibility = ReferenceEquals(s, TabMedia) ? Visibility.Visible : Visibility.Collapsed;
        ListsPage.Visibility = ReferenceEquals(s, TabLists) ? Visibility.Visible : Visibility.Collapsed;
        ShelfPage.Visibility = ReferenceEquals(s, TabShelf) ? Visibility.Visible : Visibility.Collapsed;
        SystemPage.Visibility = ReferenceEquals(s, TabSystem) ? Visibility.Visible : Visibility.Collapsed;
        ServerPage.Visibility = ReferenceEquals(s, TabServer) ? Visibility.Visible : Visibility.Collapsed;
        CalendarPage.Visibility = ReferenceEquals(s, TabCalendar) ? Visibility.Visible : Visibility.Collapsed;

        if (!ReferenceEquals(s, TabLists)) CloseListInput(false);
        if (ReferenceEquals(s, TabLists) && _lists is not null) RefreshListsView();

        if (ReferenceEquals(s, TabServer))
        {
            if (_server is null) ServerSummary.Text = "set up server.json";
            else _ = RefreshServerAsync(true);
        }
        if (ReferenceEquals(s, TabCalendar)) BuildCalendar();
    }

    // ---------- main loop ----------
    async Task TickAsync()
    {
        if (_busy || _hidden) return;
        _busy = true;
        try
        {
            _n++;
            var s = _sys.Read();
            Push(_cpuHist, s.Cpu);
            Push(_ramHist, s.RamPct);

            try { _info = await _media.PollAsync(); } catch { _info = null; }

            UpdateArt();
            ApplyTint(_info?.Accent);
            ApplyCollapsedWidth();
            RenderCompact();
            UpdateCava();
            UpdateIdleScene();
            FeatureTick();

            if (DateTime.Today != _calBuiltFor) BuildCalendar();
            if (_n % Every(S.Server.PingEverySec) == 0) _ = PingAsync();

            if (_expanded)
            {
                RenderHeader();
                CpuBig.Text = $"{s.Cpu:0}%";
                RamBig.Text = $"{s.RamPct:0}%";
                RamSub.Text = $"{s.UsedGb:0.0} / {s.TotalGb:0.0} GB";
                CpuLine.Points = Spark(_cpuHist);
                RamLine.Points = Spark(_ramHist);
                RenderMedia();

                if (ServerPage.Visibility == Visibility.Visible && _n % Every(S.Server.RefreshEverySec) == 0)
                    _ = RefreshServerAsync(false);
                if (CalendarPage.Visibility == Visibility.Visible && _n % Every(3) == 0 && _events.ReloadIfChanged())
                    BuildCalendar();
            }
        }
        finally { _busy = false; }
    }

    void Push(Queue<double> q, double v)
    {
        q.Enqueue(v);
        while (q.Count > S.General.SparkSamples) q.Dequeue();
    }

    PointCollection Spark(Queue<double> q)
    {
        int samples = S.General.SparkSamples;
        var pc = new PointCollection(q.Count);
        double step = SparkW / (samples - 1);
        int i = samples - q.Count;
        foreach (var v in q)
            pc.Add(new Point(i++ * step, SparkH - 2 - v / 100.0 * (SparkH - 4)));
        return pc;
    }

    // ---------- date/time text ----------
    static string DateFmt(DateTime d, string format, string fallback)
    {
        try { return d.ToString(format, En); }
        catch (FormatException) { return d.ToString(fallback, En); }
    }

    string Clock(DateTime n) => DateFmt(n, S.Look.ClockFormat, "HH:mm");

    // ---------- collapsed view ----------
    void RenderCompact()
    {
        bool playing = _info is { IsPlaying: true };
        PlayView.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
        IdleView.Visibility = !playing && (_scene == IdleScene.Clock || _scene == IdleScene.Nudge)
            ? Visibility.Visible : Visibility.Collapsed;
        EyesView.Visibility = !playing && _scene == IdleScene.Eyes ? Visibility.Visible : Visibility.Collapsed;
        FlyView.Visibility = !playing && _scene == IdleScene.Fly ? Visibility.Visible : Visibility.Collapsed;

        if (playing)
        {
            string title = string.IsNullOrWhiteSpace(_info!.Artist)
                ? _info.Title : $"{_info.Title} · {_info.Artist}";
            if (MiniTitle.Text != title)
            {
                MiniTitle.Text = title;
                _marqueeDebounce.Stop();
                _marqueeDebounce.Start();       // restart the scroll for the new track
            }
        }
        else
        {
            var n = DateTime.Now;
            bool nudge = _scene == IdleScene.Nudge;
            IdleText.Text = DateTime.Now < _toastUntil && _toast is not null
                ? _toast
                : nudge ? _nudgeText
                : $"{Clock(n)}  ·  {DateFmt(n, S.Look.IdleDateFormat, "ddd, MMM d")}";
            IdleDot.Visibility = _server is null || nudge ? Visibility.Collapsed : Visibility.Visible;
            IdleDot.Fill = _online ? Brushes.White : Dim;
        }
        SrvDot.Fill = _online ? Brushes.White : Dim;
        HdrDot.Fill = _online ? Brushes.White : Dim;
    }

    // ---------- expanded header ----------
    void RenderHeader()
    {
        var n = DateTime.Now;
        HdrTime.Text = Clock(n);
        HdrDate.Text = DateFmt(n, S.Look.HeaderDateFormat, "dddd, MMMM d");
        HdrServer.Visibility = _server is null ? Visibility.Collapsed : Visibility.Visible;
        HdrDot.Fill = _online ? Brushes.White : Dim;
    }

    // ---------- marquee: scroll a long track title in the collapsed notch ----------
    void MiniTitleHost_SizeChanged(object s, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        _marqueeDebounce.Stop();                // the notch width animates, so wait until it settles
        _marqueeDebounce.Start();
    }

    void StopMarquee()
    {
        MiniTitleMove.BeginAnimation(TranslateTransform.XProperty, null);
        MiniTitleHost.OpacityMask = null;
    }

    void UpdateMarquee()
    {
        StopMarquee();
        var Q = S.Marquee;
        if (_expanded || PlayView.Visibility != Visibility.Visible) return;

        double hostW = MiniTitleHost.ActualWidth;
        if (hostW <= 0) return;

        // natural (full) width of the text: a Canvas never clips or squeezes its children
        Canvas.SetLeft(MiniTitle, MarqueePad);
        MiniTitle.Width = double.NaN;
        MiniTitle.TextTrimming = TextTrimming.None;
        MiniTitle.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double textW = MiniTitle.DesiredSize.Width;
        Canvas.SetTop(MiniTitle, Math.Max(0, (MiniTitleHost.ActualHeight - MiniTitle.DesiredSize.Height) / 2));

        double overflow = MarqueePad + textW + MarqueePad - hostW;

        if (!Q.Enabled || overflow <= 1)
        {
            if (overflow > 1)   // marquee is off and the title is too long: cut it with "..."
            {
                MiniTitle.TextTrimming = TextTrimming.CharacterEllipsis;
                MiniTitle.Width = Math.Max(0, hostW - MarqueePad * 2);
            }
            return;                // otherwise it fits: it just stays still
        }

        double scrollMs = overflow / Q.SpeedPxPerSec * 1000.0;
        double t1 = Q.PauseMs;                  // wait at the start
        double t2 = t1 + scrollMs;              // arrive at the end
        double t3 = t2 + Q.PauseMs;             // wait at the end
        double t4 = t3 + Q.ReturnMs;            // glide back

        var a = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
        a.KeyFrames.Add(new LinearDoubleKeyFrame(0, Ms(t1)));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow, Ms(t2)));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow, Ms(t3)));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0, Ms(t4), new CubicEase { EasingMode = EasingMode.EaseInOut }));
        MiniTitleMove.BeginAnimation(TranslateTransform.XProperty, a);

        if (Q.FadeEdges) MiniTitleHost.OpacityMask = FadeMask(hostW);
    }

    // soft fade on the left and right edge of the host; absolute coordinates keep it glued to the
    // host edges no matter how long (or where) the text is
    static Brush FadeMask(double w)
    {
        double e = Math.Min(0.3, MarqueeFade / w);
        var b = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(0, 0),
            EndPoint = new Point(w, 0)
        };
        b.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
        b.GradientStops.Add(new GradientStop(Colors.Black, e));
        b.GradientStops.Add(new GradientStop(Colors.Black, 1 - e));
        b.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        b.Freeze();
        return b;
    }

    // ---------- idle scenes: clock -> eyes / flying sprite -> clock ... ----------
    void ResetIdle()
    {
        _idleSince = null;
        SetScene(IdleScene.Clock);
    }

    void UpdateIdleScene()
    {
        var I = S.Idle;
        bool idle = I.Enabled && !_expanded && !_hidden && !_dragging && _info is not { IsPlaying: true };
        if (!idle) { ResetIdle(); return; }

        _idleSince ??= DateTime.Now;
        double t = (DateTime.Now - _idleSince.Value).TotalSeconds - I.AfterSec;
        if (t < 0) { SetScene(IdleScene.Clock); return; }

        double cycle = I.SceneSec + I.ClockSec;
        int n = (int)(t / cycle);
        bool inScene = t % cycle < I.SceneSec;
        if (!inScene) { SetScene(IdleScene.Clock); return; }

        string name = I.Scenes[n % I.Scenes.Count];
        if (name == "nudge")
        {
            // the stalest unfinished item from your lists; nothing stale = just the clock
            if (_scene != IdleScene.Nudge) _nudgeText = NudgeText() ?? "";
            SetScene(_nudgeText.Length > 0 ? IdleScene.Nudge : IdleScene.Clock);
        }
        else SetScene(name == "fly" ? IdleScene.Fly : IdleScene.Eyes);
    }

    void SetScene(IdleScene s)
    {
        if (s == _scene) return;
        var old = _scene;
        _scene = s;

        if (old == IdleScene.Eyes) StopEyes();
        if (old == IdleScene.Fly) StopFly();

        RenderCompact();

        if (s == IdleScene.Eyes) StartEyes();
        else if (s == IdleScene.Fly) StartFly();
        else IdleView.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(250)));
    }

    static KeyTime Ms(double ms) => KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms));

    // ---------- idle scene: eyes ----------
    // Shaded, glowing eyes (see EyesView in the XAML). Besides blink / look / squint / smile there are three
    // special effects: slash (a blade wave shoots out of the eyes), glint (a sparkle sweeps across) and
    // burst (rings spread out). Motion uses easing, anticipation and spring overshoot to stay fluid.

    static readonly IEasingFunction InOutSine = new SineEase { EasingMode = EasingMode.EaseInOut };
    static readonly IEasingFunction OutCubic = new CubicEase { EasingMode = EasingMode.EaseOut };
    static readonly IEasingFunction InCubic = new CubicEase { EasingMode = EasingMode.EaseIn };
    static readonly IEasingFunction OutExpo = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 6 };
    static readonly IEasingFunction OutBack = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.7 };

    // the ellipse that cuts the bottom of each eye: far away = round eye, close = smiling eye
    static readonly Point CutRest = new(5, 25), CutSmile = new(5, 20), CutWink = new(5, 15.5);

    DateTime _fxUntil;          // the eyes are busy with a special effect until then
        bool _glintRight = true;

    double GlowBase => Math.Clamp(0.5 * S.Eyes.GlowStrength, 0, 1);

    // keyframes: (time ms, value, easing into that value; null = linear)
    static DoubleAnimationUsingKeyFrames Seq(params (double ms, double v, IEasingFunction? ease)[] k)
    {
        var a = new DoubleAnimationUsingKeyFrames();
        foreach (var (ms, v, e) in k)
            a.KeyFrames.Add(e is null
                ? new LinearDoubleKeyFrame(v, Ms(ms))
                : new EasingDoubleKeyFrame(v, Ms(ms), e));
        return a;
    }

    static void Clear(IAnimatable target, params DependencyProperty[] props)
    {
        foreach (var p in props) target.BeginAnimation(p, null);
    }

    void ScaleY(AnimationTimeline a)
    {
        EyeLScale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        EyeRScale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    void ScaleX(AnimationTimeline a)
    {
        EyeLScale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        EyeRScale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
    }

    // tilt both eyes inward (left eye clockwise, right eye counter-clockwise) = a sharp, serious look
    void Tilt(double deg, params (double ms, double f, IEasingFunction? e)[] k)
    {
        EyeLRot.BeginAnimation(RotateTransform.AngleProperty, Seq(k.Select(x => (x.ms, x.f * deg, x.e)).ToArray()));
        EyeRRot.BeginAnimation(RotateTransform.AngleProperty, Seq(k.Select(x => (x.ms, x.f * -deg, x.e)).ToArray()));
    }

    // marks the eyes as busy for a while and schedules the next action after it
    void Fx(double ms)
    {
        var E = S.Eyes;
        _fxUntil = DateTime.Now.AddMilliseconds(ms);
        _eyeTimer.Interval = TimeSpan.FromMilliseconds(ms + _rng.Next(E.GapMinMs, E.GapMaxMs + 1));
    }

    void StartEyes()
    {
        EyesView.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(250)));
        EyeGlow.Opacity = GlowBase;
        EyeGlow.BlurRadius = 9;
        EyeWake();
        StartBreathing();

        // maybe a picture peeks in a few seconds from now
        var pk = S.Peek;
        _peeking = false;
        _peeked = false;
        if (pk.Enabled && _peekImg is null) _peekImg = LoadPeek();
        _willPeek = pk.Enabled && _peekImg is not null && _rng.NextDouble() < pk.Chance;
        _peekAt = DateTime.Now.AddSeconds(pk.DelayMinSec + _rng.NextDouble() * (pk.DelayMaxSec - pk.DelayMinSec));

        _eyeTimer.Interval = TimeSpan.FromMilliseconds(900);   // first action comes quickly
        _eyeTimer.Start();
    }

    void StopEyes()
    {
        _eyeTimer.Stop();
        _peekEnd.Stop();
        StopPeekVisual();
        _peeking = false;
        _fxUntil = default;

        // drop every running animation so the eyes return to their resting pose
        Clear(EyeLScale, ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty);
        Clear(EyeRScale, ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty);
        Clear(EyeLRot, RotateTransform.AngleProperty);
        Clear(EyeRRot, RotateTransform.AngleProperty);
        Clear(EyeLMove, TranslateTransform.XProperty, TranslateTransform.YProperty);
        Clear(EyeRMove, TranslateTransform.XProperty, TranslateTransform.YProperty);
        Clear(EyeGaze, TranslateTransform.XProperty, TranslateTransform.YProperty);
        Clear(CutL, EllipseGeometry.CenterProperty);
        Clear(CutR, EllipseGeometry.CenterProperty);
        Clear(EyeGlow, DropShadowEffect.OpacityProperty, DropShadowEffect.BlurRadiusProperty);

        // effect layer
        Clear(SlashLine, OpacityProperty);
        Clear(SlashLineScale, ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty);
        Clear(SlashFlash, OpacityProperty);
        Clear(SlashFlashScale, ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty);
        Clear(SlashDashR, OpacityProperty);
        Clear(SlashDashL, OpacityProperty);
        Clear(SlashDashRMove, TranslateTransform.XProperty);
        Clear(SlashDashLMove, TranslateTransform.XProperty);
        Clear(GlintStar, OpacityProperty);
        Clear(GlintScale, ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty);
        Clear(GlintRot, RotateTransform.AngleProperty);
        Clear(GlintMove, TranslateTransform.XProperty);
        Clear(BurstRing, OpacityProperty);
        Clear(BurstRing2, OpacityProperty);
        Clear(BurstScale, ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty);
        Clear(BurstScale2, ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty);
    }

    // the glow slowly pulses while the eyes are on
    void StartBreathing()
    {
        if (S.Eyes.GlowStrength <= 0 || !S.Eyes.Breathe) return;
        EyeGlow.BeginAnimation(DropShadowEffect.BlurRadiusProperty,
            new DoubleAnimation(7, 12, TimeSpan.FromMilliseconds(1800))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = InOutSine
            });
    }

    // random behaviour, picked by the weights in settings.json
    void EyeAction()
    {
        var E = S.Eyes;
        _eyeTimer.Interval = TimeSpan.FromMilliseconds(_rng.Next(E.GapMinMs, E.GapMaxMs + 1));
        if (_peeking || DateTime.Now < _fxUntil) return;

        if (_willPeek && !_peeked && DateTime.Now >= _peekAt)
        {
            _peeked = true;
            PlayPeek();
            return;
        }

        int total = E.WeightBlink + E.WeightDoubleBlink + E.WeightLookLeft + E.WeightLookRight +
                    E.WeightSquint + E.WeightSmile + E.WeightSlash + E.WeightGlint + E.WeightBurst;
        int r = _rng.Next(total);
        if ((r -= E.WeightBlink) < 0) EyeBlink(1);
        else if ((r -= E.WeightDoubleBlink) < 0) EyeBlink(2);
        else if ((r -= E.WeightLookLeft) < 0) EyeLook(-E.LookDistance, _rng.Next(-2, 3));
        else if ((r -= E.WeightLookRight) < 0) EyeLook(E.LookDistance, _rng.Next(-2, 3));
        else if ((r -= E.WeightSquint) < 0) EyeSquint();
        else if ((r -= E.WeightSmile) < 0) EyeSmile();
        else if ((r -= E.WeightSlash) < 0) EyeSlash();
        else if ((r -= E.WeightGlint) < 0) EyeGlint();
        else EyeBurst();
    }

    // eyes open with a little spring and a flash of glow
    void EyeWake()
    {
        ScaleY(Seq((0, 0.05, null), (460, 1, OutBack)));
        EyeGlow.BeginAnimation(DropShadowEffect.OpacityProperty,
            Seq((0, 1, null), (700, GlowBase, OutCubic)));
    }

    // lids close fast, hold a beat, spring open; the eye squashes wider for a split second
    void EyeBlink(int times)
    {
        var sy = new DoubleAnimationUsingKeyFrames();
        var sx = new DoubleAnimationUsingKeyFrames();
        double t = 0;
        for (int i = 0; i < times; i++)
        {
            sy.KeyFrames.Add(new EasingDoubleKeyFrame(0.06, Ms(t + 75), InCubic));
            sy.KeyFrames.Add(new LinearDoubleKeyFrame(0.06, Ms(t + 105)));
            sy.KeyFrames.Add(new EasingDoubleKeyFrame(1, Ms(t + 250), OutBack));
            sx.KeyFrames.Add(new EasingDoubleKeyFrame(1.12, Ms(t + 75), InCubic));
            sx.KeyFrames.Add(new EasingDoubleKeyFrame(1, Ms(t + 250), OutBack));
            t += 290;
        }
        ScaleY(sy);
        ScaleX(sx);
    }

    // look sideways: tiny anticipation, quick glide, the eye on the far side follows a hair later
    void EyeLook(double x, double y)
    {
        double dir = x < 0 ? -1 : 1;
        var lead = dir > 0 ? EyeRMove : EyeLMove;
        var trail = dir > 0 ? EyeLMove : EyeRMove;

        DoubleAnimationUsingKeyFrames Glide(double delay)
        {
            var k = new List<(double, double, IEasingFunction?)>
            {
                (0, 0, null),
                (delay + 90, -dir * 1.2, InOutSine),     // anticipation: a hair the other way first
                (delay + 330, x, OutExpo),               // fast glide, soft landing
                (delay + 1150, x, null),                 // hold
                (delay + 1600, 0, InOutSine)             // drift back
            };
            return Seq(k.ToArray());
        }
        lead.BeginAnimation(TranslateTransform.XProperty, Glide(0));
        trail.BeginAnimation(TranslateTransform.XProperty, Glide(40));

        EyeGaze.BeginAnimation(TranslateTransform.YProperty,
            Seq((0, 0, null), (330, y, OutCubic), (1150, y, null), (1600, 0, InOutSine)));

        // squash and stretch while moving
        ScaleX(Seq((0, 1, null), (200, 1.12, OutCubic), (560, 1, OutBack)));
        ScaleY(Seq((0, 1, null), (200, 0.93, OutCubic), (560, 1, OutBack)));
    }

    // content squint ("- -")
    void EyeSquint()
    {
        ScaleY(Seq((0, 1, null), (260, 0.38, InOutSine), (1250, 0.38, null), (1650, 1, OutBack)));
        ScaleX(Seq((0, 1, null), (260, 1.25, InOutSine), (1250, 1.25, null), (1650, 1, OutBack)));
    }

    // round eyes whose bottom curves upward (smiling), with a tiny hop
    void EyeSmile(double delay = 0)
    {
        var cut = new PointAnimationUsingKeyFrames();
        cut.KeyFrames.Add(new LinearPointKeyFrame(CutRest, Ms(delay)));
        cut.KeyFrames.Add(new EasingPointKeyFrame(CutSmile, Ms(delay + 300), InOutSine));
        cut.KeyFrames.Add(new LinearPointKeyFrame(CutSmile, Ms(delay + 1500)));
        cut.KeyFrames.Add(new EasingPointKeyFrame(CutRest, Ms(delay + 1850), OutCubic));
        CutL.BeginAnimation(EllipseGeometry.CenterProperty, cut);
        CutR.BeginAnimation(EllipseGeometry.CenterProperty, cut);

        var hop = new List<(double, double, IEasingFunction?)> { (0, 0, null) };
        if (delay > 0) hop.Add((delay, 0, null));
        hop.Add((delay + 300, -2.2, OutBack));
        hop.Add((delay + 1500, -2.2, null));
        hop.Add((delay + 1850, 0, InOutSine));
        EyeGaze.BeginAnimation(TranslateTransform.YProperty, Seq(hop.ToArray()));
    }

    // ----- special effect 1: SLASH -----
    // the eyes snap into thin horizontal slits, then ONE horizontal line shoots out of them to both edges
    // of the notch (bright core, soft glow, a flash in the middle and two streaks racing outward).
    // The line thins out and fades while the eyes spring back open and smile.
    void EyeSlash()
    {
        const double T = 300;                  // moment of the strike (ms)
        double th = S.Eyes.SlashThickness;
        SlashCore.Height = th;
        Canvas.SetTop(SlashCore, -th / 2);

        // eyes: a little inhale, snap into slits, hold, spring open
        ScaleY(Seq((0, 1, null), (130, 1.12, OutCubic), (T, 0.07, InCubic), (560, 0.07, null), (980, 1, OutBack)));
        ScaleX(Seq((0, 1, null), (130, 0.94, OutCubic), (T, 1.75, InCubic), (560, 1.75, null), (980, 1, OutBack)));
        EyeGlow.BeginAnimation(DropShadowEffect.OpacityProperty,
            Seq((0, GlowBase, null), (T, 1, InCubic), (620, 1, null), (1300, GlowBase, InOutSine)));

        // the line: shoots out from the middle to both edges (fast), holds, then thins out and fades
        SlashLineScale.BeginAnimation(ScaleTransform.ScaleXProperty,
            Seq((0, 0, null), (T - 10, 0, null), (T + 170, 1, OutExpo)));
        SlashLineScale.BeginAnimation(ScaleTransform.ScaleYProperty,
            Seq((0, 1, null), (580, 1, null), (900, 0.06, InCubic)));
        SlashLine.BeginAnimation(OpacityProperty,
            Seq((0, 0, null), (T - 10, 0, null), (T, 1, null), (580, 1, null), (920, 0, InCubic)));

        // flash in the middle at the moment of the strike
        var flash = Seq((0, 0.2, null), (T - 10, 0.2, null), (T + 260, 1.8, OutExpo));
        SlashFlashScale.BeginAnimation(ScaleTransform.ScaleXProperty, flash);
        SlashFlashScale.BeginAnimation(ScaleTransform.ScaleYProperty, flash);
        SlashFlash.BeginAnimation(OpacityProperty,
            Seq((0, 0, null), (T - 10, 0, null), (T, 1, null), (T + 300, 0, InCubic)));

        // two bright streaks racing out along the line, one to each side
        SlashDashRMove.BeginAnimation(TranslateTransform.XProperty,
            Seq((0, 0, null), (T - 10, 0, null), (T + 380, 170, OutExpo)));
        SlashDashLMove.BeginAnimation(TranslateTransform.XProperty,
            Seq((0, 0, null), (T - 10, 0, null), (T + 380, -170, OutExpo)));
        var dash = Seq((0, 0, null), (T - 10, 0, null), (T, 1, null), (T + 260, 1, null), (T + 460, 0, InCubic));
        SlashDashR.BeginAnimation(OpacityProperty, dash);
        SlashDashL.BeginAnimation(OpacityProperty, dash);

        EyeSmile(1050);         // satisfied smile once it is over
        Fx(2200);
    }

    // ----- special effect 2: GLINT (a wink) -----
    // one eye winks (closes into a happy arch) and sends out a four-point sparkle that pops from it and
    // drifts across to the other side. The other eye stays open and perks up a little.
    void EyeGlint()
    {
        // "right": the left eye winks and the sparkle flies right; "left": the other way around
        bool winkLeft = S.Eyes.GlintDirection switch
        {
            "right" => true,
            "left" => false,
            "alternate" => (_glintRight = !_glintRight),
            _ => _rng.Next(2) == 0
        };
        int dir = winkLeft ? 1 : -1;                       // direction the sparkle travels
        var wink = winkLeft ? EyeLScale : EyeRScale;
        var open = winkLeft ? EyeRScale : EyeLScale;
        var cut = winkLeft ? CutL : CutR;
        double wx = winkLeft ? -13 : 13;                   // x of the winking eye (relative to the middle)

        // winking eye: a tiny inhale, closes into an arch (squashes wider), holds, springs open
        wink.BeginAnimation(ScaleTransform.ScaleYProperty,
            Seq((0, 1, null), (110, 1.1, OutCubic), (250, 0.42, InCubic), (780, 0.42, null), (1080, 1, OutBack)));
        wink.BeginAnimation(ScaleTransform.ScaleXProperty,
            Seq((0, 1, null), (110, 0.95, OutCubic), (250, 1.2, InCubic), (780, 1.2, null), (1080, 1, OutBack)));

        // the curved bottom makes the closed eye a "⌒" instead of a flat dash
        var arch = new PointAnimationUsingKeyFrames();
        arch.KeyFrames.Add(new LinearPointKeyFrame(CutRest, Ms(100)));
        arch.KeyFrames.Add(new EasingPointKeyFrame(CutWink, Ms(260), InOutSine));
        arch.KeyFrames.Add(new LinearPointKeyFrame(CutWink, Ms(780)));
        arch.KeyFrames.Add(new EasingPointKeyFrame(CutRest, Ms(1060), OutCubic));
        cut.BeginAnimation(EllipseGeometry.CenterProperty, arch);

        // the other eye stays open and perks up a little
        open.BeginAnimation(ScaleTransform.ScaleYProperty,
            Seq((0, 1, null), (200, 1.12, OutCubic), (900, 1.12, null), (1250, 1, OutBack)));

        // the sparkle pops out of the winking eye at the moment it closes, then drifts to the other side
        double x0 = wx - dir * 3;                          // a little outside the winking eye
        double x1 = -wx + dir * 2;                         // ends near the other eye
        GlintMove.Y = -6;
        GlintMove.BeginAnimation(TranslateTransform.XProperty,
            Seq((0, x0, null), (250, x0, null), (1150, x1, InOutSine)));

        var pop = Seq((0, 0, null), (250, 0, null), (440, 1.35, OutBack), (700, 0.8, InOutSine),
                      (950, 1.1, OutBack), (1250, 0, InCubic));
        GlintScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        GlintScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        GlintRot.BeginAnimation(RotateTransform.AngleProperty,
            Seq((0, 0, null), (250, 0, null), (1250, 150 * dir, OutCubic)));
        GlintStar.BeginAnimation(OpacityProperty,
            Seq((0, 0, null), (250, 0, null), (280, 1, null), (1000, 1, null), (1250, 0, InCubic)));

        // the eyes brighten while the sparkle is out
        EyeGlow.BeginAnimation(DropShadowEffect.OpacityProperty,
            Seq((0, GlowBase, null), (260, 1, OutCubic), (1250, GlowBase, InOutSine)));
        Fx(1500);
    }

    // ----- special effect 3: BURST -----
    // the eyes pop wide and two rings spread out from the middle
    void EyeBurst()
    {
        ScaleY(Seq((0, 1, null), (120, 1.3, OutCubic), (520, 1, OutBack)));
        ScaleX(Seq((0, 1, null), (120, 0.88, OutCubic), (520, 1, OutBack)));
        EyeGaze.BeginAnimation(TranslateTransform.YProperty,
            Seq((0, 0, null), (110, -2.5, OutCubic), (420, 0, OutBack)));
        EyeGlow.BeginAnimation(DropShadowEffect.OpacityProperty,
            Seq((0, GlowBase, null), (100, 1, OutCubic), (800, GlowBase, InOutSine)));

        void Ring(Ellipse ring, ScaleTransform st, double delay)
        {
            var grow = Seq((0, 0.35, null), (delay, 0.35, null), (delay + 800, 5.2, OutExpo));
            st.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            ring.BeginAnimation(OpacityProperty,
                Seq((0, 0, null), (delay, 0, null), (delay + 20, 0.85, null), (delay + 900, 0, InCubic)));
        }
        Ring(BurstRing, BurstScale, 0);
        Ring(BurstRing2, BurstScale2, 140);
        Fx(1100);
    }

    // ---------- idle scene: a picture peeks in ----------
    BitmapSource? LoadPeek()
    {
        try
        {
            var files = new List<string>();
            if (!string.IsNullOrWhiteSpace(S.Peek.Image))
                files.Add(Environment.ExpandEnvironmentVariables(S.Peek.Image));
            foreach (var dir in new[] { SettingsStore.Dir, AppContext.BaseDirectory })
                foreach (var name in new[] { "peek.png", "peek.jpg", "peek.jpeg" })
                    files.Add(System.IO.Path.Combine(dir, name));

            foreach (var file in files)
            {
                if (!File.Exists(file)) continue;

                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.DecodePixelHeight = Math.Max(48, (int)(S.Peek.Size * 2.2));   // small on purpose: saves memory
                bi.UriSource = new Uri(file);
                bi.EndInit();
                bi.Freeze();
                return RemoveWhiteBackground(bi);
            }
        }
        catch { }
        return null;
    }

    // Makes the plain white background around a picture transparent (flood fill from the edges),
    // so a normal .jpg works too. Pictures that already have transparency pass through unchanged.
    static BitmapSource RemoveWhiteBackground(BitmapSource src)
    {
        var bgra = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
        var px = new byte[h * stride];
        bgra.CopyPixels(px, stride, 0);

        // already has real transparency (e.g. a cut-out PNG): use it as is
        for (int i = 3; i < px.Length; i += 4)
            if (px[i] < 250) return src;

        const int Bg = 236;      // pixels at least this bright (all channels) count as background
        const int Fringe = 205;  // light anti-aliased edge pixels get faded
        var gone = new bool[w * h];
        var q = new Queue<int>();

        bool Light(int p, int min) =>
            px[p * 4 + 3] == 0 || Math.Min(px[p * 4], Math.Min(px[p * 4 + 1], px[p * 4 + 2])) >= min;

        void Push(int x, int y)
        {
            if (x < 0 || y < 0 || x >= w || y >= h) return;
            int p = y * w + x;
            if (gone[p] || !Light(p, Bg)) return;
            gone[p] = true;
            q.Enqueue(p);
        }

        for (int x = 0; x < w; x++) { Push(x, 0); Push(x, h - 1); }
        for (int y = 0; y < h; y++) { Push(0, y); Push(w - 1, y); }
        while (q.Count > 0)
        {
            int p = q.Dequeue(), x = p % w, y = p / w;
            Push(x + 1, y); Push(x - 1, y); Push(x, y + 1); Push(x, y - 1);
        }

        // fade light fringe pixels that touch the removed area
        var fringe = new List<int>();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int p = y * w + x;
                if (gone[p] || !Light(p, Fringe)) continue;
                bool touches = (x > 0 && gone[p - 1]) || (x < w - 1 && gone[p + 1]) ||
                               (y > 0 && gone[p - w]) || (y < h - 1 && gone[p + w]);
                if (touches) fringe.Add(p);
            }

        for (int p = 0; p < gone.Length; p++)
            if (gone[p]) { px[p * 4] = 0; px[p * 4 + 1] = 0; px[p * 4 + 2] = 0; px[p * 4 + 3] = 0; }
        foreach (var p in fringe) px[p * 4 + 3] = 80;

        var res = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, stride);
        res.Freeze();
        return res;
    }

    void PlayPeek()
    {
        if (_peekImg is null) return;
        var P = S.Peek;
        _peeking = true;
        PeekImg.Source = _peekImg;
        PeekImg.Visibility = Visibility.Visible;

        double inMs = P.SlideInMs;
        double outAt = P.SlideInMs + P.HoldMs;
        double endMs = outAt + P.SlideOutMs;
        double hiddenX = -(P.Size - 4), hiddenY = P.Size + 2;

        var bounce = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 };
        var back = new CubicEase { EasingMode = EasingMode.EaseIn };

        // slide in from the bottom-left, hold, slide back out
        DoubleAnimationUsingKeyFrames Slide(double hidden, double shown)
        {
            var a = new DoubleAnimationUsingKeyFrames();
            a.KeyFrames.Add(new EasingDoubleKeyFrame(shown, Ms(inMs), bounce));
            a.KeyFrames.Add(new LinearDoubleKeyFrame(shown, Ms(outAt)));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(hidden, Ms(endMs), back));
            return a;
        }
        PeekMove.BeginAnimation(TranslateTransform.XProperty, Slide(hiddenX, 0));
        PeekMove.BeginAnimation(TranslateTransform.YProperty, Slide(hiddenY, 0));

        EyeStartle(inMs, outAt, endMs);
        _peekEnd.Interval = TimeSpan.FromMilliseconds(endMs + 180);
        _peekEnd.Start();
    }

    // the eyes jump to the right and open wide, then relax
    void EyeStartle(double inMs, double outAt, double endMs)
    {
        var P = S.Peek;
        var fast = new CubicEase { EasingMode = EasingMode.EaseOut };
        var soft = new CubicEase { EasingMode = EasingMode.EaseInOut };
        double t0 = inMs * 0.7;          // reaction starts as she arrives
        double end = endMs + 80;

        var gx = new DoubleAnimationUsingKeyFrames();
        gx.KeyFrames.Add(new LinearDoubleKeyFrame(0, Ms(t0)));
        gx.KeyFrames.Add(new EasingDoubleKeyFrame(P.StartleShift, Ms(t0 + 120), fast));   // jump away to the right
        gx.KeyFrames.Add(new LinearDoubleKeyFrame(P.StartleShift, Ms(outAt + 100)));
        gx.KeyFrames.Add(new EasingDoubleKeyFrame(0, Ms(end), soft));

        var gy = new DoubleAnimationUsingKeyFrames();
        gy.KeyFrames.Add(new LinearDoubleKeyFrame(0, Ms(t0)));
        gy.KeyFrames.Add(new EasingDoubleKeyFrame(-3, Ms(t0 + 70), fast));                // little hop
        gy.KeyFrames.Add(new EasingDoubleKeyFrame(0, Ms(t0 + 260), soft));
        gy.KeyFrames.Add(new LinearDoubleKeyFrame(0, Ms(end)));

        var sy = new DoubleAnimationUsingKeyFrames();
        sy.KeyFrames.Add(new LinearDoubleKeyFrame(1, Ms(t0)));
        sy.KeyFrames.Add(new EasingDoubleKeyFrame(P.StartleOpen, Ms(t0 + 100), fast));    // wide-open, tall eyes
        sy.KeyFrames.Add(new LinearDoubleKeyFrame(P.StartleOpen, Ms(t0 + 1400)));
        sy.KeyFrames.Add(new EasingDoubleKeyFrame(1, Ms(t0 + 1700), soft));
        sy.KeyFrames.Add(new LinearDoubleKeyFrame(1, Ms(end)));

        var sx = new DoubleAnimationUsingKeyFrames();
        sx.KeyFrames.Add(new LinearDoubleKeyFrame(1, Ms(t0)));
        sx.KeyFrames.Add(new EasingDoubleKeyFrame(0.85, Ms(t0 + 100), fast));
        sx.KeyFrames.Add(new LinearDoubleKeyFrame(0.85, Ms(t0 + 1400)));
        sx.KeyFrames.Add(new EasingDoubleKeyFrame(1, Ms(t0 + 1700), soft));
        sx.KeyFrames.Add(new LinearDoubleKeyFrame(1, Ms(end)));

        EyeGaze.BeginAnimation(TranslateTransform.XProperty, gx);
        EyeGaze.BeginAnimation(TranslateTransform.YProperty, gy);
        EyeLScale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
        EyeRScale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
        EyeLScale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
        EyeRScale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
    }

    void EndPeek()
    {
        _peekEnd.Stop();
        StopPeekVisual();
        _peeking = false;
        if (_scene == IdleScene.Eyes) EyeSmile();   // relieved smile afterwards
    }

    void StopPeekVisual()
    {
        PeekMove.BeginAnimation(TranslateTransform.XProperty, null);
        PeekMove.BeginAnimation(TranslateTransform.YProperty, null);
        PeekImg.Visibility = Visibility.Collapsed;
    }

    // ---------- idle scene: flying sprite ----------
    static DrawingImage MakeSprite(string[] rows, Brush main, Brush dim)
    {
        int h = rows.Length, w = rows[0].Length;
        var g1 = new GeometryGroup();
        var g2 = new GeometryGroup();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < rows[y].Length; x++)
            {
                if (rows[y][x] == '#') g1.Children.Add(new RectangleGeometry(new Rect(x, y, 1, 1)));
                else if (rows[y][x] == '+') g2.Children.Add(new RectangleGeometry(new Rect(x, y, 1, 1)));
            }

        var dg = new DrawingGroup();
        // transparent full-size rect keeps both frames the same size
        dg.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, w, h))));
        dg.Children.Add(new GeometryDrawing(main, null, g1));
        dg.Children.Add(new GeometryDrawing(dim, null, g2));
        var img = new DrawingImage(dg);
        img.Freeze();
        return img;
    }

    void BuildFly()
    {
        var F = S.Fly;
        var white = Frozen(Color.FromArgb(0xF2, 255, 255, 255));
        var gray = Frozen(Color.FromArgb(0x88, 255, 255, 255));

        // your own sprite from settings.json, otherwise the built-in rocket / ufo
        string[] fa, fb;
        if (F.SpriteA is { Count: > 0 } && F.SpriteB is { Count: > 0 })
        {
            fa = F.SpriteA.ToArray();
            fb = F.SpriteB.ToArray();
        }
        else (fa, fb) = F.Style == "ufo" ? (UfoA, UfoB) : (RocketA, RocketB);

        _bugA = MakeSprite(fa, white, gray);
        _bugB = MakeSprite(fb, white, gray);

        int sw = fa[0].Length, sh = fa.Length;
        double imgW = sw * 2, imgH = sh * 2;
        _flyerW = 20 + imgW;
        _spriteCx = 20 + imgW / 2;

        _flyer.Width = _flyerW;
        _flyer.Height = 20;

        // thin track
        if (F.ShowTrack)
        {
            var track = new Rectangle { Width = FlyW, Height = 1, Fill = Frozen(Color.FromArgb(0x30, 255, 255, 255)) };
            Canvas.SetLeft(track, 0);
            Canvas.SetTop(track, 10);
            FlyView.Children.Add(track);
        }

        // three glowing nodes on the track
        if (F.ShowNodes)
            for (int i = 0; i < 3; i++)
            {
                double x = FlyW * (i + 1) * 0.25;
                var st = new ScaleTransform(1, 1);
                var e = new Ellipse
                {
                    Width = 5, Height = 5, Opacity = 0.45,
                    Fill = Frozen(Color.FromRgb(0x12, 0x12, 0x12)),
                    Stroke = Brushes.White, StrokeThickness = 1,
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = st
                };
                Canvas.SetLeft(e, x - 2.5);
                Canvas.SetTop(e, 7.5);
                FlyView.Children.Add(e);
                _nodes.Add(e);
                _nodeScale.Add(st);
                _nodeX.Add(x);
            }

        // flyer = light trail + sprite
        var trail = new Rectangle
        {
            Width = 20, Height = 2, RadiusX = 1, RadiusY = 1,
            Fill = new LinearGradientBrush(Color.FromArgb(0, 255, 255, 255), Color.FromArgb(0xAA, 255, 255, 255), 0)
        };
        Canvas.SetLeft(trail, 0);
        Canvas.SetTop(trail, 9);
        _flyer.Children.Add(trail);

        _bugImg.Width = imgW;
        _bugImg.Height = imgH;
        _bugImg.Stretch = Stretch.Fill;
        RenderOptions.SetBitmapScalingMode(_bugImg, BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetEdgeMode(_bugImg, EdgeMode.Aliased);
        _bugImg.Source = _bugA;
        Canvas.SetLeft(_bugImg, 20);
        Canvas.SetTop(_bugImg, (20 - imgH) / 2);
        _flyer.Children.Add(_bugImg);

        _flyer.RenderTransform = _bob;
        Canvas.SetLeft(_flyer, -_flyerW);
        Canvas.SetTop(_flyer, 0);
        FlyView.Children.Add(_flyer);
    }

    void StartFly()
    {
        var F = S.Fly;
        FlyView.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(250)));

        double durMs = F.DurationMs;
        var dur = TimeSpan.FromMilliseconds(durMs);
        _flyer.BeginAnimation(Canvas.LeftProperty,
            new DoubleAnimation(-_flyerW, FlyW, dur) { RepeatBehavior = RepeatBehavior.Forever });

        _bob.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(-F.BobPx, F.BobPx, TimeSpan.FromMilliseconds(650))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });

        // swap the two frames (flame flicker / blinking lights)
        var flap = new ObjectAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(240),
            RepeatBehavior = RepeatBehavior.Forever
        };
        flap.KeyFrames.Add(new DiscreteObjectKeyFrame(_bugA, Ms(0)));
        flap.KeyFrames.Add(new DiscreteObjectKeyFrame(_bugB, Ms(120)));
        _bugImg.BeginAnimation(Image.SourceProperty, flap);

        // nodes light up as the flyer passes over them (same period as the flight, so they stay in sync)
        for (int i = 0; i < _nodes.Count; i++)
        {
            double p = (_nodeX[i] - _spriteCx + _flyerW) / (FlyW + _flyerW);
            double t = p * durMs;

            DoubleAnimationUsingKeyFrames Pulse(double rest, double peak)
            {
                var a = new DoubleAnimationUsingKeyFrames { Duration = dur, RepeatBehavior = RepeatBehavior.Forever };
                a.KeyFrames.Add(new LinearDoubleKeyFrame(rest, Ms(Math.Max(0, t - 80))));
                a.KeyFrames.Add(new LinearDoubleKeyFrame(peak, Ms(t + 40)));
                a.KeyFrames.Add(new LinearDoubleKeyFrame(rest, Ms(Math.Min(t + 520, durMs))));
                a.KeyFrames.Add(new LinearDoubleKeyFrame(rest, Ms(durMs)));
                return a;
            }

            _nodeScale[i].BeginAnimation(ScaleTransform.ScaleXProperty, Pulse(1, 2.3));
            _nodeScale[i].BeginAnimation(ScaleTransform.ScaleYProperty, Pulse(1, 2.3));
            _nodes[i].BeginAnimation(OpacityProperty, Pulse(0.45, 1));
        }
    }

    void StopFly()
    {
        _flyer.BeginAnimation(Canvas.LeftProperty, null);
        Canvas.SetLeft(_flyer, -_flyerW);
        _bob.BeginAnimation(TranslateTransform.YProperty, null);
        _bugImg.BeginAnimation(Image.SourceProperty, null);
        for (int i = 0; i < _nodes.Count; i++)
        {
            _nodeScale[i].BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _nodeScale[i].BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _nodes[i].BeginAnimation(OpacityProperty, null);
        }
    }

    // ---------- shelf: drop target ----------
    static bool HasFiles(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop);

    // DragEnter + DragOver share this: first call starts the "dragging" state
    void Notch_DragOver(object s, DragEventArgs e)
    {
        e.Handled = true;
        if (!S.Shelf.AcceptDrops || !HasFiles(e)) { e.Effects = DragDropEffects.None; return; }
        e.Effects = DragDropEffects.Copy;

        // DragOver keeps firing while the cursor is over us; silence for 350 ms = drag ended
        _dragEnd.Stop();
        _dragEnd.Start();
        if (_dragging) return;

        _dragging = true;
        _dropped = false;
        _collapseDelay.Stop();
        if (S.Shelf.AutoOpenOnDrag)
        {
            // hold Shift to drop into your lists instead of the shelf
            bool toList = S.Lists.Enabled && (e.KeyStates & DragDropKeyStates.ShiftKey) != 0;
            (toList ? TabLists : TabShelf).IsChecked = true;
            if (!_expanded) Animate(true);
        }
        StartGlow();
    }

    void Notch_Drop(object s, DragEventArgs e)
    {
        e.Handled = true;
        if (!S.Shelf.AcceptDrops || !HasFiles(e)) return;

        try
        {
            var paths = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (S.Lists.Enabled && (e.KeyStates & DragDropKeyStates.ShiftKey) != 0) AddPathsToList(paths);
            else _shelf.Add(paths);

            int max = S.Shelf.MaxItems;
            if (max > 0)
                while (_shelf.Items.Count > max) _shelf.Remove(_shelf.Items[0]);   // drop the oldest
        }
        catch { }

        _dropped = true;
        PlayRipple(e.GetPosition(Notch));
    }

    void DragFinished()
    {
        _dragEnd.Stop();
        if (!_dragging) return;
        _dragging = false;
        StopGlow();
        if (!_dropped) _collapseDelay.Start();   // drag ended elsewhere or was cancelled
    }

    void StartGlow()
    {
        GlowRing.Visibility = Visibility.Visible;
        GlowRing.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)));
        GlowRot.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromSeconds(2.4)) { RepeatBehavior = RepeatBehavior.Forever });
        GlowFx.BeginAnimation(DropShadowEffect.BlurRadiusProperty,
            new DoubleAnimation(10, 24, TimeSpan.FromMilliseconds(900))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
    }

    void StopGlow()
    {
        GlowRot.BeginAnimation(RotateTransform.AngleProperty, null);
        GlowFx.BeginAnimation(DropShadowEffect.BlurRadiusProperty, null);
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(300));
        fade.Completed += (_, _) => { if (!_dragging) GlowRing.Visibility = Visibility.Collapsed; };
        GlowRing.BeginAnimation(OpacityProperty, fade);
    }

    void PlayRipple(Point p)
    {
        Ripple.Margin = new Thickness(p.X - 150, p.Y - 150, 0, 0);
        var dur = TimeSpan.FromMilliseconds(650);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        RippleScale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.1, 1.6, dur) { EasingFunction = ease });
        RippleScale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.1, 1.6, dur) { EasingFunction = ease });
        Ripple.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, dur));
    }

    // ---------- shelf: contents ----------
    void RefreshShelf()
    {
        int n = _shelf.Items.Count;
        ShelfCount.Text = n == 0 ? "" : n == 1 ? "1 item" : $"{n} items";
        ShelfHint.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShelfClear.Visibility = n == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    void OnShelfChanged(object? s, NotifyCollectionChangedEventArgs e)
    {
        RefreshShelf();
        if (e.Action == NotifyCollectionChangedAction.Add)
            Dispatcher.BeginInvoke(new Action(() => ShelfScroll.ScrollToRightEnd()), DispatcherPriority.Loaded);
    }

    void ShelfClear_Click(object s, RoutedEventArgs e) => _shelf.Clear();

    void ShelfRemove_Click(object s, RoutedEventArgs e)
    {
        if (s is Button { Tag: ShelfItem it }) _shelf.Remove(it);
    }

    void ShelfScroll_Wheel(object s, MouseWheelEventArgs e)
    {
        ShelfScroll.ScrollToHorizontalOffset(ShelfScroll.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    // click = open, drag = copy out to another app
    void Tile_Down(object s, MouseButtonEventArgs e)
    {
        if (s is FrameworkElement { DataContext: ShelfItem it })
        {
            _tileItem = it;
            _tileStart = e.GetPosition(null);
            _tileDragged = false;
        }
    }

    void Tile_Move(object s, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _tileItem is null || _tileDragged) return;

        var d = e.GetPosition(null) - _tileStart;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _tileDragged = true;
        var item = _tileItem;

        if (!File.Exists(item.FullPath) && !Directory.Exists(item.FullPath))
        {
            _shelf.Remove(item);   // file was moved or deleted
            _tileItem = null;
            return;
        }

        var data = new DataObject(DataFormats.FileDrop, new[] { item.FullPath });
        _dragOut = true;
        try { DragDrop.DoDragDrop((DependencyObject)s, data, DragDropEffects.Copy); }
        finally { _dragOut = false; _tileItem = null; }
    }

    void Tile_Up(object s, MouseButtonEventArgs e)
    {
        var it = _tileItem;
        _tileItem = null;
        if (it is null || _tileDragged) return;
        try { Process.Start(new ProcessStartInfo(it.FullPath) { UseShellExecute = true }); } catch { }
    }

    // ---------- calendar ----------
    void BuildCalendar()
    {
        // the day changed and you hadn't picked another date: follow today
        if (_calBuiltFor != default && _calBuiltFor != DateTime.Today && _calSel == _calBuiltFor)
        {
            _calSel = DateTime.Today;
            _calMonth = new DateTime(_calSel.Year, _calSel.Month, 1);
        }
        _calBuiltFor = DateTime.Today;

        CalTitle.Text = _calMonth.ToString("MMMM yyyy", En);
        CalDay.Text = _calSel.Day.ToString(En);
        CalWeekday.Text = _calSel.ToString("dddd", En);
        CalMonth.Text = _calSel.ToString("MMMM yyyy", En);
        RenderCalEvents();

        CalGrid.Children.Clear();
        for (int i = 0; i < 7; i++)
        {
            var dow = (DayOfWeek)(((int)FirstDay + i) % 7);
            string name = En.DateTimeFormat.GetAbbreviatedDayName(dow)[..2];
            CalGrid.Children.Add(Cell(name, null, false, false, false, false));
        }

        var first = new DateTime(_calMonth.Year, _calMonth.Month, 1);
        int offset = ((int)first.DayOfWeek - (int)FirstDay + 7) % 7;
        var start = first.AddDays(-offset);
        var today = DateTime.Today;

        for (int i = 0; i < 42; i++)
        {
            var d = start.AddDays(i);
            CalGrid.Children.Add(Cell(
                d.Day.ToString(En), d,
                dim: d.Month != _calMonth.Month,
                isToday: d == today,
                selected: d == _calSel,
                hasEvent: _events.Has(d)));
        }
    }

    UIElement Cell(string text, DateTime? date, bool dim, bool isToday, bool selected, bool hasEvent)
    {
        bool header = date is null;
        var g = new Grid
        {
            Background = Brushes.Transparent,
            Cursor = header ? Cursors.Arrow : Cursors.Hand
        };

        if (isToday)
            g.Children.Add(new Border
            {
                Width = 24, Height = 15, CornerRadius = new CornerRadius(7.5), Background = Brushes.White
            });
        else if (selected)
            g.Children.Add(new Border
            {
                Width = 24, Height = 15, CornerRadius = new CornerRadius(7.5),
                BorderBrush = RingBrush, BorderThickness = new Thickness(1)
            });

        g.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = header ? 9.5 : 11,
            FontWeight = isToday ? FontWeights.SemiBold : FontWeights.Normal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = isToday ? Brushes.Black : header ? HeaderFg : dim ? DimFg : Brushes.White
        });

        if (hasEvent)
            g.Children.Add(new Ellipse
            {
                Width = 2.5, Height = 2.5,
                Fill = isToday ? Brushes.Black : Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom
            });

        if (date is { } dt)
            g.MouseLeftButtonUp += (_, _) => SelectDate(dt);

        return g;
    }

    void SelectDate(DateTime d)
    {
        _calSel = d.Date;
        if (d.Month != _calMonth.Month || d.Year != _calMonth.Year)
            _calMonth = new DateTime(d.Year, d.Month, 1);
        BuildCalendar();
    }

    void RenderCalEvents()
    {
        CalEvents.Children.Clear();
        var evs = _events.On(_calSel);
        if (evs.Count > 0)
        {
            foreach (var t in evs.Take(S.Calendar.MaxEventsShown)) AddEventLine("• " + t, false);
            return;
        }

        var next = _events.Upcoming(_calSel.AddDays(1), S.Calendar.LookaheadDays, 1);
        if (next.Count == 0) { AddEventLine("No events", true); return; }
        string when = next[0].Date.ToString("MMM d", En);
        AddEventLine($"Next: {next[0].Title} · {when}", true);
    }

    void AddEventLine(string text, bool dim) =>
        CalEvents.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 10.5,
            Foreground = dim ? HeaderFg : Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 0, 2)
        });

    void CalPrev_Click(object s, RoutedEventArgs e) { _calMonth = _calMonth.AddMonths(-1); BuildCalendar(); }
    void CalNext_Click(object s, RoutedEventArgs e) { _calMonth = _calMonth.AddMonths(1); BuildCalendar(); }
    void CalToday_Click(object s, RoutedEventArgs e)
    {
        _calSel = DateTime.Today;
        _calMonth = new DateTime(_calSel.Year, _calSel.Month, 1);
        BuildCalendar();
    }

    // ---------- cava ----------
    void BuildCavaBars()
    {
        var fill = Frozen(Color.FromArgb(0xE6, 255, 255, 255));
        for (int i = 0; i < _bars.Length; i++)
        {
            var r = new Rectangle { Width = 3, Height = 3, RadiusX = 1.5, RadiusY = 1.5, Fill = fill };
            Canvas.SetLeft(r, i * 5);
            Canvas.SetTop(r, 7.5);
            Cava.Children.Add(r);
            _bars[i] = r;
        }
    }

    // runs only while music plays AND the notch is collapsed AND visible, so zero cost otherwise
    void UpdateCava()
    {
        bool want = S.Cava.Enabled && _info is { IsPlaying: true } && !_expanded && !_hidden;
        if (want == _cavaOn) return;
        _cavaOn = want;
        if (want) { _cava.Start(); _cavaTimer.Start(); }
        else { _cavaTimer.Stop(); _cava.Stop(); }
    }

    void CavaTick(object? s, EventArgs e)
    {
        _cava.GetLevels(_lv);
        double max = S.Cava.BarMaxHeight;
        for (int i = 0; i < _bars.Length; i++)
        {
            double h = 3 + _lv[i] * max;
            _bars[i].Height = h;
            Canvas.SetTop(_bars[i], (18 - h) / 2);
        }
    }

    // ---------- media tab ----------
    void RenderMedia()
    {
        RepeatBtn.Visibility = S.Media.ShowRepeat ? Visibility.Visible : Visibility.Collapsed;

        if (_info is null)
        {
            TitleText.Text = "Nothing playing";
            ArtistText.Text = "";
            MediaBar.Value = 0;
            PosText.Text = DurText.Text = "0:00";
            PlayBtn.Content = "\uE102";
            RepeatBtn.Opacity = 0.2;
            return;
        }

        TitleText.Text = _info.Title;
        ArtistText.Text = _info.Artist;
        PlayBtn.Content = _info.IsPlaying ? "\uE103" : "\uE102";
        DurText.Text = Fmt(_info.Duration);

        // position: live from the player, unless you are dragging or just jumped
        if (!_seeking)
        {
            var pos = _info.Position;
            if (DateTime.Now < _seekHoldUntil)
            {
                pos = _seekTarget + (_info.IsPlaying ? DateTime.Now - _seekAt : TimeSpan.Zero);
                if (pos > _info.Duration) pos = _info.Duration;
            }
            MediaBar.Value = _info.Duration.TotalSeconds > 0 ? pos.TotalSeconds / _info.Duration.TotalSeconds * 100 : 0;
            PosText.Text = Fmt(pos);
        }
        SeekHit.Cursor = SeekAllowed ? Cursors.Hand : Cursors.Arrow;

        // repeat button: off = dim, all / one = bright (one has its own icon)
        var rep = DateTime.Now < _repeatHoldUntil && _repeatLocal is { } rl ? rl : _info.Repeat;
        RepeatBtn.Content = rep == RepeatKind.One ? "\uE8ED" : "\uE8EE";
        RepeatBtn.Opacity = !_info.CanRepeat ? 0.2 : rep == RepeatKind.Off ? 0.45 : 1;
        RepeatBtn.ToolTip = !_info.CanRepeat
            ? "This player doesn't allow repeat from Windows"
            : rep switch { RepeatKind.One => "Repeat one", RepeatKind.All => "Repeat all", _ => "Repeat off" };
    }

    // ---------- seek bar + repeat ----------
    bool SeekAllowed => S.Media.AllowSeek && _info is { CanSeek: true };

    void Seek_Enter(object s, MouseEventArgs e)
    {
        if (SeekAllowed)
            MediaBar.BeginAnimation(HeightProperty, new DoubleAnimation(7, TimeSpan.FromMilliseconds(120)));
    }

    void Seek_Leave(object s, MouseEventArgs e)
    {
        if (!_seeking)
            MediaBar.BeginAnimation(HeightProperty, new DoubleAnimation(4, TimeSpan.FromMilliseconds(120)));
    }

    double SeekFraction(MouseEventArgs e)
    {
        double w = SeekHit.ActualWidth;
        return w <= 0 ? 0 : Math.Clamp(e.GetPosition(SeekHit).X / w, 0, 1);
    }

    void UpdateSeekPreview(double f)
    {
        MediaBar.Value = f * 100;
        if (_info is { } m) PosText.Text = Fmt(TimeSpan.FromTicks((long)(m.Duration.Ticks * f)));
    }

    void Seek_Down(object s, MouseButtonEventArgs e)
    {
        if (!SeekAllowed) return;
        _seeking = true;
        SeekHit.CaptureMouse();
        UpdateSeekPreview(SeekFraction(e));
        e.Handled = true;
    }

    void Seek_Move(object s, MouseEventArgs e)
    {
        if (_seeking) UpdateSeekPreview(SeekFraction(e));
    }

    async void Seek_Up(object s, MouseButtonEventArgs e)
    {
        if (!_seeking) return;
        _seeking = false;
        SeekHit.ReleaseMouseCapture();
        if (!SeekHit.IsMouseOver)
            MediaBar.BeginAnimation(HeightProperty, new DoubleAnimation(4, TimeSpan.FromMilliseconds(120)));

        double f = SeekFraction(e);
        if (_info is not { } m || m.Duration <= TimeSpan.Zero) return;

        var target = TimeSpan.FromTicks((long)(m.Duration.Ticks * f));
        _seekTarget = target;
        _seekAt = DateTime.Now;
        _seekHoldUntil = DateTime.Now.AddMilliseconds(S.Media.SeekHoldMs);
        MediaBar.Value = f * 100;
        PosText.Text = Fmt(target);

        await _media.SeekAsync(target);
        if (!CursorInsideNotch()) _collapseDelay.Start();   // the cursor left while dragging
    }

    List<RepeatKind> RepeatCycle() =>
        S.Media.RepeatModes
            .Select(x => x switch { "all" => RepeatKind.All, "one" => RepeatKind.One, _ => RepeatKind.Off })
            .ToList();

    async void Repeat_Click(object s, RoutedEventArgs e)
    {
        if (_info is not { CanRepeat: true } m) return;

        var modes = RepeatCycle();
        var cur = DateTime.Now < _repeatHoldUntil && _repeatLocal is { } rl ? rl : m.Repeat;
        int i = modes.IndexOf(cur);
        var next = modes[(i + 1) % modes.Count];     // not in the list yet (-1) -> first mode

        _repeatLocal = next;                          // show it right away while the player catches up
        _repeatHoldUntil = DateTime.Now.AddMilliseconds(1500);
        RenderMedia();
        await _media.SetRepeatAsync(next);
    }

    static string Fmt(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    void UpdateArt()
    {
        var thumb = _info?.Thumbnail;
        if (ReferenceEquals(thumb, _lastThumb)) return;
        _lastThumb = thumb;

        Brush b = Placeholder;
        if (thumb is not null)
        {
            var ib = new ImageBrush(thumb) { Stretch = Stretch.UniformToFill };
            ib.Freeze();
            b = ib;
        }
        Art.Background = b;
        MiniArt.Background = b;
    }

    // ---------- color: monochrome, only brightness follows the album art ----------
    void ApplyTint(Color? accent)
    {
        if (accent == _lastAccent) return;
        _lastAccent = accent;

        var K = S.Look;
        var dur = TimeSpan.FromMilliseconds(700);
        TintTop.BeginAnimation(GradientStop.ColorProperty,
            new ColorAnimation(Tint(accent, K.TintTopGray, 0.10 * K.AlbumInfluence, 0.42), dur));
        TintBottom.BeginAnimation(GradientStop.ColorProperty,
            new ColorAnimation(Tint(accent, K.TintBottomGray, 0.06 * K.AlbumInfluence, 0.24), dur));
    }

    Color Tint(Color? c, double baseGray, double lumGain, double colorMul)
    {
        double lum = 0, r = 0, g = 0, b = 0;
        if (c is { } a)
        {
            lum = (0.2126 * a.R + 0.7152 * a.G + 0.0722 * a.B) / 255.0;
            r = a.R * colorMul; g = a.G * colorMul; b = a.B * colorMul;
        }
        double gray = (baseGray + lumGain * lum) * 255;
        double s = c is null ? 0 : S.Look.ColorStrength;
        return Color.FromArgb((byte)S.Look.GlassAlpha,
            (byte)Math.Clamp(gray * (1 - s) + r * s, 0, 255),
            (byte)Math.Clamp(gray * (1 - s) + g * s, 0, 255),
            (byte)Math.Clamp(gray * (1 - s) + b * s, 0, 255));
    }

    // ---------- media controls ----------
    async void Prev_Click(object s, RoutedEventArgs e) => await _media.PrevAsync();
    async void Play_Click(object s, RoutedEventArgs e) => await _media.PlayPauseAsync();
    async void Next_Click(object s, RoutedEventArgs e) => await _media.NextAsync();

    // ---------- server ----------
    async Task PingAsync()
    {
        if (_server is null) return;
        _online = await _server.PingAsync();
        RenderCompact();
    }

    async Task RefreshServerAsync(bool force)
    {
        if (_server is null || _srvBusy) return;
        _srvBusy = true;
        try
        {
            var list = await _server.ContainersAsync();
            string key = string.Join(';', list.Select(c => c.Name + c.Status));
            if (force || key != _srvKey)
            {
                _srvKey = key;
                ContainerList.ItemsSource = list;
            }
            ServerSummary.Text = $"{list.Count(c => c.Running)}/{list.Count} running";
            _online = true;
        }
        catch (Exception ex)
        {
            ServerSummary.Text = Short(ex.Message);
            _online = false;
        }
        finally
        {
            _srvBusy = false;
            RenderCompact();
        }
    }

    async void Restart_Click(object s, RoutedEventArgs e)
    {
        if (_server is null || s is not Button { Tag: string name }) return;
        ServerSummary.Text = $"restarting {name}...";
        try { await _server.RestartAsync(name); }
        catch (Exception ex) { ServerSummary.Text = Short(ex.Message); return; }
        await RefreshServerAsync(true);
    }

    // two clicks within the confirm time to reboot/shutdown
    void Power_Click(object s, RoutedEventArgs e)
    {
        if (_server is null || s is not Button b) return;
        if (!ReferenceEquals(_armed, b))
        {
            DisarmPower();
            _armed = b;
            b.Content = "Sure? Click again";
            _armTimer.Start();
            return;
        }
        string tag = (string)b.Tag;
        DisarmPower();
        _ = PowerAsync(tag);
    }

    void DisarmPower()
    {
        _armTimer.Stop();
        if (_armed is null) return;
        _armed.Content = (string)_armed.Tag == "reboot" ? "Reboot" : "Shutdown";
        _armed = null;
    }

    async Task PowerAsync(string tag)
    {
        ServerSummary.Text = "sending command...";
        try
        {
            await _server!.PowerAsync(tag);
            ServerSummary.Text = "command sent";
        }
        catch (Exception ex) { ServerSummary.Text = Short(ex.Message); }
    }

    static string Short(string m)
    {
        m = m.Replace('\n', ' ').Trim();
        return m.Length > 40 ? m[..40] + "…" : m;
    }
}