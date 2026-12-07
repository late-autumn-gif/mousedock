using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MouseDock.Models;

namespace MouseDock.Services
{
    /// <summary>解析主题预设并提供颜色混合与转换。</summary>
    public static class Palette
    {
        public static BitmapSource Load(string path, int decodePixelWidth = 0)
            => ImageImport.Load(path, decodePixelWidth);

        public static Color FromHsl(double h, double s, double l)
        {
            double r, g, b;
            if (s == 0) { r = g = b = l; }
            else
            {
                double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
                double p = 2 * l - q;
                r = HueToRgb(p, q, h + 1.0 / 3);
                g = HueToRgb(p, q, h);
                b = HueToRgb(p, q, h - 1.0 / 3);
            }
            return Color.FromRgb(
                (byte)Math.Round(Math.Clamp(r, 0, 1) * 255),
                (byte)Math.Round(Math.Clamp(g, 0, 1) * 255),
                (byte)Math.Round(Math.Clamp(b, 0, 1) * 255));
        }

        private static double HueToRgb(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6) return p + (q - p) * 6 * t;
            if (t < 1.0 / 2) return q;
            if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
            return p;
        }

        public static Color Mix(Color a, Color b, double t)
        {
            t = Math.Clamp(t, 0, 1);
            return Color.FromRgb(
                (byte)Math.Round(a.R + (b.R - a.R) * t),
                (byte)Math.Round(a.G + (b.G - a.G) * t),
                (byte)Math.Round(a.B + (b.B - a.B) * t));
        }

        public static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

        internal static string NormalizeThemeMode(string mode) => mode is "light" or "dark" ? mode : "theme";

        internal static readonly Color NightBackground = ThemePreset.C("#121418");
        internal static readonly Color NightSurface = ThemePreset.C("#1B1E24");
        internal static readonly Color NightRaised = ThemePreset.C("#252931");
        internal static readonly Color NightBorder = ThemePreset.C("#363C46");
        internal static readonly Color NightText = ThemePreset.C("#E6E8EC");
        internal static readonly Color NightSecondary = ThemePreset.C("#A9B2BF");

        internal static ThemePreset ResolvePreset(string id, string mode)
        {
            var preset = ResolveVariant(id, mode);
            if (preset.IsLight) return preset;
            var theme = preset.Clone();
            ApplyNightSurfaces(theme, preset.BgTop);
            theme.Accent = ColorContrast.Legible(Mix(preset.Accent, NightText, .27), [theme.Surface, theme.Hover]);
            theme.Accent2 = ColorContrast.Legible(Mix(preset.Accent2, NightText, .27), [theme.Surface, theme.Hover]);
            return theme;
        }

        private static void ApplyNightSurfaces(ThemePreset theme, Color tint)
        {
            // 混合模式保留少量预设色相，窗口、卡片和浮层使用独立明度。
            theme.BgTop = theme.BgBottom = Mix(NightBackground, tint, .10);
            double strength = tint == NightBackground ? 0 : .10;
            theme.Surface = Mix(NightSurface, tint, strength);
            theme.Hover = Mix(NightRaised, tint, strength);
            theme.Border = NightBorder;
            theme.Text = NightText;
            theme.TextDim = NightSecondary;
        }

        internal static Color ElevatedSurface(ThemePreset theme) =>
            theme.IsLight ? theme.Surface : theme.Hover.A == 0 ? NightRaised : theme.Hover;

        private static ThemePreset ResolveVariant(string id, string mode)
        {
            mode = NormalizeThemeMode(mode);
            if (ReferenceThemes.Resolve(id, mode) is { } reference) return reference;
            var preset = ThemePreset.ById(id);
            if (mode == "theme" || preset.IsLight == (mode == "light")) return preset;

            var paired = preset.Id switch
            {
                "mint" => ReferenceThemes.Resolve("reference-mint", "light"),
                "frost" => ReferenceThemes.Resolve("ocean", "light"),
                "cloud" => ThemePreset.ById("dusk").Clone(),
                _ => ThemePreset.ById("cloud").Clone()
            };
            paired.Id = preset.Id;
            paired.Name = preset.Name;
            return paired;
        }

        /// <summary>根据预设及自定义颜色解析主题。</summary>
        public static ThemePreset ResolveTheme(AppSettings settings)
        {
            var mode = NormalizeThemeMode(settings.AppearanceMode);
            var theme = AppearanceColors.Apply(ResolvePreset(settings.ThemeId, mode), settings.ThemeColors);
            if (!UsesThemeColors(settings))
            {
                if (mode == "dark") ApplyNightSurfaces(theme, NightBackground);
                else
                {
                    theme.BgTop = theme.BgBottom = Colors.White;
                    theme.Surface = ThemePreset.C("#F3F3F3");
                    theme.Hover = ThemePreset.C("#E6E6E6");
                    theme.Border = ThemePreset.C("#B8B8B8");
                    theme.Text = ThemePreset.C("#202020");
                    theme.TextDim = ThemePreset.C("#555555");
                }
            }
            Color[] backgrounds = [theme.BgTop, theme.BgBottom, theme.Surface];
            if (!theme.IsLight)
            {
                backgrounds = [.. backgrounds, ElevatedSurface(theme)];
                theme.Accent = ColorContrast.Legible(theme.Accent, backgrounds);
                theme.Accent2 = ColorContrast.Legible(theme.Accent2, backgrounds);
            }
            theme.Text = ColorContrast.Legible(theme.Text, backgrounds);
            theme.TextDim = ColorContrast.Legible(theme.TextDim, backgrounds);
            if (AppearanceColors.TryColor(AppearanceColors.LowBatteryOverride(settings), out var low))
                theme.Low = low;
            return theme;
        }

        internal static bool UsesThemeColors(AppSettings settings) =>
            settings.MixAppearanceWithTheme || NormalizeThemeMode(settings.AppearanceMode) == "theme";

        internal static Color InterfaceAccent(ThemePreset theme, AppSettings settings) =>
            UsesThemeColors(settings) ? theme.Accent : theme.Text;

        public static bool TryParseColor(string hex, out Color color)
        {
            color = Colors.Gray;
            if (string.IsNullOrWhiteSpace(hex)) return false;
            try
            {
                var c = (Color)ColorConverter.ConvertFromString(hex.StartsWith("#") ? hex : "#" + hex);
                color = c;
                return true;
            }
            catch { return false; }
        }

        public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }
}
