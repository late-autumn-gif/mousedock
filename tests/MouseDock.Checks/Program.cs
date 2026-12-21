using System.Reflection;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
using MouseDock.Controls;
using MouseDock.Models;
using MouseDock.Services;
using MouseDock.Services.Detection;
using MouseDock.Views;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // 手动真机检查，只读本机唯一、已核对描述符的 A7 V3 Pro。禁止打印路径或实例编号。
        if (args is ["--a7-v3-power-watch"]) return PowerEventChecks.Watch();
        if (args is ["--a7-v3-read-only"])
        {
            const string product = "MCHOSE A7 V3 Pro";
            var matches = HidDiscovery.EnumerateDpiChannels(0x3837, 0x1018).Where(c =>
            {
                HidInventory.ParsePath(c.Path, out _, out _, out string label);
                return InstanceScope.MatchesUsbInstance(c.InstanceId, c.Path, c.Vid, c.Pid) &&
                    VendorProtocol.AllowsA7V3ProReports(c.Vid, c.Pid, product, label,
                        c.Signature.InputIds.ToHashSet(), c.Signature.OutputIds.ToHashSet());
            }).ToArray();
            if (matches.Length != 1) { Console.WriteLine("No unique A7 receiver collection"); return 1; }
            try
            {
                var target = new DeviceInfo { Id = matches[0].InstanceId, Detail = "3837:1018", Kind = DeviceKind.Mouse,
                    Name = product, ConfirmedModel = product, Connected = true, RecognitionEnabled = true, Dpi = -1 };
                var result = new DpiService(() => false, () => null).ReadAsync(target).GetAwaiter().GetResult();
                Console.WriteLine($"A7 V3 Pro read only: {result.Current.Label}, stage {result.Active + 1}, " +
                    string.Join("/", result.Stages.Select(stage => stage.X)));
                return 0;
            }
            catch (Exception ex) { Console.WriteLine(ex.Message); return 1; }
        }
        if (args.Contains("--inline-drag-fixture")) { HomeLayoutChecks.DragFixture(); return 0; }
        if (args.Length == 2 && args[0] == "--measure-home")
        {
            HomeLayoutChecks.MeasureRefresh(args[1]);
            return 0;
        }
        if (args.Length == 2 && args[0] == "--appearance-matrix")
        {
            AppearanceMatrixChecks.Run(args[1]);
            return 0;
        }
        if (args.Length == 2 && args[0] == "--xbox-ui") { XboxWirelessUiChecks.Run(args[1]); return 0; }
        if (args.Length == 2 && args[0] == "--scyrox-ui") { ScyroxLegacyUiChecks.Run(args[1]); return 0; }
        if (args.Length == 3 && args[0] == "--mchose-report-ui")
        {
            MchoseFeedbackUiChecks.Run(args[1], args[2]);
            Console.WriteLine("PASS captured MCHOSE report through visible WPF battery card.");
            return 0;
        }
        if (args.Contains("--settings-drag-fixture")) return LightUiChecks.RunDragFixture(true);
        if (args.Contains("--card-drag-fixture")) return LightUiChecks.RunDragFixture();
        if (args.Contains("--card-resize-live")) return WallpaperEngineChecks.RunResizeLive();
        if (args is ["--wallpaper-ink", var preview, var frozenFrame])
            return WallpaperEngineChecks.RunInk(preview, frozenFrame);
        if (args.Length == 2 && args[0] == "--wallpaper-playback") return WallpaperEngineChecks.RunPlayback(args[1]);
        if (args.Length == 2 && args[0] == "--wallpaper-scene-live")
            return WallpaperEngineChecks.RunSceneLive(args[1]);
        if (args.Contains("--wallpaper-engine-live"))
            return WallpaperEngineChecks.RunLive();
        if (args.Length == 2 && args[0] == "--startup-surface")
            return StartupChecks.Run(args[1]);
        if (args.Length == 1 && args[0] == "--dock-dpi")
        {
            UiRegressionChecks.DockDpi();
            Console.WriteLine("PASS dock DPI selector and unknown state.");
            return 0;
        }
        if (args.Length == 2 && args[0] == "--taskbar-button-fixture")
            return TaskbarFollowChecks.RunButtonFixture(args[1]);
        if (Environment.GetEnvironmentVariable(RuntimeAuditChecks.UpdateFixtureVariable) is { Length: > 0 } marker)
            return RuntimeAuditChecks.RunUpdateFixture(marker, args.Contains("--wait-for-update"));
        if (args.Contains("--taskbar-host-fixture"))
            return TaskbarEmbeddingChecks.RunHostFixture();
        if (args is ["--taskbar-native-composition"])
        {
            TaskbarEmbeddingChecks.NativeComposition();
            return 0;
        }
        if (args.Contains("--audit"))
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            return AuditChecks.Run();
        }
        if (args.Contains("--r98-live"))
            return R98KeyboardChecks.RunLive();
        if (args.Length == 2 && args[0] == "--bongo") { BongoSceneChecks.Run(args[1]); return 0; }
        if (args.Contains("--pet-input-live")) { DesktopPetInputChecks.RunLive(); Console.WriteLine("PASS background input"); return 0; }
        if (args is ["--coopanion-figures", var file])
        {
            MouseDock.Views.DesktopPetWindow.WriteCoopanionFigures(file);
            return 0;
        }
        if (args.Contains("--pet-autoplay")) { AuditChecks.DesktopPetAutoplay(); Console.WriteLine("PASS desktop pet autoplay"); return 0; }
        if (args.Contains("--pet-actions")) { AuditChecks.DesktopPetNativeActions(); Console.WriteLine("PASS native desktop pet actions"); return 0; }
        if (args.Contains("--pet-roam")) { AuditChecks.DesktopPetRoaming(); Console.WriteLine("PASS desktop pet roaming"); return 0; }
        if (args.Contains("--pet-menu")) { AuditChecks.DesktopPet(); Console.WriteLine("PASS desktop pet menu and device list"); return 0; }
        if (args.Contains("--pet-input"))
        {
            if (args.Length == 2) BongoSceneChecks.Run(args[1]);
            else DesktopPetInputChecks.Run();
            Console.WriteLine("PASS desktop pet typing and mouse click rendering.");
            return 0;
        }
        var checks = new (string Name, Action Check)[]
        {
            ("Settings support actions, bundled QR codes and diagnostic picker", SettingsSupportChecks.Run),
            ("Update notes appear once per upgrade and survive restarting", UpdateNotesChecks.VersionHistory),
            ("Update notes display the bundled version and fit both themes", UpdateNotesChecks.Layout),
            ("Update notes open and reopen from the adjacent settings button", UpdateNotesChecks.SettingsEntry),
            ("Device quick menu uses compact themed rows and one active mode", QuickMenuChecks.Run),
            ("Home layout inline drag reflows continuously and refresh invalidates only changed values", HomeLayoutChecks.InlineDrag),
            ("Home layout dark variants retain separate backgrounds", HomeLayoutChecks.DarkThemes),
            ("Home layout data and legacy widget migration", HomeLayoutChecks.Data),
            ("Card hover preserves widget surfaces across themes", HomeLayoutChecks.HoverSurfaces),
            ("Compact home DPI badge stays small and expands a selectable stage list", HomeLayoutChecks.CompactDpi),
            ("Home layout driver recommendations prefer only the matching installed client", HomeLayoutChecks.DriverPriority),
            ("Home layout driver favorites open verified clients or official web drivers directly", HomeLayoutChecks.Drivers),
            ("Home layout editor gallery save cancel undo and live readings", HomeLayoutChecks.Editor),
            ("Home layout tray selection fills both edges in light and dark", HomeLayoutChecks.Menu),
            ("Device quick actions rescan discovery without overriding preferences", DeviceQuickActionsChecks.Discovery),
            ("Device display name can be edited, persisted and restored per device", DeviceNameChecks.Run),
            ("Power transitions respond to device messages without a visible window", PowerEventChecks.Run),
            ("Neon75 dim last value during sleep and refresh on wake", Neon75Checks.Run),
            ("ZOWIE model menu keeps receivers separate and shows cached voltage", ZowieChecks.Run),
            ("Device quick actions choose and draw both battery ring variants", DeviceQuickActionsChecks.Rings),
            ("Audio shortcuts cycle each endpoint and handle disconnections", AudioShortcutChecks.CycleEndpoints),
            ("Audio shortcuts record persist and isolate the settings UI", AudioShortcutChecks.Bindings),
            ("Audio shortcuts use the hidden window and release registrations", AudioShortcutChecks.Native),
            ("Dock audio slider shows playback and switches available audio endpoints", DeviceQuickActionsChecks.DockAudioButtons),
            ("Device quick actions list audio endpoints and verify default routing", DeviceQuickActionsChecks.Audio),
            ("Xbox system battery bands reach cards without cached percentages", () => XboxWirelessUiChecks.Run()),
            ("Scyrox receiver protocol reaches the normal visible battery card", () => ScyroxLegacyUiChecks.Run()),
            ("MCHOSE reported keyboard battery remains visible in the normal card", () => MchoseFeedbackUiChecks.Run()),
            ("Light UI appearance grid retains themes modes and persistence", LightUiChecks.AppearanceLayout),
            ("Light UI floating digits stay readable on light and dark desktops", LightUiChecks.FloatingContrast),
            ("Light UI light theme controls retain contrast and working interaction", LightUiChecks.SettingsContrast),
            ("Card rows drag and keep device actions without opening left-click details", LightUiChecks.CardGestures),
            ("Light UI settings navigation retains controls without card density", LightUiChecks.Navigation),
            ("Light UI tray device editing switches from follow to a saved selection", LightUiChecks.TrayDeviceEditing),
            ("Light UI save feedback reports real success and write failure", LightUiChecks.SaveFailure),
            ("Light UI isolated startup preference can be checked and saved", LightUiChecks.IsolatedAutoStart),
            ("Light UI six tray choices retain selection and invoke exact modes", LightUiChecks.TrayChoices),
            ("Light UI compact cards preserve unknown and stale battery states", LightUiChecks.BatteryStates),
            ("DPI stages fit compact windows and retain theme changes", DpiWindowChecks.Layout),
            ("DPI workflow separates numeric edits from stage switching", DpiWindowChecks.Workflow),
            ("DPI busy readonly and disconnected states disable writes", DpiWindowChecks.ReadOnlyAndBusy),
            ("Inline DPI stages expose a writable value slider", DpiWindowChecks.InlineSlider),
            ("DPI scan values update and expire when a device is removed", DpiLifecycleChecks.MirroredReadings),
            ("DPI editors close when their physical device is removed", DpiLifecycleChecks.RemovedEditor),
            ("Dock DPI shows the selector only for a verified mouse", UiRegressionChecks.DockDpi),
            ("Independent tray targets survive selection reorder disconnect and ambiguity", MultiTrayChecks.Selection),
            ("Independent tray settings preserve legacy defaults and clone drafts", MultiTrayChecks.Preferences),
            ("Independent tray icons retain resources rename and recover after disconnect", MultiTrayChecks.Lifecycle),
            ("Tray hover respects delay manual ownership menus and cancellation", TrayInteractionChecks.Hover),
            ("Tray menu retains commands submenus state and theme colors", TrayInteractionChecks.Menu),
            ("Tray menu local hover keeps the popup and unrelated rows steady", TrayInteractionChecks.LocalMenuTilt),
            ("Tray menu light hover reaches both gutters", TrayInteractionChecks.LightMenuTilt),
            ("Interaction motion moves selection and card content", InteractionMotionChecks.SelectionAndTilt),
            ("Appearance and audio sliders follow held pointer and commit on release", InteractionMotionChecks.DragSliders),
            ("Settings hover lifts only the local tile", InteractionMotionChecks.SettingsLocalHover),
            ("Removed water style falls back across all display surfaces", InteractionMotionChecks.RemovedWaterStyle),
            ("Interaction motion keeps the refresh arc running until scan completion", InteractionMotionChecks.RefreshArc),
            ("Tray hover native preview transfers ownership without closing manual windows", TrayInteractionChecks.Controller),
            ("Low battery reminders can be disabled and restored from settings", LowBatteryWarningChecks.DisabledOption),
            ("Compact sizes persist independently with legacy defaults", DisplaySizeChecks.Preferences),
            ("Taskbar resizing preserves fit DPI signed offsets and overflow", DisplaySizeChecks.Placement),
            ("Compact size settings and resets target their own surface", DisplaySizeChecks.Settings),
            ("Compact size wheels clamp independently and synchronize settings", DisplaySizeChecks.Wheel),
            ("Compact windows resize every style through native placement", DisplaySizeChecks.Windows),
            ("Compact sizes keep all styles and device labels visible", DisplaySizeChecks.Rendering),
            ("Character selections cycle in selection order and survive restart", CharacterIdentityChecks.Assignments),
            ("Changing checked characters refreshes live taskbar and edge artwork", CharacterIdentityChecks.DefaultSelection),
            ("Compact character artwork has live battery bars and no captions", CharacterIdentityChecks.ArtworkOnly),
            ("Character devices follow the same order in floating and compact views", CharacterIdentityChecks.Floating),
            ("Character editor previews selections and preserves photo captions", CharacterIdentityChecks.Editor),
            ("Character previews preserve settings without charge marks", CharacterIdentityChecks.PreviewAndFull),
            ("Device photos retain independent artwork and captions on every surface", DevicePhotoChecks.Surfaces),
            ("Device photo editor separates images crops and applied drafts", DevicePhotoChecks.Editor),
            ("Device photos preserve legacy fallback and tolerate missing images", DevicePhotoChecks.LegacyAndMissing),
            ("Device photo floating wheel edits only the targeted crop", DevicePhotoChecks.FloatingWheel),
            ("Device photo floating drag edits artwork without moving the window", DevicePhotoChecks.FloatingDrag),
            ("Only one of the six display modes is visible", UiRegressionChecks.ExclusiveSurfaces),
            ("Desktop pet behavior schedules idle interaction rest and landing", AuditChecks.DesktopPetBehaviorSchedule),
            ("Desktop pet follows battery state without replaying completion", AuditChecks.DesktopPet),
            ("Desktop pet roams within its anchor and obeys motion controls", AuditChecks.DesktopPetRoaming),
            ("Coopanion engine handles click, drag, release and native gestures", AuditChecks.DesktopPetNativeActions),
            ("Four desktop pet characters autonomously use the Coopanion engine", AuditChecks.DesktopPetAutoplay),
            ("Desktop pet card portraits remain stable through expression changes", AuditChecks.DesktopPetHeaderExpressions),
            ("Desktop pet input activates only in desk mode while visible with motion enabled", DesktopPetInputChecks.Run),
            ("Character editor cancels drafts and applies only appearance settings", CharacterEditorChecks.Draft),
            ("Photo overlays display live device names and status", CharacterEditorChecks.PhotoDetails),
            ("Character editor completion applies the visible floating style", CharacterEditorChecks.Application),
            ("Compact character editor opens and edits the selected device on its own surface", CharacterEditorChecks.CompactSurface),
            ("Compact character editor completion retains its display mode and unrelated styles", CharacterEditorChecks.CompactCompletion),
            ("Character editor preview matches photo layout and opaque bounds", CharacterEditorChecks.PreviewAndBounds),
            ("Photo overlays correct dark text against the photo backing", CharacterEditorChecks.PhotoContrast),
            ("Floating and mini surfaces expand exclusively into the full panel", FloatingExpansionChecks.Expansion),
            ("Imported images normalize EXIF and transparent bounds", ImageImportChecks.Normalization),
            ("Background editor matches the settings aspect and resets only its draft", ImageImportChecks.BackgroundPreview),
            ("Floating edges resize with anchored geometry and independent sizes", FloatingInteractionChecks.Geometry),
            ("Multi-device icon layouts preserve row sizing and identity colors", IconCompositionChecks.Layout),
            ("Independent theme floating and tray color overrides survive reset", AppearanceColorChecks.IndependentColors),
            ("Battery state colors update ordinary icons and character plates", BatteryColorChecks.LiveStatus),
            ("Estimated battery labels reach taskbar and screen-edge styles", BatteryColorChecks.EstimatedBatteryLabels),
            ("Custom palettes correct contrast while retaining raw colors", AppearanceColorChecks.Contrast),
            ("Battery state colors update ordinary icons and character plates", BatteryColorChecks.LiveStatus),
            ("Reference themes preserve exact dark/light palettes and legacy choices", ReferenceThemeChecks.Themes),
            ("Appearance mode switches and persists from Settings and both menus", ReferenceThemeChecks.AppearanceMode),
            ("Appearance matrix keeps copy and every preview legible", () => AppearanceMatrixChecks.Run()),
            ("Reference themes retain picture settings across clone and restart", ReferenceThemeChecks.Preferences),
            ("Reference themes crop portrait and landscape images without gaps", ReferenceThemeChecks.Crop),
            ("Reference themes import tint and cancel picture drafts", ReferenceThemeChecks.Background),
            ("Reference themes apply across settings and resized picture overrides", ReferenceThemeChecks.Surfaces),
            ("Card edges resize independently and save dimensions", WallpaperEngineChecks.CardResize),
            ("Wallpaper Engine detects repeated frames without treating still images as failed", WallpaperEngineChecks.Heartbeat),
            ("Wallpaper Engine stretches the wallpaper across the whole card", WallpaperEngineChecks.WallpaperFraming),
            ("Wallpaper Engine catalog and card selection", WallpaperEngineChecks.CatalogAndMenu),
            ("Wallpaper Engine background is opt-in and keeps saved images", WallpaperEngineChecks.Preferences),
            ("Wallpaper Engine uses the selected monitor's configured wallpaper on empty CLI output", WallpaperEngineChecks.Monitor),
            ("Wallpaper Engine resolves local video and scene/web previews without escaping project paths", WallpaperEngineChecks.Assets),
            ("Wallpaper Engine stops polling and discards results when the card hides or reconfigures", WallpaperEngineChecks.Card),
            ("Floating edges resize with anchored geometry and independent sizes", FloatingInteractionChecks.Geometry),
            ("Imported images normalize EXIF and transparent bounds", ImageImportChecks.Normalization),
            ("Background editor matches the settings aspect and resets only its draft", ImageImportChecks.BackgroundPreview),
            ("Reference styles share aliases and portrait choices across surfaces", ReferenceStyleChecks.Choices),
            ("Reference styles cancel photo edits without changing saved cropping", ReferenceStyleChecks.PhotoDraft),
            ("Reference styles keep default text readable on their own backgrounds", ReferenceStyleChecks.DefaultContrast),
            ("Reference styles load complete embedded character artwork", ReferenceStyleChecks.Portraits),
            ("Reference styles match reference surfaces and grouped device rows", ReferenceStyleChecks.PaletteAndGrouping),
            ("Floating ring groups align readable percentages", ReferenceStyleChecks.GroupedRingLayout),
            ("Single-device floating styles render the correct device glyph", ReferenceStyleChecks.SingleDeviceGlyphs),
            ("Reference styles retain live values colors and vertical geometry", ReferenceStyleChecks.Rendering),
            ("Reference styles expose floating battery character and photo choices", ReferenceStyleChecks.Floating),
            ("Taskbar follow tracks growing and shrinking icon groups", TaskbarFollowChecks.Motion),
            ("Taskbar follow preserves signed icon offsets and a true zero", TaskbarFollowChecks.SignedOffset),
            ("Taskbar follow avoids tray and widget obstructions", TaskbarFollowChecks.Obstacles),
            ("Taskbar follow handles DPI and vertical taskbars", TaskbarFollowChecks.Scaling),
            ("Taskbar follow restores with a stable space reserve", TaskbarFollowChecks.RestorationReserve),
            ("Taskbar follow preserves automatic and manual preferences", TaskbarFollowChecks.Preferences),
            ("Taskbar follow filters hidden and unrelated layout elements", TaskbarFollowChecks.LayoutFiltering),
            ("Taskbar follow retains fresh geometry across a failed refresh", TaskbarFollowChecks.RefreshContinuity),
            ("Taskbar follow overflow preserves surface selection and returns", TaskbarFollowChecks.OverflowRouting),
            ("Taskbar follow has a working automatic/manual setting", TaskbarFollowChecks.SettingsControl),
            ("Taskbar pin stays beside the tray as apps open and close", TaskbarFollowChecks.PinnedPlacement),
            ("Taskbar pin recognizes the tray without an application group", TaskbarFollowChecks.PinnedLayout),
            ("Taskbar pin persists without losing either offset", TaskbarFollowChecks.PinnedPreferences),
            ("Taskbar pin caches tray layout without replacing a valid follow layout", TaskbarFollowChecks.PinnedRefresh),
            ("Taskbar pinned characters stay on a narrowed taskbar at 150 percent", TaskbarFollowChecks.PinnedCharacters),
            ("Taskbar keeps a validated position while a shell flyout interrupts layout", TaskbarFollowChecks.FlyoutPlacement),
            ("Taskbar follow reads the live Explorer layout without blocking", () =>
            {
                if (TaskbarFollowChecks.IsLowIntegrity())
                    throw new SkippedException("Low-integrity test host cannot read Explorer's XAML provider; run this check in a normal user host.");
                TaskbarFollowChecks.LiveLayout();
            }),
            ("Shared display styles preserve independent preferences", SharedDisplayStyleChecks.Preferences),
            ("Shared display styles render upright and fit every orientation", SharedDisplayStyleChecks.Rendering),
            ("Shared display styles are selectable in settings", SharedDisplayStyleChecks.Settings),
            ("Shared display styles align screen edge previews with the floating gallery", SharedDisplayStyleChecks.EdgeGallery),
            ("Shared display styles use live devices and current custom colors", SharedDisplayStyleChecks.PreviewColors),
            ("Shared display styles update live on the right edge", SharedDisplayStyleChecks.Edge),
            ("Taskbar card geometry and content stay compact", TaskbarRegressionChecks.Run),
            ("248A:5B2F identity probe keeps its channel and frame", ReceiverIdentityRegression.Run),
            ("Bluetooth stages stay isolated and stale readings dim", StartupRecoveryChecks.Run),
            ("Bluetooth stage timeouts preserve one pending worker", BluetoothStageChecks.Timeout),
            ("Bluetooth late results preserve published snapshots and recover", BluetoothStageChecks.LateResults),
            ("Bluetooth late results respect changed recognition preferences", BluetoothStageChecks.PreferenceChanges),
            ("Taskbar uses native attachment or the Windows 11 overlay", TaskbarEmbeddingChecks.AttachedToTaskbar),
            ("Taskbar foreground coverage respects native window order", TaskbarEmbeddingChecks.ForegroundLayer),
            ("Taskbar fullscreen yields before shell order and restores on exit", TaskbarEmbeddingChecks.FullscreenPlacement),
            ("Taskbar retired overlay setting is ignored and omitted on save", TaskbarFollowChecks.RetiredOverlay),
            ("Taskbar persistent topmost follows the saved window preference", TaskbarEmbeddingChecks.TopmostPreference),
            ("Taskbar restores a topmost battery strip covered by the shell", TaskbarEmbeddingChecks.RestoreTopmostOrder),
            ("Embedded taskbar follows its parent without refresh", TaskbarEmbeddingChecks.FollowsParentWithoutRefresh),
            ("Taskbar retains visible alpha composition", TaskbarEmbeddingChecks.TransparentComposition),
            ("Taskbar recovers after its native host is destroyed", TaskbarEmbeddingChecks.HostLossRecovery),
            ("Taskbar recovers after a cross-process host exits", TaskbarEmbeddingChecks.CrossProcessHostLoss),
            ("Tray redraws release native icon resources", RuntimeAuditChecks.TrayResources),
            ("Update waits for the old process before replacement and restart", RuntimeAuditChecks.UpdateWaitsForExit),
            ("Corrupt card backgrounds recover without crashing", () => VisualAuditChecks.BackgroundRecovery("dock")),
            ("Corrupt mini backgrounds recover without crashing", () => VisualAuditChecks.BackgroundRecovery("mini")),
            ("Corrupt icon photos recover without crashing", VisualAuditChecks.PhotoRecovery),
            ("Icon opacity remains adjustable after its entrance animation", VisualAuditChecks.IconOpacity),
            ("Card text and audio slider retain contrast on arbitrary backgrounds", VisualAuditChecks.DockContrast),
            ("Card warning color follows live readings", VisualAuditChecks.DockLiveWarning),
            ("Card warning color follows the configured threshold", VisualAuditChecks.DockWarningThreshold),
            ("Logitech HID readings refresh across scans", HidAuditChecks.LogitechRefresh),
            ("Failed Logitech scans do not masquerade as fresh readings", HidAuditChecks.LogitechFailure),
            ("Logitech scan deduplication preserves current generic readings", HidAuditChecks.LogitechDedupAndPreference),
            ("Logitech HID observations keep names and percentages from one interface", HidAuditChecks.LogitechCompoundObservations),
            ("Known vendor battery routes survive HID collection filtering", HidAuditChecks.VendorRoutes),
            ("Vendor routes reject unrelated interfaces and honor safe mode", HidAuditChecks.VendorGuards),
            ("VGN parser rejects unrelated or invalid battery replies", HidAuditChecks.VgnResponses),
            ("AJAZZ parser validates battery and device identity", HidAuditChecks.AjazzResponses),
            ("Vendor query interfaces require compatible report descriptors", HidAuditChecks.VendorQueryInterfaces),
            ("New settings open the taskbar surface", () =>
                Require(new AppSettings().SurfaceMode == "taskbar", "Expected the taskbar surface.")),
            ("Taskbar placement stays inside a scaled taskbar", CheckPlacement),
            ("Taskbar placement clamps offset and supports vertical taskbars", CheckEdges),
            ("Battery ring drains left bottom and right in order", CheckThreeSegmentRing),
            ("Screen edge headset ring leaves glyph clearance and uses one battery color", EdgeDisplayChecks.HeadsetRing),
            ("Battery ring preserves transparency and renders full/empty/unknown distinctly", CheckRing),
            ("Each connected selected device keeps its own glyph and battery", CheckDevices),
            ("Saved selection survives asynchronous discovery", CheckSelection),
            ("Maximized apps do not hide a revealed auto-hide taskbar", CheckFullscreen),
            ("Error report lands in the folder the user picked", CheckReportExportPath),
            ("Error report defaults to the app's own folder", CheckReportDefaultFolder),
            ("Error report failure names the step that broke", CheckReportFailureClassification),
            ("Failed export leaves a diagnostic log", CheckReportFailureLog),
            ("Mini battery text updates without rebuilding devices", AuditChecks.MiniLiveReading),
            ("Mini appearance shares menu, settings, and saved palette", MiniAppearanceChecks.Run),
            ("Charging color saves, resets, and refreshes the visible battery display", MiniAppearanceChecks.ChargingColor),
            ("Settings can reopen after a system close", AuditChecks.ClosedSettings),
            ("Merged channels preserve charging status", AuditChecks.ChargingMerge),
            ("Failed polls preserve the last reading and recover", AuditChecks.CachedReading),
            ("SC580 taskbar zero requires five scans over five seconds", AuditChecks.Sc580TaskbarReading),
            ("Unknown devices respect the chosen poll interval", AuditChecks.PollInterval),
            ("All five mini cells stay inside the window", AuditChecks.FifthMiniCell),
            ("Clearing custom backgrounds restores the theme", AuditChecks.ClearBackground),
            ("Shell overlays are not fullscreen applications", TaskbarEmbeddingChecks.ShellFullscreen),
            ("Tray clicks keep the pinned taskbar surface visible", UiRegressionChecks.PinnedTrayClick),
            ("K87 query matches the verified battery-only command", MchoseKeyboardChecks.Query),
            ("K87 validates battery responses and charging", MchoseKeyboardChecks.Responses),
            ("K87 rejects unrelated devices and interfaces", MchoseKeyboardChecks.Identity),
            ("K87 safe mode never opens a device", MchoseKeyboardChecks.SafeMode),
            ("K87 battery and charging reach the detected device", MchoseKeyboardChecks.Merge),
            ("Battery numbers update live without percent signs", EdgeDisplayChecks.Badge),
            ("Unknown charge stays free of standalone marks", EdgeDisplayChecks.Charging),
            ("Edge preferences survive clone and serialization", EdgeDisplayChecks.SettingsRoundTrip),
            ("Right edge layout handles DPI and small screens", EdgeDisplayChecks.Placement),
            ("Right edge remains exclusive with other surfaces", EdgeDisplayChecks.Exclusive),
            ("Battery badge renders all values and colors across DPI scales", EdgeDisplayChecks.Visuals),
            ("App edge mode respects selection color and live settings", EdgeDisplayChecks.WindowIntegration),
            ("Edge settings remain readable in both themes", () => UiRegressionChecks.ThemeForeground("settings", true)),
            ("R98 queries match verified read-only commands", R98KeyboardChecks.Queries),
            ("R98 reader is reachable from normal discovery", R98KeyboardChecks.DiscoveryReachable),
            ("R98 discovery preserves verified identity and physical instance", R98KeyboardChecks.DiscoveryIdentity),
            ("R98 discovery respects safety preferences and ambiguous receivers", R98KeyboardChecks.DiscoveryGuards),
            ("R98 validates exact model identity", R98KeyboardChecks.Identity),
            ("R98 validates keyboard connection state", R98KeyboardChecks.Connection),
            ("R98 safe mode never opens hardware", R98KeyboardChecks.SafeMode),
            ("R98 decodes battery and rejects corrupt replies", R98KeyboardChecks.Battery),
            ("R98 charging follows fresh replies without overriding percentages", R98KeyboardChecks.ChargingTransitions),
            ("R98 charging rejects invalid and unrecognized power replies", R98KeyboardChecks.ChargingGuards),
            ("Offline RK receiver skips keyboard-only queries", ConnectionSwitchChecks.ReceiverOffline),
            ("Online RK receiver still validates model and battery", ConnectionSwitchChecks.ReceiverOnline),
            ("Disconnected channels cannot supply old readings", ConnectionSwitchChecks.OfflineMerge),
            ("Detection preserves explicit offline evidence", ConnectionSwitchChecks.OfflinePropagation),
            ("Connection switches immediately remove the old channel", ConnectionSwitchChecks.ImmediateRemoval)
        };
        if (args.Length == 2 && args[0] == "--filter")
            checks = checks.Where(c => c.Name.Contains(args[1], StringComparison.OrdinalIgnoreCase)).ToArray();
        int failures = 0, skipped = 0;
        foreach (var (name, check) in checks)
        {
            try { check(); Console.WriteLine("PASS " + name); }
            catch (SkippedException ex) { skipped++; Console.WriteLine("SKIP " + name + ": " + ex.Message); }
            catch (Exception ex) { failures++; Console.WriteLine("FAIL " + name + ": " + ex.GetBaseException().Message); }
        }
        Console.WriteLine($"{checks.Length - failures - skipped}/{checks.Length} checks passed, {skipped} skipped.");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>A check that cannot run on this host/stage. Never counts as a pass.</summary>
    private sealed class SkippedException(string message) : Exception(message);

    private static Type ProductionType(string name)
    {
        var type = typeof(AppSettings).Assembly.GetType(name);
        Require(type != null, $"Missing {name}.");
        return type!;
    }

    private static Rect Place(Rect taskbar, uint edge, Size size, double offset, double dpi)
    {
        var method = ProductionType("MouseDock.Services.TaskbarPlacement").GetMethod("Calculate")!;
        return (Rect)method.Invoke(null, [taskbar, edge, size, offset, dpi])!;
    }

    private static void CheckPlacement()
    {
        // 80x40 DIPs at 150% is 120x60 physical pixels, centered in a 72px taskbar.
        // 8% of the remaining 1800px is 144px.
        var result = Place(new Rect(0, 1008, 1920, 72), 3, new Size(80, 40), 8, 1.5);
        Require(result == new Rect(144, 1014, 120, 60), $"Unexpected placement: {result}");

        // Same percentage on a 2K taskbar: inset grows with taskbar length, strip stays inside.
        var wide = Place(new Rect(0, 1368, 2560, 72), 3, new Size(80, 40), 8, 1.5);
        Require(Math.Abs(wide.Left - 195.2) < 0.01 && wide.Right <= 2560 && wide.Bottom <= 1440,
            $"2K percentage placement overflowed or did not scale: {wide}");
        var flush = Place(new Rect(0, 1008, 1920, 72), 3, new Size(80, 40), 100, 1.5);
        Require(flush.Right == 1920, $"100% must sit flush with the taskbar's right edge: {flush}");
    }

    private static void CheckEdges()
    {
        var bottom = Place(new Rect(-1920, 1040, 1920, 40), 3, new Size(80, 40), 9999, 1);
        Require(bottom == new Rect(-80, 1040, 80, 40), "Offset must clamp to the monitor edge.");
        var left = Place(new Rect(-48, 0, 48, 1080), 0, new Size(80, 40), 16, 1);
        Require(left == new Rect(-44, 840, 40, 80), "Vertical taskbars need a vertical strip near the bottom.");
        var small = Place(new Rect(0, 0, 320, 24), 1, new Size(80, 40), 0, 1);
        Require(small == new Rect(0, 0, 48, 24), "A small taskbar must scale the whole strip.");
    }

    private static byte[] RenderRing(int level)
    {
        var type = ProductionType("MouseDock.Controls.DeviceBatteryRing");
        var control = (FrameworkElement)Activator.CreateInstance(type)!;
        type.GetProperty("Level")!.SetValue(control, level);
        type.GetProperty("Kind")!.SetValue(control, DeviceKind.Keyboard);
        control.Measure(new Size(40, 40));
        control.Arrange(new Rect(0, 0, 40, 40));
        control.UpdateLayout();
        var bitmap = new RenderTargetBitmap(40, 40, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(control);
        var pixels = new byte[40 * 40 * 4];
        bitmap.CopyPixels(pixels, 160, 0);
        return pixels;
    }

    private static void CheckThreeSegmentRing()
    {
        bool FilledAt(double level, double angle)
        {
            var image = new RenderTargetBitmap(100, 100, 96, 96, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
                BatteryRingDrawing.Draw(dc, new Point(50, 50), 30, level, Brushes.Gray, Brushes.Red);
            image.Render(visual);
            double radians = angle * Math.PI / 180;
            int x = (int)Math.Floor(50 + 30 * Math.Sin(radians));
            int y = (int)Math.Floor(50 - 30 * Math.Cos(radians));
            var pixel = new byte[4];
            image.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
            return pixel[2] == 255 && pixel[1] == 0;
        }

        Require(FilledAt(80, 255) && !FilledAt(80, 320) && FilledAt(80, 200),
            "Left arc must run out from top to bottom before the bottom arc.");
        Require(FilledAt(50, 160) && !FilledAt(50, 200) && FilledAt(50, 108) && !FilledAt(50, 255),
            "Bottom arc must run out from left to right before the right arc.");
        Require(FilledAt(20, 40) && !FilledAt(20, 108) && !FilledAt(20, 160),
            "Right arc must run out from bottom to top.");
    }

    private static void CheckRing()
    {
        var full = RenderRing(100);
        var empty = RenderRing(0);
        var unknown = RenderRing(-1);
        Require(full[3] == 0 && full[(39 * 40 + 39) * 4 + 3] == 0,
            "The background corners must remain fully transparent.");
        Require(!full.SequenceEqual(empty), "Full and empty battery must look different.");
        Require(!empty.SequenceEqual(unknown), "Unknown battery must not look like a measured zero.");
        Require(full[(20 * 40 + 20) * 4 + 3] > 0, "The keyboard glyph must render inside the ring.");
    }

    private static void CheckDevices()
    {
        using var battery = new BatteryService(new AppSettings { Provider = "json", JsonPath = "nonexistent-test-devices.json" });
        typeof(MouseDock.App).GetProperty("Battery")!.SetValue(null, battery);
        battery.Devices.Add(new DeviceInfo { Name = "Mouse fixture", Kind = DeviceKind.Mouse, Level = 75 });
        battery.Devices.Add(new DeviceInfo { Name = "Keyboard fixture", Kind = DeviceKind.Keyboard, Level = 30 });
        battery.Devices.Add(new DeviceInfo { Name = "Disconnected", Connected = false });
        battery.Devices.Add(new DeviceInfo { Name = "Deselected", Selected = false });
        battery.VisibleDevices.Add(battery.Devices[0]);
        battery.VisibleDevices.Add(battery.Devices[1]);
        var window = new TaskbarWindow();
        try
        {
            var strip = (TaskbarBatteryStrip)((Viewbox)window.Content).Child;
            Require(strip.DeviceCount == 2, "Only selected connected devices may appear.");
            window.Show();
            window.UpdateLayout();
            window.UpdateAnchor();
            Console.WriteLine($"Native taskbar window: {window.Left:0},{window.Top:0} {window.ActualWidth:0}x{window.ActualHeight:0}, opacity={window.Opacity:0}.");
            Require(window.ActualWidth > 0 && window.ActualHeight > 0, "The native taskbar window must have a usable size.");
            battery.Devices[0].Level = 12;
            window.UpdateDevices();
            Require(((TaskbarBatteryStrip)((Viewbox)window.Content).Child).DeviceCount == 2, "Battery changes must refresh.");

            strip.Measure(new Size(144, 40));
            strip.Arrange(new Rect(0, 0, 144, 40));
            strip.UpdateLayout();
            var bitmap = new RenderTargetBitmap(576, 160, 384, 384, PixelFormats.Pbgra32);
            bitmap.Render(strip);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            var directory = Path.GetFullPath("artifacts");
            Directory.CreateDirectory(directory);
            using var file = File.Create(Path.Combine(directory, "taskbar-rings-test.png"));
            encoder.Save(file);

            battery.Devices[0].Selected = false;
            battery.Devices[1].Selected = false;
            battery.VisibleDevices.Clear();
            window.UpdateDevices();
            Require(((TaskbarBatteryStrip)((Viewbox)window.Content).Child).DeviceCount == 0, "No selection must not display a fabricated device.");
        }
        finally { window.Close(); }
    }

    private static void CheckSelection()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """[{"id":"mouse","name":"Mouse","kind":"mouse","level":60},{"id":"keyboard","name":"Keyboard","kind":"keyboard","level":80}]""");
            foreach (bool emptySelection in new[] { false, true })
            {
                var settings = new AppSettings
                {
                    Provider = "json", JsonPath = path, HasDeviceSelection = true,
                    SelectedDeviceIds = emptySelection ? [] : ["keyboard"]
                };
                using var battery = new BatteryService(settings);
                var frame = new DispatcherFrame();
                var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                timeout.Tick += (_, _) => frame.Continue = false;
                battery.Refreshed += (_, _) => frame.Continue = false;
                timeout.Start();
                Dispatcher.PushFrame(frame);
                timeout.Stop();
                Require(battery.Devices.Count == 2, "Discovery did not finish.");
                Require(!battery.Devices[0].Selected, "An unselected mouse must stay unselected after discovery.");
                Require(battery.Devices[1].Selected == !emptySelection, "Explicitly empty selection must persist.");
            }
        }
        finally { File.Delete(path); }
    }

    private static void CheckFullscreen()
    {
        var method = typeof(TaskbarPlacement).GetMethod("IsFullscreen");
        Require(method != null, "Missing distinction between maximized and fullscreen windows.");
        var monitor = new Rect(0, 0, 1920, 1080);
        bool Evaluate(Rect window, bool maximized, string className) =>
            (bool)method!.Invoke(null, [window, monitor, maximized, className, null])!;
        Require(!Evaluate(monitor, true, "OrdinaryApp"), "A maximized app must not hide taskbar rings.");
        Require(Evaluate(monitor, false, "GameWindow"), "A fullscreen app must hide taskbar rings.");
        Require(!Evaluate(monitor, false, "WorkerW"), "The desktop must not hide taskbar rings.");
        Require(!Evaluate(new Rect(0, 0, 1920, 1000), false, "OrdinaryApp"), "A normal window must not hide rings.");
    }

    // ── 错误报告落在哪里 ──
    // 要的行为：报告不往 C 盘 AppData 里塞；导出时问用户放哪，默认就是 exe 同目录。

    private static void CheckReportExportPath()
    {
        var service = ProductionType("MouseDock.Services.FeedbackService");
        var export = service.GetMethod("ExportReport", BindingFlags.Public | BindingFlags.Static)!;

        string root = Path.Combine(Path.GetTempPath(), "mousedock-report-check-" + Guid.NewGuid().ToString("N"));
        string zipPath = Path.Combine(root, "chosen", "MouseDock-report-test.zip");
        try
        {
            var result = export.Invoke(null, [new AppSettings(), new List<DeviceInfo>(), zipPath]) as string;

            Require(result == Path.GetFullPath(zipPath), $"The export must write where it was told, got {result ?? "null"}.");
            Require(File.Exists(zipPath), "The export must create the zip at the chosen path.");

            using var zip = ZipFile.OpenRead(zipPath);
            var entries = zip.Entries.Select(e => e.FullName).ToHashSet();
            Require(entries.Contains("summary.txt") && entries.Contains("report.json"),
                "The zip must carry the generated reports.");
            Require(Directory.GetDirectories(root, "work-*").Length == 0,
                "The export must not leave a scratch folder behind.");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private static void CheckReportDefaultFolder()
    {
        var service = ProductionType("MouseDock.Services.FeedbackService");
        string appFolder = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);

        string exeDir = (string)service.GetMethod("ExeDir", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, null)!;
        Require(PathsEqual(exeDir, appFolder), $"The report folder must be the app's own folder, got {exeDir}.");

        string defaultDir = (string)service.GetProperty("DefaultExportDir", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;
        string defaultPath = (string)service.GetProperty("DefaultExportPath", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;

        Require(Directory.Exists(defaultDir), $"The default report folder must exist, got {defaultDir}.");
        Require(Path.GetExtension(defaultPath).Equals(".zip", StringComparison.OrdinalIgnoreCase),
            $"The suggested report name must be a zip, got {defaultPath}.");
        Require(PathsEqual(Path.GetDirectoryName(defaultPath)!, defaultDir),
            "The suggested report path must sit inside the default folder.");

        string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MouseDock");
        Require(!defaultDir.StartsWith(appData, StringComparison.OrdinalIgnoreCase),
            $"The report must not default into {appData}.");

        // 能写就必须用 exe 旁边这个目录；写不进去才退到「文档」
        if (CanWrite(appFolder))
            Require(PathsEqual(defaultDir, appFolder), $"A writable app folder must win, got {defaultDir}.");
    }

    private static bool PathsEqual(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar),
                      Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar),
                      StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 目标路径是个目录，写文件必然失败。这种失败要落在「写入失败」上，
    /// 不能报成「生成报告内容失败」—— 用户照着换目录才有用。
    /// </summary>
    private static void CheckReportFailureClassification()
    {
        string dir = Path.Combine(Path.GetTempPath(), "mousedock-report-fail-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var result = FeedbackService.TryExportReport(new AppSettings(), [], dir);
            Require(result.FailureKind == ReportExportFailureKind.WriteFailed,
                $"A directory target must fail at the write step, got {result.FailureKind}.");
            Require(!string.IsNullOrWhiteSpace(result.Detail), "The failure must carry the real exception message.");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>失败必须留下日志，作者才能看出是 IOException、权限还是别的。</summary>
    private static void CheckReportFailureLog()
    {
        string dir = Path.Combine(Path.GetTempPath(), "mousedock-report-log-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // A file used as a directory forces the write step to fail without relying on ACLs.
            string blocked = Path.Combine(dir, "blocked");
            File.WriteAllText(blocked, "x");
            var result = FeedbackService.TryExportReport(new AppSettings(), [], Path.Combine(blocked, "report.zip"));
            string log = result.LogPath;
            Require(!string.IsNullOrEmpty(log), "A failed export must report where its log went.");
            Require(File.Exists(log), $"The diagnostic log must exist, got {log}.");
            Require(File.ReadAllText(log).Contains("WriteFailed"), "The log must name the failing step.");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    private static bool CanWrite(string folder)
    {
        try
        {
            string probe = Path.Combine(folder, ".check-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "x");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}






