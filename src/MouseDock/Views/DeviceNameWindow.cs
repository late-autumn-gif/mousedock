using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MouseDock.Models;
using MouseDock.Services;

namespace MouseDock.Views;

internal sealed partial class DeviceNameWindow : Window
{
    private readonly Func<string, string> _save;

    internal DeviceNameWindow(DeviceInfo device, Func<string, string> save)
    {
        _save = save;
        InitializeComponent();
        ApplyPalette(App.Theme, App.Settings);
        DetectedName.Text = "识别名称 · " + device.Name;
        DetectedName.ToolTip = device.Name;
        NameInput.Text = device.DisplayName;
        NameInput.MaxLength = DevicePreferences.CustomNameLimit;
        RestoreButton.Visibility = device.CustomName.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) =>
        {
            NameInput.Focus();
            NameInput.SelectAll();
        };
    }

    private void ApplyPalette(ThemePreset theme, AppSettings settings)
    {
        bool highContrast = SystemParameters.HighContrast;
        Color surface = highContrast ? SystemColors.WindowColor : Palette.WithAlpha(theme.Surface, 255);
        Color ink = highContrast ? SystemColors.WindowTextColor : ColorContrast.Legible(theme.Text, [surface]);
        Color accent = highContrast ? SystemColors.HighlightColor : Palette.WithAlpha(Palette.InterfaceAccent(theme, settings), 255);
        Color field = highContrast ? surface : Palette.Mix(surface, ink, .045);
        Color accentInk = highContrast ? SystemColors.HighlightTextColor :
            ColorContrast.Legible(theme.IsLight ? Colors.White : Colors.Black, [accent]);

        void SetBrush(string key, Color color) => Resources[key] = new SolidColorBrush(color);

        SetBrush("DialogSurface", surface);
        SetBrush("DialogInk", ink);
        Foreground = (Brush)Resources["DialogInk"];
        SetBrush("DialogMutedInk", highContrast ? ink : ColorContrast.Legible(theme.TextDim, [surface]));
        SetBrush("DialogOutline", highContrast ? ink : Palette.Mix(surface, ink, .22));
        SetBrush("DialogFieldOutline", highContrast ? ink : ColorContrast.Legible(theme.TextDim, [field], 3));
        SetBrush("DialogField", field);
        SetBrush("DialogAccent", accent);
        SetBrush("DialogAccentInk", accentInk);
        SetBrush("DialogFocus", highContrast ? accent : ColorContrast.Legible(accent, [surface, field], 3));
        SetBrush("DialogSelection", highContrast ? accent : Palette.Mix(field, accent, .35));
        SetBrush("DialogActionShade", ink);
        SetBrush("DialogError", highContrast ? ink : ColorContrast.Legible(theme.Low.A > 0 ? theme.Low : ThemePreset.C("#D75259"), [surface]));
    }

    private void OnHeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (!e.Handled && e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void OnClose(object sender, RoutedEventArgs e) => DialogResult = false;
    private void OnRestore(object sender, RoutedEventArgs e) => Commit("");
    private void OnSave(object sender, RoutedEventArgs e) => Commit(NameInput.Text);

    private void Commit(string value)
    {
        string error = _save(value);
        if (error == null)
        {
            DialogResult = true;
            return;
        }
        SaveMessage.Text = error;
        SaveMessage.Visibility = Visibility.Visible;
        NameInput.Focus();
    }
}
