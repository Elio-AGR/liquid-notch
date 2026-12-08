using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiquidNotch.Services;

public sealed class AppSettings
{
    public GeneralSettings General { get; set; } = new();
    public LayoutSettings Layout { get; set; } = new();
    public LookSettings Look { get; set; } = new();
    public TabSettings Tabs { get; set; } = new();
    public IdleSettings Idle { get; set; } = new();
    public EyeSettings Eyes { get; set; } = new();
    public FlySettings Fly { get; set; } = new();
    public PeekSettings Peek { get; set; } = new();
    public CavaSettings Cava { get; set; } = new();
    public FullscreenSettings Fullscreen { get; set; } = new();
    public ServerSettings Server { get; set; } = new();
    public CalendarSettings Calendar { get; set; } = new();
    public ShelfSettings Shelf { get; set; } = new();
    public MemorySettings Memory { get; set; } = new();
    public MediaSettings Media { get; set; } = new();
    public MarqueeSettings Marquee { get; set; } = new();
    public HotkeySettings Hotkeys { get; set; } = new();
    public VolumeSettings Volume { get; set; } = new();
    public ListsSettings Lists { get; set; } = new();

    static int Clamp(int v, int lo, int hi) => Math.Clamp(v, lo, hi);
    static double Clamp(double v, double lo, double hi) => double.IsNaN(v) ? lo : Math.Clamp(v, lo, hi);

    static bool ValidSprite(List<string>? a, List<string>? b)
    {
        if (a is null || b is null || a.Count == 0 || a.Count > 10 || a.Count != b.Count) return false;
        int w = a[0]?.Length ?? 0;
        if (w == 0 || w > 24) return false;
        return a.All(r => r is not null && r.Length == w) && b.All(r => r is not null && r.Length == w);
    }

