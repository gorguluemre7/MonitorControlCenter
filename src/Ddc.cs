using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace MonitorKontrol;

internal static class Native
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    public delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT rc, IntPtr data);

    [DllImport("user32.dll")]
    public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc cb, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX mi);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern bool EnumDisplayDevices(string? device, uint devNum, ref DISPLAY_DEVICE dd, uint flags);

    [DllImport("dxva2.dll")]
    public static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint count);

    [DllImport("dxva2.dll")]
    public static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint count, [Out] PHYSICAL_MONITOR[] arr);

    [DllImport("dxva2.dll")]
    public static extern bool DestroyPhysicalMonitor(IntPtr hPhysicalMonitor);

    [DllImport("dxva2.dll")]
    public static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr h, byte code, IntPtr type, out uint current, out uint max);

    [DllImport("dxva2.dll")]
    public static extern bool SetVCPFeature(IntPtr h, byte code, uint value);

    [DllImport("dxva2.dll")]
    public static extern bool GetCapabilitiesStringLength(IntPtr h, out uint length);

    [DllImport("dxva2.dll", CharSet = CharSet.Ansi)]
    public static extern bool CapabilitiesRequestAndCapabilitiesReply(IntPtr h, StringBuilder caps, uint length);
}

/// <summary>VCP (MCCS) kodları – monitörün DDC/CI üzerinden anladığı komutlar.</summary>
public static class Vcp
{
    public const byte FactoryReset = 0x04;
    public const byte Brightness = 0x10;
    public const byte Contrast = 0x12;
    public const byte ColorPreset = 0x14;
    public const byte RedGain = 0x16;
    public const byte GreenGain = 0x18;
    public const byte BlueGain = 0x1A;
    public const byte InputSource = 0x60;
    public const byte Volume = 0x62;
    public const byte DisplayMode = 0xDC;
    public const byte Sharpness = 0x87;

    /// <summary>Ana kartlarda zaten gösterilen kodlar.</summary>
    public static readonly HashSet<byte> MainUi = new()
    {
        Brightness, Contrast, ColorPreset, RedGain, GreenGain, BlueGain, InputSource, Volume, DisplayMode, Sharpness,
    };

    /// <summary>
    /// Gelişmiş taramada gösterilmeyecek kodlar: sadece-okunur bilgiler, sıfırlama/güç komutları,
    /// analog (VGA) ayarları ve OSD tuşlarını kilitleyebilecek kodlar.
    /// </summary>
    public static readonly HashSet<byte> ExcludedFromScan = new()
    {
        0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x08, 0x0A, 0x0B, 0x0C,   // sıfırlama, yeni kontrol, renk ısısı bilgisi
        0x0E, 0x1E, 0x20, 0x30, 0x3E,                                        // analog: saat, otomatik ayar, konum, faz
        0x52, 0xAA, 0xAC, 0xAE, 0xB2, 0xB4, 0xB6, 0xC0, 0xC6, 0xC8, 0xC9,     // bilgi (frekans, panel tipi, kullanım süresi, firmware)
        0xCA,                                                                // OSD kilidi – menü tuşlarını kilitleyebilir
        0xD6,                                                                // güç modu – ekranı kapatır
        0xDF, 0xFA, 0xFD, 0xFF,                                              // MCCS sürümü, üreticiye ait bilgi
    };

    /// <summary>MCCS standardında anlamı bilinen kodların Türkçe isimleri.</summary>
    public static readonly Dictionary<byte, string> KnownNames = new()
    {
        [0x59] = "Doygunluk: Kırmızı", [0x5A] = "Doygunluk: Sarı", [0x5B] = "Doygunluk: Yeşil",
        [0x5C] = "Doygunluk: Camgöbeği", [0x5D] = "Doygunluk: Mavi", [0x5E] = "Doygunluk: Macenta",
        [0x9B] = "Ton: Kırmızı", [0x9C] = "Ton: Sarı", [0x9D] = "Ton: Yeşil",
        [0x9E] = "Ton: Camgöbeği", [0x9F] = "Ton: Mavi", [0xA0] = "Ton: Macenta",
        [0x6C] = "Siyah seviyesi: Kırmızı", [0x6E] = "Siyah seviyesi: Yeşil", [0x70] = "Siyah seviyesi: Mavi",
        [0x72] = "Gamma", [0x8A] = "Doygunluk", [0x90] = "Renk tonu (Hue)", [0x8D] = "Sesi kapat",
        [0x8F] = "Tiz", [0x91] = "Bas", [0x92] = "Siyah seviyesi", [0x94] = "Ses dengesi",
        [0xCC] = "OSD dili", [0xDA] = "Tarama modu", [0xDB] = "Görüntü oranı / modu",
        [0xDE] = "Not alanı (işlevsiz)",
    };

