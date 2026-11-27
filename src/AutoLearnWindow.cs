using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MonitorKontrol;

/// <summary>
/// Hızlı eşleştirme: ayarları sırayla gösterir, kullanıcı monitör menüsünden değiştirdikçe
/// değişen kodu kendisi algılayıp bir sonrakine geçer. Programda butona basmak gerekmez.
/// </summary>
public sealed class AutoLearnWindow : Window
{
    DdcMonitor _m;
    readonly List<DdcMonitor> _owned = new();
    readonly MonitorSettings _ms;
    readonly List<(MenuItemDef Def, string CategoryOsd)> _queue;
    readonly HashSet<byte> _mapped;
    readonly StackPanel _body = new();
    bool _skip, _stop;
    readonly List<string> _found = new(), _skipped = new();

    public AutoLearnWindow(Window owner, DdcMonitor m, MonitorSettings ms, List<(MenuItemDef, string)> queue, HashSet<byte> mappedCodes)
    {
        _m = m; _ms = ms; _queue = queue; _mapped = mappedCodes;
        Owner = owner;
        Title = "Hızlı eşleştirme";
        Width = 600;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true; // monitör menüsüyle uğraşırken pencere önde kalsın
        Content = new Border { Padding = new Thickness(28, 22, 28, 22), Child = _body };
        Loaded += async (_, _) => await RunAsync();
        Closing += (_, _) => _stop = true;
    }

    void Show(params UIElement[] items)
    {
        _body.Children.Clear();
        foreach (var i in items) _body.Children.Add(i);
    }

