using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace MonitorKontrol;

public sealed class ScannedCode
{
    public byte Code { get; set; }
    public uint Max { get; set; }
}

public sealed class MonitorSettings
{
    /// <summary>Gelişmiş taramada cevap veren kodlar (bir kez taranır, sonra buradan okunur).</summary>
    public List<ScannedCode>? Scan { get; set; }
    /// <summary>Kullanıcının kodlara verdiği isimler. Anahtar: "E0" gibi hex.</summary>
    public Dictionary<string, string> Names { get; set; } = new();
    /// <summary>DDC/CI'ye cevap veren tüm kodlar ("Öğret" sihirbazı bunları karşılaştırır).</summary>
    public List<byte>? Responsive { get; set; }
    /// <summary>Menü ayarı kimliği -> öğretilen kod ve değer adları.</summary>
    public Dictionary<string, LearnedItem> Learned { get; set; } = new();
    /// <summary>Kullanıcının alt menülerden eklediği ayarlar.</summary>
    public List<CustomItem> Custom { get; set; } = new();
}

public sealed class LearnedItem
{
    public byte? Code { get; set; }
    public bool Unsupported { get; set; }
    /// <summary>Değer (metin olarak) -> menüde görünen ad.</summary>
    public Dictionary<string, string> Labels { get; set; } = new();
}

public sealed class CustomItem
{
    public string Id { get; set; } = "";
    public string Category { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Slider { get; set; }
}

public sealed class AutoRule
{
    public string Process { get; set; } = "";   // ör. "cs2.exe"
    public string Pnp { get; set; } = "*";      // "*" = tüm monitörler
    public byte Mode { get; set; }              // VCP 0xDC değeri
}

public sealed class AutoModeSettings
{
    public bool Enabled { get; set; }
    public List<AutoRule> Rules { get; set; } = new();
}

public sealed class HotkeySetting
{
    public string Action { get; set; } = "";
    public uint Mods { get; set; }
    public uint Vk { get; set; }
    public bool Enabled { get; set; } = true;
}

public static class HotkeyActions
{
    public const string BrightUp = "bright_up";
    public const string BrightDown = "bright_down";
    public const string ToggleApp = "toggle_app";
    public const string ZoneNext = "zone_next";
    public const string ZonePrev = "zone_prev";
    public const string PowerToggle = "power_toggle";

    public static readonly (string Action, string Label)[] All =
    {
        (BrightUp,"Parlaklığı artır (+10)"),
        (BrightDown, "Parlaklığı azalt (−10)"),
        (ToggleApp, "Programı aç / gizle"),
        (ZoneNext, "Pencereyi sonraki bölgeye taşı"),
        (ZonePrev, "Pencereyi önceki bölgeye taşı"),
        (PowerToggle, "Monitörleri kapat / aç"),
    };

    // MOD_ALT=1, MOD_CONTROL=2, MOD_SHIFT=4, MOD_WIN=8
    public static List<HotkeySetting> Defaults() => new()
    {
        new() { Action = BrightUp, Mods = 3, Vk = 0x26 },    // Ctrl+Alt+↑
        new() { Action = BrightDown, Mods = 3, Vk = 0x28 },  // Ctrl+Alt+↓
        new() { Action = ToggleApp, Mods = 3, Vk = 0x4B },   // Ctrl+Alt+K
        new() { Action = ZoneNext, Mods = 3, Vk = 0x27 },    // Ctrl+Alt+→
        new() { Action = ZonePrev, Mods = 3, Vk = 0x25 },    // Ctrl+Alt+←
        new() { Action = PowerToggle, Mods = 3, Vk = 0x23 }, // Ctrl+Alt+End
    };
}

public sealed class PowerSettings
{
    public bool NapEnabled { get; set; }
    public int NapMinutes { get; set; } = 10;
    public int NapBrightness { get; set; } = 0;
    public bool NapSkipWhenVideo { get; set; } = true;

    public bool ScheduleEnabled { get; set; }
    public string DayTime { get; set; } = "08:00";
    public int DayBrightness { get; set; } = 80;
    public string NightTime { get; set; } = "21:00";
    public int NightBrightness { get; set; } = 30;

    /// <summary>Monitör kapatma yöntemi: "signal" = görüntü sinyalini kes (önerilen), "ddc" = DDC/CI bekleme komutu.</summary>
    public string PowerOffMethod { get; set; } = "signal";

    /// <summary>Sinyali kesilmiş ekran var mı (program çökerse sonraki açılışta geri eklemek için).</summary>
    public bool DisplaysDetached { get; set; }
}

public sealed class AppSettings
{
    public Dictionary<string, MonitorSettings> Monitors { get; set; } = new();
    public AutoModeSettings AutoMode { get; set; } = new();
    public List<HotkeySetting> Hotkeys { get; set; } = HotkeyActions.Defaults();
    public PowerSettings Power { get; set; } = new();
    public bool ArrangeEnabled { get; set; } = true;
    /// <summary>Ekran anahtarı (PnP kimliği) -> Easy Arrange düzen kimliği.</summary>
    public Dictionary<string, string> Layouts { get; set; } = new();

    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MonitorControlCenter");
    static readonly string OldDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MonitorKontrol");
    static readonly string FilePath = Path.Combine(Dir, "settings.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    static AppSettings? _current;
    public static AppSettings Current => _current ??= Load();

    public MonitorSettings For(string pnpId)
    {
        if (!Monitors.TryGetValue(pnpId, out var s)) Monitors[pnpId] = s = new MonitorSettings();
        return s;
    }

    public HotkeySetting Hotkey(string action)
    {
        var h = Hotkeys.Find(x => x.Action == action);
        if (h == null)
        {
            h = HotkeyActions.Defaults().Find(x => x.Action == action) ?? new HotkeySetting { Action = action };
            Hotkeys.Add(h);
        }
        return h;
    }

    static string BackupPath => FilePath + ".bak";

    static AppSettings? TryRead(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) : null; }
        catch { return null; }
    }

    /// <summary>Eski adla (Monitör Kontrol) kaydedilmiş ayarları ilk açılışta yeni klasöre kopyalar.</summary>
    static void MigrateFromOldName()
    {
        try
        {
            if (File.Exists(FilePath) || !Directory.Exists(OldDir)) return;
            Directory.CreateDirectory(Dir);
            foreach (var f in Directory.GetFiles(OldDir))
                File.Copy(f, Path.Combine(Dir, Path.GetFileName(f)), overwrite: false);
        }
        catch { }
    }

    static AppSettings Load()
    {
        MigrateFromOldName();
        var s = TryRead(FilePath);
        if (s != null) return s;

        // Ana dosya yok ya da bozuk: son sağlam yedekten dön, bozuk dosyayı incelemek için sakla
        try { if (File.Exists(FilePath)) File.Copy(FilePath, FilePath + ".bozuk", overwrite: true); } catch { }
        return TryRead(BackupPath) ?? new AppSettings();
    }

    static readonly object SaveLock = new();

    /// <summary>
    /// Önce geçici dosyaya yazar, sonra yerine koyar; yazma sırasında elektrik kesilse bile
    /// eski dosya bozulmaz. Bir önceki sağlam sürüm .bak olarak saklanır.
    /// </summary>
    public static void Save()
    {
        lock (SaveLock)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Json));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, BackupPath, ignoreMetadataErrors: true);
                else File.Move(tmp, FilePath);
            }
            catch { }
        }
    }
}