    public static readonly Dictionary<byte, string> ColorPresetNames = new()
    {
        [0x01] = "sRGB", [0x02] = "Doğal (Native)", [0x03] = "4000K", [0x04] = "5000K",
        [0x05] = "6500K (Normal)", [0x06] = "7500K", [0x07] = "8200K", [0x08] = "9300K (Soğuk)",
        [0x09] = "10000K", [0x0A] = "11500K", [0x0B] = "Kullanıcı 1", [0x0C] = "Kullanıcı 2", [0x0D] = "Kullanıcı 3",
    };

    public static readonly Dictionary<byte, string> InputNames = new()
    {
        [0x01] = "VGA 1", [0x02] = "VGA 2", [0x03] = "DVI 1", [0x04] = "DVI 2",
        [0x0F] = "DisplayPort 1", [0x10] = "DisplayPort 2", [0x11] = "HDMI 1", [0x12] = "HDMI 2",
        [0x1B] = "USB-C",
    };

    public static readonly Dictionary<byte, string> DisplayModeNames = new()
    {
        [0x00] = "Standart", [0x01] = "Verimlilik", [0x02] = "Karma", [0x03] = "Film",
        [0x04] = "Kullanıcı", [0x05] = "Oyun", [0x06] = "Spor", [0x07] = "Profesyonel",
        [0x08] = "Standart (orta güç)", [0x09] = "Standart (düşük güç)", [0x0A] = "Demo", [0x0B] = "Mavi ışık azaltma",
    };

    public static string NameOf(Dictionary<byte, string> table, byte value) =>
        table.TryGetValue(value, out var n) ? n : $"Mod 0x{value:X2}";
}

public sealed class DdcMonitor : IDisposable
{
    static readonly Dictionary<string, string> Brands = new()
    {
        ["MNR"] = "Monster", ["DEL"] = "Dell", ["SAM"] = "Samsung", ["GSM"] = "LG", ["AOC"] = "AOC",
        ["ACI"] = "Asus", ["AUS"] = "Asus", ["BNQ"] = "BenQ", ["PHL"] = "Philips", ["HWP"] = "HP",
        ["LEN"] = "Lenovo", ["MSI"] = "MSI", ["VSC"] = "ViewSonic", ["GBT"] = "Gigabyte",
    };

    readonly object _io = new();
    readonly object _queueLock = new();
    readonly Dictionary<byte, uint> _pending = new();
    bool _queueRunning;

    public IntPtr Handle { get; }
    public string Name { get; }
    public string PnpId { get; }
    public Dictionary<byte, List<byte>> Capabilities { get; }
    /// <summary>Windows ekran adı, ör. \\.\DISPLAY1</summary>
    public string DeviceName { get; }
    /// <summary>Aynı modelden iki monitör olsa da benzersiz olan kimlik (Windows monitör aygıt kimliği).</summary>
    public string Key { get; }

    /// <summary>
    /// Monitörün aygıt yolu (model + bağlantı noktası). Kapatma/açma bununla yapılır: \\.\DISPLAYn numarası kablo ya da yer
    /// değişince başka monitöre kayabilir. Okunamadıysa ekran adı.
    /// </summary>
    public string PowerId { get; }

    DdcMonitor(IntPtr handle, string name, string pnpId, Dictionary<byte, List<byte>> caps, string deviceName, string key, string monitorPath)
    {
        Handle = handle; Name = name; PnpId = pnpId; Capabilities = caps; DeviceName = deviceName; Key = key;
        PowerId = string.IsNullOrEmpty(monitorPath) ? deviceName : monitorPath;
    }