    // Clamps every value into a sane range and fills anything missing
    public void Normalize()
    {
        General ??= new(); Layout ??= new(); Look ??= new(); Tabs ??= new(); Idle ??= new(); Eyes ??= new();
        Fly ??= new(); Peek ??= new(); Cava ??= new(); Fullscreen ??= new(); Server ??= new();
        Calendar ??= new(); Shelf ??= new(); Memory ??= new(); Media ??= new(); Marquee ??= new();

        var g = General;
        g.TickMs = Clamp(g.TickMs, 500, 5000);
        g.SparkSamples = Clamp(g.SparkSamples, 20, 200);

        var l = Layout;
        l.TopGap = Clamp(l.TopGap, 0, 20);
        l.HorizontalOffset = Clamp(l.HorizontalOffset, -800, 800);
        l.IdleWidth = Clamp(l.IdleWidth, 100, 400);
        l.PlayingWidth = Clamp(l.PlayingWidth, 100, 450);
        l.CollapsedHeight = Clamp(l.CollapsedHeight, 20, 48);
        l.ExpandedWidth = Clamp(l.ExpandedWidth, 320, 540);
        l.ExpandedHeight = Clamp(l.ExpandedHeight, 180, 270);
        l.MaxCornerRadius = Clamp(l.MaxCornerRadius, 0, 40);
        l.ExpandMs = Clamp(l.ExpandMs, 50, 2000);
        l.CollapseMs = Clamp(l.CollapseMs, 50, 2000);
        l.HoverCollapseDelayMs = Clamp(l.HoverCollapseDelayMs, 0, 3000);
        l.Bounce = Clamp(l.Bounce, 0, 1);

        var k = Look;
        k.GlassAlpha = Clamp(k.GlassAlpha, 0, 255);
        k.ColorStrength = Clamp(k.ColorStrength, 0, 1);
        k.AlbumInfluence = Clamp(k.AlbumInfluence, 0, 3);
        k.TintTopGray = Clamp(k.TintTopGray, 0, 0.5);
        k.TintBottomGray = Clamp(k.TintBottomGray, 0, 0.5);
        if (string.IsNullOrWhiteSpace(k.ClockFormat)) k.ClockFormat = "HH:mm";
        if (string.IsNullOrWhiteSpace(k.IdleDateFormat)) k.IdleDateFormat = "ddd, MMM d";
        if (string.IsNullOrWhiteSpace(k.HeaderDateFormat)) k.HeaderDateFormat = "dddd, MMMM d";
        k.FirstDayOfWeek = (k.FirstDayOfWeek ?? "").Trim().ToLowerInvariant() == "sunday" ? "sunday" : "monday";

        var t = Tabs;
        t.Start = (t.Start ?? "").Trim().ToLowerInvariant();
        if (t.Start is not ("media" or "lists" or "shelf" or "system" or "server" or "calendar")) t.Start = "media";
        if (!t.ShowMedia && !t.ShowLists && !t.ShowShelf && !t.ShowSystem && !t.ShowServer && !t.ShowCalendar)
            t.ShowMedia = true;

        var i = Idle;
        i.AfterSec = Clamp(i.AfterSec, 1, 600);
        i.SceneSec = Clamp(i.SceneSec, 3, 120);
        i.ClockSec = Clamp(i.ClockSec, 3, 600);
        i.Scenes = (i.Scenes ?? new())
            .Select(s => (s ?? "").Trim().ToLowerInvariant())
            .Where(s => s is "eyes" or "fly" or "nudge")
            .ToList();
        if (i.Scenes.Count == 0) i.Scenes = new() { "eyes", "fly" };

        var e = Eyes;
        e.LookDistance = Clamp(e.LookDistance, 0, 14);
        e.GapMinMs = Clamp(e.GapMinMs, 400, 10000);
        e.GapMaxMs = Clamp(e.GapMaxMs, e.GapMinMs, 15000);
        e.WeightBlink = Clamp(e.WeightBlink, 0, 100);
        e.WeightDoubleBlink = Clamp(e.WeightDoubleBlink, 0, 100);
        e.WeightLookLeft = Clamp(e.WeightLookLeft, 0, 100);
        e.WeightLookRight = Clamp(e.WeightLookRight, 0, 100);
        e.WeightSquint = Clamp(e.WeightSquint, 0, 100);
        e.WeightSmile = Clamp(e.WeightSmile, 0, 100);
        e.WeightSlash = Clamp(e.WeightSlash, 0, 100);
        e.WeightGlint = Clamp(e.WeightGlint, 0, 100);
        e.WeightBurst = Clamp(e.WeightBurst, 0, 100);
        e.GlowStrength = Clamp(e.GlowStrength, 0, 1.5);
        e.SlashThickness = Clamp(e.SlashThickness, 0.8, 4);
        e.GlintDirection = (e.GlintDirection ?? "").Trim().ToLowerInvariant();
        if (e.GlintDirection is not ("left" or "right" or "alternate")) e.GlintDirection = "random";
        if (e.WeightBlink + e.WeightDoubleBlink + e.WeightLookLeft + e.WeightLookRight + e.WeightSquint +
            e.WeightSmile + e.WeightSlash + e.WeightGlint + e.WeightBurst == 0)
            e.WeightBlink = 1;

        var f = Fly;
        f.Style = (f.Style ?? "").Trim().ToLowerInvariant() == "ufo" ? "ufo" : "rocket";
        f.DurationMs = Clamp(f.DurationMs, 1200, 12000);
        f.BobPx = Clamp(f.BobPx, 0, 6);
        if (!ValidSprite(f.SpriteA, f.SpriteB)) { f.SpriteA = null; f.SpriteB = null; }

        var p = Peek;
        p.Chance = Clamp(p.Chance, 0, 1);
        p.DelayMinSec = Clamp(p.DelayMinSec, 0.5, 120);
        p.DelayMaxSec = Clamp(p.DelayMaxSec, p.DelayMinSec, 180);
        p.Image ??= "";
        p.Size = Clamp(p.Size, 20, 64);
        p.Left = Clamp(p.Left, -40, 120);
        p.Top = Clamp(p.Top, -40, 40);
        p.SlideInMs = Clamp(p.SlideInMs, 150, 2000);
        p.HoldMs = Clamp(p.HoldMs, 1800, 10000);     // the eye reaction needs about 1.8 s
        p.SlideOutMs = Clamp(p.SlideOutMs, 150, 2000);
        p.StartleShift = Clamp(p.StartleShift, 0, 20);
        p.StartleOpen = Clamp(p.StartleOpen, 1, 2);

        var c = Cava;
        c.FloorDb = Clamp(c.FloorDb, -120, -10);
        c.RangeDb = Clamp(c.RangeDb, 10, 120);
        c.TiltDbPerBar = Clamp(c.TiltDbPerBar, -5, 6);
        c.MinHz = Clamp(c.MinHz, 20, 2000);
        c.MaxHz = Clamp(c.MaxHz, c.MinHz + 500, 20000);
        c.BarMaxHeight = Clamp(c.BarMaxHeight, 4, 15);

        var s2 = Fullscreen;
        s2.GuardMs = Clamp(s2.GuardMs, 100, 5000);
        s2.DebounceChecks = Clamp(s2.DebounceChecks, 1, 10);
        s2.IgnoreProcesses ??= new();

        var sv = Server;
        sv.PingEverySec = Clamp(sv.PingEverySec, 3, 300);
        sv.RefreshEverySec = Clamp(sv.RefreshEverySec, 2, 120);
        sv.ConfirmSec = Clamp(sv.ConfirmSec, 1, 10);

        var ca = Calendar;
        ca.LookaheadDays = Clamp(ca.LookaheadDays, 1, 730);
        ca.MaxEventsShown = Clamp(ca.MaxEventsShown, 1, 6);

        Shelf.MaxItems = Clamp(Shelf.MaxItems, 0, 500);

        var m = Memory;
        m.TrimEverySec = Clamp(m.TrimEverySec, 10, 3600);
        m.TrimAfterCollapseSec = Clamp(m.TrimAfterCollapseSec, 1, 60);

        var md = Media;
        md.SeekHoldMs = Clamp(md.SeekHoldMs, 300, 5000);
        md.RepeatModes = (md.RepeatModes ?? new())
            .Select(x => (x ?? "").Trim().ToLowerInvariant())
            .Where(x => x is "off" or "all" or "one")
            .Distinct().ToList();
        if (md.RepeatModes.Count < 2) md.RepeatModes = new() { "off", "all", "one" };

        var mq = Marquee;
        mq.SpeedPxPerSec = Clamp(mq.SpeedPxPerSec, 8, 200);
        mq.PauseMs = Clamp(mq.PauseMs, 0, 10000);
        mq.ReturnMs = Clamp(mq.ReturnMs, 100, 3000);


        Hotkeys ??= new(); Volume ??= new(); Lists ??= new();
        var hk = Hotkeys;
        hk.AutoCollapseSec = Clamp(hk.AutoCollapseSec, 0, 120);
        hk.Toggle ??= ""; hk.Media ??= ""; hk.Lists ??= ""; hk.Shelf ??= ""; hk.SystemTab ??= "";
        hk.Server ??= ""; hk.Calendar ??= ""; hk.QuickAdd ??= "";

        Volume.Step = Clamp(Volume.Step, 0.005, 0.2);

        var ls = Lists;
        ls.StaleAfterDays = Clamp(ls.StaleAfterDays, 3, 365);
        ls.DormantAfterDays = Clamp(ls.DormantAfterDays, ls.StaleAfterDays + 1, 1000);
        ls.ScanEveryMin = Clamp(ls.ScanEveryMin, 5, 1440);
        ls.OpenWith = (ls.OpenWith ?? "").Trim().ToLowerInvariant() == "explorer" ? "explorer" : "vscode";
        ls.NudgeFrom ??= "";
        ls.DefaultLists = (ls.DefaultLists ?? new())
            .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (ls.DefaultLists.Count == 0) ls.DefaultLists = new() { "Tasks" };
        ls.Scan = (ls.Scan ?? new())
            .Where(r => r is not null && !string.IsNullOrWhiteSpace(r.Root) && !string.IsNullOrWhiteSpace(r.List))
            .ToList();
        foreach (var r in ls.Scan)
        {
            r.Ignore ??= new();
            r.Markers ??= new();
            r.Depth = Clamp(r.Depth, 1, 8);
            r.Mode = (r.Mode ?? "").Trim().ToLowerInvariant() == "markers" ? "markers" : "children";
        }
    }
}

