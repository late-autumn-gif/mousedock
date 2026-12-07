using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Effects;
using MouseDock.Controls;
using MouseDock.Models;
using MouseDock.Services;

namespace MouseDock.Views;

public partial class DockWindow
{
    public sealed record ReadabilityBrushes(Effect GlyphEdge, Brush AudioTrack, Brush AudioThumb, Brush AudioInk,
        Brush AudioBorder, Brush AudioHover,
        Brush LowBattery, Brush Charging);

    public static readonly DependencyProperty ReadabilityProperty = DependencyProperty.Register(
        nameof(Readability), typeof(ReadabilityBrushes), typeof(DockWindow));

    public ReadabilityBrushes Readability => (ReadabilityBrushes)GetValue(ReadabilityProperty);

    private void ApplyReadability(ThemePreset theme)
    {
        // 对比色只沿字形和图标边缘绘制，壁纸仍直接显示在文字背后。
        var edge = ColorContrast.Ratio(theme.Text, Colors.Black) >= ColorContrast.Ratio(theme.Text, Colors.White)
            ? Colors.Black : Colors.White;
        var glyphEdge = new GlyphOutlineEffect(edge);
        var controlOverlay = theme.IsLight ? Colors.Black : Colors.White;
        byte controlAlpha = theme.IsLight ? (byte)0x22 : (byte)0x1A;
        Color[] contrastEdge = [edge];

        Brush Ink(Color color) => Solid(ColorContrast.Legible(color, contrastEdge, 4.7));
        var ink = (SolidColorBrush)Ink(theme.Text);
        var secondary = Ink(theme.TextDim);
        Foreground = ink;
        TextElement.SetForeground(Root, ink);
        ThemeNameText.Foreground = FooterText.Foreground = SourceText.Foreground = secondary;
        GlyphBrush = Ink(Palette.Mix(theme.Text, theme.Accent, .35));
        TrackBrush = Solid(Palette.WithAlpha(controlOverlay, controlAlpha));

        // 同一文字颜色覆盖滑道和滑块经过的位置，避免拖动时发生闪白或看不清。
        var audioTrack = ThemePreset.C(theme.IsLight ? "#FDFDFE" : "#0A0B10");
        var audioThumb = Palette.Mix(ThemePreset.C(theme.IsLight ? "#8784A1" : "#6B678A"), theme.Accent, .06);
        var audioInk = ThemePreset.C(theme.IsLight ? "#101118" : "#FFFFFF");
        var low = (SolidColorBrush)AppearanceColors.LowBatteryBrush(App.Settings, text: true);
        var charging = (SolidColorBrush)AppearanceColors.BatteryState(ink, 50, 0, true, text: true);
        SetValue(ReadabilityProperty, new ReadabilityBrushes(glyphEdge,
            Solid(audioTrack), Solid(audioThumb), Solid(audioInk),
            Solid(Palette.Mix(audioTrack, audioInk, .22)), Solid(Palette.Mix(audioTrack, audioInk, .62)), Ink(low.Color), Ink(charging.Color)));
    }

    private static SolidColorBrush Solid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
