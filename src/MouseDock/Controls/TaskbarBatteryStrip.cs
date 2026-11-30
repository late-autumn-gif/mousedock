using MouseDock.Views;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Effects;
using MouseDock.Models;
using MouseDock.Services;

namespace MouseDock.Controls;

public sealed class TaskbarBatteryStrip : Border
{
    public string StyleName { get; }
    public int DeviceCount { get; }
    public static string NormalizeStyle(string style) => style?.ToLowerInvariant() switch
    {
        "digits" => "plain",
        "compact" => "multi",
        "panel" or "card" or "tile" or "pill" or "battery" or "plain" or "multi" or "character" or "portrait" => style.ToLowerInvariant(),
        _ => "ring"
    };
    public static string AppearanceKey(AppSettings settings, ThemePreset theme) =>
        $"{settings.ReferenceCharacter}|{settings.IconBackground}|{settings.PhotoAsset}|{settings.PhotoZoom}|" +
        $"{settings.PhotoOffsetX}|{settings.PhotoOffsetY}|{settings.IconHideBackground}|{settings.IconFollowTheme}|" +
        $"{settings.CharacterTransparentBackground}|{settings.CharacterBackgroundColor}|{settings.ContinuousBatteryRing}|" +
        $"{CharacterAssignments.CacheKey(settings)}|" +
        $"{PhotoAssignments.CacheKey(settings)}|" +
        $"{theme.Surface}|{theme.Text}|{theme.Accent}|{theme.Low}|{theme.TextDim}|{settings.ChargingColor}";

    /// <summary>卡片样式下单张卡片的逻辑尺寸（未被 Viewbox 缩放前的原始尺寸）。</summary>
    internal static Size CardSize(bool vertical) => vertical ? new Size(40, 62) : new Size(58, 40);
    public static IEnumerable<(string Id, string Label)> Styles(bool vertical) =>
        new[] { ("ring", "环内数字"), ("panel", "紧凑面板"), ("card", "迷你卡片"), ("tile", "柔角方块"),
            ("pill", vertical ? "竖向胶囊" : "横向胶囊"), ("battery", "经典电池"),
            ("plain", "轻量数字"), ("multi", "多电量迷你"), ("character", "角色电量"), ("portrait", "我的照片") };

    public TaskbarBatteryStrip(IEnumerable<DeviceInfo> devices, string style, bool showNumber,
        bool vertical, Brush foreground, int lowThreshold)
        : this(devices, style, showNumber, vertical, foreground, lowThreshold, "", "") { }

    public static Brush ResolveBrush(string value, Brush fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        try
        {
            var color = (Color)ColorConverter.ConvertFromString(value);
            return new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
        }
        catch { return fallback; }
    }

    public TaskbarBatteryStrip(IEnumerable<DeviceInfo> devices, string style, bool showNumber,
        bool vertical, Brush foreground, int lowThreshold, string textColor, string batteryColor)
        : this(devices, style, showNumber, vertical, foreground, lowThreshold, textColor, batteryColor, null) { }

    public TaskbarBatteryStrip(IEnumerable<DeviceInfo> devices, string style, bool showNumber,
        bool vertical, Brush foreground, int lowThreshold, string textColor, string batteryColor, Brush themeAccent)
        : this(devices, style, showNumber, vertical, foreground, lowThreshold, textColor, batteryColor, themeAccent, null, null) { }

