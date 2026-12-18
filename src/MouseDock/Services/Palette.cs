using System;
using System.Collections.Generic;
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

        internal static readonly Color NightBackground = ThemePreset.C("#101010");
        internal static readonly Color NightSurface = ThemePreset.C("#1B1B1B");
        internal static readonly Color NightRaised = ThemePreset.C("#292929");
        internal static readonly Color NightBorder = ThemePreset.C("#383838");
        internal static readonly Color NightText = ThemePreset.C("#F3F3F3");
        internal static readonly Color NightSecondary = ThemePreset.C("#B1B1B1");

        internal static ThemePreset ResolvePreset(string id, string mode)
        {
            var preset = ResolveVariant(id, mode);
            if (preset.IsLight) return preset;
            var theme = preset.Clone();
            // 主题和混色模式分别保留自己的色相。旧预设缺失悬停色，且部分卡片比窗口更暗。
            var (top, bottom, card, raised, border) = preset.Id switch
            {
                "mint"  => ("#0D1C19", "#0A1614", "#182C27", "#244139", "#355249"),
                "cloud" => ("#181C29", "#151925", "#242A3A", "#30384F", "#424B67"),
                "dusk"  => ("#1C1830", "#161225", "#29233F", "#3A3053", "#51466C"),
                "frost" => ("#151F2D", "#101925", "#202E40", "#2D4056", "#41566F"),
                _ => (null, null, null, null, null)
            };
            if (top != null)
            {
                theme.BgTop = ThemePreset.C(top);
                theme.BgBottom = ThemePreset.C(bottom);
                theme.Surface = ThemePreset.C(card);
                theme.Hover = ThemePreset.C(raised);
                theme.Border = ThemePreset.C(border);
                if (preset.Id == "cloud")
                {
                    theme.Accent = ThemePreset.C("#ADBDFF");
                    theme.Accent2 = ThemePreset.C("#CAD3FF");
                    theme.Text = ThemePreset.C("#EFF2FF");
                    theme.TextDim = ThemePreset.C("#AFB9D5");
                }
            }
            else
            {
                // 柔化有色描边与悬停底，拉开正文与辅助文字的明度。
                theme.Border = Mix(preset.Border, preset.Surface, .30);
                theme.Hover = Mix(preset.Hover, preset.Surface, .21);
                theme.TextDim = Mix(preset.TextDim, preset.Surface, .14);
            }
            Color[] surfaces = [theme.BgTop, theme.BgBottom, theme.Surface, theme.Hover];
            theme.TextDim = ColorContrast.Legible(theme.TextDim, surfaces);
            theme.Accent = ColorContrast.Legible(theme.Accent, surfaces);
            theme.Accent2 = ColorContrast.Legible(theme.Accent2, surfaces);
            theme.Low = ColorContrast.Legible(theme.Low.A == 0 ? ThemePreset.C("#FF8390") : theme.Low, surfaces);
            return theme;
        }

        private static void ApplyNightSurfaces(ThemePreset theme)
        {
            theme.BgTop = theme.BgBottom = NightBackground;
            theme.Surface = NightSurface;
            theme.Hover = NightRaised;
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
                if (mode == "dark") ApplyNightSurfaces(theme);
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
            else if (AppearanceColors.TryColor(settings.ThemeColors?.GetValueOrDefault("surface"), out _))
            {
                // 自定义卡片可能和预设明暗相反。悬停色从实际卡片生成，避免一套文字跨越黑、白两端。
                var target = ColorContrast.Ratio(theme.Text, Colors.Black) > ColorContrast.Ratio(theme.Text, Colors.White)
                    ? Colors.Black : Colors.White;
                theme.Hover = Mix(theme.Surface, target, .12);
                theme.Border = Mix(theme.Surface, theme.Text, .19);
            }
            Color[] backgrounds = [theme.BgTop, theme.BgBottom, theme.Surface];
            if (!theme.IsLight)
            {
                // 保留达到图形对比要求的用户强调色。文字样式另按实际背景校正。
                if (AppearanceColors.TryColor(settings.ThemeColors?.GetValueOrDefault("accent"), out _))
                    theme.Accent = theme.Accent2 = ColorContrast.Legible(theme.Accent, backgrounds, 3);
                backgrounds = [.. backgrounds, ElevatedSurface(theme)];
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
