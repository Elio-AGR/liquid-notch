using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using LiquidNotch.Services;

namespace LiquidNotch;

// Lists, global hotkeys, mouse-wheel volume and the "nudge" idle scene live in this file.
public partial class MainWindow
{
    ListsService _lists = null!;
    VolumeService? _volume;
    Hotkeys? _hotkeys;
    readonly DispatcherTimer _volTimer = new() { Interval = TimeSpan.FromMilliseconds(1300) };
    readonly Random _nudgeRng = new();

    bool _pinned, _typing, _scanning;
    DateTime _pinSeen, _lastScan = DateTime.MinValue;
    IntPtr _prevFg;
    string _nudgeText = "";
    int _featTick;

    void InitFeatures()
    {
        _lists = new ListsService(S.Lists.DefaultLists);
        _volume = S.Volume.Enabled ? new VolumeService() : null;
        _volTimer.Tick += (_, _) => HideVolumeHud();

        // long nudge texts get cut with "..." instead of overflowing the notch
        IdleText.TextTrimming = TextTrimming.CharacterEllipsis;
        IdleText.MaxWidth = Math.Max(60, S.Layout.IdleWidth - 52);

        // clicking another window while typing closes the input (without taking the focus back)
        Deactivated += (_, _) => { if (_typing) CloseListInput(false, false); };

        if (_lists.Error is not null) SettingsStore.Note("lists.json: " + _lists.Error);
        RefreshListsView();
    }

    void DisposeFeatures()
    {
        _hotkeys?.Dispose();
        _volume?.Dispose();
    }

    // called every main tick
    void FeatureTick()
    {
        _featTick++;

        // lists.json edited by hand
        if (_featTick % Every(3) == 0 && _lists.ReloadIfChanged())
        {
            if (_lists.Error is not null)
            {
                SettingsStore.Note("lists.json: " + _lists.Error);
                Toast("lists.json error");
            }
            RefreshListsView();
        }

        // periodic project scan
        if (S.Lists.Enabled && S.Lists.Scan.Count > 0 &&
            (DateTime.Now - _lastScan).TotalMinutes >= S.Lists.ScanEveryMin)
            _ = RunScanAsync();
    }

    // ---------- hotkeys ----------
    void SetupHotkeys()
    {
        var H = S.Hotkeys;
        if (!H.Enabled) return;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        _hotkeys = new Hotkeys(hwnd);

        var failed = new List<string>();
        void Reg(string combo, Action action)
        {
            if (string.IsNullOrWhiteSpace(combo)) return;
            if (!_hotkeys!.Register(combo, action, out var err)) failed.Add($"{combo} ({err})");
        }

        Reg(H.Toggle, HotkeyToggle);
        Reg(H.Media, () => HotkeyOpen(TabMedia));
        Reg(H.Lists, () => HotkeyOpen(TabLists));
        Reg(H.Shelf, () => HotkeyOpen(TabShelf));
        Reg(H.SystemTab, () => HotkeyOpen(TabSystem));
        Reg(H.Server, () => HotkeyOpen(TabServer));
        Reg(H.Calendar, () => HotkeyOpen(TabCalendar));
        Reg(H.QuickAdd, HotkeyQuickAdd);

        if (failed.Count > 0)
        {
            SettingsStore.Note("hotkeys not registered: " + string.Join("; ", failed));
            Toast("hotkey not available: " + failed[0].Split(' ')[0]);
        }
    }

    // a hotkey-opened notch stays open until you press the hotkey again (or the cursor stays away a while)
    void Pin()
    {
        _pinned = true;
        _pinSeen = DateTime.Now;
        _collapseDelay.Stop();
    }

    void HotkeyToggle()
    {
        if (_hidden) return;
        if (_expanded && _pinned) { Animate(false); return; }    // Animate(false) also unpins
        if (_expanded) { Pin(); return; }                         // it was open from hovering: keep it open
        Pin();
        Animate(true);
    }

    void HotkeyOpen(RadioButton tab)
    {
        if (_hidden || tab.Visibility != Visibility.Visible) return;
        tab.IsChecked = true;
        if (!_expanded) Animate(true);
        Pin();
    }

    void HotkeyQuickAdd()
    {
        if (_hidden || !S.Lists.Enabled) return;
        OpenListInput();
    }

