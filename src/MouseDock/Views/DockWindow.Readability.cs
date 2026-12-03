using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using MouseDock.Models;
using MouseDock.Services;

namespace MouseDock.Views;

public partial class DockWindow
{
    public sealed record ReadabilityBrushes(Brush Surface, Brush Hover, Brush AudioTrack, Brush AudioThumb,
        Brush AudioInk, Brush LowBattery, Brush Charging);

    public static readonly DependencyProperty ReadabilityProperty = DependencyProperty.Register(
        nameof(Readability), typeof(ReadabilityBrushes), typeof(DockWindow));

    public ReadabilityBrushes Readability => (ReadabilityBrushes)GetValue(ReadabilityProperty);

    private void ApplyReadability(ThemePreset theme)
    {
        var edge = theme.IsLight ? Colors.White : Colors.Black;
        var surface = Palette.Mix(theme.Surface, edge, .72);
        var hover = Palette.Mix(surface, theme.Text, .06);
        const byte alpha = 222;
        // 黑白给出图片、视频和桌面上任意像素叠加解读底色后的亮度边界。
        var surfaces = new[] { surface, hover }.SelectMany(color => new[]
        {
            Palette.Mix(Colors.Black, color, alpha / 255d),
            Palette.Mix(Colors.White, color, alpha / 255d)
        }).ToArray();
        var controlOverlay = theme.IsLight ? Colors.Black : Colors.White;
        byte controlAlpha = theme.IsLight ? (byte)0x22 : (byte)0x1A;
        var textSurfaces = surfaces.Concat(surfaces.Select(color =>
            Palette.Mix(color, controlOverlay, controlAlpha / 255d))).ToArray();

        Brush Ink(Color color) => Solid(ColorContrast.Legible(color, textSurfaces, 4.7));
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
        var audioInk = Solid(ThemePreset.C(theme.IsLight ? "#101118" : "#FFFFFF"));
        var low = (SolidColorBrush)AppearanceColors.LowBatteryBrush(App.Settings, text: true);
        var charging = (SolidColorBrush)AppearanceColors.BatteryState(ink, 50, 0, true, text: true);
        SetValue(ReadabilityProperty, new ReadabilityBrushes(
            Solid(Palette.WithAlpha(surface, alpha)), Solid(Palette.WithAlpha(hover, alpha)),
            Solid(audioTrack), Solid(audioThumb), audioInk, Ink(low.Color), Ink(charging.Color)));
    }

    private static SolidColorBrush Solid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
