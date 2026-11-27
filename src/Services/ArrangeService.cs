using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace MonitorKontrol.Services;

public record Zone(double X, double Y, double W, double H);
public record ArrangeLayout(string Id, string Name, Zone[] Zones);

public static class Layouts
{
    static Zone Z(double x, double y, double w, double h) => new(x, y, w, h);
    const double T = 1 / 3.0;

    public static readonly ArrangeLayout[] All =
    {
        new("none", "Kapalı", Array.Empty<Zone>()),
        new("2", "İki eşit", new[] { Z(0, 0, .5, 1), Z(.5, 0, .5, 1) }),
        new("2l", "Geniş sol", new[] { Z(0, 0, .65, 1), Z(.65, 0, .35, 1) }),
        new("2r", "Geniş sağ", new[] { Z(0, 0, .35, 1), Z(.35, 0, .65, 1) }),
        new("3", "Üç eşit", new[] { Z(0, 0, T, 1), Z(T, 0, T, 1), Z(2 * T, 0, T, 1) }),
        new("3c", "Orta geniş", new[] { Z(0, 0, .25, 1), Z(.25, 0, .5, 1), Z(.75, 0, .25, 1) }),
        new("4", "Dört köşe", new[] { Z(0, 0, .5, .5), Z(.5, 0, .5, .5), Z(0, .5, .5, .5), Z(.5, .5, .5, .5) }),
        new("1+2", "Sol + sağda iki", new[] { Z(0, 0, .6, 1), Z(.6, 0, .4, .5), Z(.6, .5, .4, .5) }),
        new("2+1", "Solda iki + sağ", new[] { Z(0, 0, .4, .5), Z(0, .5, .4, .5), Z(.4, 0, .6, 1) }),
        new("1+3", "Sol + sağda üç", new[] { Z(0, 0, .6, 1), Z(.6, 0, .4, T), Z(.6, T, .4, T), Z(.6, 2 * T, .4, T) }),
        new("2h", "Üst / alt", new[] { Z(0, 0, 1, .5), Z(0, .5, 1, .5) }),
    };

    public static ArrangeLayout Get(string? id) => All.FirstOrDefault(l => l.Id == id) ?? All[0];

    public static ArrangeLayout For(Forms.Screen s) =>
        AppSettings.Current.Layouts.TryGetValue(Hub.ScreenKey(s), out var id) ? Get(id) : All[0];
}

/// <summary>
/// Easy Arrange: pencere sürüklenirken Shift basılıysa ekranda bölgeleri gösterir,
/// bırakıldığı bölgeye pencereyi yerleştirir.
/// </summary>
public sealed class ArrangeService : IDisposable
{
    readonly Win32.WinEventProc _proc;
    readonly DispatcherTimer _timer;
    readonly Dictionary<string, ZoneOverlay> _overlays = new();
    IntPtr _hook, _dragging;
    (Forms.Screen Screen, Zone Zone)? _target;

    public ArrangeService()
    {
        _proc = OnWinEvent;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        _timer.Tick += (_, _) => Track();
    }

    public void Start()
    {
        if (_hook == IntPtr.Zero)
            _hook = Win32.SetWinEventHook(Win32.EVENT_SYSTEM_MOVESIZESTART, Win32.EVENT_SYSTEM_MOVESIZEEND, IntPtr.Zero, _proc, 0, 0,
                Win32.WINEVENT_OUTOFCONTEXT | Win32.WINEVENT_SKIPOWNPROCESS);
    }

