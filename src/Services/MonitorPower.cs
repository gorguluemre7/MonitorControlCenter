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

    /// <summary>Bir monitörün güç durumu değişince tetiklenir (herhangi bir iş parçacığından).</summary>
    public static event Action? Changed;

    public static bool UseSignalMethod => AppSettings.Current.Power.PowerOffMethod != MethodDdc;

    public static bool IsOff(DdcMonitor m) { lock (L) return _off.Contains(m.Key); }

    static void Mark(DdcMonitor m, bool off)
    {
        bool changed;
        lock (L) changed = off ? _off.Add(m.Key) : _off.Remove(m.Key);
        if (changed) Changed?.Invoke();
    }

    /// <summary>Ana ekran sinyal kesme yöntemiyle kapatılamaz (Windows'ta her zaman bir ana ekran olmalı).</summary>
    public static bool IsPrimary(DdcMonitor m) => DisplayDetach.IsPrimary(m.DeviceName);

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
        int r = DisplayDetach.Detach(m.DeviceName);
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
        if (DisplayDetach.IsDetached(m.DeviceName))
        {
            int r = DisplayDetach.Attach(m.DeviceName);
            if (r != 0) r = DisplayDetach.ExtendAll(); // yedek yol: Win+P > Genişlet ile aynı
            if (r != 0) return $"Windows ekranı geri ekleyemedi (hata {r}). Win+P'ye basıp \"Genişlet\"i seçerek açabilirsiniz.";
            Mark(m, false);
            SaveDetachedFlag();
            return null;
        }
        if (!m.SetNow(Code, On)) return "Monitöre ulaşılamadı.";
        Mark(m, false);
        return null;
    }

    /// <summary>Kapalı işaretini kaldırır (monitör başka yoldan açıldıysa).</summary>
    public static void Forget(DdcMonitor m)
    {
        DisplayDetach.Forget(m.DeviceName);
        Mark(m, false);
        SaveDetachedFlag();
    }

    /// <summary>
    /// Kapalı işaretli bir monitör gerçekten açık mı diye bakar (ör. Win+P ya da kendi tuşuyla açıldıysa).
    /// Sadece açık olduğu kesinse işareti kaldırır; cevap yoksa kapalı saymaya devam eder.
    /// </summary>
    public static void Sync(DdcMonitor m, bool enumerated)
    {
        if (!IsOff(m)) return;
        // Sinyali kesilmiş ekran Windows listesinde görünüyorsa biri onu geri eklemiş demektir
        if (enumerated && DisplayDetach.IsDetached(m.DeviceName)) { Forget(m); return; }
        if (DisplayDetach.IsDetached(m.DeviceName)) return;
        var v = m.Get(Code);
        if (v != null && (v.Value.Current & 0xFF) == On) Mark(m, false);
    }

    /// <summary>Program kapanırken: sinyali kesilmiş ekranları geri ekler ki masaüstü eksik kalmasın.</summary>
    public static void RestoreAll(IEnumerable<DdcMonitor> monitors)
    {
        foreach (var m in monitors.Where(IsOff).ToList())
            if (DisplayDetach.IsDetached(m.DeviceName) && DisplayDetach.Attach(m.DeviceName) != 0) DisplayDetach.ExtendAll();
        if (DisplayDetach.AnyDetached) DisplayDetach.ExtendAll();
        SaveDetachedFlag();
    }

    /// <summary>Windows'un kendi "ekranı kapat" komutu: tüm ekranlar kararır, fare veya klavyeyle uyanır.</summary>
    public static void WindowsScreensOff(IntPtr hwnd) =>
        Win32.PostMessage(hwnd, Win32.WM_SYSCOMMAND, (IntPtr)Win32.SC_MONITORPOWER, (IntPtr)2);
}
