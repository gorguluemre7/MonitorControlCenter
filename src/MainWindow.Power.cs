using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using MonitorKontrol.Services;
using Forms = System.Windows.Forms;

namespace MonitorKontrol;

/// <summary>Monitörleri kapatıp açma (üst bardaki güç düğmesi, Güç sayfası, tepsi menüsü, kısayol).</summary>
public partial class MainWindow
{
    const string PowerGlyph = "";
    bool _cardsRebuilding;

    string PowerHotkeyText()
    {
        var h = AppSettings.Current.Hotkey(HotkeyActions.PowerToggle);
        return h.Enabled && h.Vk != 0 && !_hotkeyFailures.Contains(HotkeyActions.PowerToggle) ? HotkeyService.Format(h.Mods, h.Vk) : "";
    }

    string CardSubtitle(DdcMonitor m)
    {
        if (MonitorPower.IsOff(m)) return "Kapalı";
        var s = Hub.ScreenOf(m);
        return s == null ? "DDC/CI" : Hub.Describe(s);
    }

    /// <summary>Monitör kartlarını (Kapalı yazısı için) yeniler; seçimi ve açık sayfayı korur.</summary>
    void RefreshMonitorCards()
    {
        var sel = _current;
        _cardsRebuilding = true;
        try
        {
            MonitorList.ItemsSource = _monitors.Select(m => new MonitorItem(m, m.Name, CardSubtitle(m))).ToList();
            MonitorList.SelectedIndex = sel == null ? -1 : _monitors.IndexOf(sel);
        }
        finally { _cardsRebuilding = false; }
    }

    void UpdatePowerButton()
    {
        PowerButton.IsEnabled = _current != null;
        bool off = _current != null && MonitorPower.IsOff(_current);
        PowerButton.ToolTip = off ? "Seçili monitörü aç" : "Seçili monitörü kapat";
        PowerButton.Opacity = off ? 0.6 : 1;
    }

    void OnPowerChanged()
    {
        if (_monitors.Count > 0) RefreshMonitorCards();
        UpdatePowerButton();
        if (_page == "power") ShowPage();
    }

    bool _powerPolling;

    /// <summary>
    /// Monitörlerin gerçek güç durumunu arada bir okur ki kendi tuşuyla kapatılan/açılan monitör de doğru görünsün.
    /// Pencere gizliyken sadece beklemede görünen monitör varsa çalışır.
    /// </summary>
    void StartPowerPolling()
    {
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        t.Tick += async (_, _) =>
        {
            if (_powerPolling || _loadingMonitors || _reconnecting || _loadingValues || _exiting) return;
            if (!IsVisible && !MonitorPower.AnyStandby) return;
            if (OwnedWindows.Count > 0) return; // öğretme sihirbazı monitörü okuyor
            _powerPolling = true;
            try
            {
                var cur = _current;
                bool wasOff = cur != null && MonitorPower.IsOff(cur);
                var list = _monitors.ToList();
                await Task.Run(() => { foreach (var m in list) MonitorPower.Sync(m); });
                if (cur == null || _current != cur || _loadingMonitors || _loadingValues || MonitorPower.IsOff(cur) == wasOff) return;
                if (wasOff) MonitorList_SelectionChanged(this, null!); // açıldı: ayarları yeniden oku
                else { _values = new(); ShowPage(); SetStatus($"{cur.Name} kapalı"); }
            }
            finally { _powerPolling = false; }
        };
        t.Start();
    }

    async void Power_Click(object sender, RoutedEventArgs e)
    {
        if (_current != null) await SetPowerAsync(_current, on: MonitorPower.IsOff(_current));
    }

    void WindowsScreensOff() => MonitorPower.WindowsScreensOff(new WindowInteropHelper(this).Handle);