    public TaskbarBatteryStrip(IEnumerable<DeviceInfo> devices, string style, bool showNumber,
        bool vertical, Brush foreground, int lowThreshold, string textColor, string batteryColor, Brush themeAccent,
        AppSettings appearance, ThemePreset theme, bool screenEdge = false, bool taskbarGlass = false)
    {
        StyleName = taskbarGlass ? "glass" : NormalizeStyle(style);
        bool panel = StyleName == "panel";
        bool card = StyleName is "card" or "glass";
        bool multi = StyleName == "multi";
        appearance ??= new AppSettings();
        bool useEdgeColor = screenEdge && ScreenEdgeWindow.HasCustomColor(appearance);
        if (!useEdgeColor && !appearance.IconHideBackground && theme != null && StyleName is "tile" or "pill" or "battery" or "multi")
            foreground = new SolidColorBrush(theme.Text);
        var textBrush = ResolveBrush(textColor, !useEdgeColor && appearance.IconFollowTheme && theme != null
            ? new SolidColorBrush(theme.Text) : foreground);
        var batteryBrush = ResolveBrush(batteryColor, themeAccent);
        var items = devices.ToArray();
        if (StyleName == "character")
        {
            appearance = appearance.Clone();
            CharacterAssignments.Ensure(appearance, items);
        }
        DeviceCount = items.Length;
        Background = Brushes.Transparent;
        // 矢量绘制：不做位图缩放，任务栏尺寸下文字与图标保持清晰。
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        var stack = new StackPanel { Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal };
        Child = stack;
        if (panel)
            Padding = vertical ? new Thickness(1, 3, 1, 3) : new Thickness(3, 1, 3, 1);
        if (card && !taskbarGlass)
            Padding = vertical ? new Thickness(1, 2, 1, 2) : new Thickness(2, 1, 2, 1);

        var cell = StyleName switch
        {
            "card" or "glass" => CardSize(vertical),
            "tile" when screenEdge && vertical => new Size(50, 50),
            "pill" => vertical ? new Size(40, 64) : new Size(68, 40),
            "battery" => vertical ? new Size(40, 60) : new Size(64, 40),
            "plain" => vertical ? new Size(40, 52) : new Size(64, 40),
            "character" or "portrait" => vertical ? new Size(40, 68) : new Size(76, 40),
            _ => new Size(40, 40)
        };
        // 每张卡片占「本体 + 15px 间隔」，首尾各多出半个间隔，所以整体再加一个间隔。
        double length = Math.Max(1, items.Length) * ((vertical ? cell.Height : cell.Width) + (card ? 15 : 15))
            + (panel ? 8 + Math.Max(0, items.Length - 1) : 0);
        Width = vertical ? cell.Width : length;
        Height = vertical ? length : 40;
        if (multi)
        {
            Background = appearance.IconHideBackground ? Brushes.Transparent :
                new SolidColorBrush(theme?.Surface ?? ThemePreset.C("#1B1F21"));
            BorderThickness = new Thickness(0);
            CornerRadius = new CornerRadius(6);
            Width += vertical ? 0 : 2;
            Height += vertical ? 2 : 0;
            cell = vertical ? new Size(38, 40) : new Size(40, 38);
        }
        for (int i = 0; i < items.Length; i++)
        {
            if (panel && i > 0)
                stack.Children.Add(new Border
                {
                    Background = textBrush, Opacity = .4,
                    Width = vertical ? 24 : 1, Height = vertical ? 1 : 24,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                });
            if (card)
            {
                stack.Children.Add(CreateCard(items[i], showNumber, vertical, textBrush, lowThreshold,
                    taskbarGlass, foreground is SolidColorBrush { Color: var ink } && ink == Colors.Black));
                continue;
            }
            stack.Children.Add(CreateBadge(items[i], StyleName, cell, showNumber, vertical, foreground,
                lowThreshold, textBrush, batteryBrush, appearance, theme));
        }
    }

