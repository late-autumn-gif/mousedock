using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;
using MouseDock.Views;

internal static class DpiWindowChecks
{
    internal static void Layout()
    {
        var backend=new Backend();var prefs=new DevicePreferences(new AppSettings());
        var service=new DpiService(backend,()=>false,()=>prefs,2000);
        var device=Device();
        var theme=ReferenceThemes.Resolve("reference-mint","dark");
        var window=new DpiWindow(service,device,theme,false);
        try
        {
            window.RenderSnapshot(backend.State(device.Id));
            foreach(var size in new[]{new Size(410,430),new Size(540,535),new Size(720,650)})
            {
                var root=(FrameworkElement)window.Content;
                root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
                Require(window.StageSelector.Items.Count==8,"DPI did not render every hardware stage.");
                Require(window.SaveButton.ActualWidth>140&&window.SwitchButton.ActualWidth>140,"DPI actions do not fit the compact window.");
                Require(window.ValueEditor.ActualWidth>=120&&window.ValueEditor.ActualHeight>=30,"DPI numeric input lost a stable editing size.");
                foreach(var row in window.StageSelector.Items)
                {
                    var item=(ListBoxItem)window.StageSelector.ItemContainerGenerator.ContainerFromItem(row)!;
                    Require(item!=null&&item.ActualHeight==64&&item.ActualWidth>75,"DPI stage geometry moved with its value.");
                }
                var bitmap=new RenderTargetBitmap((int)size.Width,(int)size.Height,96,96,PixelFormats.Pbgra32);
                bitmap.Render(root);
                var pixels=new byte[(int)size.Width*(int)size.Height*4];bitmap.CopyPixels(pixels,(int)size.Width*4,0);
                Require(pixels.Where((_,index)=>index%4==3).Any(value=>value>0),"DPI surface rendered blank.");
            }
            var dark=((SolidColorBrush)window.Background).Color;
            window.ApplyTheme(ReferenceThemes.Resolve("reference-mint","light"));
            Require(((SolidColorBrush)window.Background).Color!=dark,"DPI theme update did not recolor the open window.");
            window.StageSelector.SelectedIndex=7;
            Require(window.ValueEditor.Text=="42000"&&backend.Applies==0,"Inspecting an inactive stage issued a hardware write.");

            var valkyrie = DpiProfiles.Find(0x374A, 0xA308)!;
            window.RenderSnapshot(new DpiSnapshot(valkyrie, 0, [new(800, 800), new(1600, 1600)],
                "02112233445566", 50, 42000, 50));
            window.StageSelector.SelectedIndex = 1;
            Require(window.SaveButton.ToolTip as string == "保存并切到此档" && window.ValueEditor.Text == "1600" &&
                window.SwitchButton.IsEnabled && window.CurrentText.Text == "800 DPI" && backend.Applies == 0,
                "Valkyrie previews the selected slot without a write and discloses activation on save.");

            var max = DpiProfiles.Find(0x374A, 0xA340)!;
            window.RenderSnapshot(new DpiSnapshot(max, 0, [new(800, 850), new(65000, 65000)],
                "vk-hub", 1, 65000, 1));
            window.StageSelector.SelectedIndex = 1;
            Require(window.SaveButton.ToolTip as string == "保存此档数值" && window.ValueEditor.Text == "65000" &&
                window.SwitchButton.IsEnabled && window.CurrentText.Text == "X 800 / Y 850 DPI" && backend.Applies == 0,
                "VK HUB preserves the active stage until a separate switch and displays a high-DPI value.");
        }
        finally{window.Close();}
    }

    internal static void InlineSlider()
    {
        var backend = new Backend();
        var prefs = new DevicePreferences(new AppSettings());
        var service = new DpiService(backend, () => false, () => prefs, 2000);
        var device = Device();
        var editor = new DpiEditor(service, device, ReferenceThemes.Resolve("reference-mint", "dark"), true);
        try
        {
            editor.RenderSnapshot(backend.State(device.Id));
            Require(editor.StageSelector.Items.Count == 8 && editor.ValueSlider.IsEnabled &&
                    editor.ValueSlider.Minimum == 10 && editor.ValueSlider.Maximum == 42000,
                    "Inline DPI editor did not list stages below the value and expose a value slider.");
            editor.StageSelector.SelectedIndex = 1;
            Require(editor.ValueEditor.Text == "1600" && editor.ValueSlider.Value == 1600,
                "Selecting a DPI stage did not move the inline slider.");
            editor.ValueSlider.Value = 1210;
            Require(editor.ValueEditor.Text == "1210" && backend.Applies == 0,
                "Dragging the inline slider edited the value without a hardware write.");
        }
        finally { editor.Dispose(); }
    }