public sealed class GeneralSettings
{
    public int TickMs { get; set; } = 1000;
    public int SparkSamples { get; set; } = 60;
    public bool AutoRestartOnChange { get; set; } = true;
}

public sealed class LayoutSettings
{
    public double TopGap { get; set; } = 5;
    public double HorizontalOffset { get; set; } = 0;
    public double IdleWidth { get; set; } = 190;
    public double PlayingWidth { get; set; } = 270;
    public double CollapsedHeight { get; set; } = 30;
    public double ExpandedWidth { get; set; } = 520;
    public double ExpandedHeight { get; set; } = 250;
    public double MaxCornerRadius { get; set; } = 26;
    public int ExpandMs { get; set; } = 420;
    public int CollapseMs { get; set; } = 260;
    public int HoverCollapseDelayMs { get; set; } = 300;
    public double Bounce { get; set; } = 0.35;
}

public sealed class LookSettings
{
    public int GlassAlpha { get; set; } = 238;
    public double ColorStrength { get; set; } = 0;
    public double AlbumInfluence { get; set; } = 1;
    public double TintTopGray { get; set; } = 0.07;
    public double TintBottomGray { get; set; } = 0.035;
    public bool Shadow { get; set; } = true;
    public string ClockFormat { get; set; } = "HH:mm";
    public string IdleDateFormat { get; set; } = "ddd, MMM d";
    public string HeaderDateFormat { get; set; } = "dddd, MMMM d";
    public string FirstDayOfWeek { get; set; } = "monday";
}

