using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace MonitorKontrol;

/// <summary>
/// "Öğret" sihirbazı: tüm kodların anlık görüntüsünü alır, kullanıcı monitör menüsünden
/// bir ayarı değiştirir, tekrar okuyup hangi kodun değiştiğini bulur.
/// </summary>
public sealed class LearnWindow : Window
{
    // Kendi kendine değişen veya bilgi amaçlı kodlar (karşılaştırmaya katılmaz)
    internal static readonly HashSet<byte> Volatile =new() { 0x02, 0x0B, 0x0C, 0x52, 0xAC, 0xAE, 0xC0, 0xC6, 0xC8, 0xC9, 0xDF, 0xFA, 0xFD, 0xFF };

    readonly DdcMonitor _m;
    readonly MonitorSettings _ms;
    readonly string _osd;
    readonly string[]? _options;
    readonly Dictionary<int, string> _known;
    readonly StackPanel _body = new();
    List<byte> _codes = new();
    Dictionary<byte, (uint Cur, uint Max)> _before = new();

    public byte? ResultCode { get; private set; }
    public uint ResultMax { get; private set; }
    public Dictionary<int, string> ResultLabels { get; } = new();
    public bool MarkedUnsupported { get; private set; }

    public LearnWindow(Window owner, DdcMonitor m, MonitorSettings ms, string name, string osd, string[]? options, Dictionary<int, string> known)
    {
        _m = m; _ms = ms; _osd = osd; _options = options; _known = known;
        Owner = owner;
        Title = $"Öğret: {name}";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Content = new Border { Padding = new Thickness(24, 20, 24, 20), Child = _body };
        Loaded += async (_, _) => await SnapshotAsync();
    }

    // ---------------------------------------------------------------- küçük yardımcılar

    void Show(params UIElement[] items)
    {
        _body.Children.Clear();
        foreach (var i in items) _body.Children.Add(i);
    }

    static TextBlock Heading(string s) => new() { Text = s, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
    static TextBlock Text(string s) => new() { Text = s, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10), LineHeight = 22 };