    internal static void Workflow()
    {
        var backend=new Backend();var prefs=new DevicePreferences(new AppSettings());
        var service=new DpiService(backend,()=>false,()=>prefs,2000);var device=Device();
        var window=new DpiWindow(service,device,ReferenceThemes.Resolve("reference-mint","dark"),false);
        try
        {
            Require(!window.SaveButton.IsEnabled&&window.CurrentText.Text.Contains("未确认"),"DPI enabled writes before a successful read.");
            Complete(window.RefreshAsync());
            Require(window.SaveButton.IsEnabled&&window.StageSelector.SelectedIndex==0,"Fresh DPI snapshot did not enable controls.");
            window.StageSelector.SelectedIndex=1;window.ValueEditor.Text="1210";Complete(window.SubmitAsync(false));
            Require(backend.Applies==1&&backend.LastStage==1&&backend.LastValue==1210&&window.StageSelector.SelectedIndex==1&&
                window.CurrentText.Text=="800 DPI","Saving an inactive stage also switched it or lost the selection.");
            Complete(window.SubmitAsync(true));
            Require(backend.LastValue==null&&window.CurrentText.Text=="1210 DPI","Switching was treated as an edit to the stage's numeric value.");
            window.ValueEditor.Text="invalid";Complete(window.SubmitAsync(false));
            Require(backend.Applies==2&&window.StatusText.Text.Contains("整数"),"Invalid text reached hardware instead of remaining editable.");
            backend.Fail=true;Complete(window.RefreshAsync());
            Require(!window.SaveButton.IsEnabled&&!window.SwitchButton.IsEnabled&&window.StageSelector.Items.Count==0&&
                window.CurrentText.Text.Contains("未确认"),"Read error left an old writable DPI snapshot on screen.");
        }
        finally{window.Close();}
    }

