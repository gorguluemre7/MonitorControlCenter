using System;
using System.Collections.Generic;
using System.Linq;

namespace MonitorKontrol.Services;

/// <summary>
/// Monitörleri kapatıp açar. İki yöntem:
/// <list type="bullet">
/// <item>"signal" (varsayılan): ekran Windows masaüstünden geçici olarak çıkarılır, görüntü sinyali kesilir ve monitör
/// kendi uykusuna geçer; açarken ekran eski konumuyla geri eklenir. Sinyal gelince kendiliğinden uyanan monitörlerde
/// (ör. MStar yongalı Monster) tek güvenilir yol budur.</item>
/// <item>"ddc": DDC/CI güç komutu (VCP 0xD6 = 04). Sinyal varken uyanmayan monitörler için (ör. çoğu Dell).</item>
/// </list>
/// Kapatılan monitörler kalıcı kimlikleriyle (Key) hatırlanır; servisler (Power Nap, Otomatik Mod)
/// bu monitörlere komut göndermez.
/// </summary>
public static class MonitorPower
{
    public const byte Code = 0xD6;
    public const uint On = 0x01, Standby = 0x04;
    public const string MethodSignal = "signal", MethodDdc = "ddc";

    static readonly object L = new();
    static readonly HashSet<string> _off = new();
    // Bu programdan kapatılmadığı halde bekleme/kapalı olduğunu bildiren monitörler (kendi tuşu, uykuda kalma)
    static readonly HashSet<string> _standby = new();
    // Az önce açılan monitörler (Key -> süre sonu): uyanması gecikirse taramada bir kez daha uyandırılır
    static readonly Dictionary<string, long> _waking = new();

    /// <summary>Son 30 sn içinde bu programdan açılan monitörlerin kimlikleri (Key).</summary>
    public static List<string> RecentlyWoken()
    {
        long now = Environment.TickCount64;
        lock (L)
        {
            foreach (var k in _waking.Where(w => w.Value < now).Select(w => w.Key).ToList()) _waking.Remove(k);
            return _waking.Keys.ToList();
        }
    }

    /// <summary>Bir monitörün güç durumu değişince tetiklenir (herhangi bir iş parçacığından).</summary>
    public static event Action? Changed;

    public static bool UseSignalMethod => AppSettings.Current.Power.PowerOffMethod != MethodDdc;

    /// <summary>Monitör kapalı mı? (Bu programdan kapatıldı ya da kendisi beklemede olduğunu bildiriyor.)</summary>
    public static bool IsOff(DdcMonitor m) { lock (L) return _off.Contains(m.Key) || _standby.Contains(m.Key); }

    /// <summary>
    /// Monitör bu programdan mı kapatıldı? Servisler buna bakar: Windows ekranları uyutunca monitörler de "beklemede" der,
    /// o sırada atlanırlarsa Power Nap parlaklığı geri yükleyemez.
    /// </summary>
    public static bool IsTurnedOff(DdcMonitor m) { lock (L) return _off.Contains(m.Key); }

    public static bool AnyStandby { get { lock (L) return _standby.Count > 0; } }

    static void Mark(DdcMonitor m, bool off)
    {
        bool changed;
        lock (L)
        {
            bool standby = _standby.Remove(m.Key);
            changed = off ? _off.Add(m.Key) : _off.Remove(m.Key) | standby;
        }
        if (changed) Changed?.Invoke();
    }

    static void MarkWaking(DdcMonitor m) { lock (L) _waking[m.Key] = Environment.TickCount64 + 30000; }

    /// <summary>Ana ekran sinyal kesme yöntemiyle kapatılamaz (Windows'ta her zaman bir ana ekran olmalı).</summary>
    public static bool IsPrimary(DdcMonitor m) => DisplayDetach.IsPrimary(m.PowerId);

