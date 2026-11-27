using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MonitorKontrol.Services;
using Forms = System.Windows.Forms;

namespace MonitorKontrol;

public partial class MainWindow
{
    sealed record Option<T>(T Value, string Text) { public override string ToString() => Text; }

    // ================================================================ Easy Arrange

    UIElement BuildArrangePage()
    {
        var root = new StackPanel();
        var s = AppSettings.Current;

        var intro = Ui.Card("Nasıl kullanılır?",
            "Bir pencereyi başlık çubuğundan sürüklerken Shift tuşuna basılı tutun: seçtiğiniz düzenin bölgeleri ekranda belirir, " +
            "pencereyi bıraktığınız bölgeye yerleşir. Kısayol tuşlarıyla (varsayılan Ctrl+Alt+← / →) etkin pencereyi bölgeler arasında da gezdirebilirsiniz.");
        var enabled = intro.Add(new CheckBox { Content = "Easy Arrange etkin", IsChecked = s.ArrangeEnabled });
        enabled.Click += (_, _) => { s.ArrangeEnabled = enabled.IsChecked == true; AppSettings.Save(); };
        root.Children.Add(intro);

        foreach (var screen in Forms.Screen.AllScreens.OrderBy(x => x.Bounds.X))
        {
            var key = Hub.ScreenKey(screen);
            var card = Ui.Card(Hub.ScreenName(screen), Hub.Describe(screen));
            var wrap = card.Add(new WrapPanel());
            var buttons = new List<ToggleButton>();
            string cur = Layouts.For(screen).Id;
            foreach (var layout in Layouts.All)
            {
                var tb = new ToggleButton { Content = LayoutPreview(layout), Padding = new Thickness(10, 10, 10, 8), Margin = new Thickness(0, 0, 10, 10), IsChecked = layout.Id == cur };
                tb.Click += (_, _) =>
                {
                    s.Layouts[key] = layout.Id;
                    AppSettings.Save();
                    foreach (var b in buttons) b.IsChecked = b == tb;
                };
                buttons.Add(tb);
                wrap.Children.Add(tb);
            }
            root.Children.Add(card);
        }
        return root;
    }

