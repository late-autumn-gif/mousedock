using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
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
        Content = new Border { Background = Background, Padding = new Thickness(22, 20, 22, 16), Child = root };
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

        var header = new Grid { Margin = new Thickness(16, 0, 12, 0), MinHeight = 82 };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
        var heading = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 8, 8) };
        var greeting = new TextBlock { FontSize = 24, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap };
        greeting.Inlines.Add(new Run("Ciallo～"));
        greeting.Inlines.Add(new Run("(∠・ω< )⌒★")
        {
            FontSize = 13, FontWeight = FontWeights.Normal, Foreground = Brush(secondary)
        });
        heading.Children.Add(greeting);
        heading.Children.Add(new TextBlock
        {
            Name = "ReleaseVersion", Text = $"MouseDock v{notes.Version}", Foreground = Brush(secondary),
            FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(1, 3, 0, 0)
        });
        header.Children.Add(heading);
        var portrait = new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/MouseDock;component/Assets/Characters/widget-mint.png")),
            Width = 84, Height = 84, Stretch = Stretch.Uniform, IsHitTestVisible = false
        };
        RenderOptions.SetBitmapScalingMode(portrait, BitmapScalingMode.HighQuality);
        var character = new Canvas
        {
            Width = 84, Height = 62, ClipToBounds = true, VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false
        };
        character.Children.Add(portrait);
        Grid.SetColumn(character, 1);
        header.Children.Add(character);
        body.Children.Add(new Border { Background = Brush(mint), CornerRadius = new CornerRadius(12), Child = header });

        var marker = ColorContrast.Legible(theme.Accent, [paper], 3);
        if (notes.Features.Count > 0) AddSection(body, "新功能", notes.Features, "", secondary, marker);
        if (notes.Devices.Count > 0) AddSection(body, "设备兼容性", notes.Devices, "", secondary, marker);
        AddSection(body, "修复", notes.Fixes, "本次没有单独列出的修复。", secondary, marker);
        if (notes.Adjustments.Count > 0) AddSection(body, "调整", notes.Adjustments, "", secondary, marker);
    }

    private static void AddSection(StackPanel body, string name, IReadOnlyList<string> notes, string empty,
        Color secondary, Color marker)
    {
        var label = new TextBlock { Text = name, FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 12, 0, 5) };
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
            // 类别与品牌之间用全角空格分隔，长名单换行时仍与首个品牌对齐。
            int split = name == "设备兼容性" ? entry.IndexOf("**　", StringComparison.Ordinal) : -1;
            if (split > 2 && entry.StartsWith("**", StringComparison.Ordinal))
            {
                var category = new TextBlock
                {
                    Text = entry[2..split], FontSize = 14, FontWeight = FontWeights.SemiBold,
                    MinWidth = 86, LineHeight = 22, Margin = new Thickness(0, 0, 8, 4)
                };
                DockPanel.SetDock(category, Dock.Left);
                row.Children.Add(category);
                row.Children.Add(Note(entry[(split + 3)..], secondary));
            }
            else row.Children.Add(Note(entry, secondary));
            body.Children.Add(row);
        }
    }

    private static TextBlock Note(string entry, Color foreground)
    {
        var text = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 22,
            Margin = new Thickness(0, 0, 0, 4), Foreground = Brush(foreground)
        };
        int start = entry.IndexOf("**", StringComparison.Ordinal);
        int end = start < 0 ? -1 : entry.IndexOf("**", start + 2, StringComparison.Ordinal);
        if (end < 0) text.Text = entry;
        else
        {
            text.Inlines.Add(new Run(entry[..start]));
            text.Inlines.Add(new Run(entry[(start + 2)..end]) { FontWeight = FontWeights.Bold });
            text.Inlines.Add(new Run(entry[(end + 2)..]));
        }
        return text;
    }

    private static SolidColorBrush Brush(Color color) => new(color);
}
