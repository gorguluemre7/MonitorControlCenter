using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using MonitorKontrol.Services;

namespace MonitorKontrol;

/// <summary>Monitörün kendi menüsüyle aynı kategorilerde ayar sayfaları (profil tanımlı monitörler için).</summary>
public partial class MainWindow
{
    MonitorProfile? _profile;
    bool _navBuilding;

    UIElement BuildMenuPage(DdcMonitor m, MenuCategory cat)
    {
        if (cat.Id == "info") return BuildInfoPage(m);
        var root = new StackPanel();
        var loading = Ui.Card();
        loading.Add(Ui.Hint("Monitörden okunuyor..."));
        root.Children.Add(loading);
        _ = FillMenuPageAsync(m, cat, root);
        return root;
    }

    async Task FillMenuPageAsync(DdcMonitor m, MenuCategory cat, StackPanel root)
    {
        var ms = AppSettings.Current.For(m.PnpId);
        var items = Profiles.ItemsOf(ms, cat);
        var codes = items.Where(i => i.Code != null).Select(i => i.Code!.Value).Distinct().ToList();
        var values = await Task.Run(() => m.ReadMany(codes));
        if (_current != m || _page != "menu:" + cat.Id) return;
        if (codes.Count > 0 && values.Count == 0 && !_reconnecting)
        {
            await ReconnectAsync($"{m.Name} cevap vermedi, yeniden bağlanılıyor...");
            return;
        }
        if (values.TryGetValue(Vcp.Brightness, out var b)) Hub.NoteBrightness(m, b.Cur, b.Max);

        root.Children.Clear();
        _sliders.Clear();

        // Tüm kategorilerde eşleşmemiş ayar varsa hızlı eşleştirmeyi öner
        var all = _profile!.Categories.SelectMany(c => Profiles.ItemsOf(ms, c).Select(it => (it, c))).ToList();
        var pending = all.Where(x => x.it.Kind != ItemKind.Info && x.it.Code == null && !x.it.Unsupported).ToList();
        if (pending.Count > 0)
        {
            var quick = Ui.Card("Hızlı eşleştirme", $"{pending.Count} ayar henüz eşleşmedi. Program ayarları sırayla gösterir; siz monitörün tuşuyla her birini bir kademe değiştirdikçe kendisi algılayıp sonrakine geçer. Yaklaşık 2–3 dakika sürer.");
            var start = quick.Add(new Button { Content = "Hızlı eşleştirmeyi başlat", Padding = new Thickness(16, 7, 16, 7), HorizontalAlignment = HorizontalAlignment.Left });
            if (Application.Current.TryFindResource("AccentButtonStyle") is Style st) start.Style = st;
            start.Click += (_, _) =>
            {
                var mapped = all.Where(x => x.it.Code != null).Select(x => x.it.Code!.Value).ToHashSet();
                var queue = pending.Select(x => (x.it.Def, x.c.Osd)).ToList();
                new AutoLearnWindow(this, m, ms, queue, mapped).ShowDialog();
                ShowPage();
            };
            root.Children.Add(quick);
        }

        foreach (var group in items.GroupBy(i => i.Def.Group ?? ""))
        {
            var card = Ui.Card(group.Key == "" ? null : group.Key);
            foreach (var it in group) card.Add(MenuRow(m, ms, it, values, cat));
            root.Children.Add(card);
        }

        var add = Ui.Card();
        add.Add(Ui.Hint("Bu listede olmayan bir ayar mı var (ör. bir alt menünün içindeki)? Ekleyip monitörden öğretebilirsiniz. Tek bir ayar yanlış eşleştiyse yanındaki ⋯ menüsünden \"Öğrenileni sıfırla\"yı seçin."));
        var addRow = add.Add(new WrapPanel { Margin = new Thickness(0, 10, 0, 0) });
        var addBtn = new Button { Content = "+  Ayar ekle", Margin = new Thickness(0, 0, 8, 0) };
        addBtn.Click += (_, _) => AddCustomItem(m, ms, cat);
        addRow.Children.Add(addBtn);
        if (ms.Learned.Count > 0)
        {
            var resetAll = new Button { Content = "Tüm öğrenilenleri sıfırla" };
            resetAll.Click += (_, _) =>
            {
                if (MessageBox.Show("Öğretilen tüm eşleşmeler ve değer adları silinsin mi? (Özel eklediğiniz ayarlar da silinir.)",
                        "Sıfırla", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                ms.Learned.Clear();
                ms.Custom.Clear();
                AppSettings.Save();
                ShowPage();
            };
            addRow.Children.Add(resetAll);
        }
        root.Children.Add(add);

        int unmapped = items.Count(i => i.Def.Kind != ItemKind.Info && i.Code == null && !i.Unsupported);
        SetStatus(unmapped > 0
            ? $"{m.Name}  •  {unmapped} ayar henüz eşleşmedi: yanındaki \"Öğret\" butonuyla eşleştirebilirsiniz"
            : $"{m.Name} bağlı  •  DDC/CI");
    }

    UIElement MenuRow(DdcMonitor m, MonitorSettings ms, ResolvedItem it, Dictionary<byte, (uint Cur, uint Max)> values, MenuCategory cat)
    {
        var d = it.Def;
        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        label.Children.Add(new TextBlock { Text = d.Name, TextWrapping = TextWrapping.Wrap });
        if (!string.Equals(d.Osd, d.Name, StringComparison.OrdinalIgnoreCase))
        {
            var osd = Ui.Hint(d.Osd);
            osd.FontSize = 11.5;
            label.Children.Add(osd);
        }

        if (d.Kind == ItemKind.Info)
            return Row(label, Ui.Hint(d.Note ?? ""), null);

        // Eşleşmemiş / desteklenmeyen / cevap vermeyen
        if (it.Code is not byte code || !values.TryGetValue(code, out var v))
        {
            string status = it.Unsupported ? "DDC/CI ile kontrol edilemiyor"
                          : it.Code != null ? "Monitör bu koda cevap vermedi"
                          : "Henüz eşleşmedi";
            var learn = new Button { Content = it.Unsupported ? "Tekrar dene" : "Öğret", MinWidth = 90 };
            learn.Click += (_, _) => Learn(m, ms, it);
            var dock = new DockPanel();
            DockPanel.SetDock(learn, Dock.Right);
            dock.Children.Add(learn);
            var st = Ui.Hint(status);
            st.VerticalAlignment = VerticalAlignment.Center;
            dock.Children.Add(st);
            return Row(label, dock, it.IsCustom ? MoreButton(m, ms, it) : null);
        }

        var kind = it.Kind;
        if (it.IsCustom && v.Max > 30) kind = ItemKind.Slider;

        switch (kind)
        {
            case ItemKind.Slider:
            {
                var row = Ui.SliderRow("", null, 0, v.Max, Math.Min(v.Cur, v.Max), val =>
                {
                    if (_suppress) return;
                    m.SetQueued(code, val);
                    if (code == Vcp.Brightness) Hub.NoteBrightness(m, val, v.Max);
                }, out var slider, labelWidth: 0);
                row.Margin = new Thickness(0);
                _sliders[code] = slider;
                return Row(label, row, MoreButton(m, ms, it));
            }

            case ItemKind.Tiles:
            {
                byte curB = (byte)(v.Cur & 0xFF);
                var opts = it.Labels.Keys.Select(k => (byte)k).ToList();
                if (!opts.Contains(curB)) opts.Insert(0, curB);
                var tiles = Ui.Tiles(opts.Select(o => (o, it.Label(o))).ToList(), curB, val =>
                {
                    if (d.Confirm && MessageBox.Show($"{m.Name}: “{it.Label(val)}” seçilsin mi?\nO girişte sinyal yoksa bu monitörün ekranı kararır.",
                            d.Name, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return false;
                    m.SetQueued(code, val);
                    if (d.Id == "pm.mode") _ = RefreshAfterAsync(m, _sliders.Keys.ToArray());
                    return true;
                }, minWidth: d.Confirm ? 150 : 104, height: d.Confirm ? 86 : 40, glyph: d.Confirm ? "" : null);

                var sp = new StackPanel();
                var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                var more = MoreButton(m, ms, it);
                DockPanel.SetDock(more, Dock.Right);
                head.Children.Add(more);
                head.Children.Add(label);
                sp.Children.Add(head);
                sp.Children.Add(tiles);
                if (d.Options != null && it.Labels.Count < d.Options.Length)
                {
                    var tip = Ui.Hint("Diğer modları buraya eklemek için: monitörde modu değiştirin, sonra ⋯ menüsünden “Şu anki değerin adını öğret”i seçin.");
                    tip.FontSize = 11.5;
                    sp.Children.Add(tip);
                }
                return sp;
            }

            default: // Choice
            {
                var opts = new SortedSet<int>(it.Labels.Keys.Where(k => k <= v.Max || v.Max == 0)) { (int)(v.Cur & 0xFF) };
                if (v.Max <= 15) for (int i = 0; i <= (int)v.Max; i++) opts.Add(i);
                var combo = new ComboBox { MinWidth = 200, HorizontalAlignment = HorizontalAlignment.Left };
                foreach (var o in opts) combo.Items.Add(new ComboBoxItem { Content = it.Label(o), Tag = o });
                combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().FirstOrDefault(c => (int)c.Tag == (int)(v.Cur & 0xFF));
                combo.SelectionChanged += (_, _) =>
                {
                    if (_suppress || combo.SelectedItem is not ComboBoxItem { Tag: int val }) return;
                    m.SetQueued(code, (uint)val);
                    if (code == Vcp.ColorPreset) _ = RefreshAfterAsync(m, _sliders.Keys.ToArray());
                };
                return Row(label, combo, MoreButton(m, ms, it));
            }
        }
    }

    static Grid Row(UIElement label, UIElement control, UIElement? trailing)
    {
        var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(control, 1);
        g.Children.Add(label);
        g.Children.Add(control);
        if (trailing != null)
        {
            if (trailing is FrameworkElement fe) fe.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(trailing, 2);
            g.Children.Add(trailing);
        }
        return g;
    }

    Button MoreButton(DdcMonitor m, MonitorSettings ms, ResolvedItem it)
    {
        var b = Ui.IconButton("", "Diğer seçenekler", (_, _) => { });
        b.VerticalAlignment = VerticalAlignment.Center;
        var menu = new ContextMenu();
        if (it.Code != null && it.Kind != ItemKind.Slider)
        {
            var lbl = new MenuItem { Header = "Şu anki değerin adını öğret" };
            lbl.Click += async (_, _) => await LearnLabelAsync(m, ms, it);
            menu.Items.Add(lbl);
        }
        var relearn = new MenuItem { Header = it.Code == null ? "Öğret" : "Yeniden öğret" };
        relearn.Click += (_, _) => Learn(m, ms, it);
        menu.Items.Add(relearn);
        if (ms.Learned.ContainsKey(it.Def.Id))
        {
            var reset = new MenuItem { Header = "Öğrenileni sıfırla" };
            reset.Click += (_, _) => { ms.Learned.Remove(it.Def.Id); AppSettings.Save(); ShowPage(); };
            menu.Items.Add(reset);
        }
        if (it.IsCustom)
        {
            var del = new MenuItem { Header = "Bu ayarı kaldır" };
            del.Click += (_, _) =>
            {
                ms.Custom.RemoveAll(c => c.Id == it.Def.Id);
                ms.Learned.Remove(it.Def.Id);
                AppSettings.Save();
                ShowPage();
            };
            menu.Items.Add(del);
        }
        b.ContextMenu = menu;
        b.Click += (_, _) => { menu.PlacementTarget = b; menu.IsOpen = true; };
        return b;
    }

    void Learn(DdcMonitor m, MonitorSettings ms, ResolvedItem it)
    {
        var w = new LearnWindow(this, m, ms, it.Def.Name, it.Def.Osd, it.Def.Options, it.Labels);
        if (w.ShowDialog() != true) return;
        var l = ms.Learned.TryGetValue(it.Def.Id, out var existing) ? existing : new LearnedItem();
        if (w.MarkedUnsupported)
        {
            l.Code = null;
            l.Unsupported = true;
        }
        else
        {
            if (l.Code != w.ResultCode) l.Labels.Clear(); // farklı koda geçildiyse eski adlar geçersiz
            l.Code = w.ResultCode;
            l.Unsupported = false;
            foreach (var (k, v) in w.ResultLabels) l.Labels[k.ToString()] = v;
            var custom = ms.Custom.FirstOrDefault(c => c.Id == it.Def.Id);
            if (custom != null) custom.Slider = w.ResultMax > 30;
        }
        ms.Learned[it.Def.Id] = l;
        AppSettings.Save();
        ShowPage();
    }

    async Task LearnLabelAsync(DdcMonitor m, MonitorSettings ms, ResolvedItem it)
    {
        if (it.Code is not byte code) return;
        var v = await Task.Run(() => m.Get(code));
        if (v == null) { SetStatus("Monitörden okunamadı, tekrar deneyin."); return; }
        int val = (int)(v.Value.Current & 0xFF);
        var name = Prompt.Ask(this, "Değerin adı",
            $"Monitörde “{it.Def.Osd}” için şu an hangi seçenek görünüyor? (değer {val})",
            it.Def.Options, it.Labels.GetValueOrDefault(val));
        if (name == null) return;
        var l = ms.Learned.TryGetValue(it.Def.Id, out var existing) ? existing : new LearnedItem { Code = it.Code };
        l.Code ??= it.Code;
        l.Labels[val.ToString()] = name;
        ms.Learned[it.Def.Id] = l;
        AppSettings.Save();
        ShowPage();
    }

    void AddCustomItem(DdcMonitor m, MonitorSettings ms, MenuCategory cat)
    {
        var name = Prompt.Ask(this, "Ayar ekle", $"Monitör menüsündeki ayarın adı ({cat.Osd} içinde):");
        if (name == null) return;
        var item = new CustomItem { Id = "custom." + Guid.NewGuid().ToString("N")[..8], Category = cat.Id, Name = name };
        ms.Custom.Add(item);
        AppSettings.Save();
        var resolved = Profiles.Resolve(ms, new MenuItemDef(item.Id, name, name, ItemKind.Choice), custom: true);
        Learn(m, ms, resolved);
        // Öğretme iptal edildiyse boş ayarı listede bırakma
        if (!ms.Learned.ContainsKey(item.Id)) { ms.Custom.Remove(item); AppSettings.Save(); ShowPage(); }
    }

    UIElement BuildInfoPage(DdcMonitor m)
    {
        var root = new StackPanel();
        var card = Ui.Card("Monitör");
        var s = Hub.ScreenOf(m);
        void Line(string k, string v) => card.Add(Row(new TextBlock { Text = k }, new TextBlock { Text = v, FontWeight = FontWeights.SemiBold }, null));
        Line("Model", Profiles.For(m)?.Name ?? m.Name);
        if (s != null)
        {
            Line("Çözünürlük", $"{s.Bounds.Width} × {s.Bounds.Height}");
            int hz = Win32.RefreshRate(s.DeviceName);
            if (hz > 1) Line("Yenileme hızı", $"{hz} Hz");
            var pos = Hub.Position(s);
            Line("Konum", (pos == "" ? "" : pos + "  •  ") + (s.Primary ? "Ana ekran" : "İkincil ekran"));
        }
        if (Val(Vcp.InputSource) is { } inp) Line("Bağlantı", Vcp.NameOf(Vcp.InputNames, (byte)(inp.Current & 0xFF)));
        Line("Kontrol", "DDC/CI (MCCS " + (m.Capabilities.Count > 0 ? "yetenek listesi okundu" : "yetenek listesi yok") + ")");
        root.Children.Add(card);

        var note = Ui.Card();
        note.Add(Ui.Hint("Firmware sürümü ve piksel saati gibi bilgiler monitörün kendi menüsündeki Information sayfasında görünür; DDC/CI üzerinden okunamıyor."));
        root.Children.Add(note);
        return root;
    }
}