public sealed class TabSettings
{
    public string Start { get; set; } = "media";
    public bool ShowMedia { get; set; } = true;
    public bool ShowLists { get; set; } = true;
    public bool ShowShelf { get; set; } = true;
    public bool ShowSystem { get; set; } = true;
    public bool ShowServer { get; set; } = true;
    public bool ShowCalendar { get; set; } = true;
}

public sealed class IdleSettings
{
    public bool Enabled { get; set; } = true;
    public double AfterSec { get; set; } = 8;
    public double SceneSec { get; set; } = 14;
    public double ClockSec { get; set; } = 20;
    public List<string> Scenes { get; set; } = new() { "eyes", "fly" };
}

public sealed class EyeSettings
{
    public double LookDistance { get; set; } = 6;
    public int GapMinMs { get; set; } = 1600;
    public int GapMaxMs { get; set; } = 4200;
    public int WeightBlink { get; set; } = 26;
    public int WeightDoubleBlink { get; set; } = 7;
    public int WeightLookLeft { get; set; } = 14;
    public int WeightLookRight { get; set; } = 14;
    public int WeightSquint { get; set; } = 9;
    public int WeightSmile { get; set; } = 18;
    public int WeightSlash { get; set; } = 8;
    public int WeightGlint { get; set; } = 9;
    public int WeightBurst { get; set; } = 6;
    public double SlashThickness { get; set; } = 1.6;
    public string GlintDirection { get; set; } = "random";
    public double GlowStrength { get; set; } = 1;
    public bool Breathe { get; set; } = true;
}

public sealed class FlySettings
{
    public string Style { get; set; } = "rocket";
    public int DurationMs { get; set; } = 3200;
    public double BobPx { get; set; } = 2;
    public bool ShowTrack { get; set; } = true;
    public bool ShowNodes { get; set; } = true;
    public List<string>? SpriteA { get; set; }
    public List<string>? SpriteB { get; set; }
}

public sealed class PeekSettings
{
    public bool Enabled { get; set; } = true;
    public double Chance { get; set; } = 0.7;
    public double DelayMinSec { get; set; } = 3;
    public double DelayMaxSec { get; set; } = 5;
    public string Image { get; set; } = "";
    public double Size { get; set; } = 44;
    public double Left { get; set; } = 3;
    public double Top { get; set; } = -2;
    public int SlideInMs { get; set; } = 420;
    public int HoldMs { get; set; } = 2180;
    public int SlideOutMs { get; set; } = 420;
    public double StartleShift { get; set; } = 10;
    public double StartleOpen { get; set; } = 1.4;
}