    /// <summary>Monitörü kapatır. Başarısızsa kullanıcıya gösterilecek açıklamayı döndürür, başarılıysa null.</summary>
    public static string? TurnOff(DdcMonitor m)
    {
        if (!UseSignalMethod)
        {
            if (!m.SetNow(Code, Standby)) return "Monitör güç komutuna cevap vermedi.";
            Mark(m, true);
            return null;
        }

        if (IsPrimary(m))
            return "Bu monitör Windows'ta ana ekran olduğu için kapatılamıyor. Windows Ekran ayarlarından başka bir monitörü " +
                   "ana ekran yapabilir ya da \"Ekranları karart\" seçeneğini kullanabilirsiniz.";

        // Önce bekleme komutu: sinyal kesilince monitörün "Sinyal yok" yazısı göstermeden uyumasını sağlar (cevap vermese de sorun değil)
        m.SetNow(Code, Standby);
        int r = DisplayDetach.Detach(m.PowerId);
        if (r != 0)
        {
            m.SetNow(Code, On);
            return r switch
            {
                -1 => "Ekran Windows'ta bulunamadı.",
                -2 => "Son açık ekran kapatılamaz.",
                _ => $"Windows ekranı çıkaramadı (hata {r}).",
            };
        }
        Mark(m, true);
        SaveDetachedFlag();
        return null;
    }

    /// <summary>
    /// Sinyali kesilmiş ekran varken program çökerse ekran masaüstüne dönmez; bunu bir sonraki açılışta düzeltebilmek için
    /// ayarlara not düşülür.
    /// </summary>
    static void SaveDetachedFlag()
    {
        bool any = DisplayDetach.AnyDetached;
        var p = AppSettings.Current.Power;
        if (p.DisplaysDetached == any) return;
        p.DisplaysDetached = any;
        AppSettings.Save();
    }

    /// <summary>Program açılırken: önceki çalışmada sinyali kesilmiş ekran kaldıysa geri ekler.</summary>
    public static void RecoverDetachedDisplays()
    {
        var p = AppSettings.Current.Power;
        if (!p.DisplaysDetached) return;
        DisplayDetach.ExtendAll();
        p.DisplaysDetached = false;
        AppSettings.Save();
    }

    /// <summary>Monitörü açar. Başarısızsa açıklama, başarılıysa null.</summary>
    public static string? TurnOn(DdcMonitor m)
    {
        if (DisplayDetach.IsDetached(m.PowerId))
        {
            int r = DisplayDetach.Attach(m.PowerId);
            if (r != 0)
            {
                // Yedek yol (Win+P > Genişlet ile aynı): Windows bu monitör takımının kayıtlı düzenini kurar. Bu, kapalı tutulan
                // diğer monitörlerin sinyalini de geri verir; onları hemen yeniden çıkar ki yanlış monitör açılmış olmasın.
                var others = DisplayDetach.DetachedIds().Where(id => !string.Equals(id, m.PowerId, StringComparison.OrdinalIgnoreCase)).ToList();
                r = DisplayDetach.ExtendAll();
                if (r == 0 && others.Count > 0)
                {
                    System.Threading.Thread.Sleep(1500);
                    foreach (var id in others) DisplayDetach.Detach(id);
                }
            }
            if (r != 0) return $"Windows ekranı geri ekleyemedi (hata {r}). Win+P'ye basıp \"Genişlet\"i seçerek açabilirsiniz.";
            MarkWaking(m);
            Mark(m, false);
            SaveDetachedFlag();
            // Sinyal geri gelince her monitör kendiliğinden uyanmaz: Dell gibileri kapatırken gönderilen bekleme komutunda (D6=04)
            // kalır, DDC/CI taramasına da cevap vermediği için listeden düşer. Ekran geri eklenince yeni bağlantıyla "aç" komutu gönder.
            if (!DdcMonitor.WakeDisplay(m.Key, 8000))
                return "Ekran Windows'a geri eklendi ama monitör uyanmadı.";
            return null;
        }
        // Kapalı monitörün eski bağlantısı, \\.\DISPLAYn numarası başka monitöre kaydıysa yanlış monitöre gider: o zaman kimlikle bul
        bool ok = HandleIsCurrent(m) ? m.SetNow(Code, On) : DdcMonitor.WakeDisplay(m.Key, 3000);
        if (!ok) return "Monitöre ulaşılamadı.";
        MarkWaking(m);
        Mark(m, false);
        return null;
    }

