using System.IO;
using System.Windows;
using System.Windows.Controls;
using MouseDock.Services;

namespace MouseDock.Views
{
    internal partial class AboutWindow : Window
    {
        internal AboutWindow(Window owner, bool firstRun)
        {
            InitializeComponent();
            DialogPalette.Apply(this, owner);
            Version.Text = "v" + UpdateService.CurrentVersionText;
            Done.Content = firstRun ? "开始使用" : "关闭";
        }

        internal static void ShowFor(Window owner, bool firstRun) => new AboutWindow(owner, firstRun).ShowDialog();

        private void OnLicenses(object sender, RoutedEventArgs e) => ShowLicenses(this);

        private static void ShowLicenses(Window owner)
        {
            string[] resources =
            [
                "MouseDock.LICENSE",
                "MouseDock.ThirdPartyNotices.md",
                "MouseDock.Coopanion.LICENSE",
                "MouseDock.Coopanion.Jint-LICENSE.txt",
                "MouseDock.Coopanion.Acornima-LICENSE.txt"
            ];
            var text = new System.Text.StringBuilder();
            foreach (string resource in resources)
            {
                using var stream = typeof(AboutWindow).Assembly.GetManifestResourceStream(resource);
                if (stream == null) continue;
                using var reader = new StreamReader(stream);
                text.AppendLine(reader.ReadToEnd()).AppendLine();
            }
            new Window
            {
                Owner = owner, Title = "开源许可", Width = 680, Height = 540,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
                Content = new TextBox
                {
                    Text = text.ToString(), IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(12)
                }
            }.ShowDialog();
        }
    }
}