    static TextBlock T(string s, double size = 14, bool bold = false, double opacity = 1, double bottom = 8) => new()
    {
        Text = s, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Opacity = opacity,
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, bottom),
    };

    static Button B(string s, Action a, bool accent = false)
    {
        var b = new Button { Content = s, Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 0, 8, 0) };
        if (accent && Application.Current.TryFindResource("AccentButtonStyle") is Style st) b.Style = st;
        b.Click += (_, _) => a();
        return b;
    }

    async Task RunAsync()
    {
        var bar = new ProgressBar { Height = 4, IsIndeterminate = true };
        if (_ms.Responsive == null)
        {
            bar.IsIndeterminate = false; bar.Maximum = 255;
            Show(T("Hazırlanıyor", 20, true), T("İlk kullanım: monitörün kodları taranıyor (yaklaşık 20 saniye, sadece okuma)."), bar);
            var p = new Progress<int>(v => bar.Value = v);
            _ms.Responsive = await Task.Run(() => _m.FindResponsive(p));
            AppSettings.Save();
        }
        else Show(T("Hazırlanıyor", 20, true), T("Monitörün şu anki değerleri okunuyor..."), bar);

        var cand = _ms.Responsive.Where(c => !LearnWindow.Volatile.Contains(c) && !_mapped.Contains(c)).ToList();
        var baseline = await Task.Run(() => _m.ReadMany(cand));

        for (int i = 0; i < _queue.Count && !_stop; i++)
        {
            var (d, catOsd) = _queue[i];
            _skip = false;
            ShowItem(d, catOsd, i);

            while (!_stop && !_skip)
            {
                var now = await Task.Run(() => _m.ReadMany(cand.Append((byte)0x52)));
                if (_stop || _skip) break;
                if (now.Count == 0)
                {
                    // Monitör sinyali kesip yeniden bağlandı (ör. MPRT değişince): yeni bağlantı al
                    await ReacquireAsync();
                    continue;
                }
                var changed = cand.Where(c => baseline.ContainsKey(c) && now.ContainsKey(c) && now[c].Cur != baseline[c].Cur).ToList();
                if (changed.Count > 0)
                {
                    // MCCS 0x52: monitör menüden en son değiştirilen kodu bildirir
                    byte? hint = now.TryGetValue(0x52, out var ac) ? (byte)(ac.Cur & 0xFF) : null;
                    byte code = hint is byte h && changed.Contains(h) ? h : changed[0];
                    uint oldV = baseline[code].Cur, newV = now[code].Cur, max = now[code].Max;

                    var learned = new LearnedItem { Code = code };
                    if (max <= 30 && d.Seen != null)
                    {
                        learned.Labels[oldV.ToString()] = d.Seen;
                        // Açık/Kapalı gibi iki seçenekli ayarda yeni değerin adı belli
                        if (d.Options is { Length: 2 } o && o.FirstOrDefault(x => x != d.Seen) is string other)
                            learned.Labels[newV.ToString()] = other;
                    }
                    _ms.Learned[d.Id] = learned;
                    AppSettings.Save();
                    _found.Add(d.Osd);

                    cand.Remove(code); // aynı ayara tekrar basılırsa sonraki ayara yazılmasın
                    foreach (var (c, v) in now) baseline[c] = v;

                    // Yanlış tuşa basıldıysa geri alma şansı
                    bool undo = false, next = false;
                    var undoBtn = B("Yanlış oldu, geri al", () => undo = true);
                    var nextBtn = B("Doğru, devam", () => next = true, accent: true);
                    var row = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
                    row.Children.Add(nextBtn);
                    row.Children.Add(undoBtn);
                    var countdown = T("", 12.5, opacity: 0.7);
                    Show(T("✓  Bulundu", 22, true), T($"{d.Osd}  →  kod 0x{code:X2}  (değer {oldV} → {newV})", 16), countdown, row);
                    for (int t = 30; t > 0 && !undo && !next && !_stop; t--)
                    {
                        countdown.Text = $"Yanlış ayara bastıysanız geri alın. {(t + 9) / 10} sn içinde sonrakine geçilecek...";
                        await Task.Delay(100);
                    }
                    if (undo)
                    {
                        _ms.Learned.Remove(d.Id);
                        AppSettings.Save();
                        _found.Remove(d.Osd);
                        cand.Add(code);
                        Show(T("Geri alındı", 22, true), T("Monitörde değiştirdiğiniz ayarı eski değerine getirmeniz gerekmez. Aynı ayar tekrar sorulacak.", 14),
                             new ProgressBar { Height = 3, IsIndeterminate = true });
                        await Task.Delay(1200);
                        baseline = await Task.Run(() => _m.ReadMany(cand));
                        i--; // aynı ayarı tekrar sor
                    }
                    break;
                }
                await Task.Delay(200);
            }

            if (_skip && !_stop)
            {
                _ms.Learned[d.Id] = new LearnedItem { Unsupported = true };
                AppSettings.Save();
                _skipped.Add(d.Osd);
                baseline = await Task.Run(() => _m.ReadMany(cand));
            }
        }

        if (!IsLoaded) return;
        var summary = new List<UIElement>
        {
            T("Bitti", 22, true),
            T($"{_found.Count} ayar eşleşti" + (_skipped.Count > 0 ? $", {_skipped.Count} ayar DDC/CI ile kontrol edilemiyor." : ".")),
        };
        if (_found.Count > 0) summary.Add(T("Eşleşenler: " + string.Join(", ", _found), 13, opacity: 0.8));
        if (_skipped.Count > 0) summary.Add(T("Atlananlar: " + string.Join(", ", _skipped), 13, opacity: 0.8));
        summary.Add(T("Seçenek adları (ör. Over Drive: Normal / Fast) ayar sayfalarında ⋯ menüsünden düzenlenebilir.", 12.5, opacity: 0.7));
        var w = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        w.Children.Add(B("Kapat", () => DialogResult = true, accent: true));
        summary.Add(w);
        Show(summary.ToArray());
    }

    async Task ReacquireAsync()
    {
        await Task.Delay(1500);
        string key = _m.Key;
        var all = await Task.Run(DdcMonitor.EnumerateAll);
        var fresh = all.FirstOrDefault(x => x.Key == key);
        foreach (var x in all) if (x != fresh) x.Dispose();
        if (fresh != null)
        {
            _m = fresh;
            _owned.Add(fresh);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        foreach (var x in _owned) x.Dispose();
    }

    void ShowItem(MenuItemDef d, string catOsd, int index)
    {
        var progress = new ProgressBar { Height = 6, Maximum = _queue.Count, Value = index, Margin = new Thickness(0, 0, 0, 6) };
        var waiting = new ProgressBar { Height = 3, IsIndeterminate = true, Margin = new Thickness(0, 14, 0, 4) };

        var crumb = T($"Monitör menüsü  ›  {catOsd}", 13, opacity: 0.7, bottom: 2);
        var name = T(d.Osd, 30, true, bottom: 4);
        name.Foreground = Application.Current.TryFindResource("AccentTextFillColorPrimaryBrush") as Brush ?? name.Foreground;
        var tr = string.Equals(d.Osd, d.Name, StringComparison.OrdinalIgnoreCase) ? null : T(d.Name, 14, opacity: 0.7);

        var items = new List<UIElement>
        {
            progress,
            T($"{index + 1} / {_queue.Count}", 12, opacity: 0.6, bottom: 14),
            T("Şimdi monitörün tuşuyla şu ayarı bir kademe değiştirin:", 14),
            crumb, name,
        };
        if (tr != null) items.Add(tr);
        items.Add(waiting);
        items.Add(T("Değişiklik bekleniyor... Algılanınca otomatik olarak sonrakine geçilir.", 12.5, opacity: 0.7));
        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(B("Bu ayar değişmiyor / yok  →  Atla", () => _skip = true));
        buttons.Children.Add(B("Bitir", () => { _stop = true; DialogResult = true; }));
        items.Add(buttons);
        Show(items.ToArray());
    }
}
