using MouseDock.Views;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using MouseDock.Models;

namespace MouseDock.Controls;

public sealed class CharacterDeviceBadge : Grid
{
    internal const double CompactArtworkCell = 40;
    internal const double FloatingArtworkCell = 120;
    internal bool ArtworkOnly { get; }

    public CharacterDeviceBadge(DeviceInfo device, CharacterBatteryIcon artwork, Brush ink,
        bool compact = false, bool vertical = false, bool showNumber = true)
    {
        DataContext = device;
        Background = Brushes.Transparent;
        ArtworkOnly = artwork.Character != "photo";
        Width = compact ? ArtworkOnly || vertical ? CompactArtworkCell : 76 : FloatingArtworkCell;
        Height = compact ? ArtworkOnly || !vertical ? CompactArtworkCell : 68 : ArtworkOnly ? FloatingArtworkCell : 158;
        double artHeight = compact ? ArtworkOnly || vertical ? 36 : 18 : 112;
        double nameHeight = compact ? vertical ? 12 : 10 : 18;
        double readingHeight = Height - artHeight - nameHeight;
        SetBinding(OpacityProperty, new Binding(nameof(DeviceInfo.ValueOpacity)));

        artwork.DataContext = device;
        artwork.Width = artwork.Height = artHeight;
        artwork.ShowNumber = artwork.ShowGlyph = false;
        artwork.HorizontalAlignment = HorizontalAlignment.Center;
        artwork.VerticalAlignment = VerticalAlignment.Center;
        artwork.SetBinding(CharacterBatteryIcon.LevelProperty, new Binding(nameof(DeviceInfo.Level)));
        artwork.SetBinding(CharacterBatteryIcon.ChargingProperty, new Binding(nameof(DeviceInfo.IsChargingActive)));
        artwork.SetBinding(CharacterBatteryIcon.FullProperty, new Binding(nameof(DeviceInfo.IsFullActive)));
        artwork.SetBinding(CharacterBatteryIcon.KindProperty, new Binding(nameof(DeviceInfo.Kind)));
        Children.Add(artwork);

        if (ArtworkOnly) return;
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(artHeight) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(nameHeight) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(readingHeight) });
        var name = new TextBlock
        {
            Name = "CharacterDeviceName", FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
            FontSize = compact ? vertical ? 9 : 8 : 11, Foreground = ink,
            LineHeight = nameHeight, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 2, 0)
        };
        name.SetBinding(TextBlock.TextProperty, new Binding(nameof(DeviceInfo.DisplayName)));
        name.SetBinding(ToolTipProperty, new Binding(nameof(DeviceInfo.DisplayName)));
        SetRow(name, 1);
        Children.Add(name);

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center };
        SetRow(row, 2);
        Children.Add(row);
        var number = new TextBlock
        {
            Name = "BatteryNumber", FontFamily = new FontFamily("Segoe UI"), Foreground = ink,
            FontSize = compact ? vertical ? 15 : 10 : 19, FontWeight = FontWeights.SemiBold,
            LineHeight = readingHeight, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            Visibility = showNumber ? Visibility.Visible : Visibility.Collapsed
        };
        number.SetBinding(TextBlock.TextProperty, compact
            ? new Binding(nameof(DeviceInfo.CompactLevelText))
            : new Binding(nameof(DeviceInfo.LevelText)));
        PercentageWarningConverter.Bind(number, ink,
            artwork.CompactLowBatteryThreshold ?? App.Settings?.LowBatteryWarn ?? 20);
        row.Children.Add(number);
    }

}
