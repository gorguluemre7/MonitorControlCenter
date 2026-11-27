using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace MonitorKontrol.Services;

/// <summary>Kısayolla parlaklık değişince ekranın altında beliren küçük gösterge.</summary>
public sealed class BrightnessToast : Window
{
    readonly ProgressBar _bar = new() { Width = 180, Height = 6, Maximum = 100, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _text = new() { Width = 44, FontSize = 15, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromMilliseconds(1500) };

    public BrightnessToast()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock
        {
            Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 20,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0),
        });
        row.Children.Add(_bar);
        row.Children.Add(_text);

        var border = new Border
        {
            Child = row, Padding = new Thickness(20, 14, 20, 14), CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1), Margin = new Thickness(12),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.35 },
        };
        border.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        border.SetResourceReference(Border.BorderBrushProperty, "SurfaceStrokeColorDefaultBrush");
        _text.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        ((TextBlock)row.Children[0]).SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        Content = border;

        SourceInitialized += (_, _) => Win32.MakeOverlay(new WindowInteropHelper(this).Handle, clickThrough: true);
        _hide.Tick += (_, _) => { _hide.Stop(); Hide(); };
    }

    public void ShowValue(int pct)
    {
        if (pct < 0) return;
        _bar.Value = pct;
        _text.Text = $"%{pct}";
        if (!IsVisible) Show();
        UpdateLayout();
        var wa = SystemParameters.WorkArea;
        Left = wa.Left + (wa.Width - ActualWidth) / 2;
        Top = wa.Bottom - ActualHeight - 60;
        _hide.Stop();
        _hide.Start();
    }
}
