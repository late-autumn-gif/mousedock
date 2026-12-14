using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Views;

internal static class UpdateNotesChecks
{
    internal static void VersionHistory()
    {
        string? previous = SettingsStore.TestDirectory;
        SettingsStore.TestDirectory = Path.GetFullPath("artifacts/update-notes/settings");
        try
        {
            var settings = new AppSettings();
            int shown = 0;
            void Show() => shown++;
            Require(ReleaseNotes.ObserveVersion(settings, "1.2.6", false, Show) && shown == 0,
                "A clean install showed upgrade notes or failed to establish a version baseline.");
            Require(ReleaseNotes.ObserveVersion(settings, "1.2.7", true, Show) && shown == 1,
                "An upgrade did not show its notes.");
            Require(SettingsStore.TrySave(settings), "Could not save the version marker.");
            settings = SettingsStore.Load(out bool existing);
            Require(existing && settings.Clone().LastStartedAppVersion == "1.2.7", "Saved version was lost on load.");
            Require(!ReleaseNotes.ObserveVersion(settings, "1.2.7", true, Show) && shown == 1 &&
                !ReleaseNotes.ObserveVersion(settings, "1.2.6", true, Show) && settings.LastStartedAppVersion == "1.2.7",
                "Restarting or downgrading must not show or reset the notice.");
            Require(ReleaseNotes.ObserveVersion(settings, "1.2.8", true, Show) && shown == 2,
                "A subsequent upgrade must show its own notice.");
            Require(ReleaseNotes.ObserveVersion(new AppSettings(), "1.2.7", true, Show) && shown == 3,
                "Existing profiles from versions before the marker missed the notice.");
        }
        finally { SettingsStore.TestDirectory = previous; }
    }