    static Button Btn(string text, bool accent, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 0, 8, 0) };
        if (accent && Application.Current.TryFindResource("AccentButtonStyle") is Style st) b.Style = st;
        b.Click += (_, _) => click();
        return b;
    }

    static WrapPanel Buttons(params Button[] bs)
    {
        var w = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var b in bs) w.Children.Add(b);
        return w;
    }

    // ---------------------------------------------------------------- adımlar

    async Task SnapshotAsync()
    {
        var bar = new ProgressBar { Height = 4, IsIndeterminate = true, Margin = new Thickness(0, 6, 0, 0) };
        if (_ms.Responsive == null)
        {
            bar.IsIndeterminate = false;
            bar.Maximum = 255;
            Show(Heading("Hazırlanıyor"), Text("İlk kullanım: monitörün cevap verdiği kodlar taranıyor (yaklaşık 20 saniye, sadece okuma yapılır)."), bar);
            var p = new Progress<int>(v => bar.Value = v);
            _ms.Responsive = await Task.Run(() => _m.FindResponsive(p));
            AppSettings.Save();
            bar.IsIndeterminate = true;
        }
        Show(Heading("Hazırlanıyor"), Text("Monitörün şu anki değerleri okunuyor..."), bar);
        _codes = _ms.Responsive.Where(c => !Volatile.Contains(c)).ToList();
        _before = await Task.Run(() => _m.ReadMany(_codes));
        ShowInstructions();
    }

    void ShowInstructions()
    {
        var hint = Text("Sadece bu ayarı değiştirin, başka ayarlara dokunmayın. Menüyü kapatmanıza gerek yok.");
        hint.Opacity = 0.7;
        Show(
            Heading("Şimdi monitörde değiştirin"),
            Text($"1.  Monitörün arkasındaki tuşla menüyü açın.\n2.  “{_osd}” ayarını bulun ve değerini değiştirin.\n3.  Buraya dönüp aşağıdaki butona basın."),
            hint,
            Buttons(Btn("Değiştirdim, bul", true, async () => await DiffAsync()), Btn("Vazgeç", false, () => DialogResult = false)));
    }

    async Task DiffAsync()
    {
        Show(Heading("Aranıyor"), Text("Hangi değerin değiştiğine bakılıyor..."), new ProgressBar { Height = 4, IsIndeterminate = true });
        var after = await Task.Run(() => _m.ReadMany(_codes.Append((byte)0x52)));
        var changes = _codes
            .Where(c => _before.ContainsKey(c) && after.ContainsKey(c) && after[c].Cur != _before[c].Cur)
            .Select(c => (Code: c, Old: _before[c].Cur, New: after[c].Cur, Max: after[c].Max))
            .ToList();
        // MCCS 0x52 (Active Control): menüden en son değiştirilen kodu bildirir
        byte? hint = after.TryGetValue(0x52, out var ac) && ac.Cur > 0 ? (byte)(ac.Cur & 0xFF) : null;

        if (changes.Count == 0) ShowNone();
        else ShowFound(changes, hint);
    }

    void ShowNone()
    {
        Show(
            Heading("Değişiklik bulunamadı"),
            Text($"“{_osd}” ayarını değiştirdiğiniz hâlde hiçbir değer değişmediyse, bu ayar DDC/CI ile kontrol edilemiyor demektir. Bazı monitörler ayarı menüden çıkınca kaydeder; menüyü kapatıp tekrar deneyebilirsiniz."),
            Buttons(
                Btn("Tekrar dene", true, async () => await SnapshotAsync()),
                Btn("Desteklenmiyor olarak işaretle", false, () => { MarkedUnsupported = true; DialogResult = true; }),
                Btn("Kapat", false, () => DialogResult = false)));
    }

    void ShowFound(List<(byte Code, uint Old, uint New, uint Max)> changes, byte? hint)
    {
        int selected = Math.Max(0, changes.FindIndex(c => c.Code == hint));
        var labelsHost = new StackPanel();
        ComboBox? oldBox = null, newBox = null;

        void BuildLabels()
        {
            labelsHost.Children.Clear();
            oldBox = newBox = null;
            var c = changes[selected];
            if (c.Max > 30) return; // kaydırıcı türü ayar: değer adı gerekmez
            labelsHost.Children.Add(Text("Değerlerin menüde nasıl göründüğünü yazın (program bu adları kullanacak):"));
            oldBox = LabelRow(labelsHost, $"Önceki değer ({c.Old})", _known.GetValueOrDefault((int)c.Old));
            newBox = LabelRow(labelsHost, $"Yeni değer ({c.New})", _known.GetValueOrDefault((int)c.New));
        }

        var items = new List<UIElement> { Heading("Bulundu") };
        if (changes.Count == 1)
        {
            var c = changes[0];
            items.Add(Text($"“{_osd}” ayarı 0x{c.Code:X2} koduna karşılık geliyor (değer {c.Old} → {c.New})."));
        }
        else
        {
            items.Add(Text("Birden fazla değer değişti. Hangisi bu ayar? (Önerilen işaretli)"));
            for (int i = 0; i < changes.Count; i++)
            {
                var c = changes[i];
                int idx = i;
                var rb = new RadioButton
                {
                    Content = $"0x{c.Code:X2}:  {c.Old} → {c.New}" + (c.Code == hint ? "   (monitör bunu bildirdi)" : ""),
                    IsChecked = i == selected, GroupName = "chg", Margin = new Thickness(0, 2, 0, 2),
                };
                rb.Checked += (_, _) => { selected = idx; BuildLabels(); };
                items.Add(rb);
            }
        }
        BuildLabels();
        items.Add(labelsHost);
        items.Add(Buttons(
            Btn("Kaydet", true, () =>
            {
                var c = changes[selected];
                ResultCode = c.Code;
                ResultMax = c.Max;
                if (!string.IsNullOrWhiteSpace(oldBox?.Text)) ResultLabels[(int)c.Old] = oldBox!.Text.Trim();
                if (!string.IsNullOrWhiteSpace(newBox?.Text)) ResultLabels[(int)c.New] = newBox!.Text.Trim();
                DialogResult = true;
            }),
            Btn("Tekrar dene", false, async () => await SnapshotAsync()),
            Btn("Vazgeç", false, () => DialogResult = false)));
        Show(items.ToArray());
    }

    ComboBox LabelRow(Panel host, string label, string? initial)
    {
        var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var t = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        var cb = new ComboBox { IsEditable = true, ItemsSource = _options, Text = initial ?? "" };
        Grid.SetColumn(cb, 1);
        g.Children.Add(t);
        g.Children.Add(cb);
        host.Children.Add(g);
        return cb;
    }
}

/// <summary>Tek satırlık metin soran küçük pencere.</summary>
public static class Prompt
{
    public static string? Ask(Window owner, string title, string message, string[]? options = null, string? initial = null)
    {
        var w = new Window
        {
            Owner = owner, Title = title, Width = 460, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
        };
        var sp = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        sp.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        var box = new ComboBox { IsEditable = true, ItemsSource = options, Text = initial ?? "" };
        sp.Children.Add(box);
        var ok = new Button { Content = "Tamam", IsDefault = true, Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 0, 8, 0) };
        if (Application.Current.TryFindResource("AccentButtonStyle") is Style st) ok.Style = st;
        var cancel = new Button { Content = "Vazgeç", IsCancel = true, Padding = new Thickness(16, 7, 16, 7) };
        ok.Click += (_, _) => w.DialogResult = true;
        var row = new WrapPanel { Margin = new Thickness(0, 16, 0, 0) };
        row.Children.Add(ok);
        row.Children.Add(cancel);
        sp.Children.Add(row);
        w.Content = sp;
        w.Loaded += (_, _) => box.Focus();
        return w.ShowDialog() == true && !string.IsNullOrWhiteSpace(box.Text) ? box.Text.Trim() : null;
    }
}
