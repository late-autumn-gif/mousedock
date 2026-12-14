# 已知问题

记录当前不修或修不了、但需要明确告知的问题。按影响排序。

## 六款鼠标的验证边界

迈从 V7 Pro 的旧报告只有接口信息。V7 Pro、V7、G3 V3、G3 S 仍需用新版本对照实机电量、插拔充电及 DPI 切档。MAD R 充电时中间读数存在偏高的公开记录，有线充电未到 100% 时暂不显示百分比。MAD R 无线和 Dark Project Novus 的充电状态尚未确认。详见[支持范围](docs/SUPPORTED-DEVICES.md#迈从vxe-与-dark-project-鼠标)。

## 桌面环境验证

Windows 11 Build 26300 上，任务栏原生挂载、屏幕像素透明合成、宿主销毁及跨进程退出恢复均已通过。任务栏检查也允许 Windows 11 使用顶层覆盖窗口，并校验可见性、位置和命中测试状态。该版本的运行结果覆盖了本机实际采用的原生挂载路径。

更新测试使用隔离目录中的真实 Windows PE 验证等待退出、替换及重启。测试关闭系统集成，使用现有自启动项和快捷方式之外的独立夹具。其他 Windows 版本的任务栏原生合成仍需在对应环境运行检查。

## 设备侧

| 设备 | 状态 | 说明 |
|---|---|---|
| 迈从 A7 V2 Pro DPI | 不支持 | 设备走 11/F9 旧通道，不响应官方 `0x12 0x67`；DPI 显示 `—`，不发写入命令 |
| 迈从 A7 V3 / G7 DPI | 只读已接入 | `0x12 0x67` 解析已实现，写入命令在官方配置表里，未取到，不猜 |
| 英菲克 248A:5B2F | 归 M137 路由 | 该号段已由 M137 GetInfo 独占，公版 33 字节旁路不再接手；身份不是 M137/M139/M620/M184 时只显示接收器，不采用电量 |
| 狼蛛 F75（3554:FA09） | 已接入，待本机确认 | 官方驱动界面 `ShowPower=0`（`AULA F75 Setup v2.0` 的 `Dev\kb\F75KR\KB.ini`），但接收器固件的 FF02/0002 20 字节 Report13 通道留了命令：5 返回型号 `0300000000CD`、74 返回百分比。协议取自用户提供的 1.1.1+bac923f 构建（`F75Protocol`）反编译，见 `F75Protocol.cs`。产品串必须是 `2.4G Wireless Receiver`，中文展示名不进专用读取器 |
| VGN 蜻蜓 F1 MOBA（3554:F503） | 已接入，用户构建验证过 | FF02/0002 17/17，帧 `08 <cmd>`、校验和 `0x55-sum`；命令 1 取 CID/MID（`2,5`/`2,6`/`2,33` 才是 MOBA）、3 查在线、4 查电量、3 复核配对地址。协议取自用户提供的 1.1.1+bac923f 构建（`VgnF1Protocol`）反编译，见 `VgnF1Protocol.cs` |
| Rainy75（WOB） | 不支持 | 官方驱动是 wobwxe.com 的 JS，`scholzri/rainy75-zmk` 的 `docs/wob-driver-analysis.md` 把协议分成按键、灯效、固件三类，没有任何电量或型号查询命令；官方 OTA 工具也不含 HID 与 battery 字符串。接收器产品串是通用的 `Wireless Gaming Keyboard`，同 VID:PID 还有 VGN S99，不能按串推型号。电量显示 `—` |
| 英菲克 248A/249A:5C2E/5D2E/5E2E/5C2F | 官方表内 | 需要 `MI_02` 与 dev_id；IN9 老协议已实现，待实机 |
| 前行者 X23 SE | 协议未取到 | 官方桌面包已解到 `D:\EWEADN\extracted`，HID 帧在 native 模块，静态未定位 |
| ATK ZERO / V75X | 待实机 | 已索引的 asar 主进程是 BYKB 灯效线，ZERO 的 FF05 命令未出现在已索引文件 |
| RK R98Pro | 驱动不含该型号 | 官方 V4.6 包已用 innoextract 解开，`Dev` 下 200+ 款键盘定义无 R98/R98Pro，不在这版覆盖范围 |

## 运行时

- 常驻实例占用 Feature 通道时，`--detect` 可能读不到电量；先停常驻进程再跑。
- 迈从 A7 V2 的 Feature 通道第一次 `GetFeature` 恒回缓存帧，已改为每次重试重发查询。
- 任务栏像素采样和宿主恢复检查需要交互式 Windows 桌面会话。
