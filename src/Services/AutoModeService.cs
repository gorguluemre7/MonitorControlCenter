using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace MonitorKontrol.Services;

/// <summary>
/// Otomatik Mod: ön plandaki uygulamaya göre monitörün görüntü modunu (VCP 0xDC) değiştirir,
/// uygulama arka plana geçince eski moda döner.
/// </summary>
public sealed class AutoModeService
{
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Dictionary<string, byte> _baseline = new();   // kural uygulanmadan önceki mod
    readonly Dictionary<string, byte> _applied = new();    // şu an uygulanmış kural modu
    bool _busy;

    public string? Foreground { get; private set; }
    public event Action<string?>? ForegroundChanged;

    public AutoModeService() => _timer.Tick += (_, _) => Tick();

    public void Start() => _timer.Start();

    public static string? ForegroundProcess()
    {
        try
        {
            var h = Win32.GetForegroundWindow();
            if (h == IntPtr.Zero) return null;
            Win32.GetWindowThreadProcessId(h, out var pid);
            using var p = Process.GetProcessById((int)pid);
            return (p.ProcessName + ".exe").ToLowerInvariant();
        }
        catch { return null; }
    }

    void Tick()
    {
        if (_busy) return;
        var cfg = AppSettings.Current.AutoMode;
        string? proc = ForegroundProcess();
        if (proc == "monitorcontrolcenter.exe") return; // ayar yaparken mevcut durumu bozma

        if (proc != Foreground)
        {
            Foreground = proc;
            ForegroundChanged?.Invoke(proc);
        }

        var rules = cfg.Enabled ? cfg.Rules.ToList() : new List<AutoRule>();
        if (!cfg.Enabled && _applied.Count == 0) return;

        _busy = true;
        Task.Run(() =>
        {
            try { Evaluate(proc, rules); }
            finally { _busy = false; }
        });
    }

    void Evaluate(string? proc, List<AutoRule> rules)
    {
        foreach (var m in Hub.Snapshot())
        {
            var rule = proc == null ? null : rules.FirstOrDefault(r =>
                r.Process.Equals(proc, StringComparison.OrdinalIgnoreCase) && (r.Pnp == "*" || r.Pnp == m.Key));

            if (rule != null)
            {
                if (_applied.TryGetValue(m.Key, out var cur) && cur == rule.Mode) continue;
                if (!_baseline.ContainsKey(m.Key))
                {
                    var v = m.Get(Vcp.DisplayMode);
                    if (v != null) _baseline[m.Key] = (byte)(v.Value.Current & 0xFF);
                }
                m.SetQueued(Vcp.DisplayMode, rule.Mode);
                _applied[m.Key] = rule.Mode;
            }
            else if (_applied.ContainsKey(m.Key))
            {
                if (_baseline.TryGetValue(m.Key, out var b)) m.SetQueued(Vcp.DisplayMode, b);
                _applied.Remove(m.Key);
                _baseline.Remove(m.Key);
            }
        }
    }
}
