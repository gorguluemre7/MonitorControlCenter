using System;
using System.Collections.Generic;
using System.Linq;
using Forms = System.Windows.Forms;

namespace MonitorKontrol;

/// <summary>Bağlı monitörlerin ortak listesi ve parlaklık yardımcıları (servisler ve arayüz birlikte kullanır).</summary>
public static class Hub
{
    static readonly object L = new();
    static List<DdcMonitor> _monitors = new();
    static readonly Dictionary<IntPtr, (uint Cur, uint Max)> _brightness = new();

    /// <summary>Servisler bir monitörün parlaklığını değiştirince tetiklenir (arka plan iş parçacığından).</summary>
    public static event Action<DdcMonitor>? BrightnessChanged;

    public static void SetMonitors(List<DdcMonitor> list)
    {
        lock (L) { _monitors = list; _brightness.Clear(); }
    }

    /// <summary>Açık monitörler (kapatılanlar hariç: servisler onlara komut gönderip uyandırmasın).</summary>
    public static DdcMonitor[] Snapshot() { lock (L) return _monitors.Where(m => !Services.MonitorPower.IsTurnedOff(m)).ToArray(); }

    public static void NoteBrightness(DdcMonitor m, uint cur, uint max)
    {
        lock (L) _brightness[m.Handle] = (cur, max);
    }

    public static (uint Cur, uint Max)? GetBrightness(DdcMonitor m, bool fresh = false)
    {
        if (!fresh) lock (L) if (_brightness.TryGetValue(m.Handle, out var c)) return c;
        var v = m.Get(Vcp.Brightness);
        if (v != null) NoteBrightness(m, v.Value.Current, v.Value.Max);
        return v;
    }

    public static double? GetBrightnessPct(DdcMonitor m, bool fresh = false)
    {
        var b = GetBrightness(m, fresh);
        return b is { Max: > 0 } v ? v.Cur * 100.0 / v.Max : null;
    }

    /// <summary>Parlaklığı yüzde olarak ayarlar, uygulanan yüzdeyi döndürür (-1: başarısız).</summary>
    public static int SetBrightnessPct(DdcMonitor m, double pct)
    {
        if (Services.MonitorPower.IsTurnedOff(m)) return -1;
        var b = GetBrightness(m);
        if (b is not { Max: > 0 } v) return -1;
        uint val = (uint)Math.Round(Math.Clamp(pct, 0, 100) * v.Max / 100.0);
        m.SetQueued(Vcp.Brightness, val);
        NoteBrightness(m, val, v.Max);
        BrightnessChanged?.Invoke(m);
        return (int)Math.Round(val * 100.0 / v.Max);
    }

    public static void SetAllPct(double pct)
    {
        foreach (var m in Snapshot()) SetBrightnessPct(m, pct);
    }

    public static int AdjustAll(int deltaPct)
    {
        int last = -1;
        foreach (var m in Snapshot())
        {
            var p = GetBrightnessPct(m);
            if (p != null) last = SetBrightnessPct(m, Math.Round(p.Value / 5) * 5 + deltaPct);
        }
        return last;
    }

    // ---------------------------------------------------------------- ekranlar

    public static string ScreenKey(Forms.Screen s) => DdcMonitor.DeviceKeyFor(s.DeviceName, 0);

    /// <summary>Ekranın masaüstündeki yeri: Sol / Orta / Sağ (tek ekranda boş).</summary>
    public static string Position(Forms.Screen s)
    {
        var all = Forms.Screen.AllScreens.OrderBy(x => x.Bounds.X).ToList();
        if (all.Count < 2) return "";
        int i = all.FindIndex(x => x.DeviceName == s.DeviceName);
        if (i == 0) return "Sol";
        if (i == all.Count - 1) return "Sağ";
        return all.Count == 3 ? "Orta" : $"{i + 1}. ekran";
    }

    public static string Describe(Forms.Screen s)
    {
        var parts = new List<string> { $"{s.Bounds.Width}×{s.Bounds.Height}" };
        var pos = Position(s);
        if (pos != "") parts.Add(pos);
        if (s.Primary) parts.Add("Ana ekran");
        return string.Join("  •  ", parts);
    }

    public static string ScreenName(Forms.Screen s)
    {
        var p = DdcMonitor.PnpIdFor(s.DeviceName, 0);
        return string.IsNullOrEmpty(p) ? s.DeviceName : DdcMonitor.DisplayName(p);
    }

    public static Forms.Screen? ScreenOf(DdcMonitor m) =>
        Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName.Equals(m.DeviceName, StringComparison.OrdinalIgnoreCase));
}