    /// <summary>
    /// 迷你卡片：半透明圆角底（任务栏透出来）、左上角图标、粗体百分比、底部型号。
    /// 全部用矢量元素，不做图片缩放，所以缩小后不糊。
    /// </summary>
    private static Border CreateCard(DeviceInfo device, bool showNumber, bool vertical, Brush textBrush, int lowThreshold,
        bool glass, bool light)
    {
        var size = CardSize(vertical);
        if (glass) size = vertical ? new Size(size.Width - 4, size.Height) : new Size(size.Width, size.Height - 4);
        const double border = 1;
        var card = new Border
        {
            Name = "TaskbarDevice", DataContext = device,
            Width = size.Width, Height = size.Height,
            CornerRadius = new CornerRadius(7),
            Background = new SolidColorBrush(Color.FromArgb(0x59, 0x10, 0x10, 0x12)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(border),
            ClipToBounds = true,
            // 相邻卡片之间留 15px：两边各 7.5，合起来就是用户要的间隔。
            Margin = vertical ? new Thickness(0, 7.5, 0, 7.5) : new Thickness(7.5, 0, 7.5, 0)
        };
        if (glass) textBrush = ApplyGlassMaterial(card, textBrush, light);
        card.SetBinding(OpacityProperty, new Binding(nameof(DeviceInfo.ValueOpacity)));

        // 只有图标和数字。型号名去掉了：任务栏本来就窄，多一行小字既挤又糊，
        // 具体型号放进 ToolTip 和 AutomationProperties 里，悬停或读屏照样能看到。
        double horizontalMargin = vertical ? 3 : 2;
        double glyphSize = vertical ? 22 : 17;
        double gap = vertical ? 5 : 4;
        var grid = new Grid
        {
            Margin = new Thickness(horizontalMargin, 4, horizontalMargin, 4),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (vertical)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(gap) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        else
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }
        card.Child = grid;

        var glyph = new DeviceGlyph
        {
            Width = glyphSize, Height = glyphSize, Thickness = 2.1,
            GlyphBrush = textBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        glyph.SetBinding(DeviceGlyph.KindProperty, new Binding(nameof(DeviceInfo.Kind)));
        if (vertical) Grid.SetRow(glyph, 0); else Grid.SetColumn(glyph, 0);
        grid.Children.Add(glyph);

        var number = new TextBlock
        {
            Name = "BatteryNumber", Foreground = textBrush,
            FontFamily = new FontFamily("Segoe UI"), FontWeight = FontWeights.Bold,
            FontSize = 16, TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = showNumber ? Visibility.Visible : Visibility.Collapsed,
            IsHitTestVisible = false
        };
        double readingWidth = size.Width - 2 * (horizontalMargin + border) - (vertical ? 0 : glyphSize + gap);
        var reading = new Viewbox
        {
            MaxWidth = readingWidth, StretchDirection = StretchDirection.DownOnly, Child = number,
            Visibility = number.Visibility
        };
        number.SetBinding(TextBlock.TextProperty, new Binding(nameof(DeviceInfo.LevelText)) { Converter = new NumberConverter() });
        if (vertical) Grid.SetRow(reading, 2); else Grid.SetColumn(reading, 2);
        grid.Children.Add(reading);
        PercentageWarningConverter.Bind(number, textBrush, lowThreshold);
        number.SetBinding(ChargeBreath.ActiveProperty, new Binding(nameof(DeviceInfo.IsChargingNumber)));

        foreach (var property in new[] { ToolTipProperty, AutomationProperties.NameProperty })
        {
            var description = new MultiBinding { Converter = new DescriptionConverter() };
            foreach (string name in new[] { nameof(DeviceInfo.Name), nameof(DeviceInfo.LevelText),
                nameof(DeviceInfo.StatusText), nameof(DeviceInfo.IsStale) })
                description.Bindings.Add(new Binding(name));
            card.SetBinding(property, description);
        }
        ToolTipService.SetInitialShowDelay(card, 300);
        return card;
    }

    private static Brush ApplyGlassMaterial(Border card, Brush textBrush, bool light)
    {
        card.CornerRadius = new CornerRadius(11);
        if (SystemParameters.HighContrast)
        {
            card.Background = SystemColors.WindowBrush;
            card.BorderBrush = SystemColors.WindowTextBrush;
            return SystemColors.WindowTextBrush;
        }

        var top = light ? Color.FromArgb(234, 250, 253, 255) : Color.FromArgb(218, 53, 67, 83);
        var bottom = light ? Color.FromArgb(215, 217, 230, 242) : Color.FromArgb(232, 16, 23, 32);
        var rimTop = light ? Color.FromArgb(246, 255, 255, 255) : Color.FromArgb(164, 221, 238, 255);
        var rimBottom = light ? Color.FromArgb(108, 106, 130, 151) : Color.FromArgb(85, 155, 176, 196);
        card.Background = new LinearGradientBrush(top, bottom, 90);
        card.BorderBrush = new LinearGradientBrush(rimTop, rimBottom, 90);
        card.Background.Freeze();
        card.BorderBrush.Freeze();

        // Allow for the extremes of light and dark wallpaper behind the translucent tint.
        Color[] backgrounds = [
            Palette.Mix(Colors.Black, bottom, bottom.A / 255d),
            Palette.Mix(Colors.White, top, top.A / 255d)
        ];
        var ink = textBrush is SolidColorBrush solid ? solid.Color : light ? Colors.Black : Colors.WhiteSmoke;
        return new SolidColorBrush(ColorContrast.Legible(ink, backgrounds));
    }

    private static Grid CreateBadge(DeviceInfo device, string style, Size cell, bool showNumber, bool vertical,
        Brush foreground, int lowThreshold, Brush textBrush, Brush batteryBrush, AppSettings appearance, ThemePreset theme)
    {
        bool panel = style == "panel";
        bool ringStyle = style == "ring";
        bool horizontalPill = style == "pill" && !vertical;
        var badge = new Grid
        {
            Name = "TaskbarDevice", DataContext = device, Background = Brushes.Transparent,
            Width = panel && vertical ? 36 : cell.Width,
            Height = panel && !vertical ? 36 : cell.Height,
            // 相邻设备的间隔统一 15px：两边各 7.5。
            Margin = vertical ? new Thickness(0, 7.5, 0, 7.5) : new Thickness(7.5, 0, 7.5, 0)
        };
        badge.SetBinding(OpacityProperty, new Binding(nameof(DeviceInfo.ValueOpacity)));
        if (style is "character" or "portrait")
        {
            var photo = PhotoAssignments.Resolve(appearance, device);
            var portrait = new CharacterBatteryIcon
            {
                Width = 36, Height = 36, Character = style == "portrait" ? "photo" : CharacterAssignments.Resolve(appearance, device),
                PhotoPath = photo.Path, PhotoZoom = photo.Zoom, PhotoOffsetX = photo.OffsetX, PhotoOffsetY = photo.OffsetY,
                ShowNumber = false, ShowGlyph = false, CompactPhotoBar = style == "portrait", Accent = batteryBrush ?? foreground,
                CompactLowBatteryThreshold = lowThreshold,
                TransparentBackground = appearance.CharacterTransparentBackground,
                Surface = ResolveBrush(appearance.CharacterBackgroundColor, theme != null ? new SolidColorBrush(theme.Surface) : Brushes.Black),
                Low = theme?.Low.A > 0 ? new SolidColorBrush(theme.Low) : Brushes.IndianRed,
                Muted = theme != null ? new SolidColorBrush(theme.TextDim) : Brushes.Gray
            };
            BindingOperations.ClearBinding(badge, OpacityProperty);
            badge.Children.Add(new CharacterDeviceBadge(device, portrait, textBrush, true, vertical, showNumber));
            return Finish(badge, device);
        }
        DeviceBatteryRing ring = null;
        if (ringStyle)
        {
            ring = new DeviceBatteryRing
            {
                GlyphBrush = textBrush, BatteryBrush = batteryBrush, LowBatteryThreshold = lowThreshold,
                ShowGlyph = false, AnimateCharge = true, ContinuousRing = appearance.ContinuousBatteryRing
            };
            ring.SetBinding(DeviceBatteryRing.KindProperty, new Binding(nameof(DeviceInfo.Kind)));
            ring.SetBinding(DeviceBatteryRing.LevelProperty, new Binding(nameof(DeviceInfo.Level)));
            ring.SetBinding(DeviceBatteryRing.ChargingProperty, new Binding(nameof(DeviceInfo.IsChargingActive)));
            ring.SetBinding(DeviceBatteryRing.FullProperty, new Binding(nameof(DeviceInfo.IsFullActive)));
            badge.Children.Add(ring);
        }
        else if (style is "tile" or "pill" or "battery" or "plain")
        {
            var shape = new ReferenceBatteryIcon
            {
                StyleName = style, Compact = true, AnimateCompactCharge = true, Vertical = vertical, Ink = foreground,
                Accent = batteryBrush ?? Brushes.MediumSeaGreen, UseStatusColors = batteryBrush == null,
                LowBatteryThreshold = lowThreshold, IsHitTestVisible = false,
                Surface = theme != null ? new SolidColorBrush(theme.Surface) : new SolidColorBrush(ThemePreset.C("#1B1F21")),
                HideBackground = appearance.IconHideBackground
            };
            shape.SetBinding(ReferenceBatteryIcon.CompactLevelProperty, new Binding(nameof(DeviceInfo.Level)));
            shape.SetBinding(ReferenceBatteryIcon.CompactChargingProperty, new Binding(nameof(DeviceInfo.IsChargingActive)));
            badge.Children.Add(shape);
        }
        // 环样式保持原样：数字居中落在环里，不放图标。环本身就是进度指示，
        // 再塞一个设备图标进去会把两者都挤变形，所以这里单独走一条路。
        if (ringStyle)
        {
            var ringNumber = new TextBlock
            {
                Name = "BatteryNumber", Foreground = textBrush,
                FontFamily = new FontFamily("Segoe UI"), FontWeight = FontWeights.SemiBold,
                FontSize = 12, TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = showNumber ? Visibility.Visible : Visibility.Collapsed,
                IsHitTestVisible = false
            };
            ringNumber.SetBinding(TextBlock.TextProperty,
                new Binding(nameof(DeviceInfo.LevelText)) { Converter = new NumberConverter() });
            PercentageWarningConverter.Bind(ringNumber, textBrush, lowThreshold);
            badge.Children.Add(ringNumber);
            return Finish(badge, device);
        }

        // 图标和数字排成一组，中间固定 5px，整组在格子内居中。
        var row = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        bool stacked = vertical || style is "tile" or "multi";
        if (stacked)
        {
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2) });
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        else
        {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        var glyph = new DeviceGlyph
        {
            Width = showNumber ? (panel ? 13 : 14) : 21,
            Height = showNumber ? (panel ? 13 : 14) : 21,
            Thickness = 1.8, GlyphBrush = textBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        glyph.SetBinding(DeviceGlyph.KindProperty, new Binding(nameof(DeviceInfo.Kind)));
        Grid.SetColumn(glyph, 0);
        row.Children.Add(glyph);

        var number = new TextBlock
        {
            Name = "BatteryNumber", Foreground = textBrush,
            FontFamily = new FontFamily("Segoe UI"), FontWeight = FontWeights.SemiBold,
            FontSize = ringStyle ? 12 : 14,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = showNumber ? Visibility.Visible : Visibility.Collapsed,
            IsHitTestVisible = false
        };
        number.SetBinding(TextBlock.TextProperty, new Binding(nameof(DeviceInfo.LevelText)) { Converter = new NumberConverter() });
        if (style == "battery")
            ApplyBatteryFillContrast(row, glyph, number, textBrush, lowThreshold);
        else PercentageWarningConverter.Bind(number, textBrush, lowThreshold);
        if (stacked) Grid.SetRow(number, 2); else Grid.SetColumn(number, 2);
        row.Children.Add(number);
        badge.Children.Add(row);
        if (style is "panel" or "pill" or "multi")
            number.SetBinding(ChargeBreath.ActiveProperty, new Binding(nameof(DeviceInfo.IsChargingNumber)));
        return Finish(badge, device);
    }

    /// <summary>挂上悬停提示与读屏名称，返回格子本身。</summary>
    private static Grid Finish(Grid badge, DeviceInfo device)
    {
        foreach (var property in new[] { ToolTipProperty, AutomationProperties.NameProperty })
        {
            var description = new MultiBinding { Converter = new DescriptionConverter() };
            foreach (string name in new[] { nameof(DeviceInfo.Name), nameof(DeviceInfo.LevelText),
                nameof(DeviceInfo.StatusText), nameof(DeviceInfo.IsStale) })
                description.Bindings.Add(new Binding(name));
            badge.SetBinding(property, description);
        }
        ToolTipService.SetInitialShowDelay(badge, 300);
        return badge;
    }

    private static void ApplyBatteryFillContrast(Grid row, DeviceGlyph glyph, TextBlock number,
        Brush textBrush, int lowThreshold)
    {
        // The icon and number can cross the edge between the fill and the desktop.
        var lowBattery = new Binding(nameof(DeviceInfo.Level)) { Converter = new LowBatteryConverter(lowThreshold) };
        var outline = new DropShadowEffect { Color = Colors.Black, ShadowDepth = 0, BlurRadius = 2, Opacity = 1 };
        outline.Freeze();
        row.Style = WithLowBatterySetter(typeof(Grid), EffectProperty, outline);
        glyph.ClearValue(DeviceGlyph.GlyphBrushProperty);
        glyph.Style = WithLowBatterySetter(typeof(DeviceGlyph), DeviceGlyph.GlyphBrushProperty, Brushes.White, textBrush);
        number.ClearValue(TextBlock.ForegroundProperty);
        number.Style = WithLowBatterySetter(typeof(TextBlock), TextBlock.ForegroundProperty, Brushes.White, textBrush);

        Style WithLowBatterySetter(Type target, DependencyProperty property, object low, object normal = null)
        {
            var style = new Style(target);
            if (normal != null) style.Setters.Add(new Setter(property, normal));
            var trigger = new DataTrigger { Binding = lowBattery, Value = true };
            trigger.Setters.Add(new Setter(property, low));
            style.Triggers.Add(trigger);
            return style;
        }
    }

    private sealed class LowBatteryConverter(int threshold) : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is int level && AppearanceColors.IsLowBattery(level, threshold);
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }

    private sealed class NumberConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is string text ? text.TrimEnd('%') : value is int level && level >= 0 ? level.ToString(CultureInfo.InvariantCulture) : "\u2014";
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }

    private sealed class DescriptionConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
            $"{values[0]} · {values[1]} · {values[2]}" + (values[3] is true ? " · 上次读数" : "");
        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

}

