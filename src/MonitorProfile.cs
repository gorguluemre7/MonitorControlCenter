using System;
using System.Collections.Generic;
using System.Linq;

namespace MonitorKontrol;

public enum ItemKind { Slider, Choice, Tiles, Info }

/// <summary>Monitör menüsündeki bir ayar. Code bilinmiyorsa kullanıcı "Öğret" ile eşleştirir.</summary>
public sealed record MenuItemDef(
    string Id, string Name, string Osd, ItemKind Kind,
    byte? Code = null,
    string[]? Options = null,                 // menüde görünen seçenek adları (etiket önerisi)
    Dictionary<int, string>? Labels = null,   // bilinen değer -> ad
    string? Group = null,                     // aynı kategoride ayrı kart
    string? Note = null,                      // Info türü için açıklama
    bool Confirm = false,                     // değiştirmeden önce onay iste (giriş kaynağı)
    string? Seen = null);                     // kullanıcının menü fotoğraflarında görünen şu anki değer

public sealed record MenuCategory(string Id, string Title, string Osd, string Glyph, string Subtitle, MenuItemDef[] Items);

public sealed record MonitorProfile(string Name, MenuCategory[] Categories);

/// <summary>Bir ayarın, kullanıcının öğrettikleriyle birleştirilmiş hali.</summary>
public sealed class ResolvedItem
{
    public required MenuItemDef Def { get; init; }
    public byte? Code { get; init; }
    public bool Unsupported { get; init; }
    public required Dictionary<int, string> Labels { get; init; }
    public bool IsCustom { get; init; }

    public ItemKind Kind => Def.Kind;
    public string Label(int v) => Labels.TryGetValue(v, out var s) ? s : $"Değer {v}";
}

public static class Profiles
{
    static readonly string[] OffOn = { "Off", "On" };

    public static MonitorProfile? For(DdcMonitor? m) =>
        m != null && m.PnpId.Equals("MNR2700", StringComparison.OrdinalIgnoreCase) ? MonsterA27V2 : null;

    static Dictionary<int, string> MccsLanguages() => new()
    {
        [0x01] = "Chinese (Traditional)", [0x02] = "English", [0x03] = "French", [0x04] = "German", [0x05] = "Italian",
        [0x06] = "Japanese", [0x07] = "Korean", [0x08] = "Portuguese", [0x09] = "Russian", [0x0A] = "Spanish",
        [0x0B] = "Swedish", [0x0C] = "Turkish", [0x0D] = "Chinese (Simplified)", [0x0E] = "Portuguese (Brazil)",
    };

    static MenuItemDef Axis(string id, string name, string osd, byte code, string group) =>
        new(id, name, osd, ItemKind.Slider, code, Group: group);

