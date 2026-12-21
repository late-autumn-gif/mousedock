using System.Collections.Generic;

namespace MouseDock.Models
{
    /// <summary>全部持久化状态，写到 %APPDATA%\MouseDock\settings.json。</summary>
    public sealed class AppSettings
    {
        public int Version { get; set; } = 6;
        public string LastStartedAppVersion { get; set; } = "";

        public string ThemeId { get; set; } = "resident";
        public string AppearanceMode { get; set; } = "theme";
        public bool MixAppearanceWithTheme { get; set; }

        // 自定义背景（取主色）与手动覆盖
        public string CustomBackground { get; set; } = ""; // 设置窗口的背景图
        public string CustomSurface { get; set; } = "";
        public Dictionary<string, string> ThemeColors { get; set; } = new();
        public Dictionary<string, string> MiniColors { get; set; } = new();
        public Dictionary<string, string> IconColors { get; set; } = new();
        public Dictionary<string, string> TrayColors { get; set; } = new();
        public double BackgroundZoom { get; set; } = 1;
        public double BackgroundPositionX { get; set; } = .5;
        public double BackgroundPositionY { get; set; } = .5;
        public double BackgroundDepth { get; set; } = .35;

        // 监视的设备 id（最多 4 台用于迷你视图，主卡片最多 6 行）
        public List<string> SelectedDeviceIds { get; set; } = new List<string>();
        public Dictionary<string, string> DeviceNames { get; set; } = new();
        public Dictionary<string, string> ZowieModels { get; set; } = new();
        public HomeLayout Home { get; set; } = new();
        public bool MultiTray { get; set; }
        public bool TrayHover { get; set; }
        // null follows main-panel selection; an empty list explicitly selects none.
        public List<string> TrayDeviceIds { get; set; }
        public bool DeviceSelectionInitialized { get; set; }
        public bool HasDeviceSelection { get; set; }
        public List<string> HiddenDeviceIds { get; set; } = new List<string>();
        public List<string> DisabledRecognitionDeviceIds { get; set; } = new List<string>();
        public string HeadsetOutputId { get; set; } = "";
        public Dictionary<string, string> HeadsetMicrophoneBindings { get; set; } = new();

        // 悬浮图标形态：mini | character | photo
        public string IconMode { get; set; } = "photo";
        public string CharacterAsset { get; set; } = "";
        public string AnimatedCharacter { get; set; } = "otter";
        public string ReferenceCharacter { get; set; } = "rei";
        public string[] SelectedCharacters { get; set; } = System.Array.Empty<string>();
        public Dictionary<string, string> DeviceCharacters { get; set; } = new();
        public HashSet<string> ManualCharacterDeviceIds { get; set; } = new(System.StringComparer.OrdinalIgnoreCase);
        public bool CharacterTransparentBackground { get; set; } = true;
        public string CharacterBackgroundColor { get; set; } = "";
        public bool AnimatedPhotoBackground { get; set; }
        public string PhotoAsset { get; set; } = "";
        public double PhotoZoom { get; set; } = 1.0;
        public double PhotoOffsetX { get; set; }
        public double PhotoOffsetY { get; set; }
        public Dictionary<string, DevicePhoto> DevicePhotos { get; set; } = new();

        public double Opacity { get; set; } = 0.96;
        public double Scale { get; set; } = 1.0;
        public double IconScale { get; set; } = 1.0;
        public double? CharacterIconScale { get; set; }

        public bool ShowDock { get; set; } = true;
        public bool ShowMini { get; set; } = true;
        public bool ShowIcon { get; set; } = true;

        public bool AutoStart { get; set; }
        public string InputHotkey { get; set; } = "";
        public string OutputHotkey { get; set; } = "";

        // 面板背景：theme（主题渐变）/ image（自定义壁纸，可来自 Wallpaper Engine 项目预览图）
        // 安全模式：关闭所有厂商通道写操作，只走标准 HID / GATT 读取
        public bool SafeMode { get; set; }

