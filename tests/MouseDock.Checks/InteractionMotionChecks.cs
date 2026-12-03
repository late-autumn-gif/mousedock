using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using MouseDock.Controls;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Views;

internal static class InteractionMotionChecks
{
    internal static void DragSliders()
    {
        using var fixture = new AppearanceFixture();
        var pointer = System.Windows.Forms.Cursor.Position;
        var window = new SettingsWindow { Left = 40, Top = 30, Topmost = true, ShowInTaskbar = false };
        fixture.Set("SettingsView", window);
        bool isDown = false;
        try
        {
            window.Show();
            window.SelectSection("appearance");
            TaskbarEmbeddingChecks.Pump(370);

            var single = (RadioButton)window.FindName("AppearanceSingle");
            var mix = (FluidSelectionGrid)single.Parent;
            var mode = (FluidSelectionGrid)window.FindName("ThemeModeChoices");
            var top = (GradientStop)window.FindName("BgTopStop");
            var day = mode.Children.OfType<RadioButton>().Single(choice => Equals(choice.Tag, "light"));
            var night = mode.Children.OfType<RadioButton>().Single(choice => Equals(choice.Tag, "dark"));
            Require(mix.ActualWidth == 56 && mode.ActualWidth == 84, "The appearance tracks were not reduced.");
            Require(single.IsChecked == true && !fixture.Settings.MixAppearanceWithTheme, "Unexpected initial mix.");

            single.Focus();
            Drag(mix, mix.ActualWidth * .75, () => !fixture.Settings.MixAppearanceWithTheme && !single.IsKeyboardFocused);
            Require(fixture.Settings.MixAppearanceWithTheme, "Releasing the two-stop track did not commit.");
            Require(!single.IsKeyboardFocused, "The old appearance stop kept its focus frame after the drag.");
            Capture((FrameworkElement)window.FindName("AppearanceSwitches"), "appearance-slider-after-drag");
            Click(day, () => Require(BackgroundFollows(), "The background lagged behind a clicked appearance switch."));
            Require(fixture.Settings.AppearanceMode == "light", "An inactive stop did not respond to a click.");
            Drag(mode, mode.ActualWidth * .5, () => day.IsChecked == true && BackgroundFollows());
            Require(fixture.Settings.AppearanceMode == "theme", "Releasing at the middle did not select Default.");
            Drag(mode, mode.ActualWidth + 20, () => fixture.Settings.AppearanceMode == "theme" && BackgroundFollows());
            Require(night.IsChecked == true && fixture.Settings.AppearanceMode == "dark",
                "The captured pointer did not select Night when released outside the track.");
            Drag(mix, mix.ActualWidth * .25, () => fixture.Settings.MixAppearanceWithTheme && BackgroundFollows());
            Require(!fixture.Settings.MixAppearanceWithTheme && top.Color == Colors.Black,
                "Returning to monochrome Night did not finish at the black background.");

            bool BackgroundFollows()
            {
                var options = fixture.Settings.Clone();
                string[] modes = ["light", "theme", "dark"];
                double modePosition = mode.ThumbStop;
                int left = (int)modePosition, right = Math.Min(left + 1, 2);
                Color Top(int index, bool blend)
                {
                    options.AppearanceMode = modes[index];
                    options.MixAppearanceWithTheme = blend;
                    return Palette.ResolveTheme(options).BgTop;
                }
                Color expected = Palette.Mix(Palette.Mix(Top(left, false), Top(right, false), modePosition - left),
                    Palette.Mix(Top(left, true), Top(right, true), modePosition - left), mix.ThumbStop);
                return top.Color == expected;
            }

            fixture.Battery.VisibleDevices.Add(new DeviceInfo { Name = "耳机测试设备", Kind = DeviceKind.Headset, Level = 86 });
            var audioWindow = new DockWindow(new WallpaperEngineSource().ReadAsync,
                () => new(new([], null), new([], null))) { Left = 80, Top = 100, Topmost = true };
            fixture.Set("Dock", audioWindow);
            try
            {
                audioWindow.Show();
                audioWindow.ApplyTheme(MouseDock.App.Theme, false);
                audioWindow.Activate();
                TaskbarEmbeddingChecks.Pump(400);
                var buttons = VisualChildren(audioWindow).OfType<FluidSelectionGrid>().Single(track => track.DragFromTrack && track.IsVisible);
                var stops = buttons.Children.OfType<Button>().ToArray();
                var apply = typeof(DockWindow).GetMethod("OnAudioOutputClick", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .CreateDelegate<RoutedEventHandler>(audioWindow);
                var requested = new List<object>();
                foreach (var stop in stops)
                {
                    // 经过真实卡片的鼠标路由验证请求，测试不更改系统默认音频。
                    stop.Click -= apply;
                    stop.Click += (sender, _) => requested.Add(((Button)sender).Tag);
                }
                DockWindow.ShowAudioSelection(buttons, new([], null));
                Require(buttons.DisplayedThumb.IsEmpty, "An unknown playback endpoint showed a false selection.");
                Drag(buttons, buttons.ActualWidth * .75, () => requested.Count == 0, buttons.ActualWidth * .25);
                Require(requested.SequenceEqual(new object[] { "headset" }) && buttons.DisplayedThumb.IsEmpty,
                    "Dragging from an unselected audio track should route once and wait for confirmation.");
                buttons.Select(stops[1]);
                TaskbarEmbeddingChecks.Pump(330);
                Require(buttons.DisplayedThumb.X > buttons.ActualWidth / 2 - 2, "The audio slider did not show the confirmed device.");
                Capture((FrameworkElement)buttons.Parent, "headset-slider-after-confirmation");
                Drag(buttons, buttons.ActualWidth * .25, () => requested.Count == 1);
                Require(requested.Last().Equals("speaker") && requested.Count == 2, "Dragging the confirmed thumb back did not switch.");
                Click(stops[0]);
                Require(requested.Last().Equals("speaker") && requested.Count == 3, "Clicking the other audio stop did not switch.");
            }
            finally { audioWindow.Close(); }
        }
        finally
        {
            if (isDown) mouse_event(0x04, 0, 0, 0, UIntPtr.Zero);
            window.Close();
            System.Windows.Forms.Cursor.Position = pointer;
        }

        void Drag(FluidSelectionGrid track, double end, Func<bool> unchanged, double? from = null)
        {
            Rect start = track.DisplayedThumb;
            double x = from ?? (start.X + start.Width / 2);
            double y = track.ActualHeight / 2;
            Move(track, x, y);
            Press();
            Require(track.IsMouseCaptured, $"The thumb did not capture the held pointer. Audio={track.DragFromTrack}, " +
                $"start={start}, pointer={System.Windows.Input.Mouse.GetPosition(track)}, over={track.IsMouseOver}, " +
                $"active={Window.GetWindow(track).IsActive}, captured={System.Windows.Input.Mouse.Captured}");
            Move(track, (x + end) / 2, y);
            var moving = track.DisplayedThumb;
            Require(!moving.IsEmpty && ((moving.X + moving.Width / 2) - x) * Math.Sign(end - x) > 5 && unchanged(),
                "The thumb did not follow the pointer, or the selection committed before release.");
            Move(track, end, y);
            Release();
            Require(!track.IsMouseCaptured, "The slider retained capture after release.");
            TaskbarEmbeddingChecks.Pump(330);
        }

        void Click(FrameworkElement item, Action? inFlight = null)
        {
            Move(item, item.ActualWidth / 2, item.ActualHeight / 2);
            Press();
            Release();
            inFlight?.Invoke();
            TaskbarEmbeddingChecks.Pump(330);
        }

        static void Move(FrameworkElement element, double x, double y)
        {
            var point = element.PointToScreen(new Point(x, y));
            System.Windows.Forms.Cursor.Position = new System.Drawing.Point((int)point.X, (int)point.Y);
            TaskbarEmbeddingChecks.Pump(70);
        }

        void Press()
        {
            mouse_event(0x02, 0, 0, 0, UIntPtr.Zero);
            isDown = true;
            TaskbarEmbeddingChecks.Pump(70);
        }

        void Release()
        {
            mouse_event(0x04, 0, 0, 0, UIntPtr.Zero);
            isDown = false;
            TaskbarEmbeddingChecks.Pump(70);
        }

        static IEnumerable<DependencyObject> VisualChildren(DependencyObject root)
        {
            yield return root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in VisualChildren(VisualTreeHelper.GetChild(root, i))) yield return child;
        }

        static void Capture(FrameworkElement element, string name)
        {
            var origin = element.PointToScreen(new Point());
            var end = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
            using var image = new System.Drawing.Bitmap((int)(end.X - origin.X), (int)(end.Y - origin.Y));
            using var graphics = System.Drawing.Graphics.FromImage(image);
            graphics.CopyFromScreen(new System.Drawing.Point((int)origin.X, (int)origin.Y), System.Drawing.Point.Empty, image.Size);
            System.IO.Directory.CreateDirectory("artifacts");
            image.Save($"artifacts/{name}.png", System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);

    internal static void SelectionAndTilt()
    {
        var grid = new FluidSelectionGrid { Width = 240, Height = 36, Columns = 3, Fill = Brushes.CadetBlue };
        var choices = Enumerable.Range(0, 3).Select(i => new RadioButton { Content = i.ToString(), GroupName = "Motion" }).ToArray();
        foreach (var choice in choices) grid.Children.Add(choice);
        choices[0].IsChecked = true;
        var window = new Window { Content = grid, ShowActivated = false, ShowInTaskbar = false, Left = -2400 };
        try
        {
            window.Show();
            window.UpdateLayout();
            var highlight = (DependencyProperty)typeof(FluidSelectionGrid)
                .GetField("HighlightProperty", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            double left = ((Rect)grid.GetValue(highlight)).Left;
            choices[1].IsChecked = true;
            if (SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
            {
                TaskbarEmbeddingChecks.Pump(95);
                double inFlight = ((Rect)grid.GetValue(highlight)).Left;
                Require(inFlight > left && inFlight < left + 80, "The selection highlight jumped instead of moving.");
            }
            TaskbarEmbeddingChecks.Pump(290);
            Require(Math.Abs(((Rect)grid.GetValue(highlight)).Left - left - 80) < 1, "The selection missed its destination.");

            var motion = new HoverCardMotion();
            var area = new Rect(0, 0, 420, 220);
            var content = new Rect(15, 13, 390, 194);
            motion.Follow(new Point(402, 201));
            var transform = motion.ContentTransform(area, content, motion.Strength);
            if (SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
                Require(Math.Abs(transform.M12) + Math.Abs(transform.M21) > .01,
                    "The card content stayed flat while its edge moved.");
            motion.Leave();
            TaskbarEmbeddingChecks.Pump(235);
            Require(motion.ContentTransform(area, content, motion.Strength).IsIdentity, "The card did not return to neutral.");
        }
        finally { window.Close(); }
    }

    internal static void SettingsLocalHover()
    {
        using var fixture = new AppearanceFixture();
        fixture.Settings.SurfaceMode = "taskbar";
        fixture.Settings.AppearanceMode = "dark";
        var originalPointer = System.Windows.Forms.Cursor.Position;
        var window = new SettingsWindow { Left = 40, Top = 30, Topmost = true, ShowInTaskbar = false };
        try
        {
            window.Show();
            window.SelectSection("display");
            window.ApplyTheme(Palette.ResolveTheme(fixture.Settings), false);
            TaskbarEmbeddingChecks.Pump(420);
            var first = (RadioButton)window.FindName("RingContinuous");
            var second = (RadioButton)window.FindName("RingSegmented");
            var card = (HoverCard)first.Template.FindName("ChoiceHit", first);
            var neighbor = (HoverCard)second.Template.FindName("ChoiceHit", second);
            var parent = (FrameworkElement)((FrameworkElement)first.Parent).Parent;
            Point initial = parent.PointToScreen(new Point());
            Require(card.GlowRadius <= 30 && VisualAncestors(card).Skip(1).All(element => element is not HoverCard),
                "A settings group still participates in hover, or the local spotlight is too large.");

            Move(card, .22);
            var left = card.Child.RenderTransform.Value;
            Move(card, .78);
            var right = card.Child.RenderTransform.Value;
            if (SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
                Require(left.OffsetY < -1 && right.OffsetY < -1 && left.M12 * right.M12 < 0,
                    $"The hovered ring option did not lift and change tilt direction. {left} / {right}");
            Require(neighbor.Child.RenderTransform.Value.IsIdentity && parent.PointToScreen(new Point()) == initial,
                "The adjacent option or group moved.");
            var root = (FrameworkElement)window.Content;
            var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth),
                (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            image.Render(root);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
            System.IO.Directory.CreateDirectory("artifacts");
            using (var output = System.IO.File.Create("artifacts/settings-local-hover.png")) png.Save(output);

            var outside = window.PointToScreen(new Point(window.ActualWidth / 2, 22));
            System.Windows.Forms.Cursor.Position = new System.Drawing.Point((int)outside.X, (int)outside.Y);
            TaskbarEmbeddingChecks.Pump(240);
            Require(card.Child.RenderTransform.Value.IsIdentity, "The local option did not settle after the pointer left.");
        }
        finally
        {
            window.Close();
            System.Windows.Forms.Cursor.Position = originalPointer;
        }

        static IEnumerable<DependencyObject> VisualAncestors(DependencyObject element)
        {
            for (DependencyObject? current = element; current != null; current = VisualTreeHelper.GetParent(current))
                yield return current;
        }

        static void Move(HoverCard card, double x)
        {
            var point = card.PointToScreen(new Point(card.ActualWidth * x, card.ActualHeight * .52));
            System.Windows.Forms.Cursor.Position = new System.Drawing.Point((int)point.X, (int)point.Y);
            TaskbarEmbeddingChecks.Pump(110);
        }
    }

    internal static void RemovedWaterStyle()
    {
        var previous = SettingsStore.TestDirectory;
        SettingsStore.TestDirectory = System.IO.Path.GetFullPath("artifacts/removed-water-style");
        try
        {
            SettingsStore.Save(new AppSettings { IconStyle = "water", TaskbarStyle = "water", EdgeStyle = "WATER" });
            var loaded = SettingsStore.Load();
            Require(loaded.IconStyle == "ring" && loaded.TaskbarStyle == "ring" && loaded.EdgeStyle == "ring",
                "A saved water style did not fall back to the default ring.");
            Require(!IconWindow.StyleChoices.Any(s => s.Item1 == "water") &&
                !TaskbarBatteryStrip.Styles(false).Any(s => s.Id == "water") &&
                !TaskbarBatteryStrip.Styles(true).Any(s => s.Id == "water") &&
                TaskbarBatteryStrip.NormalizeStyle("water") == "ring", "A display surface still offers the water style.");
            SettingsStore.Save(new AppSettings { IconStyle = "water", TaskbarStyle = "card", EdgeStyle = "pill" });
            loaded = SettingsStore.Load();
            Require(loaded.IconStyle == "ring" && loaded.TaskbarStyle == "card" && loaded.EdgeStyle == "pill",
                "Migrating the removed icon style affected other choices.");
        }
        finally { SettingsStore.TestDirectory = previous; }
    }

    internal static void RefreshArc()
    {
        using var fixture = new AppearanceFixture();
        using var scanGate = new ManualResetEventSlim();
        using var service = new BatteryService(fixture.Settings, new BlockingSource(scanGate), false);
        fixture.Set("Battery", service);
        var dock = new DockWindow { ShowActivated = false, ShowInTaskbar = false, Left = -2400 };
        fixture.Set("Dock", dock);
        dock.Show();
        var button = (Button)dock.FindName("RefreshDevicesButton");
        var arc = (Grid)dock.FindName("RefreshSpinner");
        try
        {
            _ = dock.Dispatcher.BeginInvoke(() => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            TaskbarEmbeddingChecks.Pump(125);
            Require(arc.IsVisible, "The refresh arc disappeared before the scan completed.");
            if (SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
                Require(Math.Abs(((RotateTransform)arc.RenderTransform).Angle) > 2, "The refresh arc did not rotate.");
            scanGate.Set();
            for (int i = 0; i < 30 && arc.IsVisible; i++) TaskbarEmbeddingChecks.Pump(40);
            Require(!arc.IsVisible, "The refresh arc stayed visible after the scan settled.");
        }
        finally { scanGate.Set(); }
    }

    private sealed class BlockingSource(ManualResetEventSlim gate) : IBatterySource
    {
        public string Key => "json";
        public string Label => "Refresh fixture";
        public IEnumerable<DeviceInfo> Read()
        {
            gate.Wait(TimeSpan.FromSeconds(3));
            return [];
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
