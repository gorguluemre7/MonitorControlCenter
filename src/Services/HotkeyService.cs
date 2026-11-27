using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace MonitorKontrol.Services;

/// <summary>Sistem genelinde kısayol tuşları (RegisterHotKey).</summary>
public sealed class HotkeyService : IDisposable
{
    readonly IntPtr _hwnd;
    readonly HwndSource _src;
    readonly Dictionary<int, string> _ids = new();

    public event Action<string>? Pressed;

    public HotkeyService(Window owner)
    {
        _hwnd = new WindowInteropHelper(owner).EnsureHandle();
        _src = HwndSource.FromHwnd(_hwnd);
        _src.AddHook(Hook);
    }

    /// <summary>Kısayolları kaydeder; kaydedilemeyenlerin (başka program kullanıyor) eylem adlarını döndürür.</summary>
    public List<string> Apply(IEnumerable<HotkeySetting> list)
    {
        foreach (var id in _ids.Keys) Win32.UnregisterHotKey(_hwnd, id);
        _ids.Clear();
        var failed = new List<string>();
        int next = 1;
        foreach (var h in list)
        {
            int id = next++;
            if (!h.Enabled || h.Vk == 0) continue;
            if (Win32.RegisterHotKey(_hwnd, id, h.Mods, h.Vk)) _ids[id] = h.Action;
            else failed.Add(h.Action);
        }
        return failed;
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0312 && _ids.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            Pressed?.Invoke(action);
        }
        return IntPtr.Zero;
    }

    public static string Format(uint mods, uint vk)
    {
        if (vk == 0) return "—";
        var parts = new List<string>();
        if ((mods & 2) != 0) parts.Add("Ctrl");
        if ((mods & 1) != 0) parts.Add("Alt");
        if ((mods & 4) != 0) parts.Add("Shift");
        if ((mods & 8) != 0) parts.Add("Win");
        var key = KeyInterop.KeyFromVirtualKey((int)vk);
        parts.Add(key switch
        {
            Key.Up => "↑", Key.Down => "↓", Key.Left => "←", Key.Right => "→",
            Key.PageUp => "PgUp", Key.PageDown => "PgDn",
            >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
            Key.OemPlus => "+", Key.OemMinus => "-",
            _ => key.ToString(),
        });
        return string.Join(" + ", parts);
    }

    public void Dispose()
    {
        foreach (var id in _ids.Keys) Win32.UnregisterHotKey(_hwnd, id);
        _src.RemoveHook(Hook);
    }
}
