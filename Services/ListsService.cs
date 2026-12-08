using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiquidNotch.Services;

public sealed class ListItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Text { get; set; } = "";
    public bool Done { get; set; }
    public bool Pinned { get; set; }
    public string? Path { get; set; }
    public string? Note { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;
    public DateTime Touched { get; set; } = DateTime.Now;     // last time you worked on it (set by hand)
    public DateTime? Activity { get; set; }                   // newest file change in the folder (from the scan)
    public bool Auto { get; set; }                            // added by a folder scan

    [JsonIgnore]
    public DateTime LastWork
    {
        get
        {
            var t = Touched;
            if (Activity is { } a && a > t) t = a;
            return t.Year < 2000 ? Created : t;
        }
    }
}

public sealed class ListDef
{
    public string Name { get; set; } = "";
    public string Sort { get; set; } = "stalest";            // stalest | newest | name | added
    public List<string> Ignored { get; set; } = new();        // folders you removed: the scan won't add them again
    public List<ListItem> Items { get; set; } = new();
}

public sealed class ListsData
{
    public int Current { get; set; }
    public List<ListDef> Lists { get; set; } = new();
}

public sealed record ListRow(string Id, string Text, bool Done, bool Pinned, string AgeText, int Level, bool HasPath, string? Path);

public sealed record ScanHit(string Name, string Path, DateTime Activity);

// Your lists, saved in %APPDATA%\LiquidNotch\lists.json (you can edit that file by hand, it reloads on its own)
public sealed class ListsService
{
    public ListsData Data { get; private set; } = new();
    public string? Error { get; private set; }

    readonly string _file = System.IO.Path.Combine(SettingsStore.Dir, "lists.json");
    readonly string[] _defaults;
    DateTime _stamp;
    bool _broken;

    static readonly JsonSerializerOptions Opt = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public ListsService(IEnumerable<string> defaultLists)
    {
        _defaults = defaultLists.ToArray();
        Load();
    }

    public ListDef? Current =>
        Data.Lists.Count == 0 ? null : Data.Lists[Math.Clamp(Data.Current, 0, Data.Lists.Count - 1)];

    void Load()
    {
        try
        {
            Error = null;
            if (!File.Exists(_file))
            {
                Data = new ListsData();
                foreach (var n in _defaults) Data.Lists.Add(new ListDef { Name = n });
                _broken = false;
                Save();
                return;
            }

            var d = JsonSerializer.Deserialize<ListsData>(File.ReadAllText(_file), Opt) ?? new ListsData();
            if (d.Lists.Count == 0) foreach (var n in _defaults) d.Lists.Add(new ListDef { Name = n });
            Data = d;
            _broken = false;
            _stamp = File.GetLastWriteTimeUtc(_file);
        }
        catch (Exception ex)
        {
            // keep the file untouched until it parses again
            Error = ex.Message;
            _broken = true;
            if (Data.Lists.Count == 0) foreach (var n in _defaults) Data.Lists.Add(new ListDef { Name = n });
            try { _stamp = File.GetLastWriteTimeUtc(_file); } catch { }
        }
    }

    // true if lists.json was changed from outside (an editor) and has been reloaded
    public bool ReloadIfChanged()
    {
        try
        {
            if (!File.Exists(_file) || File.GetLastWriteTimeUtc(_file) == _stamp) return false;
            Load();
            return true;
        }
        catch { return false; }
    }