    internal static void Layout()
    {
        var notes = ReleaseNotes.Current();
        Require(notes.Version == UpdateService.CurrentVersionText && notes.Devices.Count > 0 && notes.Fixes.Count > 0,
            "The running build has no matching categorized notes in the offline resource.");

        using var stream = typeof(ReleaseNotes).Assembly.GetManifestResourceStream("MouseDock.ReleaseNotes.md");
        Require(stream != null, "The release notes resource is missing.");
        using var source = new StreamReader(stream!);
        string changelog = source.ReadToEnd();
        var archived = ReleaseNotes.Read(new StringReader(changelog), "1.3.0");
        Require(archived.Features.Any(item => item.Contains("输出设备／输入设备")) &&
            archived.Features.Any(item => item.Contains("自定义名称")) &&
            new[] { "Sprime PM1", "Paro Aurora", "iKF V11 Pro", "Corsair VOID", "Nova Pro Omni", "Viper V3 Pro SE", "Sora V3" }
                .All(name => archived.Devices.Any(item => item.Contains(name))),
            "The 1.3.0 archive is missing its audio, device naming or compatibility notes.");

        var update = ReleaseNotes.Read(new StringReader(changelog), "1.3.1");
        Require(update.Features.Count == 0 &&
            new[] { "十款鼠标和十款键盘", "VT9 PRO", "瓦尔基里", "HyperX", "Akitsu" }
                .All(name => update.Devices.Any(item => item.Contains(name))) &&
            update.Fixes.Any(item => item.Contains("浅色")),
            "The 1.3.1 announcement must list the supported devices under device compatibility.");
        var currentUpdate = ReleaseNotes.Read(new StringReader(changelog), "1.3.2");
        Require(currentUpdate.Features.Count == 0 &&
            new[] { "VAXEE", "PMO", "Cloud Stinger Core Wireless", "Endgame Gear", "Jabra Link 390" }
                .All(name => currentUpdate.Devices.Any(item => item.Contains(name))) &&
            currentUpdate.Fixes.Any(item => item.Contains("罗技 HID++")),
            "The 1.3.2 announcement must list device additions under device compatibility.");
        var summary = ReleaseNotes.Read(new StringReader(changelog), "1.3.3");
        Require(summary.Features.Count == 0 && summary.Devices.Count == 4 &&
            summary.Devices[0].Contains("116 款设备") &&
            new[] { "鼠标 46 款", "键盘 35 款", "耳机 35 款" }
                .Select((label, i) => summary.Devices[i + 1].StartsWith($"**{label}**　")).All(ok => ok) &&
            new[] { "迈从", "ATK", "VXE", "G-Wolves", "LAMZU", "Alienware", "Dark Project",
                "狼蛛", "EPOMAKER", "VGN", "黑爵", "洛斐", "罗技", "索尼" }
                .All(brand => summary.Devices.Any(row => row.Contains(brand))) &&
            summary.Adjustments.Single().Contains("移除玻璃任务栏") && summary.Fixes.Any(item => item.Contains("始终置顶")),
            "The 1.3.3 notice must summarize device counts and brands and separate the retired overlay.");
        var entries = archived.Features.Concat(archived.Devices).Concat(archived.Fixes)
            .Concat(update.Features).Concat(update.Devices).Concat(update.Fixes);
        Require(!entries.Any(item => item.Contains("玻璃任务栏") || item.Contains("373B:11DC") || item.Contains("分支整合记录")),
            "A release announcement contains test-only entries.");
        foreach (string theme in new[] { "dusk", "cloud" })
        {
            var window = new UpdateNotesWindow(notes, ThemePreset.ById(theme)) { ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show();
                TaskbarEmbeddingChecks.Pump(100);
                var root = (Border)window.Content;
                var body = (ScrollViewer)((DockPanel)root.Child).Children[1];
                var groups = (StackPanel)body.Content;
                var banner = (Border)groups.Children[0];
                var header = (Grid)banner.Child;
                var heading = (StackPanel)header.Children[0];
                var sectionHeadings = groups.Children.OfType<TextBlock>().Select(block => block.Text);
                var expectedHeadings = new List<string>();
                if (notes.Features.Count > 0) expectedHeadings.Add("新功能");
                expectedHeadings.Add("设备兼容性");
                expectedHeadings.Add("修复");
                if (notes.Adjustments.Count > 0) expectedHeadings.Add("调整");
                Require(((TextBlock)heading.Children[1]).Text == $"MouseDock v{notes.Version}" &&
                    sectionHeadings.SequenceEqual(expectedHeadings), "The visible version or section headings are incorrect.");
                var deviceHeading = groups.Children.OfType<TextBlock>().Single(block => block.Text == "设备兼容性");
                var firstDevice = (DockPanel)groups.Children[groups.Children.IndexOf(deviceHeading) + 1];
                var summaryText = firstDevice.Children.OfType<TextBlock>().Single();
                string rendered = new System.Windows.Documents.TextRange(summaryText.ContentStart, summaryText.ContentEnd).Text;
                Require(rendered == notes.Devices[0].Replace("**", ""),
                    $"The first device entry did not match the notice. Rendered [{rendered}], source [{notes.Devices[0]}].");
                if (notes.Version == "1.3.3")
                {
                    var rows = groups.Children.OfType<DockPanel>().Skip(1).Take(3).ToList();
                    Require(rows.Count == 3 && rows.Select((row, i) =>
                        string.Join("　", row.Children.OfType<TextBlock>().Select(t => t.Text)) ==
                            notes.Devices[i + 1].Replace("**", "")).All(ok => ok),
                        "Brand columns or visible counts do not match the bundled notes.");
                }
                Require(window.Dismiss.IsDefault && window.Dismiss.IsCancel && window.Dismiss.IsVisible &&
                    body.ViewportHeight > 0, "The notes or the fixed acknowledgment button cannot be reached.");
                Require(banner.ActualHeight is >= 76 and <= 90, "The banner takes up too much room above the release notes.");
                Directory.CreateDirectory("artifacts/update-notes");
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                var drawing = new DrawingVisual();
                using (var context = drawing.RenderOpen())
                {
                    context.DrawRectangle(window.Background, null, new Rect(root.RenderSize));
                    context.DrawRectangle(new VisualBrush(root), null, new Rect(root.RenderSize));
                }
                bitmap.Render(drawing);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var output = File.Create($"artifacts/update-notes/{theme}.png");
                encoder.Save(output);
                window.MaxHeight = 245;
                TaskbarEmbeddingChecks.Pump(100);
                Require(body.ScrollableHeight > 0 && window.Dismiss.IsVisible, "A short display hides the dismiss button or cannot scroll.");
                window.Dismiss.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(!window.IsVisible, "The acknowledgment button did not close the notice.");
            }
            finally { if (window.IsVisible) window.Close(); }
        }
    }

    internal static void SettingsEntry()
    {
        using var fixture = new AppearanceFixture();
        fixture.Settings.LastStartedAppVersion = UpdateService.CurrentVersionText;
        var settings = new SettingsWindow { ShowActivated = false, ShowInTaskbar = false, Left = -2000 };
        try
        {
            settings.Show();
            settings.SelectSection("help");
            TaskbarEmbeddingChecks.Pump(270);
            var check = (Button)settings.FindName("CheckUpdateButton");
            var notes = (Button)settings.FindName("UpdateNotesButton");
            Require(check.IsVisible && notes.IsVisible && notes.TranslatePoint(new Point(), check) is { X: > 0, Y: 0 },
                "The announcement button is not beside Check for updates.");

            void Open() => notes.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Open();
            var first = settings.OwnedWindows.OfType<UpdateNotesWindow>().Single();
            Require(first.IsVisible && fixture.Settings.LastStartedAppVersion == UpdateService.CurrentVersionText,
                "The announcement is unavailable after it has already been shown this version.");
            Open();
            Require(settings.OwnedWindows.OfType<UpdateNotesWindow>().Single() == first,
                "Repeated clicks opened duplicate announcements.");
            first.Close();
            Open();
            var reopened = settings.OwnedWindows.OfType<UpdateNotesWindow>().Single();
            Require(reopened != first && reopened.IsVisible, "Closing the announcement prevented it from reopening.");
        }
        finally { settings.Close(); }
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
