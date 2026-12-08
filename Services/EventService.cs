using System.Globalization;
using System.IO;
using System.Text.Json;

namespace LiquidNotch.Services;

// Reads %APPDATA%\LiquidNotch\events.json (edit it any time, it reloads on its own)
public sealed class EventService
{
    public sealed class Entry
    {
        public string Date { get; set; } = "";   // "yyyy-MM-dd"
        public string Title { get; set; } = "";
        public bool Yearly { get; set; }         // true = repeats every year (month/day match)
    }

    readonly List<(DateTime Date, string Title, bool Yearly)> _items = new();
    readonly string _path;
    DateTime _stamp;

    public EventService()
    {
        _path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "LiquidNotch", "events.json");
        EnsureSample();
        Load();
    }

    void EnsureSample()
    {
        try
        {
            if (File.Exists(_path)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, """
[
  { "date": "2026-01-01", "title": "New Year's Day", "yearly": true },
  { "date": "2026-08-17", "title": "Independence Day", "yearly": true },
  { "date": "2026-12-25", "title": "Christmas Day", "yearly": true }
]
""");
        }
        catch { }
    }

    // true if the file changed and was reloaded
    public bool ReloadIfChanged()
    {
        try
        {
            if (File.GetLastWriteTimeUtc(_path) == _stamp) return false;
            Load();
            return true;
        }
        catch { return false; }
    }

    void Load()
    {
        _items.Clear();
        try
        {
            _stamp = File.GetLastWriteTimeUtc(_path);
            var list = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(_path),
                new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                });
            if (list is null) return;

            foreach (var e in list)
                if (DateTime.TryParseExact(e.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var d))
                    _items.Add((d.Date, e.Title, e.Yearly));
        }
        catch { }
    }

    static bool Matches((DateTime Date, string Title, bool Yearly) i, DateTime day) =>
        i.Yearly ? i.Date.Month == day.Month && i.Date.Day == day.Day
                 : i.Date.Date == day.Date;

    public bool Has(DateTime day) => _items.Any(i => Matches(i, day));

    public List<string> On(DateTime day) =>
        _items.Where(i => Matches(i, day)).Select(i => i.Title).ToList();

    public List<(DateTime Date, string Title)> Upcoming(DateTime from, int days, int max)
    {
        var res = new List<(DateTime, string)>();
        for (int i = 0; i <= days && res.Count < max; i++)
        {
            var d = from.Date.AddDays(i);
            foreach (var t in On(d))
                if (res.Count < max) res.Add((d, t));
        }
        return res;
    }
}