    // ---------- mouse wheel = system volume ----------
    void Notch_Wheel(object s, MouseWheelEventArgs e)
    {
        var V = S.Volume;
        if (!V.Enabled || _volume is null || _hidden) return;

        double y = _expanded ? Mouse.GetPosition(Header).Y : -1;
        bool inHeader = y >= 0 && y < Header.ActualHeight;
        bool ok = _expanded
            ? (V.ScrollOnMediaTab && MediaPage.Visibility == Visibility.Visible) || (V.ScrollOnHeader && inHeader)
            : V.ScrollOnCollapsed;
        if (!ok) return;

        float step = (float)(V.Step * (e.Delta / 120.0) * (V.Invert ? -1 : 1));
        if (_volume.Change(step) is { } r && V.ShowHud) ShowVolumeHud(r.Level, r.Muted);
        e.Handled = true;
    }

    void ShowVolumeHud(float level, bool muted)
    {
        VolumeBar.Value = muted ? 0 : level * 100;
        VolumeText.Text = muted ? "mute" : $"{Math.Round(level * 100):0}%";

        VolumeHud.Visibility = Visibility.Visible;
        VolumeHud.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
        _volTimer.Stop();
        _volTimer.Start();
    }

    void HideVolumeHud()
    {
        _volTimer.Stop();
        var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250));
        a.Completed += (_, _) => { if (VolumeHud.Opacity < 0.05) VolumeHud.Visibility = Visibility.Collapsed; };
        VolumeHud.BeginAnimation(OpacityProperty, a);
    }

    // ---------- nudge idle scene: "Revisit: <old project> · 94d" ----------
    string? NudgeText()
    {
        var L = S.Lists;
        if (!L.Enabled || _lists is null) return null;
        return _lists.Stalest(L.StaleAfterDays, L.NudgeFrom, _nudgeRng) is { } v
            ? $"Revisit  {v.Name}  ·  {v.Age}"
            : null;
    }

    // ---------- Lists ----------
    void RefreshListsView()
    {
        if (_lists is null) return;
        var L = S.Lists;
        var cur = _lists.Current;

        ListName.Text = cur?.Name ?? "—";
        ListSortText.Text = cur?.Sort ?? "stalest";
        ListInputHint.Text = $"Add to {cur?.Name ?? "list"}…   (Enter)";

        var (open, stale) = _lists.Stats(L.StaleAfterDays);
        ListStats.Text = stale > 0 ? $"{open} open · {stale} stale" : $"{open} open";

        var rows = _lists.Rows(L.StaleAfterDays, L.DormantAfterDays);
        double off = ListScroll.VerticalOffset;
        ListItems.ItemsSource = rows;
        ListEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Dispatcher.BeginInvoke(new Action(() => ListScroll.ScrollToVerticalOffset(off)), DispatcherPriority.Loaded);
    }

    void ListPrev_Click(object s, RoutedEventArgs e) { _lists.Move(-1); RefreshListsView(); }
    void ListNext_Click(object s, RoutedEventArgs e) { _lists.Move(1); RefreshListsView(); }
    void ListName_Click(object s, MouseButtonEventArgs e) { _lists.Move(1); RefreshListsView(); }
    void ListSort_Click(object s, RoutedEventArgs e) { _lists.CycleSort(); RefreshListsView(); }
    void ListAdd_Click(object s, RoutedEventArgs e) => OpenListInput();

    static string? IdOf(object s) => s is FrameworkElement { Tag: string id } ? id : null;

    void ListToggle_Click(object s, RoutedEventArgs e)
    {
        if (IdOf(s) is { } id) { _lists.Toggle(id); RefreshListsView(); }
    }

    void ListTouch_Click(object s, RoutedEventArgs e)
    {
        if (IdOf(s) is { } id) { _lists.Touch(id); RefreshListsView(); }
    }

    void ListDelete_Click(object s, RoutedEventArgs e)
    {
        if (IdOf(s) is { } id) { _lists.Delete(id); RefreshListsView(); }
    }

    void ListOpen_Click(object s, RoutedEventArgs e)
    {
        if (IdOf(s) is { } id) OpenItem(id);
    }

    // click the text: open its folder if it has one, otherwise tick it
    void ListText_Click(object s, MouseButtonEventArgs e)
    {
        if (IdOf(s) is not { } id || _lists.Get(id) is not { } it) return;
        if (!string.IsNullOrEmpty(it.Path)) OpenItem(id);
        else { _lists.Toggle(id); RefreshListsView(); }
    }

    void OpenItem(string id)
    {
        if (_lists.Get(id)?.Path is not { Length: > 0 } p) return;
        try
        {
            if (!File.Exists(p) && !Directory.Exists(p)) { Toast("folder not found"); return; }

            if (S.Lists.OpenWith == "vscode" && Directory.Exists(p))
                Process.Start(new ProcessStartInfo("cmd.exe", $"/c code \"{p}\"")
                    { UseShellExecute = false, CreateNoWindow = true });
            else
                Process.Start(new ProcessStartInfo(p) { UseShellExecute = true });
        }
        catch
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{p}\"") { UseShellExecute = true }); }
            catch { }
        }
    }

    // ----- adding items: a small input pill (its own window, so typing always works) -----
    QuickAddWindow? _quick;

    void OpenListInput()          // the "+" button and the quick-add hotkey
    {
        if (_lists.Current is null) return;
        if (_quick is not null) { _quick.FocusInput(); return; }

        var q = new QuickAddWindow(
            S.Layout.TopGap, S.Layout.HorizontalOffset,
            () => _lists.Current?.Name ?? "list",
            () => { _lists.Move(1); RefreshListsView(); return _lists.Current?.Name ?? "list"; },
            () =>
            {
                var cur = _lists.Current?.Name ?? "";
                return S.Lists.Scan.FirstOrDefault(r => r.List.Equals(cur, StringComparison.OrdinalIgnoreCase))?.Root;
            },
            CommitInput);
        q.Closed += (_, _) => _quick = null;
        _quick = q;
        q.Show();
    }

    // kept only because other code still calls it (the input is a separate window now)
    void CloseListInput(bool commit, bool restoreFocus = true) { }

    // the old in-notch input bar is gone; these stay so the XAML still compiles
    void ListInput_KeyDown(object s, KeyEventArgs e) { }
    void ListInput_LostFocus(object s, KeyboardFocusChangedEventArgs e) { }
    void ListInput_TextChanged(object s, TextChangedEventArgs e) { }

    void CommitInput(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return;

        if (text.StartsWith("/new ", StringComparison.OrdinalIgnoreCase))
        {
            _lists.NewList(text[5..]);
            RefreshListsView();
            return;
        }

        // a folder path (pasted or dragged in) becomes an item that remembers its folder
        var p = text.Trim('"');
        if (Directory.Exists(p) || File.Exists(p))
        {
            AddPathsToList(new[] { p });
            Toast("added · " + (_lists.Current?.Name ?? ""), 2.5);
            return;
        }

        var it = _lists.Add(text);
        RefreshListsView();
        if (it is not null) ScrollListTo(it.Id);
        Toast("added · " + (_lists.Current?.Name ?? ""), 2.5);
    }

    void ScrollListTo(string id)
    {
        int i = (ListItems.ItemsSource as List<ListRow>)?.FindIndex(r => r.Id == id) ?? -1;
        if (i < 0) return;
        Dispatcher.BeginInvoke(
            new Action(() => ListScroll.ScrollToVerticalOffset(Math.Max(0, i * 27 - 27))),
            DispatcherPriority.Loaded);
    }

    // Shift + drop: files/folders become items of the open list (with their path) instead of going to the shelf
    void AddPathsToList(string[] paths)
    {
        foreach (var p in paths)
        {
            bool isDir = Directory.Exists(p);
            if (!isDir && !File.Exists(p)) continue;

            var cur = _lists.Current;
            if (cur is null) return;
            if (cur.Items.Any(i => string.Equals(i.Path, p, StringComparison.OrdinalIgnoreCase))) continue;

            var name = System.IO.Path.GetFileName(p.TrimEnd('\\', '/'));
            _lists.Add(string.IsNullOrEmpty(name) ? p : name, p, isDir ? ProjectScanner.Activity(p) : null);
        }
        RefreshListsView();
    }

    // ----- project folder scan (runs in the background) -----
    async Task RunScanAsync()
    {
        if (_scanning || !S.Lists.Enabled || S.Lists.Scan.Count == 0) return;
        _scanning = true;
        _lastScan = DateTime.Now;
        try
        {
            var rules = S.Lists.Scan.ToList();
            var results = await Task.Run(() => rules.Select(r => (r.List, Hits: ProjectScanner.Scan(r))).ToList());
            foreach (var (list, hits) in results) _lists.ApplyScan(list, hits);
            if (ListsPage.Visibility == Visibility.Visible) RefreshListsView();
        }
        catch (Exception ex) { SettingsStore.Note("scan failed: " + ex.Message); }
        finally { _scanning = false; }
    }
}