    public static readonly MonitorProfile MonsterA27V2 = new("Monster Aryond A27 V2", new[]
    {
        new MenuCategory("picture", "Görüntü Modu", "Picture Mode", "", "Ön ayar modu, parlaklık, kontrast ve görüntü iyileştirmeleri", new[]
        {
            new MenuItemDef("pm.mode", "Mod", "Picture Mode", ItemKind.Tiles, 0xDC,
                new[] { "Standard", "RTS", "FPS", "MOBA", "Movie", "Photo", "Text" }, new() { [1] = "Standard" }),
            new MenuItemDef("pm.brightness", "Parlaklık", "Brightness", ItemKind.Slider, 0x10, Group: "Ayarlar"),
            new MenuItemDef("pm.contrast", "Kontrast", "Contrast", ItemKind.Slider, 0x12, Group: "Ayarlar"),
            new MenuItemDef("pm.blackeq", "Siyah dengeleyici", "Black Equalizer", ItemKind.Slider, Group: "Ayarlar"),
            new MenuItemDef("pm.sharpness", "Keskinlik", "Sharpness", ItemKind.Slider, Group: "Ayarlar"),
            new MenuItemDef("pm.overdrive", "Tepki süresi", "Over Drive", ItemKind.Choice, null, new[] { "Off", "Normal", "Fast", "Faster", "Fastest" }, Group: "Ayarlar", Seen: "Fast"),
            new MenuItemDef("pm.dcr", "Dinamik kontrast", "DCR", ItemKind.Choice, null, OffOn, Group: "Ayarlar", Seen: "Off"),
            new MenuItemDef("pm.gamma", "Gamma", "Gamma", ItemKind.Choice, 0x72, new[] { "1.8", "2.0", "2.2", "2.4", "2.6" }, new() { [3] = "2.2" }, Group: "Ayarlar"),
        }),
        new MenuCategory("color", "Renk", "Color", "", "Renk alanı, aralık ve 6 eksenli renk ayarı", new[]
        {
            new MenuItemDef("c.space", "Renk alanı", "Color Space", ItemKind.Choice, 0x14, new[] { "Native", "sRGB", "Warm", "Normal", "Cool", "User" }, new() { [2] = "Native" }),
            new MenuItemDef("c.range", "Renk aralığı", "Color Range", ItemKind.Choice, null, new[] { "Auto", "Full", "Limited" }, Seen: "Auto"),
            new MenuItemDef("c.domain", "Renk formatı", "Color Domain", ItemKind.Choice, null, new[] { "Auto", "RGB", "YUV" }, Seen: "Auto"),
            new MenuItemDef("c.weakness", "Renk körlüğü modu", "Color Weakness", ItemKind.Info, Note: "Alt menü. İçindeki ayarları aşağıdaki \"Ayar ekle\" ile öğretebilirsiniz."),
            Axis("c.sat.r", "Kırmızı doygunluk", "6-axis › Red Saturation", 0x59, "6 eksenli renk (6-axis Color)"),
            Axis("c.sat.y", "Sarı doygunluk", "6-axis › Yellow Saturation", 0x5A, "6 eksenli renk (6-axis Color)"),
            Axis("c.sat.g", "Yeşil doygunluk", "6-axis › Green Saturation", 0x5B, "6 eksenli renk (6-axis Color)"),
            Axis("c.sat.c", "Camgöbeği doygunluk", "6-axis › Cyan Saturation", 0x5C, "6 eksenli renk (6-axis Color)"),
            Axis("c.sat.b", "Mavi doygunluk", "6-axis › Blue Saturation", 0x5D, "6 eksenli renk (6-axis Color)"),
            Axis("c.sat.m", "Macenta doygunluk", "6-axis › Magenta Saturation", 0x5E, "6 eksenli renk (6-axis Color)"),
            Axis("c.hue.r", "Kırmızı ton", "6-axis › Red Hue", 0x9B, "6 eksenli renk (6-axis Color)"),
            Axis("c.hue.y", "Sarı ton", "6-axis › Yellow Hue", 0x9C, "6 eksenli renk (6-axis Color)"),
            Axis("c.hue.g", "Yeşil ton", "6-axis › Green Hue", 0x9D, "6 eksenli renk (6-axis Color)"),
            Axis("c.hue.c", "Camgöbeği ton", "6-axis › Cyan Hue", 0x9E, "6 eksenli renk (6-axis Color)"),
            Axis("c.hue.b", "Mavi ton", "6-axis › Blue Hue", 0x9F, "6 eksenli renk (6-axis Color)"),
            Axis("c.hue.m", "Macenta ton", "6-axis › Magenta Hue", 0xA0, "6 eksenli renk (6-axis Color)"),
        }),
        new MenuCategory("gaming", "Oyun Ayarları", "Gaming Setup", "", "Adaptive-Sync, MPRT, nişangah ve oyun araçları", new[]
        {
            new MenuItemDef("g.async", "Adaptive-Sync", "Adaptive-Sync", ItemKind.Choice, null, OffOn, Seen: "Off"),
            new MenuItemDef("g.mprt", "MPRT (hareket netliği)", "MPRT", ItemKind.Choice, null, OffOn, Seen: "Off"),
            new MenuItemDef("g.crosshair", "Nişangah", "Crosshair", ItemKind.Choice, null, new[] { "Off", "1", "2", "3", "4" }),
            new MenuItemDef("g.fps", "FPS göstergesi", "FPS Notice", ItemKind.Choice, null, OffOn, Seen: "Off"),
            new MenuItemDef("g.timer", "Zamanlayıcı", "Timer", ItemKind.Choice, null, new[] { "Off", "15 min", "30 min", "45 min", "60 min", "90 min" }, Seen: "Off"),
        }),
        new MenuCategory("audio", "Ses", "Audio Setup", "", "Monitörün ses seviyesi", new[]
        {
            new MenuItemDef("a.volume", "Ses seviyesi", "Volume", ItemKind.Slider, 0x62),
            new MenuItemDef("a.mute", "Sessiz", "Mute", ItemKind.Choice, 0x8D, OffOn, new() { [0] = "Off", [1] = "On" }),
        }),
        new MenuCategory("input", "Giriş Seçimi", "Input Select", "", "Monitörün hangi bağlantıdan görüntü alacağı", new[]
        {
            new MenuItemDef("i.source", "Giriş kaynağı", "Input Select", ItemKind.Tiles, 0x60, null,
                new() { [0x11] = "HDMI 1", [0x12] = "HDMI 2", [0x0F] = "DisplayPort 1", [0x10] = "DisplayPort 2" }, Confirm: true),
        }),
        new MenuCategory("system", "Sistem", "System", "", "Dil, en-boy oranı, LED ve bildirimler", new[]
        {
            new MenuItemDef("s.language", "Menü dili", "Language", ItemKind.Choice, 0xCC, null, MccsLanguages()),
            new MenuItemDef("s.aspect", "En-boy oranı", "Aspect Ratio", ItemKind.Choice, null, new[] { "Full Screen", "Auto", "4:3", "16:9", "1:1" }, Seen: "Full Screen"),
            new MenuItemDef("s.led", "Güç LED'i", "LED Indicator", ItemKind.Choice, null, new[] { "Off", "Dim", "Bright" }, Seen: "Dim"),
            new MenuItemDef("s.resnotice", "Çözünürlük bildirimi", "Resolution Notice", ItemKind.Choice, null, OffOn, Seen: "On"),
            new MenuItemDef("s.illumination", "Aydınlatma", "Illumination", ItemKind.Info, Note: "Alt menü. İçindeki ayarları \"Ayar ekle\" ile öğretebilirsiniz."),
            new MenuItemDef("s.osd", "Menü ayarları", "OSD Setup", ItemKind.Info, Note: "Alt menü (menü süresi, saydamlık vb.). İçindeki ayarları \"Ayar ekle\" ile öğretebilirsiniz."),
            new MenuItemDef("s.ddc", "DDC/CI", "DDC/CI", ItemKind.Info, Note: "Açık kalmalı: bu program monitörle DDC/CI üzerinden konuşuyor. Kapatırsanız program monitörü kontrol edemez."),
        }),
        new MenuCategory("info", "Bilgi", "Information", "", "Monitör ve bağlantı bilgileri", Array.Empty<MenuItemDef>()),
    });