    static UIElement LayoutPreview(ArrangeLayout layout)
    {
        const double W = 112, H = 63;
        var sp = new StackPanel();
        var canvas = new Canvas { Width = W, Height = H };
        var frame = new Border { Width = W, Height = H, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1) };
        frame.SetResourceReference(Border.BorderBrushProperty, "ControlStrongStrokeColorDefaultBrush");
        canvas.Children.Add(frame);
        if (layout.Zones.Length == 0)
        {
            var t = Ui.Icon("", 20);
            Canvas.SetLeft(t, W / 2 - 10); Canvas.SetTop(t, H / 2 - 12);
            canvas.Children.Add(t);
        }
        foreach (var z in layout.Zones)
        {
            var r = new Border { Width = z.W * W - 6, Height = z.H * H - 6, CornerRadius = new CornerRadius(3), Opacity = 0.85 };
            r.SetResourceReference(Border.BackgroundProperty, "AccentFillColorDefaultBrush");
            Canvas.SetLeft(r, z.X * W + 3); Canvas.SetTop(r, z.Y * H + 3);
            canvas.Children.Add(r);
        }
        sp.Children.Add(canvas);
        sp.Children.Add(new TextBlock { Text = layout.Name, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });
        return sp;
    }

    // ================================================================ Otomatik Mod

    UIElement BuildAutoPage()
    {
        var root = new StackPanel();
        var cfg = AppSettings.Current.AutoMode;

        var top = Ui.Card("Otomatik Mod",
            "Listedeki bir uygulama öne geldiğinde monitör seçtiğiniz ön ayar moduna geçer; başka bir uygulamaya geçince önceki moda döner.");
        var enabled = top.Add(new CheckBox { Content = "Otomatik Mod etkin", IsChecked = cfg.Enabled });
        enabled.Click += (_, _) => { cfg.Enabled = enabled.IsChecked == true; AppSettings.Save(); };
        var fg = top.Add(Ui.Hint(""));
        fg.Margin = new Thickness(0, 8, 0, 0);
        void ShowFg(string? p) => fg.Text = "Şu an öndeki uygulama: " + (p ?? "—");
        ShowFg(_auto.Foreground);
        Action<string?> handler = p => Dispatcher.BeginInvoke(() => ShowFg(p));
        _auto.ForegroundChanged += handler;
        fg.Unloaded += (_, _) => _auto.ForegroundChanged -= handler;
        root.Children.Add(top);

        // Seçenekler
        var monitorOpts = new List<Option<string>> { new("*", "Tüm monitörler") };
        monitorOpts.AddRange(_monitors.Select(m => new Option<string>(m.Key, MonitorLabel(m))));
        // Monster gibi profil tanımlı monitörde öğretilen mod adları (Standard, FPS, MOBA...) öncelikli
        var profiled = _monitors.FirstOrDefault(x => Profiles.For(x) != null);
        var learnedModes = new List<byte>();
        if (profiled != null)
        {
            var modeDef = Profiles.For(profiled)!.Categories.SelectMany(c => c.Items).First(i => i.Id == "pm.mode");
            learnedModes = Profiles.Resolve(AppSettings.Current.For(profiled.PnpId), modeDef).Labels.Keys.Select(k => (byte)k).ToList();
        }
        var modeValues = learnedModes.Concat(_monitors.SelectMany(m => m.ValuesFor(Vcp.DisplayMode))).Distinct().OrderBy(x => x).ToList();
        if (modeValues.Count == 0) modeValues = Vcp.DisplayModeNames.Keys.ToList();
        var modeOpts = modeValues.Select(v => new Option<byte>(v, Profiles.ModeName(profiled, v))).ToList();

        // Kurallar
        var rulesCard = Ui.Card("Kurallar");
        var list = rulesCard.Add(new StackPanel());
        void Render()
        {
            list.Children.Clear();
            if (cfg.Rules.Count == 0) list.Children.Add(Ui.Hint("Henüz kural yok. Aşağıdan ekleyin."));
            foreach (var r in cfg.Rules.ToList())
            {
                var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var proc = new TextBlock { Text = r.Process, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                var mon = Ui.Hint(monitorOpts.FirstOrDefault(o => o.Value == r.Pnp)?.Text ?? r.Pnp);
                mon.VerticalAlignment = VerticalAlignment.Center;
                var mode = new TextBlock { Text = "→ " + Profiles.ModeName(profiled, r.Mode), VerticalAlignment = VerticalAlignment.Center };
                var del = Ui.IconButton("", "Kuralı sil", (_, _) => { cfg.Rules.Remove(r); AppSettings.Save(); Render(); });
                Grid.SetColumn(proc, 1); Grid.SetColumn(mon, 2); Grid.SetColumn(mode, 3); Grid.SetColumn(del, 4);
                g.Children.Add(Ui.Icon("")); g.Children.Add(proc); g.Children.Add(mon); g.Children.Add(mode); g.Children.Add(del);
                list.Children.Add(g);
            }
        }
        Render();
        root.Children.Add(rulesCard);

        // Kural ekle
        var add = Ui.Card("Kural ekle", "Uygulamayı açık pencerelerden seçin veya .exe dosyasını gösterin.");
        var procBox = new ComboBox { IsEditable = true, ItemsSource = RunningApps() };
        var browse = new Button { Content = "Gözat...", Margin = new Thickness(8, 0, 0, 0) };
        browse.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Uygulamalar (*.exe)|*.exe" };
            if (dlg.ShowDialog(this) == true) procBox.Text = Path.GetFileName(dlg.FileName).ToLowerInvariant();
        };
        var procRow = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        procRow.Children.Add(browse);
        procRow.Children.Add(procBox);
        add.Add(Ui.Row("Uygulama", procRow));
        var monBox = add.Add(Ui.Row("Monitör", new ComboBox { ItemsSource = monitorOpts, SelectedIndex = 0 })).Children.OfType<ComboBox>().First();
        var modeBox = add.Add(Ui.Row("Ön ayar modu", new ComboBox { ItemsSource = modeOpts, SelectedIndex = modeOpts.FindIndex(o => o.Value == 0x05) is var i and >= 0 ? i : 0 })).Children.OfType<ComboBox>().First();
        var addBtn = new Button { Content = "Kural ekle", Margin = new Thickness(150, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        addBtn.Click += (_, _) =>
        {
            var name = procBox.Text.Trim().ToLowerInvariant();
            if (name.Length == 0) return;
            if (!name.EndsWith(".exe")) name += ".exe";
            var pnp = ((Option<string>)monBox.SelectedItem).Value;
            cfg.Rules.RemoveAll(r => r.Process == name && r.Pnp == pnp);
            cfg.Rules.Add(new AutoRule { Process = name, Pnp = pnp, Mode = ((Option<byte>)modeBox.SelectedItem).Value });
            AppSettings.Save();
            procBox.Text = "";
            Render();
        };
        add.Add(addBtn);
        root.Children.Add(add);
        return root;
    }

    static List<string> RunningApps()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try { if (p.MainWindowHandle != IntPtr.Zero && p.ProcessName != "MonitorControlCenter") names.Add((p.ProcessName + ".exe").ToLowerInvariant()); }
            catch { }
            finally { p.Dispose(); }
        }
        return names.ToList();
    }

    // ================================================================ Kısayol tuşları

    UIElement BuildHotkeysPage()
    {
        var root = new StackPanel();
        var s = AppSettings.Current;
        var card = Ui.Card("Kısayollar", "Değiştirmek için kutuya tıklayıp yeni tuş birleşimine basın (en az bir Ctrl / Alt / Shift / Win ile). Silmek için Backspace.");
        var warnings = new Dictionary<string, TextBlock>();

        void Apply()
        {
            _hotkeyFailures = _hotkeys.Apply(s.Hotkeys);
            foreach (var (action, w) in warnings) w.Visibility = _hotkeyFailures.Contains(action) ? Visibility.Visible : Visibility.Collapsed;
        }

        foreach (var (action, label) in HotkeyActions.All)
        {
            var h = s.Hotkey(action);
            var g = new Grid { Margin = new Thickness(0, 5, 0, 5) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });

            var labelPanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            labelPanel.Children.Add(new TextBlock { Text = label });
            var warn = new TextBlock { Text = "Bu kısayol başka bir program tarafından kullanılıyor", FontSize = 11.5, Foreground = Brushes.OrangeRed, Visibility = Visibility.Collapsed };
            labelPanel.Children.Add(warn);
            warnings[action] = warn;

            var box = new TextBox { Text = HotkeyService.Format(h.Mods, h.Vk), IsReadOnly = true, IsReadOnlyCaretVisible = false, TextAlignment = TextAlignment.Center, Cursor = Cursors.Hand };
            box.PreviewKeyDown += (_, e) =>
            {
                e.Handled = true;
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.Tab) return;
                var mk = Keyboard.Modifiers;
                if (key is Key.Back or Key.Delete && mk == ModifierKeys.None) { h.Vk = 0; h.Mods = 0; }
                else
                {
                    uint mods = (mk.HasFlag(ModifierKeys.Alt) ? 1u : 0) | (mk.HasFlag(ModifierKeys.Control) ? 2u : 0) |
                                (mk.HasFlag(ModifierKeys.Shift) ? 4u : 0) | (mk.HasFlag(ModifierKeys.Windows) ? 8u : 0);
                    if (mods == 0) return;
                    h.Mods = mods;
                    h.Vk = (uint)KeyInterop.VirtualKeyFromKey(key);
                }
                box.Text = HotkeyService.Format(h.Mods, h.Vk);
                AppSettings.Save();
                Apply();
            };
            var en = new CheckBox { IsChecked = h.Enabled, Content = "Açık", Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            en.Click += (_, _) => { h.Enabled = en.IsChecked == true; AppSettings.Save(); Apply(); };

            Grid.SetColumn(box, 1); Grid.SetColumn(en, 2);
            g.Children.Add(labelPanel); g.Children.Add(box); g.Children.Add(en);
            card.Add(g);
        }

        var reset = new Button { Content = "Varsayılanlara dön", Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        reset.Click += (_, _) => { s.Hotkeys = HotkeyActions.Defaults(); AppSettings.Save(); _hotkeyFailures = _hotkeys.Apply(s.Hotkeys); ShowPage(); };
        card.Add(reset);
        root.Children.Add(card);

        foreach (var (action, w) in warnings) w.Visibility = _hotkeyFailures.Contains(action) ? Visibility.Visible : Visibility.Collapsed;
        return root;
    }

    // ================================================================ Power Nap ve Zamanlayıcı

    UIElement BuildPowerPage()
    {
        var root = new StackPanel();
        var p = AppSettings.Current.Power;
        root.Children.Add(BuildMonitorPowerCard());

        var nap = Ui.Card("Power Nap", "Bilgisayarı belirli bir süre kullanmadığınızda tüm monitörlerin parlaklığını düşürür; fareye veya klavyeye dokununca eski parlaklığa döner.");
        var napOn = nap.Add(new CheckBox { Content = "Power Nap etkin", IsChecked = p.NapEnabled, Margin = new Thickness(0, 0, 0, 6) });
        napOn.Click += (_, _) => { p.NapEnabled = napOn.IsChecked == true; AppSettings.Save(); };
        nap.Add(Ui.SliderRow("Bekleme süresi", "", 1, 60, p.NapMinutes, v => { p.NapMinutes = (int)v; AppSettings.Save(); }, out _, v => $"{v} dk"));
        nap.Add(Ui.SliderRow("Uyku parlaklığı", "", 0, 100, p.NapBrightness, v => { p.NapBrightness = (int)v; AppSettings.Save(); }, out _, v => $"%{v}"));
        var video = nap.Add(new CheckBox { Content = "Video oynatılırken parlaklığı düşürme", IsChecked = p.NapSkipWhenVideo, Margin = new Thickness(30, 6, 0, 0) });
        video.Click += (_, _) => { p.NapSkipWhenVideo = video.IsChecked == true; AppSettings.Save(); };
        root.Children.Add(nap);

        var sch = Ui.Card("Parlaklık zamanlayıcısı", "Gündüz ve gece için ayrı parlaklık belirleyin; belirlediğiniz saatlerde tüm monitörler otomatik ayarlanır.");
        var schOn = sch.Add(new CheckBox { Content = "Zamanlayıcı etkin", IsChecked = p.ScheduleEnabled, Margin = new Thickness(0, 0, 0, 6) });
        var now = sch.Add(Ui.Hint(""));
        void UpdateNow() => now.Text = p.ScheduleEnabled ? (PowerService.IsDay(p, DateTime.Now.TimeOfDay) ? "Şu an gündüz dönemi" : "Şu an gece dönemi") : "";
        schOn.Click += (_, _) => { p.ScheduleEnabled = schOn.IsChecked == true; AppSettings.Save(); UpdateNow(); _power.Recheck(); };

        void PeriodRow(string label, string glyph, Func<string> getTime, Action<string> setTime, Func<int> getPct, Action<int> setPct)
        {
            var g = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var lbl = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            var time = new TextBox { Text = getTime(), Width = 70, HorizontalAlignment = HorizontalAlignment.Left, TextAlignment = TextAlignment.Center, ToolTip = "Başlangıç saati (SS:dd)" };
            time.LostFocus += (_, _) =>
            {
                if (TimeSpan.TryParse(time.Text, out var t) && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1))
                {
                    setTime(t.ToString(@"hh\:mm"));
                    time.Text = getTime();
                    AppSettings.Save(); UpdateNow(); _power.Recheck();
                }
                else time.Text = getTime();
            };
            time.KeyDown += (_, e) => { if (e.Key == Key.Enter) Keyboard.ClearFocus(); };
            var slider = Ui.SliderRow("", null, 0, 100, getPct(), v => { setPct((int)v); AppSettings.Save(); _power.Recheck(); }, out _, v => $"%{v}", labelWidth: 0);
            slider.Margin = new Thickness(0);
            g.Children.Add(Ui.Icon(glyph));
            Grid.SetColumn(lbl, 1); Grid.SetColumn(time, 2); Grid.SetColumn(slider, 3);
            g.Children.Add(lbl); g.Children.Add(time); g.Children.Add(slider);
            sch.Add(g);
        }
        PeriodRow("Gündüz", "", () => p.DayTime, v => p.DayTime = v, () => p.DayBrightness, v => p.DayBrightness = v);
        PeriodRow("Gece", "", () => p.NightTime, v => p.NightTime = v, () => p.NightBrightness, v => p.NightBrightness = v);
        UpdateNow();
        root.Children.Add(sch);
        return root;
    }
}
