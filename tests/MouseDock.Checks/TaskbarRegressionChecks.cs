using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MouseDock.Controls;
using MouseDock.Models;

/// <summary>
/// 任务栏与屏幕右侧共用同一套卡片，这里锁定它的几何约定。
///
/// 来源：合作者 PR #9 的 TaskbarRegressionChecks，按当前 TaskbarBatteryStrip 重写。
/// 旧测试断言的是带型号名的三行卡；现在型号名进了 ToolTip，卡片只剩图标与数字，
/// 所以改测「尺寸按方向切换」「竖排留出上下间隔」这两件事。
/// </summary>
internal static class TaskbarRegressionChecks
{
    internal static void Glass()
    {
        var device = new DeviceInfo { Name = "Mouse", Kind = DeviceKind.Mouse, Level = 78 };
        var settings = new AppSettings { TaskbarStyle = "pill" };
        TaskbarBatteryStrip Create(bool vertical, Brush ink, bool glass) =>
            new([device], settings.TaskbarStyle, true, vertical, ink, 20, "", "", null, settings, null, taskbarGlass: glass);

        Check(Create(false, Brushes.WhiteSmoke, settings.TaskbarGlass).StyleName == "pill", "Glass must be off by default.");
        settings.TaskbarGlass = true;
        var options = new System.Text.Json.JsonSerializerOptions
        {
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
        };
        var decoded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(
            System.Text.Json.JsonSerializer.Serialize(settings.Clone(), options), options);
        Check(decoded!.TaskbarGlass && decoded.TaskbarStyle == "pill", "Both preferences must survive copying and serialization.");
        var canvas = new StackPanel();
        foreach (bool light in new[] { false, true })
        foreach (bool vertical in new[] { false, true })
        {
            var strip = Create(vertical, light ? Brushes.Black : Brushes.WhiteSmoke, settings.TaskbarGlass);
            Check(strip.StyleName == "glass" && strip.DeviceCount == 1, "Glass must only replace the display style.");
            var card = (Border)((StackPanel)strip.Child).Children[0];
            strip.Measure(new Size(strip.Width, strip.Height));
            strip.Arrange(new Rect(0, 0, strip.Width, strip.Height));
            strip.UpdateLayout();
            var number = (TextBlock)((Viewbox)((Grid)card.Child).Children[1]).Child;
            number.GetBindingExpression(TextBlock.TextProperty).UpdateTarget();
            Check(number.Text == "78", $"Glass must show the real reading. Actual: [{number.Text}]");
            device.Level = -1;
            number.GetBindingExpression(TextBlock.TextProperty).UpdateTarget();
            Check(number.Text == "—", "An unavailable reading must stay unknown.");
            device.Level = 78;
            Check(card.ActualWidth == card.Width && card.ActualHeight == card.Height
                && card.Clip == null, "Glass must fit both orientations without clipping.");
            canvas.Children.Add(new Border
            {
                Background = light ? Brushes.Gainsboro : Brushes.MidnightBlue,
                Padding = new Thickness(8), Child = strip
            });
        }
        if (Environment.GetEnvironmentVariable("MOUSEDOCK_GLASS_PREVIEW") is { Length: > 0 } output)
        {
            canvas.Measure(new Size(160, double.PositiveInfinity));
            canvas.Arrange(new Rect(new Size(160, canvas.DesiredSize.Height)));
            var image = new RenderTargetBitmap(320, (int)Math.Ceiling(canvas.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
            image.Render(canvas);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var file = System.IO.File.Create(output);
            encoder.Save(file);
        }

        settings.TaskbarGlass = false;
        Check(Create(false, Brushes.WhiteSmoke, settings.TaskbarGlass).StyleName == "pill", "Disabling glass must recover the ordinary style.");

        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }

    internal static void Run()
    {
        void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        var horizontal = TaskbarBatteryStrip.CardSize(false);
        var vertical = TaskbarBatteryStrip.CardSize(true);

        Check(horizontal.Width > horizontal.Height,
            "横向卡片必须宽扁，否则图标和数字挤在一行里。");
        Check(vertical.Height > vertical.Width,
            "竖向卡片必须窄高，否则上下排列没有空间。");
        Check(vertical.Height >= 60,
            "竖向卡片至少 60 高：图标 24 加数字 22 再加间隔，低于这个数一定贴在一起。");
        Check(Math.Abs(horizontal.Height - vertical.Width) < 0.01,
            "两个方向的短边应当一致，换方向时视觉宽度才稳定。");

        // 样式名归一化：未知值必须回落到 ring，不能返回空串。
        Check(TaskbarBatteryStrip.NormalizeStyle("card") == "card", "已知样式必须原样返回。");
        Check(TaskbarBatteryStrip.NormalizeStyle("nonsense") == "ring", "未知样式必须回落到 ring。");
        Check(TaskbarBatteryStrip.NormalizeStyle(null) == "ring", "空样式必须回落到 ring。");

        // 每个方向都要能列出可用样式，且数量一致。
        var flat = System.Linq.Enumerable.ToList(TaskbarBatteryStrip.Styles(false));
        var tall = System.Linq.Enumerable.ToList(TaskbarBatteryStrip.Styles(true));
        Check(flat.Count == tall.Count, "两个方向的样式数量必须一致。");
        Check(flat.Count >= 6, "样式至少有六种。");
        Check(flat.Exists(s => s.Id == "pill") && tall.Exists(s => s.Id == "pill"),
            "胶囊样式在两个方向都要可选。");

        // 卡片容器能按设备数产出，编号从 1 起算。
        var device = new DeviceInfo
        {
            Id = "regression-card",
            Name = "ROG 游侠2 RX 98 无线版",
            Level = 65,
            Connected = true,
            Kind = DeviceKind.Keyboard
        };
        var strip = new TaskbarBatteryStrip(new[] { device }, "card", true, false,
            Brushes.White, 20, "", "#FFFFFF");
        Check(strip.DeviceCount == 1, "一台设备应当产出一张卡片。");
        Check(strip.StyleName == "card", "样式名必须反映传入值。");

        var two = new TaskbarBatteryStrip(new[] { device, device }, "pill", true, true,
            Brushes.White, 20, "", "#FFFFFF");
        Check(two.DeviceCount == 2, "两台设备应当产出两张卡片。");
        Check(two.StyleName == "pill", "样式名必须是 pill。");
    }
}

