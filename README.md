> [v1.1.1已接入型号与完整理论设备目录](docs/DEVICE-SUPPORT-1.1.1.md)：包含电量路线、耳机音频范围及未验证项。

> 设备目录收录不等于当前协议已启用或实机通过；逐项策略与D盘官方来源复核见 [2026-11-06支持审计](docs/SUPPORT-AUDIT-20261106.md)。

> [耳机分类与音频控制](docs/HEADSET-AUDIO.md)支持所选耳机音量和对应麦克风静音／恢复，在卡片窗可独立切换 Windows 默认输入和输出，展开箭头会由朝右转向下。托盘和电量窗的右键菜单也提供音频切换。

> [v1.3.3 变更记录](CHANGELOG.md) · [v1.3.3 更新公告](https://github.com/late-autumn-gif/mousedock/releases/tag/v1.3.3) · [桌宠表情与动作](docs/DESKTOP-PET.md) · [设备协议清单](docs/MouseDock设备协议清单.md)。

# MouseDock

## 自定义主面板（1.3.4 本地测试版）

主面板底部点击「＋」，可选单设备电量、多设备总览、待充电清单、驱动收藏和电量时间线。便携测试版的设置保存在程序旁的 data 目录，建议解压到独立的可写目录。

在主面板底栏点击「编辑布局」或「＋」。编辑和添加组件都在原卡片窗内完成。按住右上角六点手柄拖动，卡片跟随指针移动，也可以选中后按 Ctrl 加方向键。小卡片占半行，大卡片占整行。「在首页隐藏」保留其他显示方式的设备选择。按 Ctrl+Z 撤销，点击「完成」保存，点击「取消」放弃。组件目录底部可恢复默认布局。

在收藏卡点击「管理」打开「驱动收藏」。MouseDock 自动检测本机已安装的驱动并匹配当前连接的鼠标、键盘和耳机。匹配到桌面版时只列桌面版，未匹配到时列出对应的「XX驱动网页版」。确认添加后，单击收藏项即可启动软件或打开网站。安装或卸载客户端后无需重新收藏。驱动推荐覆盖范围、限制和检查方法见[主面板与驱动收藏](docs/HOME-LAYOUT.md)。

## 文档索引

- [当前支持设备与证据等级](docs/SUPPORTED-DEVICES.md)
- [鼠标 DPI 适配与验证记录](docs/MOUSE-DPI.md)
- [理论设备复核矩阵（2026-11-08）](docs/VERIFICATION-20260808.md)
- [测试与基线](TESTING.md)
- [已知问题](KNOWN_ISSUES.md)
- [构建与发布](DEVELOPMENT.md)
- [架构说明](ARCHITECTURE.md)
- [变更记录](CHANGELOG.md)

> Windows 桌面外设电量面板 —— 2.4G / 蓝牙 / 有线自动识别，电量实时刷新。
> 仅检查更新时联网，不上传、无遥测；读不到电量就显示 `—`，绝不编数字。

## 界面预览

<table>
  <tr>
    <th scope="col">卡片窗</th>
    <th scope="col">设置</th>
  </tr>
  <tr>
    <td align="center" valign="top"><img src="docs/screenshots/dock.png" width="252" alt="卡片窗，含设备电量、DPI 与耳机播放切换" /></td>
    <td align="center" valign="top"><img src="docs/screenshots/settings.png" width="440" alt="v1.2.9 设置的显示与样式页面" /></td>
  </tr>
</table>

**迷你窗**

<img src="docs/screenshots/mini.png" width="215" alt="迷你窗中的三台设备电量" />

### 桌宠 · 键鼠联动

四张截图均来自 v1.2.9 的键鼠联动界面，拍摄时同时触发按键和鼠标点击。

<table>
  <tr>
    <th scope="col">蜡笔小新</th>
    <th scope="col">心月狐</th>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/pet-shin-chan.png" width="240" alt="蜡笔小新桌宠按键并点击鼠标" /></td>
    <td align="center"><img src="docs/screenshots/pet-xin-yue-hu.png" width="240" alt="心月狐桌宠按键并点击鼠标" /></td>
  </tr>
  <tr>
    <th scope="col">小鸟游六花</th>
    <th scope="col">刻晴</th>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/pet-rikka.png" width="240" alt="小鸟游六花桌宠按键并点击鼠标" /></td>
    <td align="center"><img src="docs/screenshots/pet-keqing.png" width="240" alt="刻晴桌宠按键并点击鼠标" /></td>
  </tr>
</table>

界面预览中的设备读数为演示数据。

## 特性

- **任务栏电量环**：默认固定在主屏任务栏左侧，每台已勾选的设备显示对应图标和独立电量环，背景透明；最多显示 6 台
- **任务栏位置设置**：在「设置 → 显示与样式 → 任务栏」直接选择跟随图标、固定靠右或手动位置。跟随图标可微调像素偏移，手动位置按百分比调整。双击电量图标打开设置，右键打开菜单。关闭「始终置顶」后，前台应用全屏覆盖任务栏所在屏幕时会隐藏电量条，退出全屏后自动恢复。
- **屏幕右侧电量环**：设置 → 显示方式 → 屏幕右侧，支持自定义图标颜色、上下位置和边距，与其他显示模式互斥
- **卡片窗壁纸** 右键「Wallpaper Engine 壁纸」选择已下载的图片、视频、实时场景或跟随桌面。卡片保持壁纸原色，文字按局部亮度自动切换深浅。视频静音循环。实时场景需要 Wallpaper Engine 正在运行，卡片隐藏时释放专用窗口。场景停帧时优先播放作品自带的动态预览，并自动尝试恢复实时画面。预览的清晰度和构图取决于作品，只有静态预览时等待重连期间画面静止。拖动卡片边缘或四角可缩放，也可从右键「卡片尺寸」匹配壁纸比例。
- **数字和充电动画**：任务栏在图标旁、右侧模式在图标下方显示可关闭的电量数字。确认充电时按所用样式显示充电动效。
- **充电波浪**：电池和电量条统一使用波浪。竖向电池的波浪位于上沿，横向电池位于右沿。新的有效读数平滑更新填充，读数过期后保留上次电量并暂停动效。
- **电量环状态**：绿色为正常、红色为低电量、蓝色为充电、虚线为未知；悬停查看名称和具体百分比
- **只显示当前连接的设备**：内置键盘 / 触摸板 / 摄像头自动过滤；拔出即从列表消失
- **按物理设备去重**：接收器与它背后的鼠标合并成一台，不会出现「接收器 + 鼠标」两条
- **设备自定义名称**：在「设置 → 我的设备」点击设备右侧的「自定义名称」。每台设备可单独命名，重启后保留。详见[设备管理](docs/DEVICE-MANAGEMENT.md)。
- **通道判定**：`2.4G` / `蓝牙` / `蓝牙 LE` / `有线`，依据设备路径与产品串，不靠猜
- **电量多策略**：HID 标准电池 → Logitech HID++ → 厂商 32 字节私有协议 → BLE GATT
- **实时刷新**：默认 5 秒轮询（可调 5–120 秒）；USB 插拔由 `WM_DEVICECHANGE` 立即触发
- **六种显示方式**：主面板、迷你、悬浮图标、任务栏、屏幕右侧和桌宠。可从设置页或电量面板的右键菜单切换，显示样式在「设置 → 显示方式」调整。
- 任务栏、屏幕右侧和悬浮图标的样式选项使用当前显示设备的电量和配色，选择后立即应用。
- 可在「设置 → 外观」或右键菜单的「外观模式」中手动切换浅色（日间）、深色（夜间）或跟随主题。已设置的自定义颜色会继续应用。
- 在这三种模式的「显示与样式」设置中，可点选默认角色，也可打开「编辑角色与照片…」为设备单独设置。
- 右键迷你窗或打开「设置 → 外观 → 按界面自定义」，可直接点选常用颜色，也可用色轮、亮度滑杆和 HEX 色值微调。迷你窗可跟随应用主题的底色，设置窗口可以单独选背景图。
- 「设置 → 电量与提醒 → 低电量颜色」统一调整各电量组件的低电量颜色。
- 「设置 → 外观 → 按界面自定义 → 充电颜色」统一调整各电量组件的充电指示颜色，支持恢复默认。
- 卡片窗右上角或其他电量窗右键的「刷新设备」重新扫描已连接的外设，并沿用已有的设备显示选择。「设置 → 显示与样式 → 电量环样式」可切换连续圆环和三段电量弧。
- 卡片窗在耳机框下方显示「扬声器／耳机」滑块和当前默认播放设备。扬声器档选择已识别的内建扬声器，有唯一配对的麦克风时会一并切换。
- **悬浮图标形态**：外壳可选圆角 / 圆形 / 方形 / 胶囊，内容可选照片、角色动画、经典电池、极简、多设备
- **普通窗口层级**：不置顶、不抢焦点，其它窗口可以正常盖住它；268×159 起，占桌面很小一块

## 快速开始

本地修改版可运行 `.\build.ps1` 编译，产物为单文件 `app\MouseDock.exe`，运行时和图片资源都打包在 exe 里，拷走一个文件就能跑。脚本优先使用仓库内 `.dotnet\` 下的 SDK。

任务栏模式把透明电量窗做成 `Shell_TrayWnd` 的原生子窗口，不占任务栏按钮、不抢焦点，跟随任务栏移动和显隐；任务栏宿主被系统销毁后会自动重建。可通过“左侧偏移（%）”避开开始、搜索或天气按钮。

下完仓库双击 `MouseDock.cmd` 就行。它会自己在仓库里装 .NET 10 SDK（装到 `.dotnet\`，不写注册表）、把程序打成**单个** `app\MouseDock.exe`（约 82 MB，运行时和图片资源全在里面，不用另装 .NET）、在桌面和开始菜单放 `MouseDock.lnk`，然后把程序拉起来。产物那一个 exe 拷到 U 盘或发给别人也能直接双击跑。

第一次启动要解包到 `%TEMP%\.net\MouseDock\`，慢一些（约 30 秒）；之后启动 5 秒内。

```powershell
git clone https://github.com/late-autumn-gif/MouseDock.git
cd MouseDock
./MouseDock.cmd                    # 一键：装 SDK → 编译 → 建快捷方式 → 启动
.\tools\bootstrap.ps1 -NoLaunch    # 只建快捷方式，不启动
.\tools\bootstrap.ps1 -Rebuild     # 强制重编
./build.ps1                        # 只编译，产物 app\MouseDock.exe
./install.ps1                      # 只有 app 已存在时才好用；加 -AutoStart 开机启动
```

`.cmd` 里走的是 `-ExecutionPolicy Bypass`，不改系统脚本策略。压缩包从网上下载的，右键属性里可能有「解除锁定」，不解除会弹安全警告。

构建需要 .NET 10 SDK（`MouseDock.cmd` 发现缺失会自装）；运行需要 Windows 10 1809+ / Windows 11。

## 电量是怎么读到的

| 顺序 | 策略 | 适用设备 |
|---|---|---|
| 1 | HID Usage Page `0x06` / Usage `0x20`（Battery Strength） | 标准实现的外设 |
| 2 | Logitech HID++（`0x1000` / `0x1001`） | 罗技无线 |
| 3 | 厂商 32 字节私有协议（`30 00 01` Identify → 解析电量字节） | AULA / 狼蛛等国产 2.4G 接收器 |
| 4 | BLE GATT `0x180F` / `0x2A19` | 蓝牙 LE 外设 |
| 5 | 以上全部不成立 | 显示 `—`，提示里写明具体原因 |

### 已验证的键盘适配

- 狼蛛 WIN60（MINI60HE MAX，0C45:FEFC）2.4G 的正常使用及充电百分比、充电标志均经用户在专项包上实机确认。[适配边界](docs/SUPPORTED-DEVICES.md#狼蛛-win60)。

- MCHOSE K87（`05AC:024F`，2.4G）：电量和充电读取已通过离线验证，待实机复测。见 [适配记录](docs/MCHOSE-K87-2.4G.md)。
- MCHOSE K87 V3：2.4G 电量与充电状态。
- RK R98Pro V2：2.4G 电量、接收器连接状态及型号校验；切换到蓝牙后，在下一次检测时撤下离线的 2.4G 通道。刷新间隔可在设置中调整，也可点击“立即刷新”。
- 蓝牙电量取设备公开的标准接口。R98Pro V2 与 G603 的当前测试均返回 100，即使采用非缓存读取也相同；尚未找到更精确的替代读数，不把这一结果当作独立验证的实际满电。
- R98Pro V2 的充电状态尚未验证。

### 回归检查

使用 .NET 10 SDK 运行：

```powershell
dotnet run --project tests/MouseDock.Checks/MouseDock.Checks.csproj -c Release
```

部分检查需要 Windows 桌面和任务栏。更新内容与已知限制见 [CHANGELOG.md](CHANGELOG.md)。

厂商协议的帧格式来自对官方驱动的 USB 抓包还原，文档见 [docs/PROTOCOL.md](docs/PROTOCOL.md)。

## 支持设备

卓威（ZOWIE）用户可在「设置 → 我的设备」右键选择共用接收器或有线接口对应的型号。EC-CW 可读 USB 和 2.4G 上报百分比，U2-EW 无线可读百分比和充电标志。受支持的 DW 与初代 U2 直连显示电压，接收器显示缓存电压，部分型号选型后显示估算档位。均为离线验证，详见[卓威支持范围](docs/SUPPORTED-DEVICES.md#卓威无线鼠标)。

点击鼠标卡片上的 DPI 数值，箭头转向下，档位在当前数值正下方按原顺序竖排。高亮项是当前档位，重复数值对应不同物理档。点击可切换的档位后，程序会向设备回读确认。再点 DPI 收起列表，箭头转回向右。迈从 A7 V3 Pro 的 2.4G 接收器支持切换已有档位。只读或最近扫描的数值会另作标记。VXE MAD R 和 Dark Project Novus 的连接方式及充电显示限制见[六款鼠标的支持范围](docs/SUPPORTED-DEVICES.md#迈从vxe-与-dark-project-鼠标)。

使用迈从 V7 Pro 的 2.4G 接收器时，请先唤醒鼠标，再到「设置 → 我的设备」点「立即刷新」。只有接收器在线时，列表不会显示鼠标。

见 [docs/SUPPORTED-DEVICES.md](docs/SUPPORTED-DEVICES.md)。
新增一款设备通常只需在 `Services/Detection/Detection.cs` 的 `VendorMap.KnownReceivers` 加一行 `VID:PID`。

## 关于杀软误报

本程序**只在检查更新时联网、无混淆、无壳、无注入**，全部源码可审计。
自动更新可在设置里关闭，关掉后完全不发起任何网络请求。
但与 HID 设备交互本身容易触发启发式误判，因此：

- **安全模式**：`AppSettings.SafeMode` 打开后关闭所有厂商通道写操作，只保留标准 HID 读取；设置页入口暂时收起，需要时直接改 `%APPDATA%\MouseDock\settings.json`
- **可复现构建**：见 [docs/BUILD.md](docs/BUILD.md)，附 SHA-256 校验
- **代码签名**：见 [docs/SIGNING.md](docs/SIGNING.md)

## 目录结构

```
src/MouseDock/            应用本体
  Services/Detection/     设备发现、通道判定、电量读取
  Views/                  面板 / 迷你 / 悬浮图标 / 任务栏 / 设置 / 关于
tools/                    开发期工具（USB 抓包解析等，不随发行版）
docs/                     协议、构建、签名、支持设备
.github/workflows/        CI：构建与发布
```

## 许可

MIT，见 [LICENSE](LICENSE)。