    public static ResolvedItem Resolve(MonitorSettings ms, MenuItemDef d, bool custom = false)
    {
        ms.Learned.TryGetValue(d.Id, out var l);
        var labels = d.Labels != null ? new Dictionary<int, string>(d.Labels) : new Dictionary<int, string>();
        if (l != null)
            foreach (var (k, v) in l.Labels)
                if (int.TryParse(k, out var n)) labels[n] = v;
        return new ResolvedItem
        {
            Def = d, Code = l?.Code ?? d.Code, Unsupported = l?.Unsupported == true && l.Code == null,
            Labels = labels, IsCustom = custom,
        };
    }

    /// <summary>Kategorinin ayarları + kullanıcının eklediği özel ayarlar.</summary>
    public static List<ResolvedItem> ItemsOf(MonitorSettings ms, MenuCategory cat)
    {
        var list = cat.Items.Select(d => Resolve(ms, d)).ToList();
        foreach (var c in ms.Custom.Where(c => c.Category == cat.Id))
            list.Add(Resolve(ms, new MenuItemDef(c.Id, c.Name, c.Name, c.Slider ? ItemKind.Slider : ItemKind.Choice, Group: "Eklediğiniz ayarlar"), custom: true));
        return list;
    }

    /// <summary>Görüntü modu adı: profilde öğretilmişse onu, yoksa MCCS adını kullanır.</summary>
    public static string ModeName(DdcMonitor? m, byte v)
    {
        var p = For(m);
        if (p != null && m != null)
        {
            var item = p.Categories.SelectMany(c => c.Items).First(i => i.Id == "pm.mode");
            var r = Resolve(AppSettings.Current.For(m.PnpId), item);
            if (r.Labels.TryGetValue(v, out var s)) return s;
        }
        return Vcp.NameOf(Vcp.DisplayModeNames, v);
    }
}
