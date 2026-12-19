using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MouseDock.Controls;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;
using MouseDock.Views;
using Forms = System.Windows.Forms;

internal static class HomeLayoutChecks
{
    private const string Output = "artifacts/home-layout";
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static void HoverSurfaces()
    {
        // 在测试窗口内部重放 WPF 的悬停属性链，不移动用户的系统指针。
        var key = (DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey",
            BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var failures = new List<string>();
        foreach (var theme in new[] { "dark", "light" }.Concat(ThemePreset.Presets.Select(p => p.Id)))
        {
            using var fixture = new AppearanceFixture();
            fixture.Settings.AppearanceMode = theme == "light" ? "light" : "dark";
            fixture.Settings.MixAppearanceWithTheme = theme is not ("dark" or "light");
            fixture.Settings.ThemeId = fixture.Settings.MixAppearanceWithTheme ? theme : "resident";
            fixture.Set("Theme", Palette.ResolveTheme(fixture.Settings));
            var device = fixture.Battery.VisibleDevices.Single();
            device.Name = "MCHOSE A7 V3 Pro";
            device.Kind = DeviceKind.Mouse;
            device.Dpi = 1600;
            device.Level = 12;
            var kinds = Enum.GetValues<HomeKind>();
            fixture.Settings.Home.Tiles = kinds.Select(k => new HomeTile(k,
                k is HomeKind.Device or HomeKind.Battery ? device.Id : "")).ToList();
            var dock = new DockWindow((_, _) => Task.FromResult<WallpaperContent?>(null),
                () => new(new([], null), new([], null)))
                { Left = 60, Top = 70, ShowActivated = false, ReadDriverApps = () => new() };
            fixture.Set("Dock", dock);
            dock.Show();
            dock.ApplyTheme(MouseDock.App.Theme, false);
            TaskbarEmbeddingChecks.Pump(340);
            var board = (HomeBoard)dock.FindName("HomeGrid");
            Check(board.Children.Count == kinds.Length, "Missing widget in hover fixture");
            var faces = Tree(board).OfType<HomeCard>().ToArray();
            Check(faces.Length == kinds.Length && faces.All(face => face.Background == null &&
                face.SurfaceBrush != null), "The inner content must not double-paint the card background");
            if (theme == "dark") Capture(dock, "hover-idle");
            int[] Frame()
            {
                dock.UpdateLayout();
                var bitmap = new RenderTargetBitmap((int)dock.ActualWidth, (int)dock.ActualHeight,
                    96, 96, PixelFormats.Pbgra32);
                bitmap.Render(dock);
                var pixels = new int[bitmap.PixelWidth * bitmap.PixelHeight];
                bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
                return pixels;
            }
            void Verify(FrameworkElement root, string title)
            {
                var target = root.InputHitTest(new Point(14, 14)) as DependencyObject;
                Check(target != null, $"Missing hit area on {title}");
                var path = new List<UIElement>();
                for (var el = target; el != null && el != dock; el = VisualTreeHelper.GetParent(el))
                    if (el is UIElement ui) path.Add(ui);
                Check(path.Contains(root), "Hover did not reach the widget");
                int[] before = Frame();
                try
                {
                    foreach (var ui in path) ui.SetValue(key, true);
                    TaskbarEmbeddingChecks.Pump(30);
                    Check((bool)root.GetValue(UIElement.IsMouseOverProperty), "WPF hover not active");
                    int changed = before.Zip(Frame()).Count(pair => pair.First != pair.Second);
                    Console.WriteLine($"{theme} {title}: {changed} changed pixels");
                    if (theme == "dark") Capture(dock, "hover-" + title);
                    if (changed > 0) failures.Add(theme + "/" + title);
                }
                finally { foreach (var ui in path) ui.ClearValue(key); }
                TaskbarEmbeddingChecks.Pump(25);
                Check(before.SequenceEqual(Frame()), $"Residual layer on {theme}/{title}");
            }
            for (int i = 0; i < kinds.Length; i++) Verify((FrameworkElement)board.Children[i], kinds[i].ToString());
            fixture.Settings.Home.Tiles = [];
            dock.RefreshDevices();
            TaskbarEmbeddingChecks.Pump(100);
            Verify(Tree(dock).OfType<Border>().Single(b => b.Name == "Row" && b.IsVisible), "List");
            dock.Close();
        }
        Check(failures.Count == 0, "Hover changed the card surface: " + string.Join(", ", failures));
    }

    internal static void CompactDpi()
    {
        using var fixture = new AppearanceFixture();
        fixture.Settings.AppearanceMode = "dark";
        fixture.Settings.MixAppearanceWithTheme = false;
        fixture.Set("Theme", Palette.ResolveTheme(fixture.Settings));
        fixture.Battery.VisibleDevices.Clear();
        var device = new DeviceInfo
        {
            Id = "instance-compact-dpi", Name = "MCHOSE A7 V3 Pro", Selected = true,
            Kind = DeviceKind.Mouse, Level = 76, Detail = "3837:1018",
            ConfirmedModel = "MCHOSE A7 V3 Pro", PeripheralConfirmed = true,
            Connected = true, RecognitionEnabled = true
        };
        fixture.Battery.VisibleDevices.Add(device);
        device.DpiSettings = new MouseDpiState(2, 2, 6, false,
            [400, 800, 1600, 3200, 6400, 42000], Identity: "MCHOSE A7 V3 Pro");
        device.Dpi = 1600;
        device.DpiCapturedAt = DateTimeOffset.UtcNow;
        fixture.Settings.Home.Tiles = [new(HomeKind.Device, device.Id)];
        var dpiField = typeof(MouseDock.App).GetField("_dpiService", BindingFlags.Static | BindingFlags.NonPublic)!;
        object? previousDpi = dpiField.GetValue(null);
        var dpiPreferences = new DevicePreferences(fixture.Settings);
        var backend = new CompactDpiBackend(device);
        dpiField.SetValue(null, new DpiService(backend, () => false,
            () => dpiPreferences, 2000));
        var dock = new DockWindow((_, _) => Task.FromResult<WallpaperContent?>(null),
            () => new(new([], null), new([], null)))
        { Left = 60, Top = 70, ShowActivated = false };
        fixture.Set("Dock", dock);
        try
        {
            dock.ApplyTheme(MouseDock.App.Theme, false);
            dock.Show();
            TaskbarEmbeddingChecks.Pump(320);
            var badge = Tree(dock).OfType<Button>()
                .FirstOrDefault(b => b.Name == "DeviceDpiButton" && b.IsVisible && ReferenceEquals(b.DataContext, device))!;
            Check(badge != null, "Compact home tile did not realize a visible DPI badge.");
            Check(MouseDock.App.SupportsDpi(device), "Compact DPI fixture is not a supported DPI device.");
            Check(ToolTipService.GetInitialShowDelay(badge) == 500, "Compact DPI badge must show its full name after half a second.");
            string tooltip = badge!.ToolTip as string ?? "";
            Check(tooltip.Contains(device.DisplayName) && tooltip.Contains("1600 DPI"),
                "DPI badge tooltip lost the full device identity or current value.");
            var title = Tree(badge).OfType<TextBlock>().FirstOrDefault(t => t.Name == "DpiSettingTitle")!;
            var value = Tree(badge).OfType<TextBlock>().FirstOrDefault(t => t.Name == "DpiSettingValue")!;
            Check(title != null && value != null, "Compact DPI badge lost its identity blocks.");
            Check(value!.Text == "1600 DPI" && value.Visibility == Visibility.Visible && title!.Visibility == Visibility.Collapsed &&
                badge.ActualHeight <= 30 && Math.Abs(badge.ActualWidth - Tree(dock).OfType<HomeCard>().Single().ActualWidth) <= 1,
                "Small home tile must show the current DPI value as its single compact badge.");

            Capture(dock, "compact-collapsed");
            Click(badge);
            TaskbarEmbeddingChecks.Pump(240);
            var editor = Tree(dock).OfType<DpiEditor>().FirstOrDefault()!;
            Check(editor != null, "Clicking the compact DPI badge did not open an inline editor.");
            editor!.UpdateLayout();
            Check(editor.ActualWidth <= 140 && editor.StageSelector.ActualWidth <= editor.ActualWidth,
                $"Inline DPI overflowed the small tile: editor={editor.ActualWidth:F1}, stages={editor.StageSelector.ActualWidth:F1}.");
            Check(!editor.CurrentText.IsVisible && !editor.StatusText.IsVisible,
                "Expanded compact DPI repeated the current value or added status text.");
            Check(editor.StageSelector.Items.Count == 6,
                $"Available DPI stages were not listed: count={editor.StageSelector.Items.Count}.");
            Capture(dock, "wheel-first");
            var chipLabels = new List<string>();
            var columnLefts = new List<double>();
            var columnTops = new List<double>();
            foreach (var item in editor.StageSelector.ItemsSource!.Cast<object>())
            {
                var container = (ListBoxItem)editor.StageSelector.ItemContainerGenerator.ContainerFromItem(item)!;
                Check(container.Background == Brushes.Transparent && container.BorderThickness == new Thickness(0),
                    "DPI value rows must not draw boxes or borders.");
                chipLabels.Add(Tree(container).OfType<TextBlock>()
                    .Select(t => t.Text).FirstOrDefault(t => !string.IsNullOrEmpty(t)) ?? "");
                var origin = container.TransformToVisual(editor.StageSelector).Transform(new Point(0, 0));
                columnLefts.Add(origin.X);
                columnTops.Add(origin.Y);
            }
            Check(columnLefts.Max() - columnLefts.Min() > 3 && columnTops[1] < columnTops[2] && columnTops[2] < columnTops[3],
                "DPI values should curve around the center selection.");
            string[] expected = ["400", "800", "1600", "3200", "6400", "42000"];
            Check(chipLabels.SequenceEqual(expected),
                "Compact DPI list must show supported DPI values, not stage numbers: " + string.Join(", ", chipLabels));
            string[] visibleTexts = Tree(editor.StageSelector).OfType<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text).ToArray();
            Check(visibleTexts.SequenceEqual(expected),
                "Expanded compact DPI must contain only DPI numbers: " + string.Join(", ", visibleTexts));
            var decorative = Tree(editor.StageSelector).OfType<Border>().Where(b => b.IsVisible)
                .Where(b => b.Background is not null && b.Background != Brushes.Transparent ||
                            b.BorderThickness != new Thickness(0))
                .Select(b => $"{b.Name ?? "<unnamed>"} bg={b.Background} thickness={b.BorderThickness} parent={b.TemplatedParent?.GetType().Name ?? "none"}")
                .ToArray();
            Check(decorative.Length == 0,
                "Expanded compact DPI still draws decorative borders or backgrounds: " + string.Join(" | ", decorative));
            var host = Tree(dock).OfType<Border>().FirstOrDefault(b => b.Name == "DpiInlineHost")!;
            Check(host != null && host.Background == Brushes.Transparent && host.BorderThickness == new Thickness(0),
                "Expanded compact DPI must not sit inside a framed host.");

            AssertAnchored(badge, editor);
            editor.StageSelector.SelectedIndex = 1;
            TaskbarEmbeddingChecks.Pump(200);
            Check(editor.ValueEditor.Text == "800" && device.Dpi == 800 && editor.StageSelector.SelectedIndex == 1 &&
                  Tree(editor.StageSelector).OfType<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text).SequenceEqual(expected),
                "Selecting another DPI stage added elements or previewed an invalid value.");
            AssertAnchored(badge, editor);
            _ = editor.RefreshAsync();
            TaskbarEmbeddingChecks.Pump(220);
            Check(editor.ActualWidth <= 140 && editor.StageSelector.Items.Count == 6,
                "Rereading DPI restored the oversized compact layout.");
            Capture(dock, "compact-dpi");
            Check(editor.Details.Overview.IsVisible && editor.Details.Custom.IsVisible &&
                editor.Details.TranslatePoint(new Point(0, editor.Details.ActualHeight), dock).Y <=
                editor.Wheel.TranslatePoint(new Point(), dock).Y, "Half tile did not stack the DPI details and wheel.");
            int countBeforeClose = backend.Applies;
            Turn(editor.Wheel, -120);
            badge.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            TaskbarEmbeddingChecks.Pump(220);
            CheckArrow(badge, 0);
            TaskbarEmbeddingChecks.Pump(180);
            Check(backend.Applies == countBeforeClose, "Closing a wheel committed a pending selection.");
            Check(!Tree(dock).OfType<DpiEditor>().Any() && !host!.IsVisible,
                "Second badge click must collapse the list.");
            badge.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            TaskbarEmbeddingChecks.Pump(220);
            Check(Tree(dock).OfType<DpiEditor>().Count() == 1 &&
                Window.GetWindow(Tree(dock).OfType<DpiEditor>().Single()) == dock,
                "Reopening must stay inline with only one list.");
            dock.CloseInlineDpi();
            fixture.Settings.Home.Tiles = [new(HomeKind.Device, device.Id, true)];
            dock.RefreshDevices();
            TaskbarEmbeddingChecks.Pump(160);
            var wide = Tree(dock).OfType<Button>().Single(b => b.Name == "DeviceDpiButton" && b.IsVisible);
            Click(wide);
            TaskbarEmbeddingChecks.Pump(240);
            AssertAnchored(wide, Tree(dock).OfType<DpiEditor>().Single(e => e.IsVisible));
            dock.CloseInlineDpi();
            fixture.Settings.Home.Tiles = [];
            dock.RefreshDevices();
            TaskbarEmbeddingChecks.Pump(160);
            var rowButton = Tree(dock).OfType<Button>().Single(b => b.Name == "DeviceDpiButton" &&
                b.IsVisible && ReferenceEquals(b.DataContext, device));
            CheckArrow(rowButton, 0);
            Capture(dock, "row-collapsed");
            for (int i = 0; i < 3; i++)
            {
                rowButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                TaskbarEmbeddingChecks.Pump(40);
            }
            TaskbarEmbeddingChecks.Pump(240);
            var rowList = Tree(dock).OfType<DpiEditor>().Single(e => e.IsVisible);
            Check(rowList.StageSelector.Items.Count == 6 &&
                rowList.TranslatePoint(new Point(), dock).Y >= rowButton.TranslatePoint(new Point(0, rowButton.ActualHeight), dock).Y,
                "The full-width list must appear directly below the DPI row.");
            Capture(dock, "row-dpi");
            Check(rowList.Details.Ordinal.Text == "3 / 6" && rowList.Details.Phase.Text == "当前档位" &&
                rowList.Details.Marks.Children.Count == 6 && rowList.ValueEditor.IsEnabled && rowList.SaveButton.IsEnabled &&
                rowList.Details.TranslatePoint(new Point(rowList.Details.ActualWidth, 0), dock).X <=
                rowList.Wheel.TranslatePoint(new Point(), dock).X, "Missing or overlapping stage details and custom DPI.");
            int originalWrites = backend.Applies;
            foreach (string invalid in new[] { "", "1.2", "-1", "199", "42001", "1600" })
            {
                rowList.ValueEditor.Text = invalid;
                Click(rowList.SaveButton);
                Check(rowList.StatusText.IsVisible && device.Dpi == 1600 && backend.Applies == originalWrites,
                    "Invalid or unchanged DPI must not be written.");
            }
            rowList.ValueEditor.Text = "1234";
            TaskbarEmbeddingChecks.Pump(370);
            Check(device.Dpi == 1600 && backend.Applies == originalWrites, "Typing alone wrote a DPI value.");
            Click(rowList.SaveButton);
            TaskbarEmbeddingChecks.Pump(280);
            Check(device.Dpi == 1234 && backend.Applies == originalWrites + 1 && rowList.StageSelector.SelectedIndex == 2 &&
                device.DpiSettings.Values.SequenceEqual(new[] { 400, 800, 1234, 3200, 6400, 42000 }) &&
                rowList.Details.Phase.Text == "当前档位", "Custom value did not preserve and confirm the other stages.");
            Capture(dock, "custom-dpi");
            _ = rowList.RefreshAsync();
            TaskbarEmbeddingChecks.Pump(260);
            AssertAnchored(rowButton, rowList);
            var root = (Border)dock.Content;
            root.Width = 414;
            TaskbarEmbeddingChecks.Pump(100);
            AssertAnchored(rowButton, rowList);
            root.Width = 288;
            TaskbarEmbeddingChecks.Pump(100);
            AssertAnchored(rowButton, rowList);
            void CheckArrow(Button trigger, double expectedAngle)
            {
                var arrow = Tree(trigger).OfType<System.Windows.Shapes.Path>().Single(p => p.Name == "DpiChevron");
                var angle = (arrow.RenderTransform as RotateTransform)?.Angle ?? 0;
                Check(Math.Abs(angle - expectedAngle) < .1, $"DPI chevron angle {angle}, expected {expectedAngle}.");
            }
            void AssertAnchored(Button trigger, DpiEditor list)
            {
                CheckArrow(trigger, 90);
                var anchor = Tree(trigger).OfType<TextBlock>().Single(t => t.Name == "DpiSettingValue");
                double Center(FrameworkElement element) => element.TranslatePoint(new Point(element.ActualWidth / 2, 0), dock).X;
                var labels = Tree(list.StageSelector).OfType<TextBlock>().Where(t => t.IsVisible).ToArray();
                Check(labels.Length == 6, "Expected all six stage numbers.");
                int active = list.StageSelector.SelectedIndex;
                var chosen = labels[active];
                Check(Math.Abs(Center(chosen) - Center(anchor)) <= 1.5,
                    $"Selected DPI at {Center(chosen):F1}, badge value at {Center(anchor):F1}.");
                Check(Math.Abs(chosen.TranslatePoint(new Point(0, chosen.ActualHeight / 2), list.Wheel).Y - list.Wheel.ActualHeight / 2) < 1.5,
                    "The active stage must be at wheel height center.");
                foreach (var label in labels.Where((_, index) => Math.Abs(index - active) <= 1))
                {
                    var point = label.TranslatePoint(new Point(label.ActualWidth / 2, label.ActualHeight / 2), dock);
                    Check(ReferenceEquals(dock.InputHitTest(point), label), $"DPI {label.Text} hit target did not move with its text.");
                }
                Check(!dock.CanDragCardFrom(list.Wheel.Rail), "Sliding DPI would move the whole dock.");
            }
            static void Turn(DpiWheel wheel, int delta)
            {
                var input = new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, delta)
                {
                    RoutedEvent = UIElement.PreviewMouseWheelEvent
                };
                wheel.Stages.RaiseEvent(input);
                Check(input.Handled, "The wheel gesture leaked into the device list.");
            }

