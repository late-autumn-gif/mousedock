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
        Brush LowBattery, Brush Charging, Brush Secondary, bool Wallpaper = false)
    {
        public FontWeight TitleWeight => Wallpaper ? FontWeights.Normal : FontWeights.SemiBold;
        public double FooterSize => Wallpaper ? 12 : 11.5;
    }

    public static readonly DependencyProperty ReadabilityProperty = DependencyProperty.Register(
        nameof(Readability), typeof(ReadabilityBrushes), typeof(DockWindow));

    public ReadabilityBrushes Readability => (ReadabilityBrushes)GetValue(ReadabilityProperty);

    private bool hasPicture;
    private bool NeedsGlyphEdge => !WallpaperEnabled && (_bareDensity || hasPicture || _backgroundOpacity < .94);

    private void ApplyReadability(ThemePreset theme)
    {
        if (WallpaperEnabled)
        {
            ApplyWallpaperInk(theme);
            return;
        }
        ResetWallpaperInk();
        var edge = ColorContrast.Ratio(theme.Text, Colors.Black) >= ColorContrast.Ratio(theme.Text, Colors.White)
            ? Colors.Black : Colors.White;
        // 纯色或轻微透明的卡片无需逐字渲染描边。低透明度和普通图片仍需独立的对比边缘。
        var glyphEdge = NeedsGlyphEdge ? new GlyphOutlineEffect(edge) : null;
        var controlOverlay = theme.IsLight ? Colors.Black : Colors.White;
        byte controlAlpha = theme.IsLight ? (byte)0x22 : (byte)0x1A;
        Color[] contrastEdge = glyphEdge != null ? [edge] : [theme.BgTop, theme.BgBottom];

        Brush Ink(Color color) => Solid(ColorContrast.Legible(color, contrastEdge, 4.7));
        var ink = (SolidColorBrush)Ink(theme.Text);
        var secondary = Ink(theme.TextDim);
        Foreground = ink;
        TextElement.SetForeground(Root, ink);
        ThemeNameText.Foreground = FooterText.Foreground = SourceText.Foreground = secondary;
        GlyphBrush = Ink(Palette.Mix(theme.Text, theme.Accent, .35));
        TrackBrush = Solid(Palette.WithAlpha(controlOverlay, controlAlpha));
        WellBrush = Solid(Palette.WithAlpha(controlOverlay, theme.IsLight ? (byte)0x0A : (byte)0x08));
        WellEdgeBrush = Solid(Palette.WithAlpha(controlOverlay, theme.IsLight ? (byte)0x12 : (byte)0x0E));

        // 同一文字颜色覆盖滑道和滑块经过的位置，避免拖动时发生闪白或看不清。
        var audioTrack = theme.IsLight ? ThemePreset.C("#FDFDFE") : theme.BgTop;
        var audioThumb = theme.IsLight ? Palette.Mix(ThemePreset.C("#8784A1"), theme.Accent, .06) :
            ColorContrast.Legible(Palette.Mix(Palette.ElevatedSurface(theme), Palette.InterfaceAccent(theme, App.Settings), .19), [audioTrack], 3);
        var audioInk = theme.IsLight ? ThemePreset.C("#101118") :
            ColorContrast.Legible(theme.Text, [audioTrack, audioThumb]);
        var low = (SolidColorBrush)AppearanceColors.LowBatteryBrush(App.Settings, text: true);
        var charging = (SolidColorBrush)AppearanceColors.BatteryState(ink, 50, 0, true, text: true);
        SetValue(ReadabilityProperty, new ReadabilityBrushes(glyphEdge,
            Solid(audioTrack), Solid(audioThumb), Solid(audioInk),
            Solid(theme.IsLight ? Palette.Mix(audioTrack, audioInk, .22) : theme.Border), Solid(Palette.Mix(audioTrack, audioInk, .62)), Ink(low.Color), Ink(charging.Color), secondary));
    }

    private static SolidColorBrush Solid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