    /// <summary>Ekranın benzersiz monitör kimliği, ör. MONITOR\MNR2700\{...}\0003</summary>
    public static string DeviceKeyFor(string displayDevice, uint index)
    {
        var dd = new Native.DISPLAY_DEVICE { cb = Marshal.SizeOf<Native.DISPLAY_DEVICE>() };
        if (Native.EnumDisplayDevices(displayDevice, index, ref dd, 0) ||
            Native.EnumDisplayDevices(displayDevice, 0, ref dd, 0))
            return dd.DeviceID;
        return displayDevice;
    }

    /// <summary>PnP kimliğinden okunabilir ad (ör. MNR2700 -> Monster A27 V2).</summary>
    public static string DisplayName(string pnp) => FriendlyName(pnp, "", pnp);

    public override string ToString() => Name;

    /// <summary>Yetenek listesi okunamadıysa her şeyi deneriz.</summary>
    public bool Supports(byte code) => Capabilities.Count == 0 || Capabilities.ContainsKey(code);

    public List<byte> ValuesFor(byte code) =>
        Capabilities.TryGetValue(code, out var l) ? l : new List<byte>();

    public (uint Current, uint Max)? Get(byte code)
    {
        lock (_io)
        {
            for (int i = 0; i < 3; i++)
            {
                if (Native.GetVCPFeatureAndVCPFeatureReply(Handle, code, IntPtr.Zero, out var cur, out var max))
                    return (cur, max);
                Thread.Sleep(40);
            }
        }
        return null;
    }

    public bool SetNow(byte code, uint value)
    {
        lock (_io)
        {
            for (int i = 0; i < 3; i++)
            {
                if (Native.SetVCPFeature(Handle, code, value)) return true;
                Thread.Sleep(50);
            }
        }
        return false;
    }

    /// <summary>
    /// Kaydırıcı sürüklenirken monitöre yüzlerce komut göndermemek için
    /// her kod için sadece en son değeri arka planda yazar.
    /// </summary>
    public void SetQueued(byte code, uint value)
    {
        lock (_queueLock)
        {
            _pending[code] = value;
            if (_queueRunning) return;
            _queueRunning = true;
        }
        Task.Run(() =>
        {
            while (true)
            {
                KeyValuePair<byte, uint> item;
                lock (_queueLock)
                {
                    if (_pending.Count == 0) { _queueRunning = false; return; }
                    item = _pending.First();
                    _pending.Remove(item.Key);
                }
                SetNow(item.Key, item.Value);
            }
        });
    }

    /// <summary>Verilen kodları okur (cevap vermeyenler sonuçta yer almaz).</summary>
    public Dictionary<byte, (uint Cur, uint Max)> ReadMany(IEnumerable<byte> codes, IProgress<int>? progress = null)
    {
        var r = new Dictionary<byte, (uint, uint)>();
        int n = 0;
        foreach (var c in codes)
        {
            progress?.Report(n++);
            uint cur = 0, max = 0;
            bool ok = false;
            lock (_io)
            {
                for (int i = 0; i < 2 && !ok; i++)
                {
                    ok = Native.GetVCPFeatureAndVCPFeatureReply(Handle, c, IntPtr.Zero, out cur, out max);
                    if (!ok) Thread.Sleep(30);
                }
            }
            if (ok) r[c] = (cur, max);
        }
        return r;
    }

    /// <summary>0x00–0xFF arasında cevap veren tüm kodlar (sadece okuma).</summary>
    public List<byte> FindResponsive(IProgress<int>? progress = null) =>
        ReadMany(Enumerable.Range(0, 256).Select(i => (byte)i), progress).Keys.ToList();

    /// <summary>Tüm VCP kodlarını sadece okuyarak tarar; ayarlanabilir görünenleri döndürür.</summary>
    public List<(byte Code, uint Current, uint Max)> ScanAdjustable(IProgress<int>? progress = null)
    {
        var found = new List<(byte, uint, uint)>();
        for (int code = 0; code < 256; code++)
        {
            progress?.Report(code);
            byte c = (byte)code;
            if (Vcp.ExcludedFromScan.Contains(c) || Vcp.MainUi.Contains(c)) continue;
            uint cur = 0, max = 0;
            bool ok = false;
            lock (_io)
            {
                for (int i = 0; i < 2 && !ok; i++)
                {
                    ok = Native.GetVCPFeatureAndVCPFeatureReply(Handle, c, IntPtr.Zero, out cur, out max);
                    if (!ok) Thread.Sleep(30);
                }
            }
            // max 0 veya çok büyükse (ör. 65535) bu bir ayar değil, bilgi alanıdır
            if (ok && max >= 1 && max <= 255) found.Add((c, Math.Min(cur, max), max));
        }
        return found;
    }