public sealed class CavaSettings
{
    public bool Enabled { get; set; } = true;
    public double FloorDb { get; set; } = -70;
    public double RangeDb { get; set; } = 55;
    public double TiltDbPerBar { get; set; } = 1.5;
    public double MinHz { get; set; } = 60;
    public double MaxHz { get; set; } = 12000;
    public double BarMaxHeight { get; set; } = 15;
}

public sealed class FullscreenSettings
{
    public bool Hide { get; set; } = true;
    public int GuardMs { get; set; } = 500;
    public int DebounceChecks { get; set; } = 2;
    public bool UseShellState { get; set; } = true;
    public bool UseGeometry { get; set; } = true;
    public bool KeepOnTop { get; set; } = true;
    public List<string> IgnoreProcesses { get; set; } = new()
    {
        "Lively", "wallpaper", "webwallpaper",
        "explorer", "StartMenuExperienceHost", "SearchHost", "SearchApp",
        "ShellExperienceHost", "ShellHost", "TextInputHost"
    };
}

public sealed class ServerSettings
{
    public int PingEverySec { get; set; } = 15;
    public int RefreshEverySec { get; set; } = 5;
    public int ConfirmSec { get; set; } = 3;
}

public sealed class CalendarSettings
{
    public int LookaheadDays { get; set; } = 90;
    public int MaxEventsShown { get; set; } = 3;
}

public sealed class ShelfSettings
{
    public bool AcceptDrops { get; set; } = true;
    public bool AutoOpenOnDrag { get; set; } = true;
    public int MaxItems { get; set; } = 0;
}

public sealed class MemorySettings
{
    public bool Trim { get; set; } = true;
    public int TrimEverySec { get; set; } = 60;
    public int TrimAfterCollapseSec { get; set; } = 3;
}

public sealed class MediaSettings
{
    public bool AllowSeek { get; set; } = true;
    public bool ShowRepeat { get; set; } = true;
    public List<string> RepeatModes { get; set; } = new() { "off", "all", "one" };
    public int SeekHoldMs { get; set; } = 1500;
    public bool LogCapabilities { get; set; } = true;
}

public sealed class MarqueeSettings
{
    public bool Enabled { get; set; } = true;
    public double SpeedPxPerSec { get; set; } = 30;
    public int PauseMs { get; set; } = 1200;
    public int ReturnMs { get; set; } = 500;
    public bool FadeEdges { get; set; } = true;
}

public sealed class HotkeySettings
{
    public bool Enabled { get; set; } = true;
    public string Toggle { get; set; } = "Ctrl+Alt+N";
    public string QuickAdd { get; set; } = "Ctrl+Alt+A";
    public string Media { get; set; } = "";
    public string Lists { get; set; } = "Ctrl+Alt+L";
    public string Shelf { get; set; } = "";
    [JsonPropertyName("system")] public string SystemTab { get; set; } = "";
    public string Server { get; set; } = "";
    public string Calendar { get; set; } = "";
    public double AutoCollapseSec { get; set; } = 6;
}

public sealed class VolumeSettings
{
    public bool Enabled { get; set; } = true;
    public double Step { get; set; } = 0.02;
    public bool Invert { get; set; } = false;
    public bool ScrollOnMediaTab { get; set; } = true;
    public bool ScrollOnHeader { get; set; } = true;
    public bool ScrollOnCollapsed { get; set; } = true;
    public bool ShowHud { get; set; } = true;
}

public sealed class ScanRule
{
    public string List { get; set; } = "Projects";
    public string Root { get; set; } = "";
    public string Mode { get; set; } = "children";       // children = every sub-folder is a project; markers = search for project folders
    public int Depth { get; set; } = 4;                  // markers mode: how many levels below the root to search
    public List<string> Markers { get; set; } = new();    // markers mode: files that mark a project (empty = built-in list)
    public List<string> Ignore { get; set; } = new();     // folder names to skip
}

