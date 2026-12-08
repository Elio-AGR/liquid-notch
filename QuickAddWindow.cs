using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using LiquidNotch.Services;

namespace LiquidNotch;

// A small input pill at the top of the screen. It is its own window, so it can always take the keyboard focus.
// Enter = add, Esc = cancel, Tab = next list, clicking somewhere else = cancel.
public sealed class QuickAddWindow : Window
{
    readonly TextBox _box;
    readonly TextBlock _hint, _target;
    readonly Func<string> _listName, _nextList;
    readonly Action<string> _submit;
    bool _done;
    int _checks;

    static SolidColorBrush Brush(byte a, byte r, byte g, byte b) => new(Color.FromArgb(a, r, g, b));

    public QuickAddWindow(double topGap, double offsetX, Func<string> listName, Func<string> nextList,
        Action<string> submit)
    {
        _listName = listName;
        _nextList = nextList;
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
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0)
        };

        var input = new Grid();
        input.Children.Add(_hint);
        input.Children.Add(_box);

        var grid = new Grid { Margin = new Thickness(18, 0, 16, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(input);
        Grid.SetColumn(_target, 1);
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
        Deactivated += (_, _) => Finish(false);
        Loaded += OnLoaded;
    }

    void RefreshLabels()
    {
        string name = _listName();
        _hint.Text = $"Add to {name}…";
        _target.Text = $"{name}  ·  Tab";
    }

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
        string text = _box.Text;
        Close();
        if (commit && !string.IsNullOrWhiteSpace(text)) _submit(text);
    }

    void OnLoaded(object s, RoutedEventArgs e)
    {
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(140)));
        TakeFocus();

        // if Windows refuses to give us the focus: try again, then give up (and say so in settings.log)
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        t.Tick += (_, _) =>
        {
            if (_done || IsActive) { t.Stop(); return; }
            if (++_checks >= 4)
            {
                t.Stop();
                SettingsStore.Note("quick add: the input window could not take the keyboard focus");
                Finish(false);
                return;
            }
            TakeFocus();
        };
        t.Start();
    }

    void TakeFocus()
    {
        Win32.ForceForeground(new WindowInteropHelper(this).Handle);
        Activate();
        _box.Focus();
        Keyboard.Focus(_box);
    }

    public void FocusInput() => TakeFocus();
}