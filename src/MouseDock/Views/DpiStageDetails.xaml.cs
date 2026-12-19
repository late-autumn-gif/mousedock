using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using MouseDock.Services.Detection;

namespace MouseDock.Views;

internal partial class DpiStageDetails : StackPanel
{
    private DpiSnapshot state;
    private int lastIndex = -1;
    private string lastPhase;

    public DpiStageDetails()
    {
        InitializeComponent();
        Input.GotKeyboardFocus += (_, _) => Input.SelectAll();
        Input.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (Input.IsKeyboardFocusWithin) return;
            Input.Focus();
            e.Handled = true;
        };
        Input.IsKeyboardFocusWithinChanged += (_, _) => UpdateField();
        Loaded += (_, _) => UpdateField();
    }

    internal void UpdateField()
    {
        bool wallpaper = Window.GetWindow(this) is DockWindow { Readability.Wallpaper: true };
        if (wallpaper) Field.Background = Brushes.Transparent;
        else Field.SetResourceReference(BackgroundProperty, "DpiHover");
        if (Input.IsKeyboardFocusWithin) Field.SetResourceReference(Border.BorderBrushProperty, "DpiAccent");
        else if (wallpaper) Field.SetResourceReference(Border.BorderBrushProperty, "DpiTextDim");
        else Field.BorderBrush = Brushes.Transparent;
    }

    internal void Bind(DpiSnapshot snapshot)
    {
        state = snapshot;
        lastIndex = -1;
        bool stages = state is { CurrentOnly: false };
        bool editable = state?.CanEditValue == true;
        Visibility = stages || editable ? Visibility.Visible : Visibility.Collapsed;
        Overview.Visibility = stages ? Visibility.Visible : Visibility.Collapsed;
        Custom.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
        Custom.Margin = new Thickness(0, stages ? 16 : 0, 0, 0);
        if (editable)
            Input.ToolTip = $"当前档位 · {state.Minimum}–{state.Maximum} DPI · 步长 {state.Step}";
        Marks.Children.Clear();
        if (!stages) return;
        for (int i = 0; i < state.Stages.Count; ++i)
            Marks.Children.Add(new Rectangle { RadiusX = 1.5, RadiusY = 1.5, Margin = new Thickness(2, 0, 2, 0) });
        ShowStage(state.Active, false);
    }

    internal void ShowStage(int index, bool applying)
    {
        if (state == null || state.CurrentOnly || index < 0 || index >= state.Stages.Count) return;
        string phase = applying ? "确认中" : index == state.Active ? "当前档位" : "预选档位";
        if (index == lastIndex && lastPhase == phase) return;
        lastIndex = index;
        lastPhase = phase;
        Phase.Text = phase;
        Ordinal.Text = $"{index + 1} / {state.Stages.Count}";
        for (int i = 0; i < Marks.Children.Count; ++i)
        {
            var bar = (Rectangle)Marks.Children[i];
            bar.SetResourceReference(Shape.FillProperty, i == index ? "DpiAccent" : "DpiInk");
            bar.Opacity = i == index ? 1 : .2;
        }
    }
}
