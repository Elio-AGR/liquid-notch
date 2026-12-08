using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LiquidNotch.Services;

public sealed class ShelfItem
{
    public string FullPath { get; init; } = "";
    public string Name { get; init; } = "";
    public ImageSource? Icon { get; init; }
}

// Files/folders parked on the notch. Only references are stored, nothing is copied.
public sealed class ShelfService
{
    public ObservableCollection<ShelfItem> Items { get; } = new();

    readonly string _file = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "LiquidNotch", "shelf.json");

    public ShelfService() => Load();

    public int Add(IEnumerable<string> paths)
    {
        int added = 0;
        foreach (var p in paths)
        {
            if (!File.Exists(p) && !Directory.Exists(p)) continue;
            if (Items.Any(i => string.Equals(i.FullPath, p, StringComparison.OrdinalIgnoreCase))) continue;
            Items.Add(Make(p));
            added++;
        }
        if (added > 0) Save();
        return added;
    }

    public void Remove(ShelfItem item)
    {
        if (Items.Remove(item)) Save();
    }

    public void Clear()
    {
        if (Items.Count == 0) return;
        Items.Clear();
        Save();
    }

    static ShelfItem Make(string p)
    {
        var name = Path.GetFileName(p.TrimEnd('\\', '/'));
        return new ShelfItem
        {
            FullPath = p,
            Name = string.IsNullOrEmpty(name) ? p : name,
            Icon = IconFor(p)
        };
    }

    void Load()
    {
        try
        {
            if (!File.Exists(_file)) return;
            var list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(_file));
            if (list is null) return;
            foreach (var p in list)
                if (File.Exists(p) || Directory.Exists(p)) Items.Add(Make(p));
        }
        catch { }
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(Items.Select(i => i.FullPath).ToList()));
        }
        catch { }
    }

    // ---- shell icon (no System.Drawing needed) ----
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string path, uint attrs, ref SHFILEINFO info, uint size, uint flags);

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr h);

    static ImageSource? IconFor(string path)
    {
        try
        {
            var info = new SHFILEINFO();
            SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), 0x100); // SHGFI_ICON (large)
            if (info.hIcon == IntPtr.Zero) return null;
            try
            {
                var src = Imaging.CreateBitmapSourceFromHIcon(
                    info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally { DestroyIcon(info.hIcon); }
        }
        catch { return null; }
    }
}