        public string BackgroundMode { get; set; } = "theme";
        public string WallpaperPath { get; set; } = "";

        // 数据源：auto（自动检测真实设备）| demo | json | hid
        public string Provider { get; set; } = "auto";
        public string JsonPath { get; set; } = "";
        public int RefreshSeconds { get; set; } = 30;

        /// <summary>低电量提醒阈值（百分比）。档位 0/10/20/30/40，0 关闭提醒，默认 20。</summary>
        public string LowBatteryColor { get; set; }
        public string ChargingColor { get; set; }
        public int LowBatteryWarn { get; set; } = 20;

        /// <summary>启动时自动检查更新。默认开；断网时静默跳过。</summary>
        public bool AutoUpdate { get; set; } = true;

        /// <summary>是否已经展示过「关于」通告。只在第一次启动弹一次。</summary>
        public bool HasShownAbout { get; set; }

        /// <summary>界面形态三选一：dock（主面板）/ mini（迷你）/ icon（悬浮图标）。</summary>
        public bool SurfaceHidden { get; set; }
        public string SurfaceMode { get; set; } = "taskbar";

        /// <summary>任务栏左侧/底部偏移，相对任务栏可用长度的百分比（0-100，v6 起；旧版是 DIP，启动时迁移）。</summary>
        public double TaskbarOffset { get; set; } = 8;
        public bool TaskbarFollowIcons { get; set; } = true;
        public bool TaskbarPinToTray { get; set; }
        /// <summary>图标组外的逻辑像素间距；负数在前，非负数在后，0 紧贴右边缘。</summary>
        public double TaskbarIconOffset { get; set; }
        /// <summary>ring = 圆环；panel = 胶囊条；card = 迷你卡片。</summary>
        public bool ContinuousBatteryRing { get; set; }
        public string TaskbarStyle { get; set; } = "ring";
        public double TaskbarSizePercent { get; set; } = 100;
        public string TaskbarTextColor { get; set; } = "";
        public string TaskbarBatteryColor { get; set; } = "";
        public string EdgeGlyphColor { get; set; } = "#F5F5F5";
        public bool EdgeGlyphColorCustomized { get; set; }
        public string EdgeStyle { get; set; } = "ring";
        public double EdgeVerticalPosition { get; set; } = 0.5;
        public bool DesktopPetEnabled { get; set; }
        public string DesktopPetCharacter { get; set; } = "shin-chan";
        public string DesktopPetDevice { get; set; } = "";
        public bool DesktopPetReduceMotion { get; set; }
        public bool DesktopPetDeskMode { get; set; }
        public string DesktopPetCoopanionPath { get; set; } = "";
        public bool DesktopPetRandomActions { get; set; } = true;
        public bool DesktopPetBlink { get; set; } = true;
        public bool DesktopPetRest { get; set; } = true;
        public int DesktopPetMotionSpeed { get; set; } = 100;
        public int DesktopPetActionFrequency { get; set; } = 100;
        public bool DesktopPetLocked { get; set; }
        public int DesktopPetRoamRadius { get; set; } = 96;
        public int DesktopPetSize { get; set; } = 100;
        public string DesktopPetMonitor { get; set; } = "";
        public double DesktopPetX { get; set; } = 1;
        public double DesktopPetY { get; set; } = .75;
        public bool NotifyChargeCompleted { get; set; } = true;

        public double EdgeSizePercent { get; set; } = 100;
        public double EdgeInset { get; set; } = 12;

        /// <summary>悬浮图标样式：photo（照片）/ tile（圆角方块）/ ring（环形刻度）/ pill（横向胶囊）/ battery（经典电池）。</summary>
        public string IconStyle { get; set; } = "ring";
        public bool IconFollowTheme { get; set; }
        public bool IconHideBackground { get; set; }

