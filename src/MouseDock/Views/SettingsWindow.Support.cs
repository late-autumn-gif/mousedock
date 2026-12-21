using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using MouseDock.Services;

namespace MouseDock.Views;

public partial class SettingsWindow
{
    private Button _supportOpener;
    private Button _zoomOpener;

    private static BitmapImage ReadCode(string path)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri("pack://application:,,,/MouseDock;component/Assets/" + path);
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void OnOpenSupport(object sender, RoutedEventArgs e)
    {
        bool group = sender == GroupButton;
        if (group)
            GroupCode.Source = ReadCode("qq-group.png");
        else
        {
            PaymentImage.Source = ReadCode("Support/wechat-pay.jpg");
            ThanksImage.Source = ReadCode("Support/wechat-thanks.jpg");
        }

        _supportOpener = (Button)sender;
        SupportTitle.Text = group ? "MouseDock QQ 群" : "支持作者";
        SupportCaption.Text = group ? "QQ 群 148894057" : "觉得好用的话可以支持一下作者吗，谢谢喵~ciallo~";
        GroupCode.Visibility = group ? Visibility.Visible : Visibility.Collapsed;
        DonationCodes.Visibility = group ? Visibility.Collapsed : Visibility.Visible;
        ZoomedCode.Visibility = Visibility.Collapsed;
        SettingsBody.IsEnabled = false;
        SupportOverlay.Visibility = Visibility.Visible;
        CloseSupportButton.Focus();
    }

    private void OnZoomCode(object sender, RoutedEventArgs e)
    {
        _zoomOpener = (Button)sender;
        SupportTitle.Text = sender == PaymentButton ? "微信支付" : "微信赞赏";
        ZoomedImage.Source = sender == PaymentButton ? PaymentImage.Source : ThanksImage.Source;
        DonationCodes.Visibility = Visibility.Collapsed;
        ZoomedCode.Visibility = Visibility.Visible;
        ZoomedCode.Focus();
    }

    private void OnBackToCodes(object sender, RoutedEventArgs e) => DismissSupport();
    private void OnCloseSupport(object sender, RoutedEventArgs e) => CloseSupport();

    private void OnSupportBackdrop(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource == SupportOverlay) CloseSupport();
    }

    private void DismissSupport()
    {
        if (_zoomOpener == null) { CloseSupport(); return; }
        SupportTitle.Text = "支持作者";
        ZoomedImage.Source = null;
        ZoomedCode.Visibility = Visibility.Collapsed;
        DonationCodes.Visibility = Visibility.Visible;
        _zoomOpener.Focus();
        _zoomOpener = null;
    }

    private void CloseSupport()
    {
        if (_supportOpener == null) return;
        SupportOverlay.Visibility = Visibility.Collapsed;
        SettingsBody.IsEnabled = true;
        GroupCode.Source = PaymentImage.Source = ThanksImage.Source = ZoomedImage.Source = null;
        if (IsVisible) _supportOpener.Focus();
        _supportOpener = _zoomOpener = null;
    }

    internal Func<System.Threading.Tasks.Task<bool>> TryProjectStar { get; set; } = ProjectStar.TryStarAsync;
    internal Func<bool> OpenProjectPage { get; set; } = ProjectStar.OpenRepository;

    private async void OnStarClick(object sender, RoutedEventArgs e)
    {
        if (!StarButton.IsVisible || !StarButton.IsEnabled) return;
        StarButton.IsEnabled = false;
        StarStatus.Text = "正在连接 GitHub…";
        var result = await ProjectStar.RunAsync(TryProjectStar, () => IsVisible && OpenProjectPage());
        StarStatus.Text = result switch
        {
            ProjectStar.Result.Starred => "已在 GitHub 上标星，谢谢支持！",
            ProjectStar.Result.Opened => "请在 GitHub 项目页点击 Star 完成标星。",
            _ => "未能确认点星结果，请访问 " + ProjectStar.Repository
        };
        if (result == ProjectStar.Result.Starred)
        {
            StarButton.ClearValue(ContentControl.ContentTemplateProperty);
            StarButton.Content = "已标星";
            System.Windows.Automation.AutomationProperties.SetName(StarButton, "已标星");
        }
        else StarButton.IsEnabled = true;
    }
}