    void Save()
    {
        if (_broken) return;
        try
        {
            Directory.CreateDirectory(SettingsStore.Dir);
            var tmp = _file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Data, Opt));
            File.Move(tmp, _file, true);
            _stamp = File.GetLastWriteTimeUtc(_file);
        }
        catch { }
    }

    // ---------- lists ----------
    public void Move(int dir)
    {
        if (Data.Lists.Count == 0) return;
        Data.Current = (Data.Current + dir + Data.Lists.Count) % Data.Lists.Count;
        Save();
    }

    public void NewList(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        int i = Data.Lists.FindIndex(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (i < 0) { Data.Lists.Add(new ListDef { Name = name }); i = Data.Lists.Count - 1; }
        Data.Current = i;
        Save();
    }

    public void CycleSort()
    {
        if (Current is not { } l) return;
        string[] modes = { "stalest", "newest", "name", "added" };
        int i = Array.IndexOf(modes, l.Sort);
        l.Sort = modes[(i + 1) % modes.Length];
        Save();
    }

    // ---------- items ----------
    public ListItem? Get(string id) => Current?.Items.FirstOrDefault(i => i.Id == id);

    public ListItem? Add(string text, string? path = null, DateTime? activity = null)
    {
        var l = Current;
        text = text.Trim();
        if (l is null || text.Length == 0) return null;

        var it = new ListItem { Text = text, Path = path, Activity = activity };
        if (activity is not null) it.Touched = default;     // its age comes from the folder
        l.Items.Add(it);
        Save();
        return it;
    }

    public void Toggle(string id)
    {
        if (Get(id) is not { } it) return;
        it.Done = !it.Done;
        if (!it.Done) it.Touched = DateTime.Now;
        Save();
    }

    // "I worked on this today"
    public void Touch(string id)
    {
        if (Get(id) is not { } it) return;
        it.Touched = DateTime.Now;
        Save();
    }

    public void Delete(string id)
    {
        var l = Current;
        if (l is null || Get(id) is not { } it) return;
        if (it.Auto && it.Path is not null) l.Ignored.Add(it.Path);    // do not let the scan bring it back
        l.Items.Remove(it);
        Save();
    }

    // ---------- view ----------
    public static string AgeText(double d) =>
        d < 1 ? "today" :
        d < 14 ? $"{(int)d}d" :
        d < 60 ? $"{(int)(d / 7)}w" :
        d < 365 ? $"{(int)(d / 30)}mo" : $"{(int)(d / 365)}y";

    public static int Level(double days, bool done, int stale, int dormant) =>
        done ? 0 : days >= dormant ? 3 : days >= stale ? 2 : days >= stale / 2.0 ? 1 : 0;

    public List<ListRow> Rows(int stale, int dormant)
    {
        var l = Current;
        if (l is null) return new();

        IOrderedEnumerable<ListItem> q = l.Items.OrderBy(i => i.Done).ThenByDescending(i => i.Pinned);
        q = l.Sort switch
        {
            "newest" => q.ThenByDescending(i => i.LastWork),
            "name" => q.ThenBy(i => i.Text, StringComparer.OrdinalIgnoreCase),
            "added" => q.ThenBy(i => i.Created),
            _ => q.ThenBy(i => i.LastWork)
        };

        var now = DateTime.Now;
        return q.Select(i =>
        {
            double days = Math.Max(0, (now - i.LastWork).TotalDays);
            return new ListRow(i.Id, i.Text, i.Done, i.Pinned, AgeText(days),
                Level(days, i.Done, stale, dormant), !string.IsNullOrEmpty(i.Path), i.Path);
        }).ToList();
    }

    public (int Open, int Stale) Stats(int stale)
    {
        var l = Current;
        if (l is null) return (0, 0);
        var now = DateTime.Now;
        int open = l.Items.Count(i => !i.Done);
        int st = l.Items.Count(i => !i.Done && (now - i.LastWork).TotalDays >= stale);
        return (open, st);
    }

    // a random pick among the 5 stalest unfinished items (optionally from one list); null if none is stale
    public (string Name, string Age)? Stalest(int stale, string? listName, Random rng)
    {
        var now = DateTime.Now;
        var cands = new List<ListItem>();
        foreach (var l in Data.Lists)
        {
            if (!string.IsNullOrWhiteSpace(listName) && !l.Name.Equals(listName, StringComparison.OrdinalIgnoreCase))
                continue;
            cands.AddRange(l.Items.Where(i => !i.Done && (now - i.LastWork).TotalDays >= stale));
        }
        if (cands.Count == 0) return null;

        var pool = cands.OrderBy(i => i.LastWork).Take(5).ToList();
        var it = pool[rng.Next(pool.Count)];
        return (it.Text, AgeText((now - it.LastWork).TotalDays));
    }

    // ---------- folder scan ----------
    public void ApplyScan(string listName, IEnumerable<ScanHit> hits)
    {
        var list = Data.Lists.FirstOrDefault(l => l.Name.Equals(listName, StringComparison.OrdinalIgnoreCase));
        if (list is null)
        {
            list = new ListDef { Name = listName };
            Data.Lists.Add(list);
        }

        bool changed = false;
        foreach (var h in hits)
        {
            if (list.Ignored.Any(p => string.Equals(p, h.Path, StringComparison.OrdinalIgnoreCase))) continue;

            var it = list.Items.FirstOrDefault(i => string.Equals(i.Path, h.Path, StringComparison.OrdinalIgnoreCase));
            if (it is null)
            {
                list.Items.Add(new ListItem
                {
                    Text = h.Name, Path = h.Path, Auto = true,
                    Created = h.Activity, Touched = default, Activity = h.Activity
                });
                changed = true;
            }
            else if (it.Activity != h.Activity)
            {
                it.Activity = h.Activity;
                changed = true;
            }
        }
        if (changed) Save();
    }
}