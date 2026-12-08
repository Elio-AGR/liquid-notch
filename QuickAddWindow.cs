using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using LiquidNotch.Services;

namespace LiquidNotch;

// A small input pill at the top of the screen. It is its own window so it can take keyboard focus normally.
// If Windows refuses to focus it within 500 ms, it falls back to KeyCapture so typing still works.
// Enter = add, Esc = cancel, Tab = next list, clicking outside = cancel.
public sealed class QuickAddWindow : Window
{
    static readonly bool AllowKeyCapture = true;      // false = disable low-level keyboard hook fallback

    readonly TextBox _box;
    readonly TextBlock _hint, _target;
    readonly Button _browse;
    readonly Func<string> _listName, _nextList;
    readonly Func<string?> _projectRoot;
    readonly Action<string> _submit;
    KeyCapture? _cap;
    DispatcherTimer? _idle;
    DispatcherTimer? _focusCheck;
    bool _done, _picking;
    int _checks;

    static SolidColorBrush Brush(byte a, byte r, byte g, byte b) => new(Color.FromArgb(a, r, g, b));

    public QuickAddWindow(double topGap, double offsetX, Func<string> listName, Func<string> nextList,
        Func<string?> projectRoot, Action<string> submit)
    {
        _listName = listName;
        _nextList = nextList;
        _projectRoot = projectRoot;
        _submit = submit;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        Width = 400;
        Height = 40;
        Left = (SystemParameters.PrimaryScreenWidth - Width) / 2 + offsetX;
        Top = Math.Max(0, topGap - 3);
        Opacity = 0;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");

        _hint = new TextBlock
        {
            Foreground = Brush(0x70, 255, 255, 255), FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
        };
        _box = new TextBox
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Foreground = Brushes.White, CaretBrush = Brushes.White,
            SelectionBrush = Brush(0x66, 255, 255, 255), FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center, MaxLength = 200
        };
        _target = new TextBlock
        {
            Foreground = Brush(0x90, 255, 255, 255), FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0)
        };
        _browse = new Button
        {
            Content = "📁",
            ToolTip = "Browse project folder",
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Brush(0xCC, 255, 255, 255),
            FontSize = 12,
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            Focusable = false
        };
        _browse.Click += (_, _) => BrowseFolder();

        var input = new Grid();
        input.Children.Add(_hint);
        input.Children.Add(_box);

        var grid = new Grid { Margin = new Thickness(18, 0, 16, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(input);
        Grid.SetColumn(_browse, 1);
        grid.Children.Add(_browse);
        Grid.SetColumn(_target, 2);
        grid.Children.Add(_target);

        Content = new Border
        {
            CornerRadius = new CornerRadius(20),
            Background = Brush(0xF6, 0x10, 0x10, 0x10),
            BorderBrush = Brush(0x44, 255, 255, 255),
            BorderThickness = new Thickness(1),
            Child = grid
        };

        RefreshLabels();
        _box.TextChanged += (_, _) =>
            _hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        PreviewKeyDown += OnKey;
        MouseLeftButtonDown += (_, _) => { _box.Focus(); Keyboard.Focus(_box); };
        Deactivated += (_, _) => { if (_cap is null && !_picking) Finish(false); };
        Closed += (_, _) => StopCapture();
        Loaded += OnLoaded;
    }

    void RefreshLabels()
    {
        string name = _listName();
        bool isProject = _projectRoot() is not null || name.Equals("Projects", StringComparison.OrdinalIgnoreCase);
        _hint.Text = isProject ? $"Add to {name} or paste path…" : $"Add to {name}…";
        _target.Text = $"{name}  ·  Tab";
        _browse.Visibility = isProject ? Visibility.Visible : Visibility.Collapsed;
    }

    void BrowseFolder()
    {
        if (_done || _picking) return;
        _picking = true;
        StopCapture();
        try
        {
            var dlg = new OpenFolderDialog { Title = "Select project folder" };
            var root = _projectRoot();
            if (!string.IsNullOrWhiteSpace(root) && Directory.Exists(root))
                dlg.InitialDirectory = root;

            if (dlg.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
            {
                _box.Text = dlg.FolderName;
                _picking = false;
                Finish(true);
                return;
            }
        }
        catch { }

        _picking = false;
        if (!_done) TakeFocus();
    }

    // Normal typing path when the TextBox has keyboard focus
    void OnKey(object s, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Finish(true); e.Handled = true; }
        else if (e.Key == Key.Escape) { Finish(false); e.Handled = true; }
        else if (e.Key == Key.Tab) { _nextList(); RefreshLabels(); e.Handled = true; }
    }

    void Finish(bool commit)
    {
        if (_done) return;
        _done = true;
        _focusCheck?.Stop();
        string text = _box.Text;
        StopCapture();
        Close();
        if (commit && !string.IsNullOrWhiteSpace(text)) _submit(text);
    }

    void OnLoaded(object s, RoutedEventArgs e)
    {
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(140)));
        TakeFocus();

        if (_box.IsKeyboardFocused)
        {
            SettingsStore.Note("quick add: normal keyboard focus");
            return;
        }

        // Retry focus once after 250 ms; if still unfocused at 500 ms, switch to key capture fallback
        _focusCheck = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _focusCheck.Tick += (_, _) =>
        {
            if (_done) { _focusCheck.Stop(); return; }
            if (_box.IsKeyboardFocused)
            {
                _focusCheck.Stop();
                SettingsStore.Note("quick add: normal keyboard focus");
                return;
            }
            if (++_checks == 1) { TakeFocus(); return; }

            _focusCheck.Stop();
            if (AllowKeyCapture) StartCapture();
            else { SettingsStore.Note("quick add: no keyboard focus"); Finish(false); }
        };
        _focusCheck.Start();
    }

    void TakeFocus()
    {
        Win32.ForceForeground(new WindowInteropHelper(this).Handle);
        Activate();
        _box.Focus();
        Keyboard.Focus(_box);
    }

    public void FocusInput() => TakeFocus();

    // Fallback: low-level keyboard hook when Windows does not grant focus
    void StartCapture()
    {
        var cap = new KeyCapture();
        cap.Key += OnCapturedKey;
        cap.Click += OnCapturedClick;
        if (!cap.Start())
        {
            SettingsStore.Note("quick add: could not start key capture");
            cap.Dispose();
            Finish(false);
            return;
        }

        _cap = cap;
        SettingsStore.Note("quick add: typing through key capture (window did not get keyboard focus)");
        ((Border)Content).BorderBrush = Brush(0xCC, 255, 255, 255);    // Brighter outline = listening

        _idle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _idle.Tick += (_, _) => Finish(false);
        _idle.Start();
    }

    void StopCapture()
    {
        _idle?.Stop();
        _idle = null;
        _cap?.Dispose();
        _cap = null;
    }

    void OnCapturedKey(uint vk, string? text, bool ctrl)
    {
        // Defer UI updates and window close out of the low-level hook callback
        Dispatcher.BeginInvoke(() =>
        {
            if (_done) return;
            _idle?.Stop();
            _idle?.Start();                         // Any key resets the 20 s idle timeout

            switch (vk)
            {
                case 0x0D: Finish(true); return;                                        // Enter
                case 0x1B: Finish(false); return;                                       // Esc
                case 0x09: _nextList(); RefreshLabels(); return;                        // Tab
                case 0x08:                                                              // Backspace
                    if (_box.Text.Length > 0) _box.Text = _box.Text[..^1];
                    return;
            }

            if (ctrl && vk == 0x56)                                                     // Ctrl+V
            {
                try { _box.Text += (Clipboard.GetText() ?? "").Replace("\r", "").Replace("\n", " "); } catch { }
                return;
            }
            if (text is not null && !ctrl) _box.Text += text;
        });
    }

    void OnCapturedClick(int x, int y)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_done) return;
            var tl = PointToScreen(new Point(0, 0));
            var br = PointToScreen(new Point(ActualWidth, ActualHeight));
            if (x < tl.X || x > br.X || y < tl.Y || y > br.Y) Finish(false);
        });
    }
}