    /// <summary>
    /// DDC/CI yönteminde, kapatılacak monitörlerden sonra açık ekran kalmıyorsa uyarır: DDC/CI ile kapatılan monitör
    /// fare veya klavyeyle uyanmaz. (Sinyal kesme yönteminde ana ekran hep Windows'un karartmasıyla kapanır, fareyle açılır.)
    /// </summary>
    bool ConfirmOff(ICollection<DdcMonitor> targets)
    {
        if (MonitorPower.UseSignalMethod) return true;
        int ddcOnLeft = _monitors.Count(m => !MonitorPower.IsOff(m) && !targets.Contains(m));
        int otherScreens = Forms.Screen.AllScreens.Count(s => !_monitors.Any(m =>
            !MonitorPower.IsOff(m) && m.DeviceName.Equals(s.DeviceName, StringComparison.OrdinalIgnoreCase)));
        if (ddcOnLeft > 0 || otherScreens > 0) return true;

        string hk = PowerHotkeyText();
        string how = hk != ""
            ? $"Geri açmak için {hk} kısayoluna basın."
            : "Şu an monitörleri açacak bir kısayol tanımlı değil; \"Kısayol tuşları\" sayfasından \"Monitörleri kapat / aç\" için bir tuş atamanız önerilir.";
        return MessageBox.Show(
            $"Tüm monitörler kapanacak.\n\nDDC/CI ile kapatılan monitör fare veya klavyeyle açılmaz. {how}\n\nDevam edilsin mi?",
            "Monitörleri kapat", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
    }

    async Task SetPowerAsync(DdcMonitor m, bool on)
    {
        if (!on && !ConfirmOff(new[] { m })) return;
        SetStatus(on ? $"{m.Name} açılıyor..." : $"{m.Name} kapatılıyor...");
        string? err = await Task.Run(() => on ? MonitorPower.TurnOn(m) : MonitorPower.TurnOff(m));
        if (err != null)
        {
            if (on) ShowCannotWake(new[] { m }, err);
            else
            {
                SetStatus($"{m.Name} kapatılamadı.");
                MessageBox.Show(err, "Monitör kapatılamadı", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            return;
        }
        await AfterPowerChangeAsync(new[] { m }, on);
    }

    async Task SetAllPowerAsync(bool on, bool confirm = true)
    {
        var targets = _monitors.Where(m => MonitorPower.IsOff(m) == on).ToList();
        bool darkenPrimary = false;
        if (!on && MonitorPower.UseSignalMethod)
        {
            // Ana ekranın sinyali kesilemez: onu Windows karartır (fareye/klavyeye dokununca açılır)
            var primary = await Task.Run(() => targets.Where(MonitorPower.IsPrimary).ToList());
            targets = targets.Except(primary).ToList();
            darkenPrimary = true;
        }
        if (targets.Count == 0 && !darkenPrimary) return;
        if (!on && confirm && !ConfirmOff(targets)) return;

        SetStatus(on ? "Monitörler açılıyor..." : "Monitörler kapatılıyor...");
        var results = await Task.Run(() => targets.Select(m => (m, err: on ? MonitorPower.TurnOn(m) : MonitorPower.TurnOff(m))).ToList());
        var failed = results.Where(r => r.err != null).ToList();
        var done = results.Where(r => r.err == null).Select(r => r.m).ToList();
        if (failed.Count > 0)
        {
            if (on) ShowCannotWake(failed.Select(f => f.m).ToList(), failed[0].err!);
            else SetStatus($"Kapatılamadı: {string.Join(", ", failed.Select(f => f.m.Name))} ({failed[0].err})");
        }
        if (darkenPrimary)
        {
            await Task.Delay(done.Count > 0 ? 1500 : 300); // ekran düzeni değişikliği otursun, yoksa ekran hemen uyanabilir
            WindowsScreensOff();
        }
        if (done.Count > 0) await AfterPowerChangeAsync(done, on, keepStatus: failed.Count > 0);
    }

    async Task AfterPowerChangeAsync(IList<DdcMonitor> changed, bool on, bool keepStatus = false)
    {
        string names = string.Join(", ", changed.Select(c => c.Name));
        if (!on)
        {
            if (!keepStatus)
            {
                string hk = PowerHotkeyText();
                SetStatus($"{names} kapatıldı. Açmak için güç düğmesi, tepsi menüsü{(hk != "" ? " veya " + hk : "")}.");
            }
            if (_current != null && changed.Contains(_current)) { _values = new(); ShowPage(); }
            return;
        }

        if (!keepStatus) SetStatus($"{names} açılıyor...");
        bool currentWoke = _current != null && changed.Contains(_current);
        if (currentWoke) { _loadingValues = true; ShowPage(); }
        await Task.Delay(3000); // monitörün uyanıp DDC/CI'ye cevap vermesini bekle
        if (!keepStatus) SetStatus($"{names} açıldı");
        // Ekran geri eklendiyse Windows zaten "ekran değişti" olayıyla yeniden bağlanır; değilse ayarları burada yeniden oku
        if (currentWoke && _current != null && changed.Contains(_current) && !_reconnecting && !_loadingMonitors)
            MonitorList_SelectionChanged(this, null!);
    }

    void ShowCannotWake(IList<DdcMonitor> list, string reason)
    {
        string names = string.Join(", ", list.Select(m => m.Name));
        SetStatus($"{names} açılamadı.");
        var r = MessageBox.Show(
            $"{names} açılamadı: {reason}\n\n" +
            "Monitörü kendi güç tuşuyla açabilirsiniz. Açtıktan sonra \"Evet\"e basın; kapalı işareti kaldırılıp monitörler yeniden taranır.",
            "Monitör açılamadı", MessageBoxButton.YesNo, MessageBoxImage.Information);
        if (r == MessageBoxResult.Yes)
        {
            foreach (var m in list) MonitorPower.Forget(m);
            _ = LoadMonitorsAsync(_current?.Key);
        }
    }

    /// <summary>Seçili monitör kapalıyken ayar sayfalarının yerine gösterilen kart.</summary>
    UIElement BuildOffCard(DdcMonitor m)
    {
        var card = Ui.Card($"{m.Name} kapalı", "Monitör kapalı ya da bekleme modunda. Kapalıyken ayarları okunamaz; açınca ayarlar yeniden yüklenir.");
        var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        var on = new Button { Content = PowerContent("Monitörü aç"), Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(0, 0, 8, 8) };
        on.Click += async (_, _) => await SetPowerAsync(m, on: true);
        row.Children.Add(on);
        card.Add(row);
        string hk = PowerHotkeyText();
        if (hk != "") card.Add(Ui.Hint($"Kısayol: {hk} (tüm monitörleri kapatır / açar)"));
        return card;
    }

    static StackPanel PowerContent(string text)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(Ui.Icon(PowerGlyph, 14));
        sp.Children.Add(new TextBlock { Text = text, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return sp;
    }

    /// <summary>Güç sayfasının en üstündeki "Monitör gücü" kartı.</summary>
    Border BuildMonitorPowerCard()
    {
        var p = AppSettings.Current.Power;
        string hk = PowerHotkeyText();
        var card = Ui.Card("Monitör gücü",
            "Monitörleri tek tek kapatıp açın. Kapatılan monitörü buradan, üstteki güç düğmesinden, " +
            "sistem tepsisindeki menüden" + (hk != "" ? $" veya {hk} kısayoluyla" : "") + " açabilirsiniz.");

        if (_monitors.Count == 0) card.Add(Ui.Hint("DDC/CI destekleyen monitör bulunamadı."));
        foreach (var m in _monitors)
        {
            bool off = MonitorPower.IsOff(m);
            var screen = Hub.ScreenOf(m);
            var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = Ui.Icon("");
            icon.Opacity = off ? 0.4 : 1;
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(new TextBlock { Text = MonitorLabel(m) });
            string state = off ? "Kapalı" : "Açık";
            if (!off && screen?.Primary == true && MonitorPower.UseSignalMethod) state += "  •  Ana ekran (tek başına kapatılamaz)";
            texts.Children.Add(Ui.Hint(state));
            var b = new Button { Content = PowerContent(off ? "Aç" : "Kapat"), MinWidth = 100, Padding = new Thickness(12, 6, 12, 6) };
            b.Click += async (_, _) => await SetPowerAsync(m, on: off);
            Grid.SetColumn(texts, 1); Grid.SetColumn(b, 2);
            g.Children.Add(icon); g.Children.Add(texts); g.Children.Add(b);
            card.Add(g);
        }

        var all = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        Button Btn(string text, string tip, Func<Task> act)
        {
            var btn = new Button { Content = text, ToolTip = tip, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 8) };
            btn.Click += async (_, _) => await act();
            all.Children.Add(btn);
            return btn;
        }
        if (_monitors.Count > 1)
        {
            Btn("Tümünü kapat", "Tüm monitörleri kapatır (ana ekran Windows tarafından karartılır, fareye dokununca açılır)",
                () => SetAllPowerAsync(on: false)).IsEnabled = _monitors.Any(m => !MonitorPower.IsOff(m));
            Btn("Tümünü aç", "Kapatılan tüm monitörleri açar", () => SetAllPowerAsync(on: true)).IsEnabled = _monitors.Any(MonitorPower.IsOff);
        }
        Btn("Ekranları karart (Windows)", "Windows'un kendi ekran kapatma komutu: tüm ekranlar kararır, fareye veya klavyeye dokununca açılır.",
            async () => { await Task.Delay(400); WindowsScreensOff(); });
        card.Add(all);

        card.Add(new TextBlock { Text = "Kapatma yöntemi", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 6) });
        card.Add(Ui.Tiles(new List<(byte, string)> { (0, "Görüntü sinyalini kes (önerilen)"), (1, "DDC/CI bekleme komutu") },
            (byte)(MonitorPower.UseSignalMethod ? 0 : 1),
            v =>
            {
                if (_monitors.Any(MonitorPower.IsOff))
                {
                    MessageBox.Show("Yöntemi değiştirmeden önce kapalı monitörleri açın.", "Kapatma yöntemi", MessageBoxButton.OK, MessageBoxImage.Information);
                    return false;
                }
                p.PowerOffMethod = v == 0 ? MonitorPower.MethodSignal : MonitorPower.MethodDdc;
                AppSettings.Save();
                Dispatcher.BeginInvoke(ShowPage);
                return true;
            }, minWidth: 200));
        card.Add(Ui.Hint(
            "Görüntü sinyalini kes: monitör Windows masaüstünden geçici olarak çıkarılır ve sinyal gelmeyince uykuya geçer; açınca " +
            "eski yerine geri eklenir. Pencereler kapanan monitörden diğer ekranlara taşınır. Bu değişiklik Windows'a kaydedilmez; bir sorun " +
            "olursa Win+P > Genişlet veya yeniden başlatma eski düzeni getirir.\n" +
            "DDC/CI bekleme komutu: masaüstü değişmez, ama bazı monitörler (ör. Monster) sinyal gördüğü için hemen geri açılır."));
        return card;
    }

    void BuildTrayPowerMenu(Forms.ToolStripMenuItem power)
    {
        power.DropDownItems.Clear();
        foreach (var m in _monitors)
        {
            var mon = m;
            bool off = MonitorPower.IsOff(mon);
            power.DropDownItems.Add($"{MonitorLabel(mon)}  —  {(off ? "Aç" : "Kapat")}", null,
                (_, _) => Dispatcher.BeginInvoke(async () => await SetPowerAsync(mon, on: off)));
        }
        if (_monitors.Count == 0) power.DropDownItems.Add(new Forms.ToolStripMenuItem("DDC/CI monitör yok") { Enabled = false });
        if (_monitors.Count > 1)
        {
            power.DropDownItems.Add(new Forms.ToolStripSeparator());
            power.DropDownItems.Add(new Forms.ToolStripMenuItem("Tümünü kapat", null,
                (_, _) => Dispatcher.BeginInvoke(async () => await SetAllPowerAsync(on: false))) { Enabled = _monitors.Any(m => !MonitorPower.IsOff(m)) });
            power.DropDownItems.Add(new Forms.ToolStripMenuItem("Tümünü aç", null,
                (_, _) => Dispatcher.BeginInvoke(async () => await SetAllPowerAsync(on: true))) { Enabled = _monitors.Any(MonitorPower.IsOff) });
        }
        power.DropDownItems.Add(new Forms.ToolStripSeparator());
        power.DropDownItems.Add("Ekranları karart (fare/klavye ile açılır)", null,
            async (_, _) => { await Task.Delay(400); WindowsScreensOff(); });
    }
}
