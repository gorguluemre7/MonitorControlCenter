using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using MonitorKontrol.Services;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace MonitorKontrol;

public partial class MainWindow : Window
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "MonitorControlCenter";
    const string OldRunName = "MonitorKontrol"; // eski sürümün açılış kaydı

    public sealed record MonitorItem(DdcMonitor Monitor, string Title, string Subtitle);

    static readonly byte[] MainCodes =
    {
        Vcp.Brightness, Vcp.Contrast, Vcp.Volume, Vcp.Sharpness, Vcp.ColorPreset,
        Vcp.RedGain, Vcp.GreenGain, Vcp.BlueGain, Vcp.DisplayMode, Vcp.InputSource,
    };

    readonly ArrangeService _arrange = new();
    readonly AutoModeService _auto = new();
    readonly PowerService _power = new();
    readonly HotkeyService _hotkeys;
    BrightnessToast? _toast;
    List<string> _hotkeyFailures = new();

    List<DdcMonitor> _monitors = new();
    DdcMonitor? _current;
    Dictionary<byte, (uint Current, uint Max)?> _values = new();
    bool _loadingValues;
    readonly Dictionary<byte, Slider> _sliders = new();
    CheckBox? _syncBox;
    string _page = "display";
    bool _suppress;          // programatik değişikliklerde monitöre yazma
    bool _exiting;
    bool _trayHintShown;
    Forms.NotifyIcon? _tray;

    public MainWindow()
    {
        InitializeComponent();

        var icoUri = new Uri("pack://application:,,,/Assets/app.ico");
        Icon = BitmapFrame.Create(icoUri);
        LogoImage.Source = new BitmapImage(new Uri("pack://application:,,,/Assets/app-256.png"));
        using (var icoStream = Application.GetResourceStream(icoUri).Stream)
            SetupTray(new Drawing.Icon(icoStream, Forms.SystemInformation.SmallIconSize));
        AutoStartBox.IsChecked = IsAutoStartEnabled();

        _hotkeys = new HotkeyService(this);
        _hotkeys.Pressed += OnHotkey;
        // Yeni sürümde eklenen kısayollar eski ayar dosyasında yok: varsayılanlarıyla ekle
        foreach (var (action, _) in HotkeyActions.All) AppSettings.Current.Hotkey(action);
        _hotkeyFailures = _hotkeys.Apply(AppSettings.Current.Hotkeys);

        _arrange.Start();
        _auto.Start();
        _power.Status += s => Dispatcher.BeginInvoke(() => SetStatus(s));
        _power.Start();
        Hub.BrightnessChanged += m => Dispatcher.BeginInvoke(() => OnExternalBrightness(m));
        MonitorPower.Changed += () => Dispatcher.BeginInvoke(OnPowerChanged);
        MonitorPower.RecoverDetachedDisplays();

        BuildNav();
        _ = LoadMonitorsAsync();
        StartPowerPolling();
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(OnDisplaySettingsChanged);
    }

    // ================================================================ menü

    void BuildNav()
    {
        void Header(string text)
        {
            Nav.Items.Add(new ListBoxItem
            {
                IsEnabled = false, Focusable = false, Padding = new Thickness(14, 14, 0, 4),
                Content = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Opacity = 0.6 },
            });
        }
        void Item(string glyph, string text, string key, string? sub = null)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(Ui.Icon(glyph, 16));
            var texts = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(new TextBlock { Text = text });
            if (sub != null) texts.Children.Add(new TextBlock { Text = sub, FontSize = 11, Opacity = 0.55 });
            sp.Children.Add(texts);
            Nav.Items.Add(new ListBoxItem { Content = sp, Tag = key, Padding = new Thickness(12, sub == null ? 9 : 6, 12, sub == null ? 9 : 6) });
        }

        _navBuilding = true;
        string keep = _page;
        Nav.Items.Clear();

        Header(_profile != null ? "MONİTÖR MENÜSÜ" : "MONİTÖR");
        if (_profile != null)
        {
            Item("", "Hızlı Ayarlar", "display", "Sık kullanılanlar");
            foreach (var cat in _profile.Categories) Item(cat.Glyph, cat.Title, "menu:" + cat.Id, cat.Osd);
            Item("", "Tüm kodlar (uzman)", "advanced");
        }
        else
        {
        Item("", "Görüntü", "display");
        Item("", "Renk", "color");
        Item("", "Giriş kaynağı", "input");
        Item("", "Gelişmiş", "advanced");
        }
        Header("ARAÇLAR");
        Item("", "Easy Arrange", "arrange");
        Item("", "Otomatik Mod", "auto");
        Item("", "Kısayol tuşları", "hotkeys");
        Item("", "Güç ve Zamanlayıcı", "power", "Aç / kapat, Power Nap");

        // Aynı sayfada kal; monitör türü değiştiyse karşılık gelen sayfaya geç
        string target = (_profile != null, keep) switch
        {
            (true, "color") => "menu:color",
            (true, "input") => "menu:input",
            (false, "menu:picture") => "display",
            (false, "menu:color") => "color",
            (false, "menu:input") => "input",
            (false, var k) when k.StartsWith("menu:") => "display",
            _ => keep,
        };
        var items = Nav.Items.OfType<ListBoxItem>().Where(i => i.Tag is string).ToList();
        Nav.SelectedItem = items.FirstOrDefault(i => (string)i.Tag == target) ?? items.First();
        _page = (string)((ListBoxItem)Nav.SelectedItem).Tag;
        _navBuilding = false;
    }

    void Nav_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_navBuilding) return;
        if (Nav.SelectedItem is ListBoxItem { Tag: string key })
        {
            _page = key;
            ShowPage();
        }
    }

    void ShowPage()
    {
        _sliders.Clear();
        _syncBox = null;
        PageScroll.ScrollToTop();

        var cat = _page.StartsWith("menu:") ? _profile?.Categories.FirstOrDefault(c => "menu:" + c.Id == _page) : null;
        if (cat != null)
        {
            PageTitle.Text = cat.Title;
            PageSubtitle.Text = $"{cat.Subtitle}   •   Monitör menüsünde: {cat.Osd}";
            PageHost.Content = MonitorPage(m => BuildMenuPage(m, cat))();
            return;
        }

        (string title, string sub, Func<UIElement> build) = _page switch
        {
            "display" => (_profile != null ? "Hızlı Ayarlar" : "Görüntü", "Parlaklık, kontrast, mod, ses ve keskinlik", MonitorPage(BuildDisplayPage)),
            "color" => ("Renk", "Renk sıcaklığı ve kırmızı / yeşil / mavi dengesi", MonitorPage(BuildColorPage)),
            "input" => ("Giriş kaynağı", "Monitörün hangi bağlantıdan görüntü alacağını seçin", MonitorPage(BuildInputPage)),
            "advanced" => (_profile != null ? "Tüm kodlar (uzman)" : "Gelişmiş", "Monitörün DDC/CI üzerinden açtığı tüm ham kodlar", MonitorPage(BuildAdvancedPage)),
            "arrange" => ("Easy Arrange", "Pencereleri hazır düzenlere yerleştirin", (Func<UIElement>)BuildArrangePage),
            "auto" => ("Otomatik Mod", "Uygulamaya göre görüntü modunu otomatik değiştirin", BuildAutoPage),
            "hotkeys" => ("Kısayol tuşları", "Programı açmadan klavyeden kontrol edin", BuildHotkeysPage),
            "power" => ("Güç ve Zamanlayıcı", "Monitörleri açıp kapatın, boşta parlaklığı düşürün, saate göre parlaklık ayarlayın", BuildPowerPage),
            _ => ("", "", () => new Grid()),
        };
        PageTitle.Text = title;
        PageSubtitle.Text = sub;
        PageHost.Content = build();
    }

    Func<UIElement> MonitorPage(Func<DdcMonitor, UIElement> build) => () =>
    {
        if (_current == null || _loadingValues)
        {
            var c = Ui.Card();
            c.Add(Ui.Hint(_loadingValues || _monitors.Count == 0 && RefreshButton.IsEnabled == false
                ? "Monitör okunuyor..."
                : "DDC/CI destekleyen monitör bulunamadı. Monitörün menüsünden DDC/CI seçeneğini açıp yenile butonuna basın."));
            return c;
        }
        if (MonitorPower.IsOff(_current)) return BuildOffCard(_current);
        return build(_current);
    };

    // ================================================================ monitörler

    bool _loadingMonitors;

    async Task LoadMonitorsAsync(string? preferKey = null)
    {
        if (_loadingMonitors) return; // aynı anda iki tarama bağlantı sızdırır
        _loadingMonitors = true;
        try { await LoadMonitorsCoreAsync(preferKey); }
        finally { _loadingMonitors = false; }
    }

    async Task LoadMonitorsCoreAsync(string? preferKey)
    {
        SetStatus("Monitörler aranıyor (DDC/CI)...");
        RefreshButton.IsEnabled = false;
        MonitorList.ItemsSource = null;
        _current = null;
        ShowPage();

        var old = _monitors;
        // Kapatılan monitörü bazı bağlantılarda (DisplayPort) Windows listeden çıkarır; yine de açılabilsin diye bağlantısını tut
        var ghosts = old.Where(MonitorPower.IsOff).ToList();
        _monitors = new();
        Hub.SetMonitors(new List<DdcMonitor>());
        foreach (var m in old) if (!ghosts.Contains(m)) m.Dispose();

        var found = await Task.Run(() =>
        {
            var list = DdcMonitor.EnumerateAll();
            // Az önce açılan monitör henüz uyanmadıysa DDC/CI'ye cevap vermez ve listeye girmez: bir kez daha uyandırıp tekrar tara
            var missing = MonitorPower.RecentlyWoken().Where(k => !list.Any(f => f.Key == k)).ToList();
            if (missing.Count > 0)
            {
                foreach (var k in missing) DdcMonitor.WakeDisplay(k, 4000);
                System.Threading.Thread.Sleep(1000);
                foreach (var extra in DdcMonitor.EnumerateAll())
                    if (list.Any(f => f.Key == extra.Key)) extra.Dispose(); else list.Add(extra);
            }
            foreach (var m in list) MonitorPower.Sync(m); // kapalı işaretli olup başka yoldan açılmış mı?
            return list;
        });
        foreach (var g in ghosts)
        {
            // Beklemedeki monitör taramaya cevap vermeyebilir: hâlâ bağlıysa listede tut, kablosu çekildiyse bırak
            if (found.Any(f => f.Key == g.Key) || !MonitorPower.IsTurnedOff(g) && !DisplayDetach.IsActive(g.PowerId)) g.Dispose();
            else found.Add(g);
        }
        // Masaüstündeki sırasıyla (soldan sağa) göster
        found = found.OrderBy(m => MonitorPower.IsOff(m) ? int.MaxValue : Hub.ScreenOf(m)?.Bounds.X ?? int.MaxValue).ToList(); // kapalının ekran adı başka monitöre geçmiş olabilir
        _monitors = found;
        Hub.SetMonitors(found);
        RefreshButton.IsEnabled = true;

        MonitorList.ItemsSource = found.Select(m => new MonitorItem(m, m.Name, CardSubtitle(m))).ToList();

        if (found.Count == 0)
        {
            _loadingValues = false;
            SetStatus("DDC/CI destekleyen monitör bulunamadı.");
            ShowPage();
            return;
        }
        // Açılışta ana ekrandaki monitörü seç
        int pick = found.FindIndex(m => Hub.ScreenOf(m)?.Primary == true);
        if (preferKey != null && found.FindIndex(m => m.Key == preferKey) is int keep and >= 0) pick = keep;
        MonitorList.SelectedIndex = pick >= 0 ? pick : 0;
    }

    async void MonitorList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_cardsRebuilding || MonitorList.SelectedItem is not MonitorItem item) return;
        var m = item.Monitor;
        _current = m;
        UpdatePowerButton();
        var profile = Profiles.For(m);
        if (profile != _profile) { _profile = profile; BuildNav(); }
        _loadingValues = true;
        ShowPage();
        SetStatus($"{m.Name} okunuyor...");

        // Kapalı monitörden ayar okunamaz: sadece "kapalı" kartını göster (yeniden bağlanmaya çalışma)
        if (MonitorPower.IsOff(m))
        {
            await Task.Run(() => MonitorPower.Sync(m));
            if (_current != m) return;
            if (MonitorPower.IsOff(m))
            {
                _values = new();
                _loadingValues = false;
                ShowPage();
                SetStatus($"{m.Name} kapalı");
                return;
            }
        }

        // Profil tanımlı monitörde Hızlı Ayarlar'ın kullandığı öğretilmiş kodlar da okunur
        var extra = new[] { "pm.mode", "pm.sharpness" }.Select(id => ProfileItem(m, id)?.Code).OfType<byte>().ToList();
        var values = await Task.Run(() => MainCodes
            .Where(c => m.Supports(c) || c == Vcp.Volume || c == Vcp.Sharpness)
            .Concat(extra).Distinct()
            .ToDictionary(c => c, c => m.Get(c)));
        if (_current != m) return;

        // Hiç cevap yoksa bağlantı eskimiş olabilir (monitör sinyali kesip yeniden bağlandı): bir kez yeniden bağlan
        if (!values.Values.Any(v => v != null) && !_reconnecting)
        {
            await ReconnectAsync($"{m.Name} cevap vermedi, yeniden bağlanılıyor...");
            return;
        }

        _values = values;
        if (values.TryGetValue(Vcp.Brightness, out var b) && b != null) Hub.NoteBrightness(m, b.Value.Current, b.Value.Max);
        _loadingValues = false;
        ShowPage();
        SetStatus(values.Values.Any(v => v != null)
            ? $"{m.Name} bağlı  •  DDC/CI"
            : $"{m.Name} cevap vermiyor. Monitör menüsünden DDC/CI açık olmalı.");
    }

    bool _reconnecting;
    System.Windows.Threading.DispatcherTimer? _displayChangeTimer;

    /// <summary>
    /// Monitörleri yeniden bulur; seçili monitörü ve açık sayfayı korur.
    /// Monitör sinyali kesip yeniden bağlandığında (ör. MPRT, en-boy oranı değişince) eski bağlantı geçersiz olur.
    /// </summary>
    async Task ReconnectAsync(string status)
    {
        if (_reconnecting) return;
        _reconnecting = true;
        try
        {
            string? key = _current?.Key;
            SetStatus(status);
            await Task.Delay(1500); // monitörün yeniden bağlanmasını bekle
            await LoadMonitorsAsync(key);
        }
        finally { _reconnecting = false; }
    }

    void OnDisplaySettingsChanged()
    {
        // Windows bu olayı art arda birkaç kez gönderebilir: son olaydan 2 sn sonra bir kez yeniden bağlan
        if (_displayChangeTimer == null)
        {
            _displayChangeTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _displayChangeTimer.Tick += async (_, _) =>
            {
                // Tarama sürüyorsa olayı yutma (liste eski kalır): zamanlayıcı çalışmaya devam eder, tarama bitince yeniden bakılır
                if (_loadingMonitors || _reconnecting) return;
                _displayChangeTimer!.Stop();
                await ReconnectAsync("Ekran bağlantısı değişti, monitörlere yeniden bağlanılıyor...");
            };
        }
        _displayChangeTimer.Stop();
        _displayChangeTimer.Start();
    }

    async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadMonitorsAsync();

    (uint Current, uint Max)? Val(byte code) => _values.TryGetValue(code, out var v) ? v : null;

    /// <summary>Profil tanımlı monitörde bir menü ayarının (öğretilenlerle birleşmiş) hali.</summary>
    static ResolvedItem? ProfileItem(DdcMonitor m, string id)
    {
        var def = Profiles.For(m)?.Categories.SelectMany(c => c.Items).FirstOrDefault(i => i.Id == id);
        return def == null ? null : Profiles.Resolve(AppSettings.Current.For(m.PnpId), def);
    }

    // ================================================================ sayfa: Görüntü

    UIElement BuildDisplayPage(DdcMonitor m)
    {
        var root = new StackPanel();

        var bc = Ui.Card("Parlaklık ve Kontrast");
        AddVcpSlider(bc, m, Vcp.Brightness, "Parlaklık", "");
        AddVcpSlider(bc, m, Vcp.Contrast, "Kontrast", "");
        if (_sliders.ContainsKey(Vcp.Brightness))
        {
            var quick = new WrapPanel { Margin = new Thickness(30, 8, 0, 0) };
            foreach (var pct in new[] { 0, 25, 50, 75, 100 })
            {
                var b = new Button { Content = $"%{pct}", Margin = new Thickness(0, 0, 8, 6), MinWidth = 60 };
                b.Click += (_, _) => { var s = _sliders[Vcp.Brightness]; s.Value = Math.Round(s.Maximum * pct / 100.0); };
                quick.Children.Add(b);
            }
            bc.Add(quick);
            if (_monitors.Count > 1)
                _syncBox = bc.Add(new CheckBox { Content = "Parlaklığı tüm monitörlere uygula", Margin = new Thickness(30, 4, 0, 0) });
        }
        if (Ui.Body(bc).Children.Count > 1) root.Children.Add(bc);

        var modes = OptionsFor(m, Vcp.DisplayMode, Vcp.DisplayModeNames);
        if (_profile != null)
        {
            // Monster: menüdeki mod adları (Standard, FPS, MOBA...) — öğretilenler
            var modeItem = ProfileItem(m, "pm.mode");
            modes = null;
            if (modeItem?.Code is byte mc0 && Val(mc0) is { } mv)
            {
                byte cur = (byte)(mv.Current & 0xFF);
                var opts = modeItem.Labels.Keys.Select(k => (byte)k).ToList();
                if (!opts.Contains(cur)) opts.Insert(0, cur);
                modes = (opts.Select(o => (o, modeItem.Label(o))).ToList(), cur);
            }
        }
        if (modes != null)
        {
            var mc = Ui.Card("Ön ayar modu", "Monitörün görüntü profilleri. Otomatik Mod sayfasından uygulamalara göre otomatik geçiş ayarlayabilirsiniz.");
            mc.Add(Ui.Tiles(modes.Value.Options, modes.Value.Current, v =>
            {
                m.SetQueued(Vcp.DisplayMode, v);
                _ = RefreshAfterAsync(m, Vcp.Brightness, Vcp.Contrast, Vcp.RedGain, Vcp.GreenGain, Vcp.BlueGain);
                return true;
            }, minWidth: 110));
            root.Children.Add(mc);
        }

        var oc = Ui.Card("Ses ve Keskinlik");
        // Monster'da keskinlik standart koddan (0x87) değil, öğretilen koddan gelir
        byte sharpCode = _profile == null ? Vcp.Sharpness : ProfileItem(m, "pm.sharpness")?.Code ?? 0;
        AddVcpSlider(oc, m, Vcp.Volume, "Ses", "");
        if (sharpCode != 0) AddVcpSlider(oc, m, sharpCode, "Keskinlik", "");
        if (Ui.Body(oc).Children.Count > 1) root.Children.Add(oc);

        return root;
    }

    // ================================================================ sayfa: Renk

    UIElement BuildColorPage(DdcMonitor m)
    {
        var root = new StackPanel();

        var presets = OptionsFor(m, Vcp.ColorPreset, Vcp.ColorPresetNames);
        if (presets != null)
        {
            var pc = Ui.Card("Renk sıcaklığı", "Düşük Kelvin daha sıcak (sarımsı), yüksek Kelvin daha soğuk (mavimsi) görüntü verir. RGB ayarları genelde \"Kullanıcı\" modunda etkilidir.");
            pc.Add(Ui.Tiles(presets.Value.Options, presets.Value.Current, v =>
            {
                m.SetQueued(Vcp.ColorPreset, v);
                _ = RefreshAfterAsync(m, Vcp.RedGain, Vcp.GreenGain, Vcp.BlueGain, Vcp.Brightness, Vcp.Contrast);
                return true;
            }, minWidth: 120));
            root.Children.Add(pc);
        }

        var rgb = Ui.Card("RGB kazancı");
        AddVcpSlider(rgb, m, Vcp.RedGain, "Kırmızı", null, Brushes.IndianRed);
        AddVcpSlider(rgb, m, Vcp.GreenGain, "Yeşil", null, Brushes.MediumSeaGreen);
        AddVcpSlider(rgb, m, Vcp.BlueGain, "Mavi", null, Brushes.CornflowerBlue);
        if (Ui.Body(rgb).Children.Count > 1)
        {
            var reset = new Button { Content = "RGB'yi ortala (50)", Margin = new Thickness(30, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            reset.Click += (_, _) =>
            {
                foreach (var c in new[] { Vcp.RedGain, Vcp.GreenGain, Vcp.BlueGain })
                    if (_sliders.TryGetValue(c, out var s)) s.Value = Math.Round(s.Maximum / 2);
            };
            rgb.Add(reset);
            root.Children.Add(rgb);
        }

        var more = Ui.Card();
        more.Add(Ui.Hint("Doygunluk, ton ve siyah seviyesi gibi ince ayarlar \"Gelişmiş\" sayfasında."));
        root.Children.Add(more);
        return root;
    }

    // ================================================================ sayfa: Giriş

    UIElement BuildInputPage(DdcMonitor m)
    {
        var root = new StackPanel();
        var inputs = OptionsFor(m, Vcp.InputSource, Vcp.InputNames);
        var card = Ui.Card("Giriş kaynakları", "Vurgulu olan şu anki giriş. Sinyal olmayan bir girişe geçerseniz bu monitörün ekranı kararır; geri dönmek için buradan tekrar seçebilir veya monitörün tuşunu kullanabilirsiniz.");
        if (inputs == null)
        {
            card.Add(Ui.Hint("Bu monitör giriş kaynağı değiştirmeyi desteklemiyor."));
        }
        else
        {
            card.Add(Ui.Tiles(inputs.Value.Options, inputs.Value.Current, v =>
            {
                var name = Vcp.NameOf(Vcp.InputNames, v);
                if (MessageBox.Show($"{m.Name} girişi \"{name}\" olarak değiştirilsin mi?", "Giriş kaynağı",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return false;
                m.SetQueued(Vcp.InputSource, v);
                _values[Vcp.InputSource] = (v, Val(Vcp.InputSource)?.Max ?? 0);
                return true;
            }, minWidth: 150, height: 86, glyph: ""));
        }
        root.Children.Add(card);
        return root;
    }

    // ================================================================ sayfa: Gelişmiş

    UIElement BuildAdvancedPage(DdcMonitor m)
    {
        var root = new StackPanel();

        var info = Ui.Card("Tüm ayarlar (deneysel)",
            "Monitörün cevap verdiği bütün kodlar burada. Bir kaydırıcıyı oynatıp monitörde neyin değiştiğine bakın, sonra soldaki kutuya bir isim yazın (ör. Overdrive); isim kaydedilir ve liste başına taşınır.");
        var buttons = new WrapPanel();
        var rescan = new Button { Content = "Yeniden tara", Margin = new Thickness(0, 0, 8, 0) };
        var reset = new Button { Content = "Fabrika ayarları" };
        buttons.Children.Add(rescan);
        buttons.Children.Add(reset);
        info.Add(buttons);
        root.Children.Add(info);

        var list = Ui.Card();
        var body = Ui.Body(list);
        root.Children.Add(list);

        rescan.Click += async (_, _) => await FillAdvancedAsync(m, body, rescan: true);
        reset.IsEnabled = m.Supports(Vcp.FactoryReset);
        reset.Click += async (_, _) =>
        {
            if (MessageBox.Show($"{m.Name} fabrika ayarlarına döndürülsün mü?", "Fabrika ayarları",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            await Task.Run(() => m.SetNow(Vcp.FactoryReset, 1));
            await Task.Delay(1500);
            MonitorList_SelectionChanged(this, null!);
        };

        _ = FillAdvancedAsync(m, body, rescan: false);
        return root;
    }

    async Task FillAdvancedAsync(DdcMonitor m, StackPanel body, bool rescan)
    {
        body.Children.Clear();
        var progress = new ProgressBar { Height = 4, Maximum = 255, Margin = new Thickness(0, 4, 0, 4) };
        body.Children.Add(progress);

        var ms = AppSettings.Current.For(m.PnpId);
        List<(byte Code, uint Current, uint Max)> rows;
        if (rescan || ms.Scan == null)
        {
            SetStatus("Tüm kodlar taranıyor (yaklaşık 20 sn, sadece okuma yapılır)...");
            var p = new Progress<int>(v => progress.Value = v);
            rows = await Task.Run(() => m.ScanAdjustable(p));
            ms.Scan = rows.Select(r => new ScannedCode { Code = r.Code, Max = r.Max }).ToList();
            AppSettings.Save();
        }
        else
        {
            SetStatus("Gelişmiş ayarlar okunuyor...");
            progress.IsIndeterminate = true;
            var cached = ms.Scan.ToList();
            rows = await Task.Run(() => cached
                .Select(sc => (sc.Code, v: m.Get(sc.Code)))
                .Where(x => x.v != null)
                .Select(x => (x.Code, Math.Min(x.v!.Value.Current, x.v.Value.Max), x.v.Value.Max))
                .ToList());
        }
        body.Children.Remove(progress);
        if (_current != m || _page != "advanced")
        {
            if (_current != null) SetStatus($"{_current.Name} bağlı  •  DDC/CI"); // eski "taranıyor" yazısı kalmasın
            return;
        }

        string NameFor(byte c) => ms.Names.TryGetValue(c.ToString("X2"), out var n) ? n : Vcp.KnownNames.GetValueOrDefault(c, "");
        foreach (var (code, cur, max) in rows.OrderBy(r => NameFor(r.Code) == "" ? 1 : 0).ThenBy(r => r.Code))
            body.Children.Add(AdvancedRow(m, code, cur, max, NameFor(code)));
        SetStatus($"{m.Name}: {rows.Count} gelişmiş ayar");
    }

    UIElement AdvancedRow(DdcMonitor m, byte code, uint cur, uint max, string name)
    {
        var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });

        var codeText = new TextBlock { Text = code.ToString("X2"), Opacity = 0.55, FontFamily = new FontFamily("Consolas"), VerticalAlignment = VerticalAlignment.Center };
        var nameBox = new TextBox { Text = name, Margin = new Thickness(0, 0, 12, 0), ToolTip = $"VCP 0x{code:X2} — isim verin", VerticalAlignment = VerticalAlignment.Center };
        nameBox.LostFocus += (_, _) =>
        {
            var names = AppSettings.Current.For(m.PnpId).Names;
            var key = code.ToString("X2");
            if (string.IsNullOrWhiteSpace(nameBox.Text)) names.Remove(key); else names[key] = nameBox.Text.Trim();
            AppSettings.Save();
        };
        nameBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) Keyboard.ClearFocus(); };

        var slider = new Slider
        {
            Minimum = 0, Maximum = max, Value = cur, IsSnapToTickEnabled = true, TickFrequency = 1, SmallChange = 1,
            LargeChange = Math.Max(1, max / 10), VerticalAlignment = VerticalAlignment.Center,
        };
        var valueText = new TextBlock { Text = cur.ToString(), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        slider.ValueChanged += (_, e) =>
        {
            uint v = (uint)Math.Round(e.NewValue);
            valueText.Text = v.ToString();
            if (!_suppress) m.SetQueued(code, v);
        };
        slider.PreviewMouseWheel += (_, e) =>
        {
            slider.Value = Math.Clamp(slider.Value + (e.Delta > 0 ? 1 : -1), 0, slider.Maximum);
            e.Handled = true;
        };

        Grid.SetColumn(nameBox, 1); Grid.SetColumn(slider, 2); Grid.SetColumn(valueText, 3);
        grid.Children.Add(codeText); grid.Children.Add(nameBox); grid.Children.Add(slider); grid.Children.Add(valueText);
        return grid;
    }

    // ================================================================ ortak yardımcılar

    void AddVcpSlider(Border card, DdcMonitor m, byte code, string label, string? glyph, Brush? dot = null)
    {
        if (Val(code) is not { Max: > 0 } v) return;
        uint max = v.Max;
        card.Add(Ui.SliderRow(label, glyph, 0, max, Math.Min(v.Current, max), val =>
        {
            _values[code] = (val, max);
            if (_suppress) return;
            m.SetQueued(code, val);
            if (code != Vcp.Brightness) return;
            Hub.NoteBrightness(m, val, max);
            if (_syncBox?.IsChecked == true)
            {
                double pct = val * 100.0 / max;
                foreach (var other in _monitors.Where(o => o != m))
                    _ = Task.Run(() => Hub.SetBrightnessPct(other, pct));
            }
        }, out var slider, dot: dot));
        _sliders[code] = slider;
    }

    /// <summary>Monitörün bir kod için bildirdiği seçenekler (yoksa null).</summary>
    (List<(byte Value, string Text)> Options, byte Current)? OptionsFor(DdcMonitor m, byte code, Dictionary<byte, string> names)
    {
        if (Val(code) is not { } v) return null;
        byte cur = (byte)(v.Current & 0xFF);
        var opts = m.ValuesFor(code).Distinct().ToList();
        if (opts.Count == 0) return null;
        if (!opts.Contains(cur)) opts.Insert(0, cur);
        return (opts.Select(o => (o, Vcp.NameOf(names, o))).ToList(), cur);
    }

    async Task RefreshAfterAsync(DdcMonitor m, params byte[] codes)
    {
        await Task.Delay(500);
        var wanted = codes.Where(_sliders.ContainsKey).ToArray();
        var fresh = await Task.Run(() => wanted.ToDictionary(c => c, c => m.Get(c)));
        if (_current != m) return;
        _suppress = true;
        foreach (var (code, v) in fresh)
            if (v != null && _sliders.TryGetValue(code, out var s)) s.Value = Math.Min(v.Value.Current, (uint)s.Maximum);
        _suppress = false;
    }

    void OnExternalBrightness(DdcMonitor m)
    {
        if (m != _current || !_sliders.TryGetValue(Vcp.Brightness, out var s)) return;
        var b = Hub.GetBrightness(m);
        if (b == null) return;
        _suppress = true;
        s.Value = Math.Min(b.Value.Cur, (uint)s.Maximum);
        _suppress = false;
    }

    void SetStatus(string s) => StatusText.Text = s;

    static string MonitorLabel(DdcMonitor m)
    {
        var s = Hub.ScreenOf(m);
        var pos = s == null ? "" : Hub.Position(s);
        return pos == "" ? m.Name : $"{m.Name} ({pos})";
    }

    // ================================================================ kısayollar

    void OnHotkey(string action)
    {
        switch (action)
        {
            case HotkeyActions.BrightUp:
            case HotkeyActions.BrightDown:
                int delta = action == HotkeyActions.BrightUp ? 10 : -10;
                Task.Run(() => Hub.AdjustAll(delta)).ContinueWith(t =>
                    Dispatcher.BeginInvoke(() => (_toast ??= new BrightnessToast()).ShowValue(t.Result)));
                break;
            case HotkeyActions.ToggleApp:
                if (IsVisible && IsActive) Hide(); else ShowFromTray();
                break;
            case HotkeyActions.ZoneNext: _arrange.MoveForeground(+1); break;
            case HotkeyActions.ZonePrev: _arrange.MoveForeground(-1); break;
            case HotkeyActions.PowerToggle:
                // Kapalı monitör varsa hepsini aç, yoksa hepsini kapat (kısayol bilerek basıldığı için onay sorulmaz)
                _ = SetAllPowerAsync(on: _monitors.Any(MonitorPower.IsOff), confirm: false);
                break;
        }
    }

    // ================================================================ Windows ile başlat

    static bool IsAutoStartEnabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (k == null) return false;
        // Eski sürümün açılış kaydı varsa yeni ada ve bu exe'nin yoluna taşı
        if (k.GetValue(OldRunName) != null)
        {
            k.DeleteValue(OldRunName, throwOnMissingValue: false);
            k.SetValue(RunName, $"\"{Environment.ProcessPath}\" --tray");
        }
        return k.GetValue(RunName) != null;
    }

    void AutoStart_Click(object sender, RoutedEventArgs e)
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
        if (AutoStartBox.IsChecked == true) k.SetValue(RunName, $"\"{Environment.ProcessPath}\" --tray");
        else k.DeleteValue(RunName, throwOnMissingValue: false);
    }

    // ================================================================ sistem tepsisi

    void SetupTray(Drawing.Icon icon)
    {
        _tray = new Forms.NotifyIcon { Icon = icon, Text = "Monitor Control Center", Visible = true };
        _tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) ShowFromTray(); };
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Aç", null, (_, _) => ShowFromTray());
        menu.Items.Add(new Forms.ToolStripSeparator());
        var bright = new Forms.ToolStripMenuItem("Parlaklık (tüm monitörler)");
        foreach (var pct in new[] { 0, 25, 50, 75, 100 })
            bright.DropDownItems.Add($"%{pct}", null, (_, _) => Task.Run(() => Hub.SetAllPct(pct)));
        menu.Items.Add(bright);
        var power = new Forms.ToolStripMenuItem("Monitör gücü");
        power.DropDownItems.Add("..."); // alt menü oku görünsün; içerik menü açılırken kurulur
        menu.Opening += (_, _) => BuildTrayPowerMenu(power);
        menu.Items.Add(power);
        var arrange = new Forms.ToolStripMenuItem("Easy Arrange etkin") { CheckOnClick = true };
        menu.Opening += (_, _) => arrange.Checked = AppSettings.Current.ArrangeEnabled;
        arrange.Click += (_, _) => { AppSettings.Current.ArrangeEnabled = arrange.Checked; AppSettings.Save(); };
        menu.Items.Add(arrange);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Çıkış", null, (_, _) => ExitApp());
        _tray.ContextMenuStrip = menu;
    }

    void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (_current != null && _sliders.Count > 0) _ = RefreshAfterAsync(_current, _sliders.Keys.ToArray());
    }

    void ExitApp()
    {
        _exiting = true;
        _hotkeys.Dispose();
        _arrange.Dispose();
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        MonitorPower.RestoreAll(_monitors); // sinyali kesilen ekranlar masaüstüne geri dönsün
        foreach (var m in _monitors) m.Dispose();
        Application.Current.Shutdown();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState == WindowState.Minimized) Hide();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exiting)
        {
            e.Cancel = true;
            Hide();
            if (!_trayHintShown && _tray != null)
            {
                _trayHintShown = true;
                _tray.ShowBalloonTip(2500, "Monitor Control Center", "Uygulama sistem tepsisinde çalışmaya devam ediyor. Kapatmak için simgeye sağ tıklayıp Çıkış'ı seçin.", Forms.ToolTipIcon.Info);
            }
        }
        base.OnClosing(e);
    }
}