        /// <summary>悬浮图标外形：soft（圆角）/ circle（圆形）/ square（方角）/ pill（横向胶囊）。</summary>
        public string IconShape { get; set; } = "soft";

        // 三个窗口各自的背景图，空字符串表示用预设主题渐变
        public string DockBackground { get; set; } = "";
        public double DockWidth { get; set; }
        public double DockHeight { get; set; }
        public bool DockFollowWallpaperEngine { get; set; }
        public bool DockWallpaperLiveScene { get; set; }
        public string DockWallpaperEngineSelection { get; set; } = "";
        public string MiniBackground { get; set; } = "";
        public bool? MiniFollowThemeBackground { get; set; }

        internal bool FollowsMiniThemeBackground => MiniFollowThemeBackground ?? string.IsNullOrWhiteSpace(MiniBackground);
        public string IconBackground { get; set; } = "";

        /// <summary>窗口置顶。</summary>
        public bool AlwaysOnTop { get; set; } = false;

        /// <summary>鼠标穿透：点不到窗口，直接落到下面的程序上。</summary>
        public bool ClickThrough { get; set; } = false;

        /// <summary>卡片窗样式：standard（标准）/ compact（紧凑）/ bare（极简无底色）。</summary>

        /// <summary>迷你窗样式：standard / compact / bare。</summary>
        public string MiniStyle { get; set; } = "standard";

        // 窗口位置（NaN 表示还没放过）
        public double DockX { get; set; } = double.NaN;
        public double DockY { get; set; } = double.NaN;
        public double MiniX { get; set; } = double.NaN;
        public double MiniY { get; set; } = double.NaN;
        public double IconX { get; set; } = double.NaN;
        public double IconY { get; set; } = double.NaN;

