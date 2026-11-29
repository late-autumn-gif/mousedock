using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using MouseDock.Models;
using MouseDock.Services;

namespace MouseDock.Views;

internal sealed class UpdateNotesWindow : Window
{
    internal Button Dismiss { get; }

    internal UpdateNotesWindow(ReleaseNotes notes, ThemePreset theme)
    {
        Title = "MouseDock · 版本更新说明";
        Width = Math.Min(510, SystemParameters.WorkArea.Width - 24);
        MaxHeight = Math.Min(610, SystemParameters.WorkArea.Height - 24);
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        UseLayoutRounding = true;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");

        Color paper = theme.BgTop;
        Color mint = Palette.Mix(paper, Color.FromRgb(123, 219, 176), .19);
        Color text = ColorContrast.Legible(theme.Text, [paper, mint]);
        Color secondary = ColorContrast.Legible(theme.TextDim, [paper, mint]);
        Color action = Palette.Mix(paper, Color.FromRgb(122, 215, 171), .72);
        Background = Brush(paper);
        Foreground = Brush(text);

        var root = new DockPanel();
        Content = new Border { Padding = new Thickness(22, 20, 22, 16), Child = root };
        Dismiss = new Button
        {
            Name = "DismissNotes", Content = "知道啦", IsDefault = true, IsCancel = true,
            HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 112, MinHeight = 38,
            Padding = new Thickness(18, 5, 18, 5), FontWeight = FontWeights.SemiBold,
            Background = Brush(action), Foreground = Brush(ColorContrast.Legible(Colors.Black, [action]))
        };
        Dismiss.Click += (_, _) => Close();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        };
        var footer = new Border { Child = Dismiss, Padding = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        var body = new StackPanel();
        root.Children.Add(new ScrollViewer
        {
            Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        });

        var header = new Grid { Margin = new Thickness(19, 8, 12, 8) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(122) });
        var heading = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(new TextBlock { Text = "Ciallo～", FontSize = 31, FontWeight = FontWeights.ExtraBold });
        heading.Children.Add(new TextBlock
        {
            Name = "ReleaseVersion", Text = $"MouseDock v{notes.Version}", Foreground = Brush(secondary),
            FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(1, 4, 0, 0)
        });
        header.Children.Add(heading);
        var character = new Grid { Width = 122, Height = 122 };
        character.Children.Add(new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/MouseDock;component/Assets/Characters/widget-mint.png")),
            Stretch = Stretch.Uniform, IsHitTestVisible = false
        });
        character.Children.Add(new TextBlock
        {
            Text = "(｡•̀ᴗ-)✧", Foreground = Brushes.White, FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 9), IsHitTestVisible = false
        });
        Grid.SetColumn(character, 1);
        header.Children.Add(character);
        body.Children.Add(new Border { Background = Brush(mint), CornerRadius = new CornerRadius(14), Child = header });

        var marker = ColorContrast.Legible(theme.Accent, [paper], 3);
        AddSection(body, "新功能", notes.Features, "本次没有新增功能。", secondary, marker);
        AddSection(body, "修复", notes.Fixes, "本次没有单独列出的修复。", secondary, marker);
    }

    private static void AddSection(StackPanel body, string name, IReadOnlyList<string> notes, string empty,
        Color secondary, Color marker)
    {
        var label = new TextBlock { Text = name, FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 16, 0, 5) };
        AutomationProperties.SetHeadingLevel(label, AutomationHeadingLevel.Level2);
        body.Children.Add(label);
        if (notes.Count == 0) body.Children.Add(Note(empty, secondary));
        foreach (string entry in notes)
        {
            var row = new DockPanel();
            var dot = new Ellipse
            {
                Width = 5, Height = 5, Fill = Brush(marker), VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(1, 8, 9, 0)
            };
            DockPanel.SetDock(dot, Dock.Left);
            row.Children.Add(dot);
            row.Children.Add(Note(entry, secondary));
            body.Children.Add(row);
        }
    }

    private static TextBlock Note(string entry, Color foreground) => new()
    {
        Text = entry, TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 22,
        Margin = new Thickness(0, 0, 0, 5), Foreground = Brush(foreground)
    };

    private static SolidColorBrush Brush(Color color) => new(color);
}