    void OnWinEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0) return;
        if (ev == Win32.EVENT_SYSTEM_MOVESIZESTART)
        {
            if (!AppSettings.Current.ArrangeEnabled) return;
            _dragging = hwnd;
            _target = null;
            _timer.Start();
        }
        else if (ev == Win32.EVENT_SYSTEM_MOVESIZEEND)
        {
            _timer.Stop();
            var t = _target;
            HideOverlays();
            _target = null;
            if (t != null && hwnd == _dragging)
            {
                var h = hwnd;
                var target = t.Value;
                // Pencere kendi taşıma işlemini bitirsin, sonra yerleştir
                var d = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
                d.Tick += (_, _) => { d.Stop(); MoveToZone(h, target.Screen, target.Zone); };
                d.Start();
            }
            _dragging = IntPtr.Zero;
        }
    }

    void Track()
    {
        bool shift = (Win32.GetAsyncKeyState(Win32.VK_SHIFT) & 0x8000) != 0;
        if (!shift) { HideOverlays(); _target = null; return; }

        Win32.GetCursorPos(out var p);
        _target = null;
        foreach (var s in Forms.Screen.AllScreens)
        {
            var layout = Layouts.For(s);
            if (layout.Zones.Length == 0) continue;
            var ov = OverlayFor(s, layout);
            int hit = -1;
            var wa = s.WorkingArea;
            if (wa.Contains(p.X, p.Y))
            {
                double fx = (p.X - wa.X) / (double)wa.Width, fy = (p.Y - wa.Y) / (double)wa.Height;
                hit = Array.FindIndex(layout.Zones, z => fx >= z.X && fx < z.X + z.W && fy >= z.Y && fy < z.Y + z.H);
                if (hit >= 0) _target = (s, layout.Zones[hit]);
            }
            ov.Highlight(hit);
        }
    }

    ZoneOverlay OverlayFor(Forms.Screen s, ArrangeLayout layout)
    {
        if (!_overlays.TryGetValue(s.DeviceName, out var ov))
            _overlays[s.DeviceName] = ov = new ZoneOverlay();
        ov.ShowOn(s.WorkingArea, layout);
        return ov;
    }

    void HideOverlays()
    {
        foreach (var ov in _overlays.Values) ov.Hide();
    }

    /// <summary>Kısayol: etkin pencereyi bulunduğu ekranın sonraki/önceki bölgesine taşır.</summary>
    public void MoveForeground(int dir)
    {
        var h = Win32.GetForegroundWindow();
        if (h == IntPtr.Zero) return;
        var s = Forms.Screen.FromHandle(h);
        var layout = Layouts.For(s);
        int n = layout.Zones.Length;
        if (n == 0) return;

        var r = VisibleBounds(h);
        var wa = s.WorkingArea;
        double cx = ((r.Left + r.Right) / 2.0 - wa.X) / wa.Width, cy = ((r.Top + r.Bottom) / 2.0 - wa.Y) / wa.Height;
        int idx = Array.FindIndex(layout.Zones, z => cx >= z.X && cx < z.X + z.W && cy >= z.Y && cy < z.Y + z.H);
        int next = idx < 0 ? (dir > 0 ? 0 : n - 1) : ((idx + dir) % n + n) % n;
        MoveToZone(h, s, layout.Zones[next]);
    }

    static Win32.RECT VisibleBounds(IntPtr h)
    {
        if (Win32.DwmGetWindowAttribute(h, 9 /*DWMWA_EXTENDED_FRAME_BOUNDS*/, out var fr, Marshal.SizeOf<Win32.RECT>()) == 0) return fr;
        Win32.GetWindowRect(h, out var wr);
        return wr;
    }

    public static void MoveToZone(IntPtr h, Forms.Screen s, Zone z)
    {
        if (Win32.IsZoomed(h) || Win32.IsIconic(h)) Win32.ShowWindow(h, Win32.SW_RESTORE);
        var wa = s.WorkingArea;
        int x = wa.X + (int)Math.Round(z.X * wa.Width), y = wa.Y + (int)Math.Round(z.Y * wa.Height);
        int w = (int)Math.Round(z.W * wa.Width), hgt = (int)Math.Round(z.H * wa.Height);

        // Görünmez pencere kenarlıklarını (Windows 10/11 gölge payı) telafi et
        Win32.GetWindowRect(h, out var wr);
        var fr = VisibleBounds(h);
        int l = fr.Left - wr.Left, t = fr.Top - wr.Top, rr = wr.Right - fr.Right, b = wr.Bottom - fr.Bottom;
        Win32.SetWindowPos(h, IntPtr.Zero, x - l, y - t, w + l + rr, hgt + t + b, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) Win32.UnhookWinEvent(_hook);
        foreach (var ov in _overlays.Values) ov.Close();
    }
}

/// <summary>Sürükleme sırasında bölgeleri gösteren şeffaf, tıklanamaz pencere.</summary>
sealed class ZoneOverlay : Window
{
    readonly Canvas _canvas = new();
    readonly List<Border> _zones = new();
    ArrangeLayout? _layout;
    System.Drawing.Rectangle _area;
    int _hit = -2;
    static readonly Color Accent = Application.Current.TryFindResource("SystemAccentColor") is Color c ? c : Color.FromRgb(0x3B, 0x82, 0xF6);

    public ZoneOverlay()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Content = _canvas;
        SourceInitialized += (_, _) => Win32.MakeOverlay(new WindowInteropHelper(this).Handle, clickThrough: true);
        SizeChanged += (_, _) => Rebuild();
    }

    public void ShowOn(System.Drawing.Rectangle area, ArrangeLayout layout)
    {
        bool changed = _layout != layout || _area != area;
        _layout = layout; _area = area;
        if (!IsVisible) { Show(); changed = true; }
        if (changed)
        {
            var h = new WindowInteropHelper(this).Handle;
            Win32.SetWindowPos(h, Win32.HWND_TOPMOST, area.X, area.Y, area.Width, area.Height, Win32.SWP_NOACTIVATE);
            Rebuild();
        }
    }

    void Rebuild()
    {
        _canvas.Children.Clear();
        _zones.Clear();
        _hit = -2;
        if (_layout == null || ActualWidth <= 0) return;
        double W = ActualWidth, H = ActualHeight;
        for (int i = 0; i < _layout.Zones.Length; i++)
        {
            var z = _layout.Zones[i];
            var b = new Border
            {
                Width = Math.Max(0, z.W * W - 16), Height = Math.Max(0, z.H * H - 16),
                CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(3),
                BorderBrush = new SolidColorBrush(Accent),
                Background = new SolidColorBrush(Color.FromArgb(60, 20, 20, 30)),
                Child = new TextBlock
                {
                    Text = (i + 1).ToString(), FontSize = 64, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
                    Opacity = 0.85, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            Canvas.SetLeft(b, z.X * W + 8);
            Canvas.SetTop(b, z.Y * H + 8);
            _canvas.Children.Add(b);
            _zones.Add(b);
        }
    }

    public void Highlight(int index)
    {
        if (index == _hit) return;
        _hit = index;
        for (int i = 0; i < _zones.Count; i++)
            _zones[i].Background = new SolidColorBrush(i == index ? Color.FromArgb(110, Accent.R, Accent.G, Accent.B) : Color.FromArgb(60, 20, 20, 30));
    }
}
