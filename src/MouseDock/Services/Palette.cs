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

        internal static ThemePreset ResolvePreset(string id, string mode)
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
                bool light = mode == "light";
                theme.BgTop = theme.BgBottom = light ? Colors.White : Colors.Black;
                theme.Surface = ThemePreset.C(light ? "#F3F3F3" : "#191919");
                theme.Hover = ThemePreset.C(light ? "#E6E6E6" : "#282828");
                theme.Border = ThemePreset.C(light ? "#B8B8B8" : "#515151");
                theme.Text = ThemePreset.C(light ? "#202020" : "#F2F2F2");
                theme.TextDim = ThemePreset.C(light ? "#555555" : "#BDBDBD");
            }
            Color[] backgrounds = [theme.BgTop, theme.BgBottom, theme.Surface];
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
