using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MouseDock;
using MouseDock.Controls;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Views;

internal static class AppearanceMatrixChecks
{
    private static readonly (string Surface, string Panel)[] Galleries =
        [("taskbar", "TaskbarStyleChoices"), ("edge", "EdgeStyleChoices"), ("icon", "IconStyleChoices")];

    internal static void Run(string? output = null)
    {
        using var fixture = new AppearanceFixture();
        fixture.Battery.VisibleDevices.Add(new DeviceInfo { Id = "keyboard-fixture", Name = "Keyboard fixture", Kind = DeviceKind.Keyboard, Level = 42 });
        fixture.Battery.VisibleDevices[0].Level = 78;
        var settings = new SettingsWindow { ShowActivated = false, ShowInTaskbar = false, Left = -2400 };
        fixture.Set("SettingsView", settings);
        settings.Show();
        var root = (Border)settings.Content;
        root.BeginAnimation(UIElement.OpacityProperty, null);
        root.Opacity = 1;
        int checkedStyles = 0;
        double minPrimary = double.PositiveInfinity, minQuiet = double.PositiveInfinity, minPreview = double.PositiveInfinity;
        foreach (var preset in ThemePreset.Presets)
        foreach (string mode in new[] { "light", "dark", "theme", "dark-mixed" })
        {
            fixture.Settings.ThemeId = preset.Id;
            fixture.Settings.MixAppearanceWithTheme = mode == "dark-mixed";
            fixture.Settings.AppearanceMode = mode == "dark-mixed" ? "dark" : mode;
            var theme = Palette.ResolveTheme(fixture.Settings);
            fixture.Set("Theme", theme);
            foreach (bool follow in new[] { false, true })
            foreach (var (surface, name) in Galleries)
            {
                fixture.Settings.SurfaceMode = surface;
                fixture.Settings.IconFollowTheme = follow;
                settings.Reload();
                settings.UpdateLayout();
                var panel = (Panel)settings.FindName(name);
                string context = $"{preset.Id}/{mode}/{surface}/follow={follow}";
                CheckPalette(settings, theme, context, ref minPrimary, ref minQuiet);
                var expected = surface == "icon" ? IconWindow.StyleChoices.Select(style => style.Id) :
                    TaskbarBatteryStrip.Styles(surface == "edge").Select(style => style.Id);
                Require(panel.Children.OfType<Control>().Select(control => control.Tag?.ToString()).SequenceEqual(expected),
                    context + " has missing or reordered styles.");
                var ink = surface == "taskbar"
                    ? ((SolidColorBrush)((Control)settings.FindName("TaskbarTextColorSwatch")).Background).Color
                    : ScreenEdgeWindow.ResolveForeground(fixture.Settings, theme);
                foreach (Control choice in panel.Children)
                {
                    string tag = choice.Tag?.ToString() ?? "";
                    string label = surface == "icon" ? ((TextBlock)((StackPanel)((Button)choice).Content).Children[1]).Text :
                        AutomationProperties.GetName(choice);
                    var caption = Descendants<TextBlock>(choice).First(block => block.Text == label);
                    var formatted = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                        new Typeface(caption.FontFamily, caption.FontStyle, caption.FontWeight, caption.FontStretch),
                        caption.FontSize, caption.Foreground, VisualTreeHelper.GetDpi(caption).PixelsPerDip);
                    Require(caption.ActualWidth + 2 >= formatted.Width && caption.ActualHeight + 1 >= formatted.Height,
                        $"{context}/{tag} clips the style caption.");
                    if (surface == "taskbar")
                    {
                        var frame = ((DockPanel)((RadioButton)choice).Content).Children[0] as Border;
                        var backdrop = ((SolidColorBrush)frame!.Background).Color;
                        double ratio = ColorContrast.Ratio(ink, backdrop);
                        minPreview = Math.Min(minPreview, ratio);
                        Require(ratio >= 4.5, $"{context}/{tag} uses a {ratio:0.00}:1 foreground and preview surface.");
                        Require(frame.ActualWidth >= 40 && frame.ActualHeight >= 32 &&
                            frame.Child.RenderSize.Width >= 17 && frame.Child.RenderSize.Height >= 19,
                            $"{context}/{tag} preview has insufficient space.");
                    }
                    else if (surface == "edge")
                    {
                        var content = ((RadioButton)choice).Content as StackPanel;
                        Require(content?.Children[0] is Viewbox { Child: DeviceBatteryBadge or TaskbarBatteryStrip } image &&
                            image.ActualHeight >= 50 && image.ActualWidth >= 22 && image.Child.RenderSize.Height >= 19,
                            $"{context}/{tag} must display the live preview directly on the tile. Measured {content?.Children[0].RenderSize}.");
                        foreach (var number in Descendants<TextBlock>(choice).Where(block => block.Name == "BatteryNumber"))
                        {
                            var color = ((SolidColorBrush)number.Foreground).Color;
                            foreach (var background in new[] { theme.Surface,
                                ((SolidColorBrush)settings.FindResource("ControlFillBrush")).Color,
                                ((SolidColorBrush)settings.FindResource("ThemeChoiceBrush")).Color })
                            {
                                double ratio = ColorContrast.Ratio(color, background);
                                minPreview = Math.Min(minPreview, ratio);
                                Require(ratio >= 4.5, $"{context}/{tag} preview contrast is {ratio:0.00}:1.");
                            }
                        }
                    }
                    checkedStyles++;
                }
                if (output != null && follow) Capture(panel, theme.BgTop, Path.Combine(output, surface, mode, preset.Id + ".png"));
            }
        }
        Console.WriteLine($"{ThemePreset.Presets.Length} themes × 4 combinations; {checkedStyles} style cells. Minimum contrast: labels {minPrimary:0.00}, secondary {minQuiet:0.00}, preview ink {minPreview:0.00}.");
    }

    private static void CheckPalette(SettingsWindow settings, ThemePreset theme, string context, ref double minPrimary, ref double minQuiet)
    {
        Color Resource(string key) => ((SolidColorBrush)settings.FindResource(key)).Color;
        static Color Over(Color background, Color overlay) => Palette.Mix(background, overlay, overlay.A / 255d);
        var quiet = Resource("QuietTextBrush");
        var primary = Resource("TextBrush");
        var card = Resource("CardBrush");
        var control = Resource("ControlFillBrush");
        var selected = Resource("ThemeChoiceBrush");
        var hover = Resource("ButtonHoverBrush");
        var glow = Palette.WithAlpha(Resource("ControlAccentBrush"), 34);
        if (context.Contains("/dark/") || context.Contains("/light/"))
        {
            foreach (var color in new[] { card, control, selected, hover, Resource("MenuSurfaceBrush") })
                Require(color.R == color.G && color.G == color.B, context + " has a tinted interface surface.");
        }
        Color[] backgrounds = [theme.BgTop, theme.BgBottom, theme.Surface, Over(theme.BgTop, card), Over(theme.BgBottom, card),
            control, selected, Over(control, hover), Over(selected, hover),
            Over(Over(theme.BgTop, card), glow), Over(Over(theme.BgBottom, card), glow)];
        double p = backgrounds.Min(background => ColorContrast.Ratio(primary, background));
        double q = backgrounds.Min(background => ColorContrast.Ratio(quiet, background));
        minPrimary = Math.Min(minPrimary, p);
        minQuiet = Math.Min(minQuiet, q);
        Require(p >= 4.5 && q >= 4.5, $"{context} loses text contrast: primary {p:0.00}, secondary {q:0.00}.");
    }

    private static void Capture(FrameworkElement panel, Color background, string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        int width = (int)Math.Ceiling(panel.ActualWidth), height = (int)Math.Ceiling(panel.ActualHeight);
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(new SolidColorBrush(background), null, new Rect(0, 0, width + 20, height + 20));
            drawing.DrawRectangle(new VisualBrush(panel), null, new Rect(10, 10, width, height));
        }
        var bitmap = new RenderTargetBitmap(width + 20, height + 20, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
