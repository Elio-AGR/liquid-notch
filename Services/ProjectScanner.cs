using System.IO;
using System.IO.Enumeration;

namespace LiquidNotch.Services;

// Finds project folders: either every sub-folder of a root ("children") or any folder that contains a
// project marker file, searched a few levels deep ("markers"). Also tells when a project was last worked on.
public static class ProjectScanner
{
    // folders never looked into, at any depth (dependency caches, build output, system folders)
    static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", "bin", "obj", ".git", "__pycache__", "dist", "build", "target", "out", "packages",
        "venv", "env", "site-packages", "vendor", "pkg", "AppData", "Windows", "Program Files",
        "Program Files (x86)", "ProgramData", "$Recycle.Bin", "System Volume Information", "Recovery"
    };

    static readonly string[] DefaultMarkers =
    {
        ".git", "*.sln", "*.csproj", "package.json", "pyproject.toml", "requirements.txt", "Cargo.toml",
        "go.mod", "pom.xml", "build.gradle", "CMakeLists.txt", "docker-compose.yml", "*.ino", "*.uproject"
    };

    // hidden entries (like .git) stay visible; junctions and system entries are skipped
    static readonly EnumerationOptions Opt = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.System | FileAttributes.ReparsePoint
    };

    public static List<ScanHit> Scan(ScanRule rule)
    {
        var hits = new List<ScanHit>();
        try
        {
            var root = Environment.ExpandEnvironmentVariables(rule.Root);
            if (!Directory.Exists(root)) return hits;

            if (rule.Mode == "markers")
            {
                var markers = rule.Markers.Count > 0 ? rule.Markers.ToArray() : DefaultMarkers;
                int budget = 30000;                    // folders visited, so a huge drive cannot take forever
                Find(root, 0, rule, markers, hits, ref budget);
            }
            else
            {
                foreach (var dir in Directory.EnumerateDirectories(root))
                {
                    var name = System.IO.Path.GetFileName(dir);
                    if (name.StartsWith('.') || Ignored(rule, name)) continue;
                    hits.Add(new ScanHit(name, dir, Activity(dir)));
                }
            }
        }
        catch { }
        return hits;
    }

    static bool Ignored(ScanRule r, string name) =>
        r.Ignore.Any(x => x.Equals(name, StringComparison.OrdinalIgnoreCase));

    static bool IsMarker(string name, string[] markers)
    {
        foreach (var m in markers)
        {
            if (m.StartsWith('*') ? name.EndsWith(m[1..], StringComparison.OrdinalIgnoreCase)
                                  : name.Equals(m, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    // a folder with a marker (.git, *.sln, package.json ...) is a project; we do not look inside it
    static void Find(string dir, int depth, ScanRule rule, string[] markers, List<ScanHit> hits, ref int budget)
    {
        if (budget-- <= 0) return;

        var subs = new List<string>();
        bool isProject = false;
        try
        {
            var entries = new FileSystemEnumerable<(string Name, bool IsDir)>(
                dir, (ref FileSystemEntry e) => (e.FileName.ToString(), e.IsDirectory), Opt);

            foreach (var (name, isDir) in entries)
            {
                if (IsMarker(name, markers)) { isProject = true; break; }
                if (isDir && !name.StartsWith('.') && !SkipDirs.Contains(name) && !Ignored(rule, name))
                    subs.Add(System.IO.Path.Combine(dir, name));
            }
        }
        catch { return; }

        if (isProject)
        {
            hits.Add(new ScanHit(System.IO.Path.GetFileName(dir.TrimEnd('\\', '/')), dir, Activity(dir)));
            return;
        }
        if (depth >= rule.Depth) return;
        foreach (var s in subs) Find(s, depth + 1, rule, markers, hits, ref budget);
    }

    // newest sign of life in a folder: git history, otherwise the newest file (shallow walk)
    public static DateTime Activity(string dir)
    {
        DateTime best = Safe(() => Directory.GetLastWriteTime(dir));

        var head = System.IO.Path.Combine(dir, ".git", "logs", "HEAD");
        if (File.Exists(head))
        {
            var t = Safe(() => File.GetLastWriteTime(head));
            if (t > best) best = t;
        }

        int budget = 3000;
        Walk(dir, 0, ref best, ref budget);
        return best;
    }

    static DateTime Safe(Func<DateTime> f)
    {
        try { return f(); } catch { return DateTime.MinValue; }
    }

    static void Walk(string dir, int depth, ref DateTime best, ref int budget)
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                if (--budget < 0) return;
                var t = File.GetLastWriteTime(f);
                if (t > best) best = t;
            }
            if (depth >= 2) return;

            foreach (var d in Directory.EnumerateDirectories(dir))
            {
                if (budget < 0) return;
                if (SkipDirs.Contains(System.IO.Path.GetFileName(d))) continue;
                Walk(d, depth + 1, ref best, ref budget);
            }
        }
        catch { }
    }
}