    /// <summary>Monitörün ekran adı (\\.\DISPLAYn) hâlâ bu monitörü mü gösteriyor? (Değilse eski DDC bağlantısı başka monitöre gider.)</summary>
    static bool HandleIsCurrent(DdcMonitor m) =>
        string.Equals(DdcMonitor.DeviceKeyFor(m.DeviceName, 0), m.Key, StringComparison.OrdinalIgnoreCase);

    /// <summary>Kapalı işaretini kaldırır (monitör başka yoldan açıldıysa).</summary>
    public static void Forget(DdcMonitor m)
    {
        DisplayDetach.Forget(m.PowerId);
        Mark(m, false);
        SaveDetachedFlag();
    }

    /// <summary>
    /// Monitörün bildirdiği gerçek güç durumuna bakar: Win+P ya da kendi tuşuyla açıldıysa kapalı işaretini kaldırır,
    /// başka yoldan kapandıysa ya da uykuda kaldıysa kapalı gösterir. Cevap yoksa bilinen durum değişmez.
    /// </summary>
    public static void Sync(DdcMonitor m)
    {
        // Sinyali kesilmiş monitör yeniden masaüstündeyse biri onu geri eklemiş demektir (Win+P, Ekran ayarları).
        // Ekran adına göre değil monitör kimliğine göre bakılır: ad başka monitöre geçmiş olabilir.
        if (DisplayDetach.IsDetached(m.PowerId))
        {
            if (DisplayDetach.IsActive(m.PowerId)) Forget(m);
            return;
        }
        if (!HandleIsCurrent(m)) return; // eski bağlantı başka monitörü okur
        var v = m.Get(Code);
        if (v == null) return;
        uint state = v.Value.Current & 0xFF;
        if (state == On) { Mark(m, false); return; }
        if (state is < 2 or > 5) return; // 02-05: bekleme, askıda, kapalı; diğerleri anlamsız cevap
        if (RecentlyWoken().Contains(m.Key)) return; // henüz uyanıyor
        bool changed;
        lock (L) changed = !_off.Contains(m.Key) && _standby.Add(m.Key);
        if (changed) Changed?.Invoke();
    }

    /// <summary>Program kapanırken: sinyali kesilmiş ekranları geri ekler ki masaüstü eksik kalmasın.</summary>
    public static void RestoreAll(IEnumerable<DdcMonitor> monitors)
    {
        var detached = monitors.Where(m => DisplayDetach.IsDetached(m.PowerId)).ToList();
        foreach (var m in detached)
            if (DisplayDetach.IsDetached(m.PowerId) && DisplayDetach.Attach(m.PowerId) != 0) DisplayDetach.ExtendAll();
        if (DisplayDetach.AnyDetached) DisplayDetach.ExtendAll();
        SaveDetachedFlag();
        // Dell gibileri sinyal gelince kendiliğinden uyanmaz: uyandırmadan çıkılırsa karanlık kalır
        foreach (var m in detached) DdcMonitor.WakeDisplay(m.Key, 5000);
    }

    /// <summary>Windows'un kendi "ekranı kapat" komutu: tüm ekranlar kararır, fare veya klavyeyle uyanır.</summary>
    public static void WindowsScreensOff(IntPtr hwnd) =>
        Win32.PostMessage(hwnd, Win32.WM_SYSCOMMAND, (IntPtr)Win32.SC_MONITORPOWER, (IntPtr)2);
}
