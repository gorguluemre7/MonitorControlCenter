using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace MonitorKontrol.Services;

/// <summary>
/// Power Nap: bilgisayar boştayken parlaklığı düşürür, kullanıcı dönünce geri yükler.
/// Zamanlayıcı: gündüz/gece saatlerine göre parlaklığı ayarlar.
/// </summary>
public sealed class PowerService
{
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    // Anahtar: monitörün kalıcı kimliği (Key). Bağlantı tutamacı (Handle) yeniden bağlanınca değiştiği için kullanılmaz.
    readonly Dictionary<string, double> _saved = new();
    Task _chain = Task.CompletedTask;
    bool _napped;
    string? _period;
    int _ticks;

    public bool IsNapping => _napped;
    public event Action<string>? Status;

    public PowerService() => _timer.Tick += (_, _) => Tick();

    public void Start() => _timer.Start();

    /// <summary>Zamanlayıcı ayarları değişince mevcut dönemi hemen yeniden uygula.</summary>
    public void Recheck() { _period = null; CheckSchedule(); }

    void Run(Action a) => _chain = _chain.ContinueWith(_ => { try { a(); } catch { } });

    static uint IdleMs()
    {
        var lii = new Win32.LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<Win32.LASTINPUTINFO>() };
        return Win32.GetLastInputInfo(ref lii) ? (uint)Environment.TickCount - lii.dwTime : 0;
    }

    /// <summary>Video oynatıcı gibi bir uygulama ekranın açık kalmasını istiyor mu?</summary>
    static bool DisplayRequired()
    {
        try { return Win32.CallNtPowerInformation(16, IntPtr.Zero, 0, out var state, 4) == 0 && (state & 0x2) != 0; }
        catch { return false; }
    }

    void Tick()
    {
        var p = AppSettings.Current.Power;
        if (p.NapEnabled)
        {
            uint idle = IdleMs();
            if (!_napped && idle >= (uint)p.NapMinutes * 60000 && !(p.NapSkipWhenVideo && DisplayRequired())) Nap(p.NapBrightness);
            else if (_napped && idle < 1500) Wake();
        }
        else if (_napped) Wake();

        if (_ticks++ % 20 == 0) CheckSchedule();
    }

    void Nap(int pct)
    {
        _napped = true;
        Run(() =>
        {
            foreach (var m in Hub.Snapshot())
            {
                var cur = Hub.GetBrightnessPct(m, fresh: true);
                if (cur == null) continue;
                lock (_saved) _saved[m.Key] = cur.Value;
                Hub.SetBrightnessPct(m, pct);
            }
        });
        Status?.Invoke("Power Nap: parlaklık düşürüldü");
    }

    void Wake()
    {
        _napped = false;
        Run(() =>
        {
            foreach (var m in Hub.Snapshot())
            {
                double v;
                lock (_saved) { if (!_saved.Remove(m.Key, out v)) continue; }
                Hub.SetBrightnessPct(m, v);
            }
        });
        Status?.Invoke("Power Nap: parlaklık geri yüklendi");
    }

    static bool TryTime(string s, out TimeSpan t) => TimeSpan.TryParse(s, out t) && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1);

    public static bool IsDay(PowerSettings p, TimeSpan now)
    {
        if (!TryTime(p.DayTime, out var day) || !TryTime(p.NightTime, out var night)) return true;
        return day <= night ? now >= day && now < night : now >= day || now < night;
    }

    void CheckSchedule()
    {
        var p = AppSettings.Current.Power;
        if (!p.ScheduleEnabled) { _period = null; return; }
        // Monitörler henüz bulunmadıysa (program yeni açıldı / yeniden bağlanıyor) dönemi "uygulandı" sayma
        if (Hub.Snapshot().Length == 0) return;
        string period = IsDay(p, DateTime.Now.TimeOfDay) ? "day" : "night";
        if (period == _period) return;
        _period = period;
        int pct = period == "day" ? p.DayBrightness : p.NightBrightness;

        if (_napped)
        {
            // Uyanınca yeni dönemin parlaklığına dönülsün
            lock (_saved) foreach (var k in new List<string>(_saved.Keys)) _saved[k] = pct;
        }
        else Run(() => Hub.SetAllPct(pct));
        Status?.Invoke(period == "day" ? $"Zamanlayıcı: gündüz parlaklığı (%{pct})" : $"Zamanlayıcı: gece parlaklığı (%{pct})");
    }
}
