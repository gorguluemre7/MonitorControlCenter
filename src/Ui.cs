using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace MonitorKontrol;

/// <summary>Sayfaları koddan kurmak için küçük arayüz yardımcıları.</summary>
static class Ui
{
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static Border Card(string? title = null, string? subtitle = null)
    {
        var panel = new StackPanel();
        if (title != null)
            panel.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, subtitle == null ? 10 : 2) });
        if (subtitle != null)
        {
            var h = Hint(subtitle);
            h.Margin = new Thickness(0, 0, 0, 12);
            panel.Children.Add(h);
        }
        return new Border { Child = panel, Style = (Style)Application.Current.FindResource("CardStyle") };
    }

    public static StackPanel Body(Border card) => (StackPanel)card.Child;

    public static T Add<T>(this Border card, T child) where T : UIElement
    {
        Body(card).Children.Add(child);
        return child;
    }

    public static TextBlock Icon(string glyph, double size = 16) => new()
    {
        Text = glyph, FontFamily = IconFont, FontSize = size, VerticalAlignment = VerticalAlignment.Center,
    };

    public static TextBlock Hint(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return t;
    }

    public static Grid Row(string label, UIElement control, string? glyph = null, double labelWidth = 150)
    {
        var g = new Grid { Margin = new Thickness(0, 5, 0, 5) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(glyph == null ? 0 : 30) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (glyph != null) g.Children.Add(Icon(glyph));
        var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(l, 1);
        Grid.SetColumn(control, 2);
        g.Children.Add(l);
        g.Children.Add(control);
        return g;
    }

    /// <summary>İkon + etiket + kaydırıcı + değer satırı. Fare tekerleği ile de ayarlanır.</summary>
    public static Grid SliderRow(string label, string? glyph, double min, double max, double value, Action<uint> onChange,
                                 out Slider slider, Func<uint, string>? format = null, Brush? dot = null, double labelWidth = 120)
    {
        format ??= v => v.ToString();
        var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });

        UIElement icon = dot != null
            ? new System.Windows.Shapes.Ellipse { Width = 12, Height = 12, Fill = dot, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center }
            : Icon(glyph ?? "");
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        var s = new Slider
        {
            Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), IsSnapToTickEnabled = true, TickFrequency = 1,
            SmallChange = 1, LargeChange = Math.Max(1, (max - min) / 10), VerticalAlignment = VerticalAlignment.Center,
        };
        var val = new TextBlock
        {
            Text = format((uint)s.Value), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right,
            FontWeight = FontWeights.SemiBold,
        };
        s.ValueChanged += (_, e) =>
        {
            uint v = (uint)Math.Round(e.NewValue);
            val.Text = format(v);
            onChange(v);
        };
        s.PreviewMouseWheel += (_, e) =>
        {
            double step = Keyboard.Modifiers == ModifierKeys.Shift ? s.LargeChange : Math.Max(1, Math.Round((max - min) / 50));
            s.Value = Math.Clamp(s.Value + (e.Delta > 0 ? step : -step), min, max);
            e.Handled = true;
        };

        Grid.SetColumn(text, 1); Grid.SetColumn(s, 2); Grid.SetColumn(val, 3);
        g.Children.Add(icon); g.Children.Add(text); g.Children.Add(s); g.Children.Add(val);
        slider = s;
        return g;
    }

    /// <summary>Seçeneklerden birini seçtiren kutucuklar (Dell programındaki ön ayar kutucukları gibi).</summary>
    public static WrapPanel Tiles(IList<(byte Value, string Text)> options, byte current, Func<byte, bool> onSelect,
                                  double minWidth = 120, double height = 40, string? glyph = null)
    {
        var wrap = new WrapPanel();
        var buttons = new List<ToggleButton>();
        byte selected = current;
        foreach (var (value, text) in options)
        {
            object content = text;
            if (glyph != null)
            {
                var sp = new StackPanel();
                var ic = Icon(glyph, 22);
                ic.HorizontalAlignment = HorizontalAlignment.Center;
                ic.Margin = new Thickness(0, 0, 0, 6);
                sp.Children.Add(ic);
                sp.Children.Add(new TextBlock { Text = text, HorizontalAlignment = HorizontalAlignment.Center });
                content = sp;
            }
            var tb = new ToggleButton
            {
                Content = content, MinWidth = minWidth, Height = height, Margin = new Thickness(0, 0, 8, 8),
                IsChecked = value == current, Tag = value, Padding = new Thickness(14, 4, 14, 4),
            };
            tb.Click += (_, _) =>
            {
                byte v = (byte)tb.Tag;
                if (v == selected) { tb.IsChecked = true; return; }
                if (!onSelect(v)) { foreach (var b in buttons) b.IsChecked = (byte)b.Tag == selected; return; }
                selected = v;
                foreach (var b in buttons) b.IsChecked = b == tb;
            };
            buttons.Add(tb);
            wrap.Children.Add(tb);
        }
        return wrap;
    }

    public static Button IconButton(string glyph, string tooltip, RoutedEventHandler click)
    {
        var b = new Button { Content = Icon(glyph, 14), ToolTip = tooltip, Padding = new Thickness(10, 7, 10, 7) };
        b.Click += click;
        return b;
    }
}