    public void Dispose() => Native.DestroyPhysicalMonitor(Handle);

    // ---------------------------------------------------------------- keşif

    public static List<DdcMonitor> EnumerateAll()
    {
        var result = new List<DdcMonitor>();
        var hMonitors = new List<IntPtr>();
        Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, ref Native.RECT _, IntPtr _) =>
        {
            hMonitors.Add(h);
            return true;
        }, IntPtr.Zero);

        foreach (var hMon in hMonitors)
        {
            if (!Native.GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out var count) || count == 0) continue;
            var arr = new Native.PHYSICAL_MONITOR[count];
            if (!Native.GetPhysicalMonitorsFromHMONITOR(hMon, count, arr)) continue;

            var mi = new Native.MONITORINFOEX { cbSize = Marshal.SizeOf<Native.MONITORINFOEX>() };
            Native.GetMonitorInfo(hMon, ref mi);

            for (uint i = 0; i < count; i++)
            {
                var handle = arr[i].hPhysicalMonitor;
                string pnp = PnpIdFor(mi.szDevice, i);
                string caps = ReadCapabilities(handle);
                var parsed = ParseVcp(caps);

                // DDC/CI cevap vermiyorsa (ör. dizüstü dahili ekranı) listeye alma
                if (parsed.Count == 0 && !Native.GetVCPFeatureAndVCPFeatureReply(handle, Vcp.Brightness, IntPtr.Zero, out _, out _))
                {
                    Native.DestroyPhysicalMonitor(handle);
                    continue;
                }

                result.Add(new DdcMonitor(handle, FriendlyName(pnp, caps, arr[i].szPhysicalMonitorDescription), pnp, parsed, mi.szDevice, DeviceKeyFor(mi.szDevice, i),
                    Services.DisplayDetach.MonitorPathFor(mi.szDevice, i)));
            }
        }
        return result;
    }

    /// <summary>
    /// Masaüstüne yeni geri eklenen ekrana (eski bağlantı geçersizken) yeni bir bağlantıyla güç-açık komutu (VCP D6 = 01) gönderir.
    /// Monitör aygıt kimliğiyle bulunur (ekran adıyla değil: o başka monitöre kaymış olabilir).
    /// Sonuç: monitör bulunamadıysa ya da açık olduğunu bildirmediyse false.
    /// </summary>
    public static bool WakeDisplay(string key, int timeoutMs)
    {
        const byte power = 0xD6;
        long until = Environment.TickCount64 + timeoutMs;
        bool found = false, unknown = false;
        while (true)
        {
            var hMonitors = new List<IntPtr>();
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, ref Native.RECT _, IntPtr _) => { hMonitors.Add(h); return true; }, IntPtr.Zero);
            foreach (var hMon in hMonitors)
            {
                var mi = new Native.MONITORINFOEX { cbSize = Marshal.SizeOf<Native.MONITORINFOEX>() };
                if (!Native.GetMonitorInfo(hMon, ref mi)) continue;
                if (!Native.GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out var count) || count == 0) continue;
                var arr = new Native.PHYSICAL_MONITOR[count];
                if (!Native.GetPhysicalMonitorsFromHMONITOR(hMon, count, arr)) continue;
                bool confirmed = false;
                for (uint i = 0; i < count && !confirmed; i++)
                {
                    var h = arr[i].hPhysicalMonitor;
                    if (!string.Equals(DeviceKeyFor(mi.szDevice, i), key, StringComparison.OrdinalIgnoreCase)) continue;
                    found = true;
                    Native.SetVCPFeature(h, power, 0x01);
                    Thread.Sleep(150);
                    if (Native.GetVCPFeatureAndVCPFeatureReply(h, power, IntPtr.Zero, out var cur, out _))
                        confirmed = (cur & 0xFF) == 0x01;
                    else unknown = true; // güç durumunu bildirmeyen monitör: komut gitti, açıldığını varsay
                }
                foreach (var p in arr) Native.DestroyPhysicalMonitor(p.hPhysicalMonitor);
                if (confirmed) return true;
            }
            if (Environment.TickCount64 >= until) return found && unknown;
            Thread.Sleep(500);
        }
    }

    public static string PnpIdFor(string displayDevice, uint index)
    {
        var dd = new Native.DISPLAY_DEVICE { cb = Marshal.SizeOf<Native.DISPLAY_DEVICE>() };
        if (Native.EnumDisplayDevices(displayDevice, index, ref dd, 0) ||
            Native.EnumDisplayDevices(displayDevice, 0, ref dd, 0))
        {
            // "MONITOR\MNR2700\{...}\0001"
            var parts = dd.DeviceID.Split('\\');
            if (parts.Length > 1) return parts[1];
        }
        return "";
    }

    static string ReadCapabilities(IntPtr handle)
    {
        for (int i = 0; i < 2; i++)
        {
            if (Native.GetCapabilitiesStringLength(handle, out var len) && len > 0)
            {
                var sb = new StringBuilder((int)len);
                if (Native.CapabilitiesRequestAndCapabilitiesReply(handle, sb, len))
                    return sb.ToString();
            }
            Thread.Sleep(100);
        }
        return "";
    }

    static string FriendlyName(string pnp, string caps, string fallback)
    {
        string brand = pnp.Length >= 3 && Brands.TryGetValue(pnp[..3], out var b) ? b : (pnp.Length >= 3 ? pnp[..3] : "");
        string? model = EdidModelName(pnp);
        if (string.IsNullOrWhiteSpace(model))
        {
            int m = caps.IndexOf("model(", StringComparison.OrdinalIgnoreCase);
            if (m >= 0)
            {
                int e = caps.IndexOf(')', m);
                if (e > m) model = caps.Substring(m + 6, e - m - 6);
            }
        }
        if (string.IsNullOrWhiteSpace(model)) return string.IsNullOrEmpty(brand) ? fallback : $"{brand} ({pnp})";
        if (model.StartsWith(brand, StringComparison.OrdinalIgnoreCase)) return model;
        return string.IsNullOrEmpty(brand) ? model : $"{brand} {model}";
    }

    /// <summary>Monitörün EDID'sindeki model adını (0xFC tanımlayıcısı) kayıt defterinden okur.</summary>
    static string? EdidModelName(string pnp)
    {
        if (string.IsNullOrEmpty(pnp)) return null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\DISPLAY\" + pnp);
            if (key == null) return null;
            foreach (var inst in key.GetSubKeyNames())
            {
                using var p = key.OpenSubKey(inst + @"\Device Parameters");
                if (p?.GetValue("EDID") is not byte[] e || e.Length < 128) continue;
                for (int d = 54; d <= 108; d += 18)
                    if (e[d] == 0 && e[d + 1] == 0 && e[d + 3] == 0xFC)
                        return Encoding.ASCII.GetString(e, d + 5, 13).Split('\n')[0].Trim();
            }
        }
        catch { }
        return null;
    }

    /// <summary>"vcp(02 10 14(05 08 0B) 60(0F 11) ...)" kısmını ayrıştırır.</summary>
    static Dictionary<byte, List<byte>> ParseVcp(string caps)
    {
        var r = new Dictionary<byte, List<byte>>();
        int i = caps.IndexOf("vcp(", StringComparison.OrdinalIgnoreCase);
        if (i < 0) return r;
        i += 4;
        byte? last = null;
        while (i < caps.Length)
        {
            char c = caps[i];
            if (c == ')') break;
            if (c == '(')
            {
                int j = caps.IndexOf(')', i);
                if (j < 0) break;
                var vals = caps.Substring(i + 1, j - i - 1)
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Where(t => t.Length <= 2 && t.All(Uri.IsHexDigit))
                    .Select(t => Convert.ToByte(t, 16)).ToList();
                if (last.HasValue) r[last.Value] = vals;
                i = j + 1;
                continue;
            }
            if (Uri.IsHexDigit(c))
            {
                int j = i;
                while (j < caps.Length && Uri.IsHexDigit(caps[j])) j++;
                if (j - i <= 2)
                {
                    last = Convert.ToByte(caps[i..j], 16);
                    r[last.Value] = new List<byte>();
                }
                i = j;
                continue;
            }
            i++;
        }
        return r;
    }
}
