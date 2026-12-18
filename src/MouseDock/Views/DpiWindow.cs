using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;

namespace MouseDock.Views;

/// <summary>
/// Legacy shell retained for programmatic checks. Interactive DPI adjustment
/// now opens the same editor inline in the dock card instead of a separate window.
/// </summary>
public partial class DpiWindow : Window
{
    private readonly DpiEditor editor;
    private SolidColorBrush backgroundBrush;

    public DpiWindow(DpiService service, DeviceInfo device, ThemePreset theme)
        : this(service, device, theme, true) { }

    internal DpiWindow(DpiService service, DeviceInfo device, ThemePreset theme, bool autoRead)
    {
        editor = new DpiEditor(service, device, theme);
        Content = editor;
        Width = 430;
        SizeToContent = SizeToContent.Height;
        MaxHeight = Math.Max(300, SystemParameters.WorkArea.Height - 40);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Foreground = new SolidColorBrush(theme.Text);
        ApplyTheme(theme);
        Closed += (_, _) => editor.Dispose();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        if (autoRead) Loaded += async (_, _) => await editor.RefreshAsync();
    }

    internal TextBlock CurrentText => editor.CurrentText;
    internal TextBlock StatusText => editor.StatusText;
    internal TextBlock subtitle => editor.subtitle;
    internal ListBox StageSelector => editor.StageSelector;
    internal TextBox ValueEditor => editor.ValueEditor;
    internal Slider ValueSlider => editor.ValueSlider;
    internal Button SaveButton => editor.SaveButton;
    internal Button SwitchButton => editor.SwitchButton;

    public void ApplyTheme(ThemePreset theme)
    {
        editor.ApplyTheme(theme);
        if (backgroundBrush == null)
        {
            backgroundBrush = new SolidColorBrush(theme.BgTop);
            Background = backgroundBrush;
        }
        else backgroundBrush.Color = theme.BgTop;
    }

    internal void RenderSnapshot(DpiSnapshot state, int? selectedStage = null) =>
        editor.RenderSnapshot(state, selectedStage);

    internal Task RefreshAsync() => editor.RefreshAsync();

    internal Task SubmitAsync(bool switching) => editor.SubmitAsync(switching);
}