            var wheel = rowList.Wheel;
            int writes = backend.Applies;
            Turn(wheel, -60);
            Check(wheel.PreviewIndex == 2, "Partial wheel tick must not switch.");
            Turn(wheel, -60);
            Turn(wheel, -120);
            TaskbarEmbeddingChecks.Pump(185);
            Check(rowList.Details.Phase.Text == "预选档位" && rowList.Details.Ordinal.Text == "5 / 6" &&
                !rowList.SaveButton.IsEnabled && rowList.ValueEditor.Text == "1600", "Preview must not replace the confirmed custom value.");
            Check(wheel.PreviewIndex == 4 && Math.Abs(wheel.Position - 4) < .01 &&
                device.Dpi == 1600 && backend.Applies == writes, "Scrolling wrote before settling.");
            TaskbarEmbeddingChecks.Pump(370);
            Check(device.Dpi == 6400 && backend.Applies == ++writes && wheel.Stages.SelectedIndex == 4,
                $"Expected one final wheel switch. DPI={device.Dpi} writes={backend.Applies}");
            Turn(wheel, -1200);
            TaskbarEmbeddingChecks.Pump(520);
            Check(device.Dpi == 42000 && backend.Applies == ++writes && wheel.PreviewIndex == 5,
                "Wheel overshot the last stage.");
            Turn(wheel, -120);
            TaskbarEmbeddingChecks.Pump(400);
            Check(backend.Applies == writes, "Wheel rewrote the last stage at the boundary.");
            wheel.BeginSlide(wheel.Rail.ActualHeight - 11);
            wheel.DragTo(wheel.Rail.ActualHeight / 2);
            TaskbarEmbeddingChecks.Pump(410);
            Check(Math.Abs(wheel.Position - 2.5) < .01 && device.Dpi == 42000 && backend.Applies == writes,
                "Dragging should preview smoothly without applying even after a pause.");
            wheel.FinishSlide(0);
            TaskbarEmbeddingChecks.Pump(280);
            Check(device.Dpi == 400 && backend.Applies == ++writes && wheel.Stages.SelectedIndex == 0,
                "Slider release did not commit exactly the first stage.");
            wheel.BeginSlide(11);
            wheel.DragTo(100);
            wheel.Reset();
            wheel.FinishSlide(100);
            TaskbarEmbeddingChecks.Pump(360);
            Check(device.Dpi == 400 && backend.Applies == writes && wheel.Position == 0,
                "Cancelling a slide must discard its unconfirmed target.");
            wheel.Rail.Value = 2;
            TaskbarEmbeddingChecks.Pump(520);
            Check(device.Dpi == 1600 && backend.Applies == ++writes, "Accessible slider change must commit once.");
            backend.ReadOnly = true;
            _ = rowList.RefreshAsync();
            TaskbarEmbeddingChecks.Pump(270);
            Check(!rowList.Details.Custom.IsVisible && !rowList.SaveButton.IsEnabled && !wheel.Rail.IsEnabled &&
                rowList.StatusText.IsVisible && rowList.Details.Overview.IsVisible,
                "Read-only stage table exposed writable actions.");
            backend.ReadOnly = false;
            backend.Duplicate = true;
            _ = rowList.RefreshAsync();
            TaskbarEmbeddingChecks.Pump(280);
            string[] duplicate = Tree(wheel.Stages).OfType<TextBlock>().Select(t => t.Text).Take(2).ToArray();
            Check(duplicate.SequenceEqual(new[] { "800 · 1档", "800 · 2档" }), "Duplicate stage identities were lost: " + string.Join(",", duplicate));
            Capture(dock, "duplicate-dpi");
            Turn(wheel, 120);
            TaskbarEmbeddingChecks.Pump(500);
            Check(wheel.Stages.SelectedIndex == 1 && device.Dpi == 800 && backend.Applies == ++writes,
                "Wrong duplicate stage selected.");
            Turn(wheel, 120);
            TaskbarEmbeddingChecks.Pump(500);
            Check(wheel.Stages.SelectedIndex == 0 && device.Dpi == 800 && backend.Applies == ++writes,
                "Identical values must remain individually addressable.");
            Turn(wheel, -120);
            device.Connected = false;
            TaskbarEmbeddingChecks.Pump(425);
            Check(backend.Applies == writes, "Disconnect committed a pending preview.");
            Check(rowList.StatusText.IsVisible && !rowList.StageSelector.IsEnabled && rowList.StageSelector.Items.Count == 0,
                "A disconnected mouse must show a status in place of selectable stages.");
            backend.Duplicate = false;
            device.Connected = true;
            dock.CloseInlineDpi();
            root.Width = 316;
            fixture.Settings.AppearanceMode = "light";
            fixture.Set("Theme", Palette.ResolveTheme(fixture.Settings));
            dock.ApplyBackground("");
            dock.ShowInlineDpi(device);
            TaskbarEmbeddingChecks.Pump(320);
            var light = Tree(dock).OfType<DpiEditor>().Single(e => e.IsVisible);
            AssertAnchored(rowButton, light);
            Capture(dock, "wheel-light");
            dock.CloseInlineDpi();
            fixture.Settings.DockFollowWallpaperEngine = true;
            dock.ApplyBackground("");
            dock.ShowInlineDpi(device);
            TaskbarEmbeddingChecks.Pump(280);
            var paper = Tree(dock).OfType<DpiEditor>().Single(e => e.IsVisible);
            foreach (byte gray in new byte[] { 0, 255 })
            {
                var pixels = Enumerable.Repeat(gray, 64 * 36 * 4).ToArray();
                var solid = BitmapSource.Create(64, 36, 96, 96, PixelFormats.Bgr32, null, pixels, 64 * 4);
                dock.PresentSceneFrame(solid, 64000, 64000, 100);
                TaskbarEmbeddingChecks.Pump(600);
                Check(paper.ValueEditor.Foreground is SolidColorBrush ink && (gray == 0 ? ink.Color.R > 230 : ink.Color.R < 30) &&
                    paper.Details.Field.Background == Brushes.Transparent, "Custom DPI input lost wallpaper contrast.");
                Capture(dock, "wheel-wall-" + gray);
            }
        }
        finally
        {
            dock.Close();
            dpiField.SetValue(null, previousDpi);
        }
    }

    private sealed class CompactDpiBackend(DeviceInfo device) : IDpiBackend
    {
        public int Applies;
        public bool Duplicate, ReadOnly;
        private DpiSnapshot State() => new DpiSnapshot(
            new DpiProfile(0x3837, 0x1018, 0x4D, 1, device.ConfirmedModel, DpiFamily.ModernMhub,
                Wired: false, WriteApproved: true),
            2, new[] { Duplicate ? 800 : 400, 800, 1600, 3200, 6400, 42000 }.Select(v => new DpiStage(v, v)),
            "mhub4d|3|6", 200, 42000, 1, !ReadOnly, "MHUB 4D 档位表")
            { CardState = new MouseDpiState(2, 2, 6, false,
                [Duplicate ? 800 : 400, 800, 1600, 3200, 6400, 42000], Identity: device.ConfirmedModel) }
            .Bind(device.Id, "compact-dpi");

        public DpiSnapshot Read(string instance, ushort vid, ushort pid, Action guard)
        {
            guard();
            return State();
        }

        public DpiSnapshot ReadModern(string instance, string product, ushort vid, ushort pid, Action guard)
        {
            guard();
            return State();
        }

        public DpiSnapshot Apply(DpiSnapshot before, int stage, int? value, Action guard)
        {
            guard();
            Interlocked.Increment(ref Applies);
            var next = before.Target(stage, value);
            return new DpiSnapshot(next.Profile, next.Active, next.Stages, next.Context, next.Minimum,
                next.Maximum, next.Step, next.Writable)
            {
                CardState = before.CardState with { Index = (byte)next.Active, Values = next.Stages.Select(s => s.X).ToArray() }
            }.Bind(device.Id, "compact-dpi");
        }
    }

    internal static void Data()
    {
        using var fixture = new AppearanceFixture();
        var d = fixture.Battery.VisibleDevices[0];
        d.Level = 0;
        DeviceInfo[] devices = [d, new() { Level = -1 }, new() { Level = 20 }, new() { Level = 2, IsStale = true },
            new() { Level = 3, Charging = true }, new() { Level = 5, Connected = false }, new() { Level = 21 }];
        Check(HomeLayout.LowDevices(devices, 20).SequenceEqual([d, devices[2]]), "Low queue lost zero or admitted invalid data.");
        var migrated = new HomeLayout();
        using var sample = System.Text.Json.JsonDocument.Parse("""
            { "WidgetEntries":[{"Key":"widget:battery","Size":"large","Device":"demo"},
                {"Key":"widget:timeline","Visible":false},{"Key":"demo","Visible":false},
                {"Key":"widget:audio-scenes"},{"Key":"widget:mode"},{"Key":"widget:overview"},
                {"Key":"widget:unknown"},null],
              "WidgetBatteryStyle":"segments",
              "DriverFavorites":[{"Url":"https://hub.aulacn.com/"},{"Url":"https://example.invalid/"}] }
            """);
        SettingsStore.ImportTestLayout(sample.RootElement, migrated);
        Check(migrated.Tiles is [{ Kind: HomeKind.Battery, DeviceId: "demo", Face: BatteryFace.Segments, Large:true },
            { Kind:HomeKind.Device, Hidden:true }, { Kind:HomeKind.Overview }] &&
            migrated.Drivers is ["aula-web"], "Old flat widget settings lost binding, style, visibility or trusted favorites.");
        using var both = System.Text.Json.JsonDocument.Parse("""{"Home":{},"WidgetEntries":[{"Key":"widget:mode"}]}""");
        SettingsStore.ImportTestLayout(both.RootElement, migrated);
        Check(migrated.Tiles.Count == 3, "Legacy entries resurrected after reset.");
        var win60 = new DeviceInfo { Kind = DeviceKind.Keyboard, Name = "WIN60",
            ConfirmedModel = MouseDock.Services.Detection.KeyboardExpansionAulaHub.Win60Model };
        Check(DriverLauncher.Discover([win60], new Dictionary<string,string>(), []).Any(c => c.Driver.Id == "aula-hec"),
            "WIN60 HEC driver missing.");
        var layout = fixture.Settings.Home;
        layout.Observe(devices, DateTimeOffset.Now);
        Check(layout.History.Count == 0, "Timeline collected before opt-in.");
        layout.Tiles = [new(HomeKind.Device, d.Id, Hidden: true), new(HomeKind.Device, d.Id),
            new(HomeKind.Timeline), new(HomeKind.Timeline), new((HomeKind)999)];
        layout.Normalize();
        Check(layout.Tiles.Count == 2 && layout.Tiles[0].Hidden, "Duplicate or invalid entries.");
        var clone = fixture.Settings.Clone();
        clone.Home.Tiles.Clear();
        Check(layout.Tiles.Count == 2, "Draft aliases settings.");
        layout.Observe(devices, DateTimeOffset.Now);
        layout.Observe(devices, DateTimeOffset.Now);
        Check(layout.History.Count == 4, "Timeline did not filter stale, unknown, offline or repeated data.");
        for (int i = 1; i <= 150; i++) { d.Level = i % 100; layout.Observe([d], DateTimeOffset.Now); }
        Check(layout.History.Count == 120 && layout.History[0].Level == d.LevelText, "History cap/order.");
        var legacy = new HomeLayout { Tiles = [new((HomeKind)5), new((HomeKind)6), new((HomeKind)7)] };
        legacy.Normalize();
        Check(legacy.Tiles is [{ Kind: HomeKind.Timeline }] && Enum.GetValues<HomeKind>().Length == 6,
            "Old widget IDs must not be reassigned to other tools.");
    }

    private static IEnumerable<DependencyObject> Tree(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var descendant in Tree(child)) yield return descendant;
        }
    }

    private static void Capture(Window window, string file)
    {
        TaskbarEmbeddingChecks.Pump(100);
        window.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)(1.5 * window.ActualWidth), (int)(1.5 * window.ActualHeight),
            144, 144, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Output);
        using var stream = File.Create($"{Output}/{file}.png");
        png.Save(stream);
    }

    private static void Click(Button button)
    {
        Check(button.IsEnabled, "Disabled button: " + button.Name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        TaskbarEmbeddingChecks.Pump(35);
    }

    // 仅供手动对照，固定设备、变化频率和刷新次数，不启动设备轮询或厂商程序。
    internal static void MeasureRefresh(string marker)
    {
        using var fixture = new AppearanceFixture();
        var devices = fixture.Battery.VisibleDevices;
        devices.Add(new() { Id = "keyboard", Kind = DeviceKind.Keyboard, Name = "WIN60", Level = 63, Charging = true });
        devices.Add(new() { Id = "other", Kind = DeviceKind.Mouse, Name = "Mouse 2", Level = 10 });
        fixture.Settings.Home.Tiles = HomeLayout.IncludeDevices([], devices);
        foreach (var kind in new[] { HomeKind.Battery, HomeKind.Overview, HomeKind.Low, HomeKind.Drivers, HomeKind.Timeline })
            fixture.Settings.Home.Tiles.Add(new(kind));
        var dock = new DockWindow((_, _) => Task.FromResult<WallpaperContent?>(null),
            () => new(new([], null), new([], null))) { Left = 60, Top = 70 };
        fixture.Set("Dock", dock);
        dock.Show();
        TaskbarEmbeddingChecks.Pump(550);
        for (int i = 0; i < 20; i++) dock.RefreshDevices();
        TaskbarEmbeddingChecks.Pump(450);
        File.WriteAllText(marker, Environment.ProcessId.ToString());
        TaskbarEmbeddingChecks.Pump(900);
        var times = new double[240];
        long start = GC.GetAllocatedBytesForCurrentThread();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < times.Length; i++)
        {
            if (i % 20 == 0) devices[1].Level++;
            long tick = System.Diagnostics.Stopwatch.GetTimestamp();
            dock.RefreshDevices();
            dock.UpdateLayout();
            times[i] = System.Diagnostics.Stopwatch.GetElapsedTime(tick).TotalMilliseconds;
            TaskbarEmbeddingChecks.Pump(Math.Max(1, (int)((i + 1) * 40 - clock.Elapsed.TotalMilliseconds)));
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Array.Sort(times);
        Check(devices[1].Level == 75 && fixture.Settings.Home.History[0].Level == "75%", "Lost the final update.");
        Console.WriteLine($"samples={times.Length} allocated={allocated} median_ms={times[119]:F4} p95_ms={times[227]:F4} elapsed_ms={clock.ElapsedMilliseconds}");
        TaskbarEmbeddingChecks.Pump(500);
    }

    internal static void DragFixture()
    {
        using var fixture = new AppearanceFixture();
        fixture.Settings.AppearanceMode = "dark";
        fixture.Set("Theme", Palette.ResolveTheme(fixture.Settings));
        var d = fixture.Battery.VisibleDevices.Single();
        d.Name = "MCHOSE A7";
        fixture.Settings.Home.Tiles = [new(HomeKind.Battery), new(HomeKind.Overview), new(HomeKind.Device, d.Id, true)];
        var dock = new DockWindow((_, _) => Task.FromResult<WallpaperContent?>(null),
            () => new(new([], null), new([], null)))
            { Title = "MouseDock Inline Layout Test", Left = 160, Top = 120, ShowInTaskbar = true };
        fixture.Set("Dock", dock);
        dock.Show();
        dock.ApplyTheme(MouseDock.App.Theme, false);
        TaskbarEmbeddingChecks.Pump(310);
        LightUiChecks.ShowFixtureInTaskbar(dock);
        dock.EditHome();
        var board = (HomeBoard)dock.EditorView!.FindName("Board");
        var first = (Button)board.Children[0];
        var second = (Button)board.Children[1];
        int movements = 0;
        bool reflow = false;
        first.AddHandler(System.Windows.Input.Mouse.PreviewMouseMoveEvent, new System.Windows.Input.MouseEventHandler((_, _) =>
        {
            if (!first.IsMouseCaptured || first.RenderTransform is not TranslateTransform) return;
            movements++;
            reflow |= Grid.GetColumn(second) == 0;
        }), true);
        var end = DateTime.UtcNow.AddMinutes(3);
        while (dock.IsVisible && dock.EditorView != null && DateTime.UtcNow < end) TaskbarEmbeddingChecks.Pump(100);
        Console.WriteLine($"Captured moves={movements}, live reflow={reflow}, saved={fixture.Settings.Home.Tiles[0].Kind}");
    }

    internal static void InlineDrag()
    {
        using var fixture = new AppearanceFixture();
        var d = fixture.Battery.VisibleDevices.Single();
        d.Name = "MCHOSE A7";
        fixture.Settings.AppearanceMode = "dark";
        fixture.Set("Theme", Palette.ResolveTheme(fixture.Settings));
        fixture.Settings.Home.Tiles = [new(HomeKind.Battery), new(HomeKind.Overview), new(HomeKind.Device, d.Id, true)];
        var dock = new DockWindow((_, _) => Task.FromResult<WallpaperContent?>(null),
            () => new(new([], null), new([], null))) { Left = 60, Top = 70 };
        fixture.Set("Dock", dock);
        dock.Show();
        dock.ApplyTheme(MouseDock.App.Theme, false);
        TaskbarEmbeddingChecks.Pump(310);
        var face = Tree(dock).OfType<HomeCard>().First();
        var heading = face.Children[0];
        dock.RefreshDevices();
        Check(heading == face.Children[0], "Unchanged refresh recreated contents.");
        d.Charging = true;
        dock.RefreshDevices();
        Check(face.Summary.Contains("充电中"), "Charging flag was not invalidated.");
        d.IsStale = true;
        dock.RefreshDevices();
        Check(face.Summary.Contains("已过期") && !face.Summary.Contains("76%"), "Stale reading survived.");
        d.IsStale = false;
        d.Charging = false;
        dock.RefreshDevices();
        TaskbarEmbeddingChecks.Pump(80);
        var size = dock.RenderSize;
        Click((Button)dock.FindName("EditLayout"));
        var editor = dock.EditorView!;
        Check(dock.OwnedWindows.Count == 0 && Window.GetWindow(editor) == dock, "Extra editor window.");
        var board = (HomeBoard)editor.FindName("Board");
        var scroll = (ScrollViewer)editor.FindName("Scroll");
        Button Card(int index) => (Button)board.Children[index];
        HomeKind Kind(int index) => ((HomeTile)Card(index).Tag).Kind;
        void Drag(bool accept)
        {
            var first = Card(0);
            var second = Card(1);
            var handle = (Border)((Grid)first.Content).Children[1];
            Check(Tree(handle).OfType<System.Windows.Shapes.Ellipse>().Count() == 6, "Grip missing.");
            Point Grip() => handle.TranslatePoint(new Point(15, 15), scroll);
            var start = Grip();
            var end = second.TranslatePoint(new Point(48, 40), scroll);
            Check(dock.InputHitTest(scroll.TranslatePoint(start, dock)) == handle, "Grip is not hit-testable.");
            editor.BeginDrag(first, start);
            var halfway = start + new Vector(-26, 12);
            editor.DragTo(halfway);
            dock.UpdateLayout();
            Check((Grip() - halfway).Length < 2 && Grid.GetColumn(second) == 2, $"No in-slot pointer tracking. Wanted {halfway}, grip {Grip()}, column {Grid.GetColumn(second)}.");
            editor.DragTo(end);
            Check(Grid.GetColumn(second) == 0 && (Grip() - end).Length < 2 &&
                fixture.Settings.Home.Tiles[0].Kind == HomeKind.Battery, "Missing live reflow or draft leaked.");
            editor.FinishDrag(accept);
            TaskbarEmbeddingChecks.Pump(60);
        }
        Drag(false);
        Check(Kind(0) == HomeKind.Battery, "Cancelled drag changed the order.");
        Drag(true);
        Check(Kind(0) == HomeKind.Overview, "Drop was not applied.");
        Click((Button)editor.FindName("Undo"));
        Check(Kind(0) == HomeKind.Battery && !((Button)editor.FindName("Undo")).IsEnabled, "Undo is not atomic.");
        Capture(dock, "night-editor");
        Drag(true);
        Click((Button)editor.FindName("Done"));
        Check(dock.EditorView == null && SettingsStore.Load().Home.Tiles[0].Kind == HomeKind.Overview &&
            Math.Abs(size.Width - dock.ActualWidth) < 2 && Math.Abs(size.Height - dock.ActualHeight) < 2, "Drop or size was not saved/restored.");
        dock.EditHome(true);
        dock.Hide();
        Check(dock.EditorView == null, "Hidden dock kept an editing session.");
        dock.Show();
        dock.SizeToContent = SizeToContent.Manual;
        ((Border)dock.Content).Width = double.NaN;
        dock.Width = 265;
        dock.Height = 190;
        TaskbarEmbeddingChecks.Pump(100);
        dock.EditHome(true);
        TaskbarEmbeddingChecks.Pump(90);
        editor = dock.EditorView!;
        Check(dock.ActualWidth >= 315 && ((Grid)editor.FindName("Catalog")).IsVisible, "Small dock clipped catalog.");
        Click((Button)editor.FindName("Back"));
        Click((Button)editor.FindName("Cancel"));
        Check(Math.Abs(dock.ActualWidth - 265) < 2 && Math.Abs(dock.ActualHeight - 190) < 2, "Manual bounds not restored.");
    }

    internal static void DarkThemes()
    {
        using var fixture = new AppearanceFixture();
        fixture.Settings.AppearanceMode = "dark";
        fixture.Settings.ThemeId = "resident";
        fixture.Set("Theme", Palette.ResolveTheme(fixture.Settings));
        var devices = fixture.Battery.VisibleDevices;
        devices[0].Name = "MCHOSE A7";
        devices.Add(new() { Id = "kbd", Kind = DeviceKind.Keyboard, Name = "狼蛛 WIN60", Level = 63, Charging = true });
        devices.Add(new() { Id = "headset", Kind = DeviceKind.Headset, Name = "无线耳机", Level = 12 });
        var dock = new DockWindow((_, _) => Task.FromResult<WallpaperContent?>(null),
            () => new(new([], null), new([], null))) { Left = 60, Top = 70 };
        fixture.Set("Dock", dock);
        dock.Show();
        dock.ApplyTheme(MouseDock.App.Theme, false);
        TaskbarEmbeddingChecks.Pump(330);
        Capture(dock, "night-card");
        var previews = new List<(string Name, BitmapSource Card)>();
        void Preview(string name)
        {
            var card = new RenderTargetBitmap((int)dock.ActualWidth, (int)dock.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            card.Render(dock);
            previews.Add((name, card));
        }
        Preview("夜间 · 高雅黑");
        var settings = new SettingsWindow { ShowActivated = false, ShowInTaskbar = false };
        fixture.Set("SettingsView", settings);
        settings.Show();
        settings.SelectSection("display");
        TaskbarEmbeddingChecks.Pump(340);
        Capture(settings, "night-settings");
        settings.SelectSection("appearance");
        TaskbarEmbeddingChecks.Pump(340);
        Capture(settings, "night-appearance");
        settings.Hide();
        fixture.Settings.MixAppearanceWithTheme = true;
        var backgrounds = new HashSet<Color>();
        foreach (var preset in ThemePreset.Presets)
        {
            fixture.Settings.ThemeId = preset.Id;
            var theme = Palette.ResolveTheme(fixture.Settings);
            Check(!theme.IsLight && theme.BgTop != Palette.NightBackground && backgrounds.Add(theme.BgTop),
                "Dark variants must keep distinct backgrounds: " + preset.Id);
            fixture.Set("Theme", theme);
            dock.ApplyTheme(theme, false);
            Capture(dock, "dark-" + preset.Id);
            Preview(theme.Name);
        }
        var comparison = new DrawingVisual();
        double width = previews.Max(p => p.Card.Width) + 16, height = previews.Max(p => p.Card.Height) + 52;
        using (var dc = comparison.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(ThemePreset.C("#242426")), null, new Rect(0, 0, 4 * width, 3 * height));
            for (int i = 0; i < previews.Count; i++)
            {
                var (name, card) = previews[i];
                var title = new FormattedText(name, System.Globalization.CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), 15, Brushes.White, 1);
                int col = i % 4, row = i / 4;
                dc.DrawText(title, new Point(col * width + 14, row * height + 11));
                dc.DrawImage(card, new Rect(col * width + 8, row * height + 40, card.Width, card.Height));
            }
        }
        var sheet = new RenderTargetBitmap((int)(4 * width), (int)(3 * height), 96, 96, PixelFormats.Pbgra32);
        sheet.Render(comparison);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(sheet));
        using var output = File.Create($"{Output}/dark-comparison.png");
        png.Save(output);
    }

    internal static void Editor()
    {
        using var fixture = new AppearanceFixture();
        var d = fixture.Battery.VisibleDevices.Single();
        d.Name = "MCHOSE A7 V3";
        d.Level = 30;
        fixture.Set("Theme", ReferenceThemes.Resolve("ocean", "light"));
        var dock = new DockWindow((_, _) => Task.FromResult<WallpaperContent?>(null),
            () => new(new([], null), new([], null))) { Left = 60, Top = 70 };
        fixture.Set("Dock", dock);
        dock.Show();
        dock.ApplyTheme(MouseDock.App.Theme, false);
        TaskbarEmbeddingChecks.Pump(310);
        Check(Tree(dock).OfType<TextBlock>().Any(t => t.Name == "Pct" && t.IsVisible), "Default device card changed.");
        LayoutEditor Open()
        {
            Click((Button)dock.FindName("EditLayout"));
            Check(dock.OwnedWindows.Count == 0 && dock.EditorView is { IsVisible: true } &&
                Window.GetWindow(dock.EditorView) == dock, "Editor must use the card window.");
            return dock.EditorView!;
        }
        var editor = Open();
        void Press(string name) => Click((Button)editor.FindName(name));
        HomeBoard Board() => (HomeBoard)editor.FindName("Board");
        void Add(HomeKind kind)
        {
            Press("OpenCatalog");
            Click(Tree(editor).OfType<Button>().Single(b => Equals(b.Tag, kind)));
        }
        Add(HomeKind.Battery);
        Press("Large");
        Check(Grid.GetColumnSpan(Board().Children[1]) == 3, "Large card did not span both columns.");
        Press("Undo");
        Check(Grid.GetColumn(Board().Children[1]) == 2, "Undo did not restore size.");
        editor.MoveTo((HomeTile)((Button)Board().Children[0]).Tag);
        Check(((HomeTile)((Button)Board().Children[0]).Tag).Kind == HomeKind.Battery, "Reorder did not move selected tile.");
        Press("Undo");
        Press("StyleButton");
        var style = ((Button)editor.FindName("StyleButton")).ContextMenu!;
        Check(style.Items.Count == 5, "Missing battery styles.");
        ((MenuItem)style.Items[3]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        style.IsOpen = false;
        Check(((HomeTile)((Button)Board().Children[1]).Tag).Face == BatteryFace.Segments, "Style not applied.");
        Press("Undo");
        Click((Button)Board().Children[0]);
        Capture(dock, "editor");
        Press("OpenCatalog");
        Check(((Panel)editor.FindName("Choices")).Children.Count == 5, "Expected five catalog choices.");
        Check(Tree((Panel)editor.FindName("Choices")).OfType<TextBlock>().Count(t => t.Text == "30%") == 1,
            "Catalog previews diverge from the device battery.");
        Capture(dock, "catalog");
        Check(!Tree(editor).OfType<Button>().Any(b => Equals(b.Tag, HomeKind.Battery)), "Duplicate catalog button.");
        Press("Back");
        Press("Remove");
        Press("Cancel");
        Check(fixture.Settings.Home.Tiles.Count == 0 && !d.Hidden, "Cancel wrote settings.");
        editor = Open();
        Add(HomeKind.Battery);
        Add(HomeKind.Low);
        Press("Large");
        Press("Done");
        var stored = SettingsStore.Load().Home;
        Check(stored.Tiles.Count == 3 && stored.Tiles[2].Large, "Completed layout did not survive reload.");
        Check(dock.FindName("EditLayout") is Button { IsVisible: true } &&
            dock.FindName("AddWidget") is Button { IsVisible: true }, "Home actions missing.");
        Capture(dock, "home");
        var cards = Tree(dock).OfType<HomeCard>().Where(c => c.IsVisible).ToArray();
        Check(cards.Length == 3 && cards[1].Summary.Contains("30%"), "Missing live tile or preview mismatch.");
        Check(Tree(dock).OfType<Button>().Any(b => b.Name == "DeviceDpiButton" && b.IsVisible), "DPI entry lost.");
        var second = new DeviceInfo { Id = "other", Name = d.Name, Kind = DeviceKind.Headset, Level = 60, IsBatteryEstimated = true };
        fixture.Battery.VisibleDevices.Add(second);
        dock.RefreshDevices();
        TaskbarEmbeddingChecks.Pump(100);
        Check(Tree(dock).OfType<Button>().Any(b => b.Name == "InputDevicesButton" && b.IsVisible), "Headset control lost.");
        var batteryButton = Tree(dock).OfType<Button>().Single(b => b.Content is HomeCard c && c.Summary.StartsWith("单设备电量"));
        Click(batteryButton);
        var choices = batteryButton.ContextMenu!;
        ((MenuItem)choices.Items[2]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        choices.IsOpen = false;
        TaskbarEmbeddingChecks.Pump(70);
        Check(Tree(dock).OfType<HomeCard>().Single(c => c.Summary.StartsWith("单设备电量")).Summary.Contains("≈60%"),
            "Two equal model names broke the binding or lost the estimate mark.");
        fixture.Battery.VisibleDevices.Remove(second);
        dock.RefreshDevices();
        TaskbarEmbeddingChecks.Pump(65);
        cards = Tree(dock).OfType<HomeCard>().Where(c => c.IsVisible).ToArray();
        Check(cards[1].Summary.Contains("绑定设备未连接") && cards[1].Summary.Contains("—"), "Bound tile fell back to another physical device.");
        Click(Tree(dock).OfType<Button>().Single(b => b.Content == cards[1]));
        var restoreAuto = Tree(dock).OfType<Button>().Single(b => b.Content == cards[1]).ContextMenu!;
        ((MenuItem)restoreAuto.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        restoreAuto.IsOpen = false;
        TaskbarEmbeddingChecks.Pump(65);
        cards = Tree(dock).OfType<HomeCard>().Where(c => c.IsVisible).ToArray();
        d.Level = 0;
        dock.RefreshDevices();
        Check(cards[2].Summary.Contains("0%"), "Low card did not follow updates.");
        fixture.Settings.AppearanceMode = "dark";
        fixture.Set("Theme", Palette.ResolveTheme(fixture.Settings));
        dock.ApplyTheme(MouseDock.App.Theme, false);
        editor = Open();
        Press("Remove");
        Press("Done");
        Check(fixture.Battery.VisibleDevices.Contains(d) && !d.Hidden && fixture.Settings.Home.Tiles[0].Hidden,
            "Home hide changed the shared selection.");
        editor = Open();
        Click((Button)Board().Children[0]);
        Press("Remove");
        foreach (var kind in new[] { HomeKind.Drivers, HomeKind.Overview, HomeKind.Timeline })
            Add(kind);
        Capture(dock, "dark-editor");
        Press("Done");
        Capture(dock, "dark-home");
        Check(Tree(dock).OfType<HomeCard>().Count() == 6 && SettingsStore.Load().Home.Tiles.Count == 6,
            "Device and five widgets must be mounted and persisted.");
        Check(Tree(dock).OfType<HomeCard>().Any(c => c.Summary.Contains("多设备总览") && c.Summary.Contains("0%")),
            "Overview must follow the same live readings as device cards.");
        var keyboard = new DeviceInfo { Id = "win60-demo", Name = "狼蛛 WIN60", Kind = DeviceKind.Keyboard,
            Transport = "2.4G", Level = 63, Charging = true };
        fixture.Battery.VisibleDevices.Add(keyboard);
        dock.RefreshDevices();
        TaskbarEmbeddingChecks.Pump(80);
        HomeCard Overview() => Tree(dock).OfType<HomeCard>().Single(c => c.Summary.StartsWith("多设备总览"));
        Check(Overview().Summary.Contains("0%") && Overview().Summary.Contains("63% ↑"),
            "Overview lost the zero reading or the precise charging percentage.");
        Click(Tree(dock).OfType<Button>().Single(b => b.Content == Overview()));
        var fullList = Tree(dock).OfType<Button>().Single(b => b.Content == Overview()).ContextMenu!;
        Check(fullList.Items.OfType<MenuItem>().Any(m => m.Header.ToString()!.Contains("63%") &&
            m.Header.ToString()!.Contains("充电中")), "Overview details lack charging status.");
        fullList.IsOpen = false;
        Capture(dock, "overview");
        keyboard.Charging = false;
        keyboard.Level = 64;
        dock.RefreshDevices();
        Check(Overview().Summary.Contains("64%") && !Overview().Summary.Contains("↑"),
            "Overview retained a stale charging flag.");
        keyboard.IsStale = true;
        dock.RefreshDevices();
        Check(!Overview().Summary.Contains("64%") && Overview().Summary.Contains("已过期"),
            "Overview treated stale percentage as live.");
        fixture.Battery.VisibleDevices.Remove(keyboard);
        dock.RefreshDevices();
        TaskbarEmbeddingChecks.Pump(100);
        Check(!Overview().Summary.Contains("WIN60"), "Overview retained a removed keyboard.");
        editor = Open();
        d.IsStale = true;
        Press("OpenCatalog");
        Check(Tree((Panel)editor.FindName("Choices")).OfType<TextBlock>().Count(t => t.Text == "—") == 1,
            "Stale catalog preview must be unknown.");
        d.IsStale = false;
        Press("Reset");
        Press("Done");
        Check(SettingsStore.Load().Home.Tiles.Count == 0 && Tree(dock).OfType<TextBlock>().Any(t => t.Name == "Pct" && t.IsVisible),
            "Reset did not restore default layout.");
        Capture(dock, "default-list");
    }

    internal static void DriverPriority()
    {
        var empty = new Dictionary<string, string>();
        foreach (var (name, kind, key) in new[] {
            ("MCHOSE V7 Pro", DeviceKind.Mouse, "mhub"), ("迈从 G87 V2", DeviceKind.Keyboard, "mhub"),
            ("VXE MAD R", DeviceKind.Mouse, "atk"), ("ATK A9 ProMax 2.0 NK", DeviceKind.Mouse, "atk"),
            ("VGN V98 Pro", DeviceKind.Keyboard, "vgn"), ("雷柏 VT3 MAX", DeviceKind.Mouse, "rapoo"),
            ("狼蛛 F75", DeviceKind.Keyboard, "aula"), ("瓦尔基里 VK M5 Lite", DeviceKind.Mouse, "vk-driver") })
        {
            var client = DriverLauncher.Find(key);
            string web = client.Fallback;
            var apps = new Dictionary<string, string> { [key] = Path.Combine(@"D:\Demo", client.Exe) };
            DeviceInfo[] devices = [new() { Name = name, Kind = kind }];
            string[] old = [web, key];
            var desktop = DriverLauncher.Discover(devices, apps, old);
            Check(desktop.Count == 1 && desktop[0].Driver.Id == key && desktop[0].Favorite && desktop[0].Models.Contains(name) &&
                !DriverLauncher.OtherWeb(desktop, apps).Any(e => e.Id == web), "Duplicate web driver for " + name);
            var online = DriverLauncher.Discover(devices, empty, old);
            Check(online.Count == 1 && online[0].Driver.Id == web && online[0].Favorite && online[0].Models.Contains(name) &&
                online[0].Driver.Title.EndsWith("驱动网页版"), "Web fallback missing for " + name);
            Check(DriverLauncher.Favorites(old, apps).Single().Id == key &&
                DriverLauncher.Favorites(old, empty).Single().Id == web &&
                DriverLauncher.Resolve(web, apps)?.FileName == apps[key] &&
                DriverLauncher.Resolve(key, empty)?.FileName == online[0].Driver.Web, "Inconsistent shortcut for " + name);
            Check(DriverLauncher.Discover(devices, apps, []).Single().Driver.Id == key &&
                DriverLauncher.Discover(devices, empty, []).Single().Driver.Id == web, "Auto-match failed for " + name);
        }
        var mixed = DriverLauncher.Discover([
            new() { Name = "狼蛛 F75", Kind = DeviceKind.Keyboard },
            new() { Name = "AULA MINI60HE MAX", Kind = DeviceKind.Keyboard },
            new() { Name = "AULA F99", Kind = DeviceKind.Keyboard },
            new() { Name = "ATK A9", Kind = DeviceKind.Mouse, IsStale = true },
            new() { Name = "接收器", Kind = DeviceKind.Mouse, ReceiverDiscovered = true, ConfirmedModel = "MCHOSE V7" }
        ], new Dictionary<string, string> { ["aula"] = "present", ["vgn"] = "present" }, []);
        Check(mixed.Count == 3 && mixed.Single(c => c.Driver.Id == "aula-hec").Models.Contains("MINI60HE") &&
            mixed.Single(c => c.Driver.Id == "aula").Models == "键盘 · 狼蛛 F75" &&
            mixed.Single(c => c.Driver.Id == "vgn").Models == "", "Unrelated client suppressed a model-specific web driver.");
    }

    internal static void Drivers()
    {
        using var fixture = new AppearanceFixture();
        fixture.Set("Theme", ReferenceThemes.Resolve("ocean", "light"));
        var home = fixture.Settings.Home;
        fixture.Battery.VisibleDevices[0].Name = "MCHOSE V7 Pro";
        fixture.Battery.VisibleDevices[0].Dpi = 1600;
        Check(home.Tiles.Count == 0, "Must start from the default device list.");
        var calls = new List<System.Diagnostics.ProcessStartInfo>();
        var dock = new DockWindow((_, _) => Task.FromResult<WallpaperContent?>(null),
            () => new(new([], null), new([], null))) { StartDriver = calls.Add };
        fixture.Set("Dock", dock);
        dock.Show();
        dock.ApplyTheme(MouseDock.App.Theme, false);
        TaskbarEmbeddingChecks.Pump(300);
        var installed = DriverLauncher.Installed();
        var noApps = new Dictionary<string, string>();
        var models = new DeviceInfo[]
        {
            new() { Name = "MCHOSE V7 Pro", Kind = DeviceKind.Mouse, CustomName = "ATK A9 ProMax" },
            new() { Name = "ATK A9 ProMax 2.0 NK", Kind = DeviceKind.Mouse },
            new() { Name = "狼蛛 WIN60", Kind = DeviceKind.Keyboard },
            new() { Name = "VGN 蜻蜓 F1 MOBA", Kind = DeviceKind.Mouse },
            new() { Name = "雷柏 VT9 PRO", Kind = DeviceKind.Mouse },
            new() { Name = "雷柏 VT3 MAX", Kind = DeviceKind.Mouse },
            new() { Name = "ROG Delta II", Kind = DeviceKind.Headset },
            new() { Name = "迈从 G87 V2", Kind = DeviceKind.Keyboard, Selected = false },
            new() { Name = "HyperX Cloud III Wireless", Kind = DeviceKind.Headset },
            new() { Name = "狼蛛 F99", Kind = DeviceKind.Keyboard },
            new() { Name = "VGN F1", Kind = DeviceKind.Mouse, ReceiverDiscovered = true },
            new() { Name = "Keychron K2", Kind = DeviceKind.Keyboard, Connected = false },
            new() { Name = "VGN F2", Kind = DeviceKind.Mouse, RecognitionEnabled = false }
        };
        foreach (var model in models) fixture.Battery.Devices.Add(model);
        var matches = DriverLauncher.Discover(models, new Dictionary<string, string>
            { ["hyperx"] = "present", ["aula-f99"] = "present", ["aula"] = "present", ["rapoo-game"] = "present" }, []);
        Check(matches.Single(c => c.Driver.Id == "mhub-web").Models.Contains("G87 V2") &&
            matches.Single(c => c.Driver.Id == "mhub-web").Models.Contains("V7 Pro") &&
            matches.Single(c => c.Driver.Id == "hyperx").Models.Contains("Cloud III") &&
            matches.Single(c => c.Driver.Id == "rog-web").Models.Contains("Delta II") &&
            matches.Single(c => c.Driver.Id == "rapoo-game").Models.Contains("VT9 PRO") &&
            matches.Single(c => c.Driver.Id == "rapoo-web").Models == "鼠标 · 雷柏 VT3 MAX" &&
            matches.Single(c => c.Driver.Id == "aula-f99").Models.Contains("F99") &&
            matches.Single(c => c.Driver.Id == "aula").Models == "" &&
            matches.Single(c => c.Driver.Id == "aula-hec").Models.Contains("WIN60") &&
            matches.Single(c => c.Driver.Id == "vgn-web").Models == "鼠标 · VGN 蜻蜓 F1 MOBA" &&
            !matches.Any(c => c.Driver.Id == "keychron-web"), "Device discovery used an alias, a receiver, an offline model or the wrong client.");
        Console.WriteLine("Detected supported clients (not launched): " + string.Join(", ", installed.Keys.Order()));
        foreach (var (id, path) in installed)
        {
            var plan = DriverLauncher.Resolve(id, installed)!;
            Check(File.Exists(path) && plan.FileName == path && plan.Arguments == "" &&
                Path.GetFileName(plan.FileName).Equals(DriverLauncher.Find(id).Exe, StringComparison.OrdinalIgnoreCase),
                "Driver target is not the installed main executable.");
        }
        var web = DriverLauncher.Catalog.Where(e => e.Web != null).ToArray();
        foreach (var entry in web)
        {
            var cmd = DriverLauncher.Resolve(entry.Id, noApps)!;
            Check(cmd.UseShellExecute && cmd.Arguments.Length == 0 &&
                new Uri(cmd.FileName).Scheme == "https" && cmd.FileName == entry.Web, "Bad web target.");
        }
        Check(DriverLauncher.Find("atk-web").Web != DriverLauncher.Find("vgn-web").Web, "ATK and VGN were combined.");
        Check(DriverLauncher.Resolve("https://example.org", installed) == null &&
            DriverLauncher.Resolve("unknown.exe", installed) == null, "Unlisted target accepted.");
        Check(DriverLauncher.Resolve("atk", new Dictionary<string, string>())!.FileName == DriverLauncher.Find("atk-web").Web,
            "ATK client missing fallback.");
        Check(DriverLauncher.Resolve("aula-f99", new Dictionary<string, string>()) == null, "Wrong model fallback.");
        Check(!DriverLauncher.Matches(DriverLauncher.Find("vk"), "Valkyrie VK M2", "Valkyrie All, Inc."), "VK and VK M2 confused.");
        var available = DriverLauncher.Discover(models, installed, []);
        Check(available.Count(c => c.Driver.Id == "aula-hec") == 1, "WIN60 HEC not available.");
        string Active(string id) => DriverLauncher.Preferred(DriverLauncher.Find(id), installed).Id;
        void Choose(string id, bool cancel = false)
        {
            if (fixture.Settings.Home.Tiles.Count == 0) dock.ManageDrivers();
            else Click(Tree(dock).OfType<Button>().Single(b => Equals(b.Content, "管理")));
            var picker = dock.OwnedWindows.OfType<DriverFavoritesWindow>().Single();
            for (int i = 0; i < 60 && !Tree(picker).OfType<Button>().Any(m => Equals(m.Tag, id)); i++)
                TaskbarEmbeddingChecks.Pump(50);
            var item = Tree(picker).OfType<Button>().Single(m => Equals(m.Tag, id));
            bool wasAdded = fixture.Settings.Home.Drivers.Contains(id);
            var target = DriverLauncher.Find(id);
            Check(Tree(item).OfType<TextBlock>().Any(t => t.Text == target.Title),
                "Driver row lost the desktop/web label.");
            if (cancel)
            {
                Capture(picker, "discovery");
                var more = Tree(picker).OfType<Button>().Single(b => b.Content is string text && text.StartsWith("浏览其他"));
                Click(more);
                var options = Tree(picker).OfType<Button>().Where(b => b.Tag is string).Select(b => (string)b.Tag).ToList();
                Check(available.All(c => options.Contains(c.Driver.Id)) && installed.Keys.Select(DriverLauncher.Find)
                    .Where(d => d.Fallback != null).All(d => !options.Contains(d.Fallback)), "Browse duplicated an installed driver.");
            }
            Click(Tree(picker).OfType<Button>().Single(m => Equals(m.Tag, id)));
            Check(((Border)picker.FindName("Confirmation")).IsVisible && fixture.Settings.Home.Drivers.Contains(id) == wasAdded,
                "Favorite changed without confirmation.");
            Check(((TextBlock)picker.FindName("SelectedName")).Text == target.Title &&
                ((TextBlock)picker.FindName("Location")).Text == (target.Web ?? installed[id]), "Unexpected confirmation target.");
            if (cancel) Capture(picker, "confirm");
            Click((Button)picker.FindName(cancel ? "Cancel" : "Confirm"));
            picker.Close();
            TaskbarEmbeddingChecks.Pump(65);
        }
        Choose(Active("mhub-web"), true);
        Check(fixture.Settings.Home.Tiles.Count == 0 && fixture.Settings.Home.Drivers.Count == 0 && calls.Count == 0, "Cancel changed the layout or launched a driver.");
        foreach (var id in new[] { "mhub-web", "aula-hec", "atk-web", "vgn-web", "rapoo-web" }.Select(Active).Concat(installed.Keys.Order().Take(3)).Distinct())
        {
            int before = calls.Count;
            Choose(id);
            Check(SettingsStore.Load().Home.Drivers.Contains(id) && calls.Count == before, "Manage launched a driver or lost the favorite.");
            var shortcut = Tree(dock).OfType<Button>().Single(b => Equals(b.Tag, id));
            Check(Tree(shortcut).OfType<TextBlock>().Any(t => t.Text == DriverLauncher.Find(id).Title),
                $"Favorite lost the driver type for {id}: {string.Join("/", Tree(shortcut).OfType<TextBlock>().Select(t => t.Text))}");
            Click(shortcut);
            for (int i = 0; i < 60 && calls.Count == before; i++) TaskbarEmbeddingChecks.Pump(50);
            Check(calls.Count == before + 1 && calls.Last().FileName == (DriverLauncher.Find(id).Web ?? installed[id]),
                "One click did not dispatch exactly one matching driver.");
        }
        Capture(dock, "drivers");
        Choose(Active("atk-web"));
        Check(!SettingsStore.Load().Home.Drivers.Contains(Active("atk-web")), "Favorite removal failed.");

        // 同一收藏在安装和卸载间切换。仅拦截启动参数，不创建或执行外部程序。
        var demo = new Dictionary<string, string> { ["mhub"] = @"D:\Demo\MCHOSE HUB.exe" };
        fixture.Settings.Home.Drivers = ["mhub-web", "mhub"];
        void Rescan(Dictionary<string, string> apps, string expected)
        {
            dock.ReadDriverApps = () => apps;
            var task = dock.ScanDriverApps();
            for (int i = 0; i < 60 && !task.IsCompleted; i++) TaskbarEmbeddingChecks.Pump(50);
            Check(task.IsCompletedSuccessfully, "Driver detection did not complete.");
            TaskbarEmbeddingChecks.Pump(50);
            Check(Tree(dock).OfType<Button>().Count(b => b.Tag is "mhub" or "mhub-web") == 1 &&
                Tree(dock).OfType<Button>().Any(b => Equals(b.Tag, expected)), "Favorite did not follow desktop availability.");
        }
        Rescan(noApps, "mhub-web");
        int beforeInstall = calls.Count;
        dock.ReadDriverApps = () => demo;
        Click(Tree(dock).OfType<Button>().Single(b => Equals(b.Tag, "mhub-web")));
        for (int i = 0; i < 60 && calls.Count == beforeInstall; i++) TaskbarEmbeddingChecks.Pump(50);
        Check(calls.Count == beforeInstall + 1 && calls.Last().FileName == demo["mhub"],
            "Installing the client did not replace the web favorite on click.");
        Rescan(demo, "mhub");
        int beforeChange = calls.Count;
        dock.ReadDriverApps = () => noApps;
        Click(Tree(dock).OfType<Button>().Single(b => Equals(b.Tag, "mhub")));
        for (int i = 0; i < 60 && calls.Count == beforeChange; i++) TaskbarEmbeddingChecks.Pump(50);
        Check(calls.Count == beforeChange + 1 && calls.Last().FileName == DriverLauncher.Find("mhub-web").Web,
            "Uninstalled client did not fall back to its web target.");
        Choose("mhub-web");
        Check(SettingsStore.Load().Home.Drivers.Count == 0, "Removing the shared favorite left a second entry.");
    }

    internal static void Menu()
    {
        using var fixture = new AppearanceFixture();
        Directory.CreateDirectory(Output);
        foreach (string mode in new[] { "light", "dark" })
        {
            fixture.Settings.AppearanceMode = mode;
            fixture.Set("Theme", Palette.ResolveTheme(fixture.Settings));
            var create = typeof(MouseDock.App).GetMethod("CreateTrayMenu", BindingFlags.Static | BindingFlags.NonPublic)!;
            using var menu = (Forms.ContextMenuStrip)create.Invoke(null, [null])!;
            var position = Forms.Cursor.Position.X < 400 ? 430 : 15;
            menu.Show(new System.Drawing.Point(position, 50));
            TaskbarEmbeddingChecks.Pump(260);
            var pin = menu.Items.OfType<Forms.ToolStripMenuItem>().Single(i => i.Text == "始终置顶");
            using var idle = new System.Drawing.Bitmap(menu.Width, menu.Height);
            menu.DrawToBitmap(idle, menu.ClientRectangle);
            pin.Select();
            TaskbarEmbeddingChecks.Pump(320);
            using var selected = new System.Drawing.Bitmap(menu.Width, menu.Height);
            menu.DrawToBitmap(selected, menu.ClientRectangle);
            selected.Save($"{Output}/tray-{mode}.png");
            int y = pin.Bounds.Top + pin.Height / 2;
            foreach (int x in new[] { 1, 3, menu.Width - 4, menu.Width - 2 })
                Check(idle.GetPixel(x, y) != selected.GetPixel(x, y), $"Menu gap at {mode} x={x}.");
            menu.Close();
        }
    }
}
