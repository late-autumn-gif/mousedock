using System.Windows;
using System.Windows.Media;
using MouseDock.Services;

namespace MouseDock.Views;

internal static class DialogPalette
{
    internal static void Apply(Window dialog, Window owner)
    {
        if (owner?.IsVisible == true)
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        var theme = App.Theme;
        var background = theme.BgTop;
        var paper = theme.Surface;
        var accent = ColorContrast.Legible(Palette.InterfaceAccent(theme, App.Settings), [paper, background], 3);
        var fill = Palette.Mix(paper, accent, .12);
        Color[] surfaces = [paper, background, fill];
        dialog.Background = new SolidColorBrush(background);
        dialog.Resources["TextBrush"] = dialog.Foreground = new SolidColorBrush(ColorContrast.Legible(theme.Text, surfaces));
        dialog.Resources["QuietTextBrush"] = new SolidColorBrush(ColorContrast.Legible(theme.TextDim, surfaces));
        dialog.Resources["PaperBrush"] = new SolidColorBrush(paper);
        dialog.Resources["ActionFill"] = new SolidColorBrush(fill);
        dialog.Resources["ControlFillBrush"] = new SolidColorBrush(fill);
        dialog.Resources["ControlOutlineBrush"] = new SolidColorBrush(ColorContrast.Legible(theme.TextDim, surfaces, 3));
        dialog.Resources["ControlAccentBrush"] = new SolidColorBrush(accent);
        dialog.Resources["ControlMarkBrush"] = new SolidColorBrush(
            ColorContrast.Ratio(Colors.White, accent) > ColorContrast.Ratio(Colors.Black, accent) ? Colors.White : Colors.Black);
    }
}