    internal static void ReadOnlyAndBusy()
    {
        var backend=new Backend();var prefs=new DevicePreferences(new AppSettings());var device=Device();
        var service=new DpiService(backend,()=>false,()=>prefs,2000);
        var window=new DpiWindow(service,device,ReferenceThemes.Resolve("reference-mint","light"),false);
        try
        {
            var readOnly=new DpiSnapshot(DpiProfiles.Find(0x3554,0xF58E)!,0,new[]{new DpiStage(800,800)},
                "2,32|0055|",200,18000,50,note:"接收器只读");
            window.RenderSnapshot(readOnly);
            Require(!window.SaveButton.IsEnabled&&!window.SwitchButton.IsEnabled&&!window.ValueEditor.IsEnabled&&window.StageSelector.IsEnabled,
                "Read-only DPI states did not keep browsing separate from mutations.");
            window.RenderSnapshot(new DpiSnapshot(new DpiProfile(0x3837,0x100B,0,0,"A7",DpiFamily.MchoseReadOnly,WriteApproved:false),
                0,new[]{new DpiStage(1200,1200)},"current-only",50,32000,1,false,"最近扫描只读").Bind(device.Id,"scan-only"));
            Require(window.CurrentText.Text=="1200 DPI"&&window.StageSelector.Items.Count==0&&!window.SaveButton.IsEnabled,
                "MCHOSE current-only display invented hardware stages or enabled editing.");
            var modern = new DpiSnapshot(new DpiProfile(0x3837,0x101D,0xFF01,1,"MCHOSE V7 Pro",DpiFamily.ModernMhub,WriteApproved:false),
                2,new[]{new DpiStage(400,400),new DpiStage(800,800),new DpiStage(1600,1600),new DpiStage(3200,3200)},
                "mhub4d|0|MCHOSE V7 Pro",200,42000,1,true,"MHUB 4D 档位表；当前只读").Bind(device.Id,"mhub");
            window.RenderSnapshot(modern);
            Require(window.CurrentText.Text=="1600 DPI"&&window.StageSelector.Items.Count==4&&!window.SaveButton.IsEnabled&&
                !window.ValueEditor.IsEnabled&&window.SwitchButton.Visibility==Visibility.Visible&&!window.SwitchButton.IsEnabled&&
                window.StageSelector.IsEnabled&&window.subtitle.Text.Contains("当前第 3 档")&&window.subtitle.Text.Contains("实时读取"),
                "MHUB read-only snapshot did not show the live stage table without offering writes.");
            var razer=DpiProfiles.Find(0x1532,0x00C1)!;
            window.RenderSnapshot(new DpiSnapshot(razer,0,new[]{new DpiStage(800,800)},"current",100,35000,50));
            Require(window.SaveButton.IsEnabled&&window.ValueEditor.Text=="800"&&window.StageSelector.Items.Count==0&&
                window.SwitchButton.Visibility==Visibility.Collapsed&&!window.SwitchButton.IsEnabled,
                "Razer current-DPI control must not present a fictitious hardware stage or block direct editing.");
            device.Kind=DeviceKind.Mouse;device.Detail="24AE:1464";device.Connected=true;device.Dpi=1200;
            device.DpiCapturedAt=DateTimeOffset.UtcNow;
            device.DpiSettings=new(0,0,1,true,[1200],MouseDpiProtocol.RapooStatus,Writable:false,CurrentY:1600);
            Complete(window.RefreshAsync());
            Require(window.CurrentText.Text=="X 1200 / Y 1600 DPI"&&device.DpiLabel=="X 1200 / Y 1600 DPI"&&
                window.StageSelector.Items.Count==0&&!window.SaveButton.IsEnabled,
                "Rapoo displays both reported axes in the card and window without write controls.");
            device.DpiCapturedAt=DateTimeOffset.UtcNow.AddMinutes(-2);
            Require(!service.Supports(device),"expired Rapoo settings cannot appear as a current reading.");
            device.Detail="373B:11D8";device.DpiSettings=null;
            backend.Block=new ManualResetEventSlim(false);
            var read=window.RefreshAsync();
            Require(backend.Entered.Wait(1000),"Busy fixture did not begin.");
            Require(!window.SaveButton.IsEnabled&&!window.StageSelector.IsEnabled,"A pending DPI request allowed another action.");
            window.Close();backend.Block.Set();Complete(read);
            Require(!window.StatusText.Text.Contains("已从设备读取"),"A closed window accepted a late result.");
        }
        finally{window.Close();backend.Block?.Set();}
    }
    private static DeviceInfo Device()=>new(){Id="instance-dpi-window",Name="ATK Zero",Detail="373B:11D8"};
    private static void Complete(Task task)
    {
        var frame=new DispatcherFrame();var deadline=DateTime.UtcNow.AddSeconds(4);
        var timer=new DispatcherTimer(TimeSpan.FromMilliseconds(5),DispatcherPriority.Background,(_,__)=>
        {if(task.IsCompleted||DateTime.UtcNow>deadline)frame.Continue=false;},Dispatcher.CurrentDispatcher);
        try{if(!task.IsCompleted)Dispatcher.PushFrame(frame);}
        finally{timer.Stop();}
        Require(task.IsCompleted,"DPI UI task did not complete.");task.GetAwaiter().GetResult();
    }
    private static void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
    private sealed class Backend : IDpiBackend
    {
        private DpiSnapshot? current;
        internal int Applies,LastStage;internal int? LastValue;internal bool Fail;
        internal ManualResetEventSlim? Block;internal readonly ManualResetEventSlim Entered=new(false);
        internal DpiSnapshot State(string instance)=>new DpiSnapshot(DpiProfiles.Find(0x373B,0x11D8)!,0,
            new[]{800,1600,3200,6400,10000,20000,30000,42000}.Select(v=>new DpiStage(v,v)),"1,26",10,42000,10).Bind(instance,"window-fake");
        public DpiSnapshot Read(string instance,ushort vid,ushort pid,Action guard)
        {Entered.Set();Block?.Wait();guard();if(Fail)throw new InvalidOperationException("模拟读取失败");return current??=State(instance);}
        public DpiSnapshot Apply(DpiSnapshot before,int stage,int? value,Action guard)
        {guard();Applies++;LastStage=stage;LastValue=value;return current=before.Target(stage,value).Bind(before.InstanceId,"window-fake");}
    }
}