        public AppSettings Clone()
        {
            return new AppSettings
            {
                LastStartedAppVersion = LastStartedAppVersion,
                ThemeId = ThemeId,
                AppearanceMode = AppearanceMode,
                MixAppearanceWithTheme = MixAppearanceWithTheme,
                CustomBackground = CustomBackground,
                CustomSurface = CustomSurface,
                ThemeColors = new(ThemeColors ?? new()),
                MiniColors = new(MiniColors ?? new()),
                IconColors = new(IconColors ?? new()),
                TrayColors = new(TrayColors ?? new()),
                BackgroundZoom = BackgroundZoom,
                BackgroundPositionX = BackgroundPositionX,
                BackgroundPositionY = BackgroundPositionY,
                BackgroundDepth = BackgroundDepth,
                SelectedDeviceIds = new List<string>(SelectedDeviceIds),
                DeviceNames = new(DeviceNames ?? new()),
                ZowieModels = new(ZowieModels ?? new()),
                Home = Home.Clone(),
                MultiTray = MultiTray,
                TrayHover = TrayHover,
                TrayDeviceIds = TrayDeviceIds == null ? null : new List<string>(TrayDeviceIds),
                DeviceSelectionInitialized = DeviceSelectionInitialized,
                HiddenDeviceIds = new List<string>(HiddenDeviceIds),
                DisabledRecognitionDeviceIds = new List<string>(DisabledRecognitionDeviceIds),
                IconMode = IconMode,
                CharacterAsset = CharacterAsset,
                PhotoAsset = PhotoAsset,
                AnimatedCharacter = AnimatedCharacter,
                ReferenceCharacter = ReferenceCharacter,
                SelectedCharacters = SelectedCharacters == null ? System.Array.Empty<string>() : [.. SelectedCharacters],
                DeviceCharacters = new(DeviceCharacters ?? new(), System.StringComparer.OrdinalIgnoreCase),
                ManualCharacterDeviceIds = new(ManualCharacterDeviceIds ?? new(), System.StringComparer.OrdinalIgnoreCase),
                CharacterTransparentBackground = CharacterTransparentBackground,
                CharacterBackgroundColor = CharacterBackgroundColor,
                AnimatedPhotoBackground = AnimatedPhotoBackground,
                PhotoZoom = PhotoZoom,
                PhotoOffsetX = PhotoOffsetX,
                PhotoOffsetY = PhotoOffsetY,
                DevicePhotos = new(DevicePhotos ?? new(), System.StringComparer.OrdinalIgnoreCase),
                Opacity = Opacity,
                Scale = Scale,
                IconScale = IconScale,
                CharacterIconScale = CharacterIconScale,
                ShowDock = ShowDock,
                ShowMini = ShowMini,
                ShowIcon = ShowIcon,
                AutoStart = AutoStart,
                InputHotkey = InputHotkey,
                OutputHotkey = OutputHotkey,
                SafeMode = SafeMode,

                Provider = Provider,
                JsonPath = JsonPath,
                RefreshSeconds = RefreshSeconds,
                LowBatteryColor = LowBatteryColor,
                ChargingColor = ChargingColor,
                LowBatteryWarn = LowBatteryWarn,
                SurfaceMode = SurfaceMode,
                SurfaceHidden = SurfaceHidden,
                TaskbarOffset = TaskbarOffset,
                TaskbarFollowIcons = TaskbarFollowIcons,
                TaskbarPinToTray = TaskbarPinToTray,
                TaskbarIconOffset = TaskbarIconOffset,
            ContinuousBatteryRing = ContinuousBatteryRing,
            TaskbarStyle = TaskbarStyle,
                TaskbarSizePercent = TaskbarSizePercent,
            TaskbarTextColor = TaskbarTextColor,
            TaskbarBatteryColor = TaskbarBatteryColor,
                EdgeGlyphColor = EdgeGlyphColor,
                EdgeGlyphColorCustomized = EdgeGlyphColorCustomized,
                EdgeStyle = EdgeStyle,
                EdgeVerticalPosition = EdgeVerticalPosition,
                DesktopPetEnabled = DesktopPetEnabled,
                DesktopPetCharacter = DesktopPetCharacter,
                DesktopPetDevice = DesktopPetDevice,
                DesktopPetReduceMotion = DesktopPetReduceMotion,
                DesktopPetDeskMode = DesktopPetDeskMode,
                DesktopPetCoopanionPath = DesktopPetCoopanionPath,
                DesktopPetRandomActions = DesktopPetRandomActions,
                DesktopPetBlink = DesktopPetBlink,
                DesktopPetRest = DesktopPetRest,
                DesktopPetMotionSpeed = DesktopPetMotionSpeed,
                DesktopPetActionFrequency = DesktopPetActionFrequency,
                DesktopPetLocked = DesktopPetLocked,
                DesktopPetRoamRadius = DesktopPetRoamRadius,
                DesktopPetSize = DesktopPetSize,
                DesktopPetMonitor = DesktopPetMonitor,
                DesktopPetX = DesktopPetX,
                DesktopPetY = DesktopPetY,
                NotifyChargeCompleted = NotifyChargeCompleted,
                EdgeSizePercent = EdgeSizePercent,
                EdgeInset = EdgeInset,
                IconStyle = IconStyle,
                IconFollowTheme=IconFollowTheme, IconHideBackground=IconHideBackground,
                IconShape = IconShape,
                DockBackground = DockBackground,
                DockWidth = DockWidth,
                DockHeight = DockHeight,
                DockFollowWallpaperEngine = DockFollowWallpaperEngine,
                DockWallpaperEngineSelection = DockWallpaperEngineSelection,
                DockWallpaperLiveScene = DockWallpaperLiveScene,
                MiniBackground = MiniBackground,
                MiniFollowThemeBackground = MiniFollowThemeBackground,
                IconBackground = IconBackground,
                AlwaysOnTop = AlwaysOnTop,
                ClickThrough = ClickThrough,
                MiniStyle = MiniStyle,
                DockX = DockX, DockY = DockY,
                MiniX = MiniX, MiniY = MiniY,
                IconX = IconX, IconY = IconY
            };
        }
    }
}