public sealed class ListsSettings
{
    public bool Enabled { get; set; } = true;
    public List<string> DefaultLists { get; set; } = new() { "Projects", "Tasks" };
    public int StaleAfterDays { get; set; } = 30;
    public int DormantAfterDays { get; set; } = 90;
    public string OpenWith { get; set; } = "vscode";
    public string NudgeFrom { get; set; } = "Projects";
    public int ScanEveryMin { get; set; } = 30;
    public List<ScanRule> Scan { get; set; } = new() { new ScanRule { List = "Projects", Root = @"C:\Archive\dev" } };
}

public static class SettingsStore
{
    public static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiquidNotch");

    public static string FilePath => Path.Combine(Dir, "settings.json");

    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static AppSettings Load()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            WriteDefaults();
            if (!File.Exists(FilePath)) File.WriteAllText(FilePath, Template);
            var s = Parse();
            s.Normalize();
            return s;
        }
        catch (Exception ex)
        {
            Log("settings.json: " + ex.Message);
            var d = new AppSettings();
            d.Normalize();
            return d;
        }
    }

    // true if the file currently parses (used before an automatic restart)
    public static bool IsValid()
    {
        try { Parse(); return true; } catch { return false; }
    }

    // a fresh copy of every setting with its default value, next to your file: copy new keys from it
    static void WriteDefaults()
    {
        try
        {
            var p = Path.Combine(Dir, "settings.default.json");
            if (!File.Exists(p) || File.ReadAllText(p) != Template) File.WriteAllText(p, Template);
        }
        catch { }
    }

    // null = the file parses; otherwise a short description of what is wrong (with the line number)
    public static string? Validate()
    {
        try { Parse(); return null; }
        catch (JsonException ex)
        {
            return ex.LineNumber is { } l ? $"line {l + 1}: {ex.Message}" : ex.Message;
        }
        catch (Exception ex) { return ex.Message; }
    }

    // one line into settings.log: what happened when settings.json changed
    public static void Note(string line)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.AppendAllText(Path.Combine(Dir, "settings.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}\n");
        }
        catch { }
    }

    static AppSettings Parse() =>
        JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options) ?? new AppSettings();

    static void Log(string line)
    {
        try
        {
            File.AppendAllText(Path.Combine(Dir, "error.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}\n");
        }
        catch { }
    }

    public const string Template = """
// LiquidNotch settings
// - Save this file and the app restarts itself with the new values (installed app only).
// - Comments (//) and trailing commas are allowed.
// - Out-of-range values are clamped. If the file has a syntax error, the previous values stay active.
// - Delete this file to get a fresh copy with every default (it is recreated on the next start).
{
  "general": {
    "tickMs": 1000,                 // main refresh loop, 500-5000. Lower = smoother clock/media, more CPU
    "sparkSamples": 60,             // points in the CPU/RAM graphs (20-200)
    "autoRestartOnChange": true     // restart automatically when this file is saved
  },

  "layout": {
    "topGap": 5,                    // gap between the notch and the top of the screen, px (0-20)
    "horizontalOffset": 0,          // shift left (-) or right (+) from the center, px
    "idleWidth": 190,               // collapsed width with no music (100-400)
    "playingWidth": 270,            // collapsed width while music plays (100-450)
    "collapsedHeight": 30,          // collapsed height (20-48). Match your top bar items
    "expandedWidth": 520,           // expanded width (320-540)
    "expandedHeight": 250,          // expanded height (180-270)
    "maxCornerRadius": 26,          // roundness of the expanded notch (0-40)
    "expandMs": 420,                // expand animation length
    "collapseMs": 260,              // collapse animation length
    "hoverCollapseDelayMs": 300,    // wait before collapsing after the mouse leaves
    "bounce": 0.35                  // overshoot when expanding (0 = none, 1 = a lot)
  },

  "look": {
    "glassAlpha": 238,              // 0-255. Lower = more see-through
    "colorStrength": 0.0,           // 0 = pure monochrome, 1 = album-art color
    "albumInfluence": 1.0,          // how much album-art brightness changes the shade (0-3)
    "tintTopGray": 0.07,            // top shade, 0 = black, up to 0.5
    "tintBottomGray": 0.035,        // bottom shade
    "shadow": true,                 // soft shadow under the notch (false = a bit lighter)
    "clockFormat": "HH:mm",         // .NET format. 12-hour: "h:mm tt"
    "idleDateFormat": "ddd, MMM d", // date next to the clock while collapsed
    "headerDateFormat": "dddd, MMMM d", // date in the expanded header
    "firstDayOfWeek": "monday"      // "monday" or "sunday" (calendar)
  },

  "tabs": {
    "start": "media",               // media, lists, shelf, system, server or calendar
    "showMedia": true,
    "showLists": true,
    "showShelf": true,
    "showSystem": true,
    "showServer": true,
    "showCalendar": true
  },

  "idle": {
    "enabled": true,                // idle animations on/off
    "afterSec": 8,                  // idle time before the first animation
    "sceneSec": 14,                 // how long each animation scene lasts
    "clockSec": 20,                 // clock time between scenes
    "scenes": ["eyes", "fly"]       // played in turns: "eyes", "fly" (one entry = only that one)
  },

  "eyes": {
    "lookDistance": 6,              // how far the eyes look left/right, px (0-14)
    "gapMinMs": 1600,               // pause between eye actions (min)
    "gapMaxMs": 4200,               // pause between eye actions (max)
    "weightBlink": 26,              // chance weights, 0 = never. Bigger = more often
    "weightDoubleBlink": 7,
    "weightLookLeft": 14,
    "weightLookRight": 14,
    "weightSquint": 9,
    "weightSmile": 18,
    "weightSlash": 8,               // special effect: a blade wave shoots out of the eyes
    "weightGlint": 9,               // special effect: a sparkle sweeps across both eyes
    "weightBurst": 6,               // special effect: the eyes pop wide and rings spread out
    "slashThickness": 1.6,          // thickness of the slash line, px (0.8-4)
    "glintDirection": "random",     // which eye winks and sends out the sparkle: "right" = left eye winks, sparkle flies right; "left" = the other way; "alternate" or "random"
    "glowStrength": 1.0,            // glow around the eyes, 0 = off (up to 1.5)
    "breathe": true                 // the glow slowly pulses
  },

  "fly": {
    "style": "rocket",              // "rocket" or "ufo"
    "durationMs": 3200,             // time for one trip across the track (smaller = faster)
    "bobPx": 2,                     // up/down wobble while flying (0-6)
    "showTrack": true,
    "showNodes": true,              // the three nodes that light up when passed
    // Your own sprite (optional): two frames, same size, max 24 wide x 10 tall.
    // "#" = white, "+" = dim, "." = empty. Remove the // to use it.
    // "spriteA": ["..##..", "######", "..##.."],
    // "spriteB": ["..##..", "######", ".+##+."]
  },

  "peek": {
    "enabled": true,                // picture that peeks in from the bottom-left during the eyes scene
    "chance": 0.7,                  // chance per eyes scene (1 = always)
    "delayMinSec": 3,               // appears this long after the eyes show up (min)
    "delayMaxSec": 5,               // (max)
    "image": "",                    // full path. Empty = peek.png / peek.jpg in this folder or next to the exe
    "size": 44,                     // picture size, px
    "left": 3,                      // position inside the notch
    "top": -2,
    "slideInMs": 420,
    "holdMs": 2180,                 // min 1800
    "slideOutMs": 420,
    "startleShift": 10,             // how far the eyes jump to the right
    "startleOpen": 1.4              // how wide the eyes open (1-2)
  },

  "cava": {
    "enabled": true,                // audio bars while music plays and the notch is collapsed
    "floorDb": -70,                 // more negative = more sensitive
    "rangeDb": 55,                  // smaller = bars hit the top more easily
    "tiltDbPerBar": 1.5,            // boosts the high bars
    "minHz": 60,
    "maxHz": 12000,
    "barMaxHeight": 15              // px (4-15)
  },

  "fullscreen": {
    "hide": true,                   // hide the notch during fullscreen video/games
    "guardMs": 500,                 // check interval (also keeps the notch in front of the status bar)
    "debounceChecks": 2,            // checks in a row before hiding
    "useShellState": true,          // Windows' own fullscreen detection
    "useGeometry": true,            // window covers the whole monitor without a title bar
    "keepOnTop": true,              // stay above other windows (e.g. your status bar)
    "ignoreProcesses": [            // never counted as a fullscreen app (prefix match)
      "Lively", "wallpaper", "webwallpaper",
      "explorer", "StartMenuExperienceHost", "SearchHost", "SearchApp",
      "ShellExperienceHost", "ShellHost", "TextInputHost"
    ]
  },

  "server": {
    "pingEverySec": 15,             // homelab online check (collapsed notch)
    "refreshEverySec": 5,           // container list refresh while the Server tab is open
    "confirmSec": 3                 // time to confirm Reboot/Shutdown with a second click
  },

  "calendar": {
    "lookaheadDays": 90,            // how far "Next:" looks for an event
    "maxEventsShown": 3             // events listed for the selected day
  },

  "shelf": {
    "acceptDrops": true,
    "autoOpenOnDrag": true,         // expand and open the Shelf tab when you drag a file over the notch
    "maxItems": 0                   // 0 = unlimited, otherwise the oldest items are dropped
  },

  "media": {
    "allowSeek": true,              // click or drag the progress bar to jump
    "showRepeat": true,             // repeat button next to the playback controls
    "repeatModes": ["off", "all", "one"],  // the order a click cycles through: off, all (repeat playlist), one (repeat this track)
    "seekHoldMs": 1500,             // keep showing your chosen position this long while the player catches up
    "logCapabilities": true         // writes media.log once per player: shows what it allows (seek/repeat)
  },

  "marquee": {
    "enabled": true,                // scroll long titles in the collapsed notch (false = cut with "...")
    "speedPxPerSec": 30,            // scroll speed (8-200)
    "pauseMs": 1200,                // wait at the start and at the end
    "returnMs": 500,                // glide back to the start
    "fadeEdges": true               // soft fade on both sides while the text is moving
  },

  "hotkeys": {
    "enabled": true,                // global hotkeys on/off
    "toggle": "Ctrl+Alt+N",         // open / close the notch from anywhere
    "quickAdd": "Ctrl+Alt+A",       // open the notch on Lists and start typing a new item
    "lists": "Ctrl+Alt+L",          // jump straight to a tab (empty = no hotkey)
    "media": "",
    "shelf": "",
    "system": "",
    "server": "",
    "calendar": "",
    "autoCollapseSec": 6            // a hotkey-opened notch closes this long after the cursor leaves (0 = only when you press the hotkey again)
  },

  "volume": {
    "enabled": true,                // mouse wheel changes the system volume
    "step": 0.02,                   // 2% per wheel notch
    "invert": false,
    "scrollOnMediaTab": true,       // wheel over the Media tab
    "scrollOnHeader": true,         // wheel over the clock/date header on any tab
    "scrollOnCollapsed": true,      // wheel over the small notch
    "showHud": true                 // small volume bar while scrolling
  },

  "lists": {
    "enabled": true,
    "defaultLists": ["Projects", "Tasks"],   // created the first time (stored in lists.json)
    "staleAfterDays": 30,           // untouched this long = "stale" (outlined badge)
    "dormantAfterDays": 90,         // untouched this long = "dormant" (solid badge)
    "openWith": "vscode",           // "vscode" or "explorer": what opens when you click an item with a folder
    "nudgeFrom": "Projects",        // the idle scene "nudge" picks stale items from this list ("" = all lists)
    "scanEveryMin": 30,             // how often the folders below are re-scanned
    "scan": [                       // every sub-folder of "root" becomes an item; its age = newest change inside
      { "list": "Projects", "root": "C:\\Archive\\dev", "ignore": [] }
    ]
  },

  "memory": {
    "trim": true,                   // release unused memory (lower number in Task Manager)
    "trimEverySec": 60,
    "trimAfterCollapseSec": 3
  }
}
""";
}