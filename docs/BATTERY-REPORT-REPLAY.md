# MouseDock 电量诊断报告 v2

## 抓取方式

1. 让设备保持故障发生时的连接方式。测试 2.4G 时，确认外设仍在 2.4G 档并唤醒外设。测试插线后读数时，勾选「正在测试插线后的电量」。这项标注来自操作人，独立于协议中的充电标志。
2. 在「导出错误报告」里选对应设备。如果设备没有出现在列表，选「全部设备」。
3. 保存 ZIP。应用在后台做三轮 HID 采样，每轮结束后等 8 秒再开始下一轮，实际总耗时还取决于设备响应。适配时可一并提供商品完整型号、固件版本和对应时刻官方驱动的读数。

单设备按物理实例在接口查询之前限域。同一 VID/PID 的另一只接收器不会因型号相同被加入。全部设备模式使用同一格式，保留没有适配的接口、打不开的接口及排除原因。主动查询沿用正常读取器和安全模式，不为未知设备遍历私有命令。诊断不采集 DPI。蓝牙等非 HID 来源通常只保留应用界面快照；系统手柄新增有界电池报告采样，见下文。

2026-11-15：[Xbox 系统电量](XBOX-WIRELESS.md)新增 `WindowsGameController` 回放、可选 `BatteryBand` 相对读数字段。全部设备模式另保存 `XInputBatteryDiagnostics`，槽位仅作诊断，不构成物理关联；单设备与安全模式不查询 XInput。系统原始身份及输入状态不导出。旧报告缺少这些证据时继续未知。

## ZIP 内容

- `summary.txt` 汇总采样时间、来源、连接方式、识别状态、百分比、充电状态和失败阶段。
- `report.json` 保存 v2 清单、采样前界面快照、报告内的实例别名、轮次索引和样本趋势。连续返回 100% 标记为 `repeated-100-unverified`。
- `battery-replay.json`、`samples/02.json`、`samples/03.json` 各对应一轮。记录 VID/PID、USB 设备版本字段、MI/COL、Usage Page/Usage、HID 报告长度和可提取的报告编号、路由与查询边界、打开错误及读取结果。USB 设备版本字段不等同于厂商固件版本，报告编号为空表示能力表未给出可用编号。
- 支持帧证据的读取器记录时间、请求、响应长度和校验结果。响应仅保留解析所需字段，其他字节被遮蔽。没有帧证据的读取器仍可能提供采样时的读数或失败结果。

ZIP 保存在用户所选位置。实例编号仅在报告内有效。报告保留产品名和故障数据供预览，省略原始 HID 路径、设备实例 ID、蓝牙地址、按键输入、全局设置与缓存文件。

瓦尔基里 `ExtraMouse:ValkyrieLegacy64` 回放只接受同一实例的唯一 Feature `03` 集合记录。2.4G 样本须含电量查询前后的型号与在线回复。响应保留用于校验的帧头、型号编号和电量字节，其他字段置零。回放按报文重算百分比和充电状态。旧读取器的记录维持原有证据等级。

`ExtraMouse:ValkyrieRongyuan` 的无线回放要求唯一的本实例 `MI_02/FFFF:0002` Feature `00`，并校验 `F7` 前后同一鼠标的身份编号。无线百分比从遮蔽后的状态帧重算，充电状态保持未知。确认身份的有线鼠标若有标准电量描述符，读数沿用标准 HID 诊断条目。

共享接收器 `SharedReceiverGet10` 现在也覆盖原厂列出的 VK M2 1K 和 VK M3 单色版有线及无线接口。两轮 `10` 响应的型号须一致。瓦尔基里响应在校验通过后仅保留型号、在线位、状态和百分比，再为脱敏后的帧重算校验字节。

## 两个实机例子

| 设备 | 需要的证据 | 实机观察 |
| --- | --- | --- |
| 狼蛛 SC580 | 同一物理实例的 `089D:062F`，`FF02/0000`，33 字节 Input/Output，report 0，Identify 中 `M137`、在线、电量和充电字段。连续两次同型号在线应答后采用结果。 | 未就绪时接收器仍在，回包被识别为休眠，电量留空。唤醒并插线后连续三轮报 100% 和充电中。 |
| VGN Neon 75 Air | `391D:2A05`，`FFFF/0002`，65 字节 Feature，report 0，F7 请求和两次有效响应。校验就绪位、百分比和独立充电位。100% 要求同一接口连续两次一致，回放还核对采集结果和充电状态。已拦截的跳变保持未知。 | 未插线唤醒后也观察到连续 100%。插线前曾报 86% 至 87%。插线后连续三轮报 100%，2.4G 回包充电位仍为 0。 |

这些读数反映协议字段。要验证充电中的真实百分比，需在同一实例上对照插线前、刚插线、充电一段时间和拔线后的读数，最好同步记录厂商驱动的百分比及连接方式。如果插线立刻跳到 100% 且保持恒定，这批数据不足以确认实时电量或充满。

## 离线重放

IO Aurora 的 `3554:FB08` 和 `3554:FB09` 回放分别校验产品名、专用 HID 集合、同一设备上的两次 `08 04` 查询及 800 毫秒应答期限。导出保留响应头、百分比、电源状态和脱敏后的校验和。当前使用实时 Input，应答来自 Feature 的固件需要另行验证其读数是否随本次查询更新。[实机记录](https://github.com/HeyOkay/HaloBattery/issues/493) · [公开协议](https://github.com/HeyOkay/HaloBattery/blob/main/providers/io_aurora.py)

Logitech ASTRO A50 X 的 `046D:0B0B` 沿用 `06` 电量命令。回放需要 A50 X 对应的物理基座、HID 描述符及该型号的两个查询阶段，避免将另一款基座的报告复算成 A50 X。[实机接口记录](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/105) · [协议实现](https://github.com/symNistaken/TaskbarVitals/blob/main/src/drivers/astro.cpp#L1116-L1184)

Logitech ASTRO A50 Gen 5 的 `046D:0B1C` 报告保留同一基座的 MI_08 `FF32:0074` 描述符与两次 `02 0C 03 00 06 0C` 电量查询。回放验证请求、响应长度及 1 秒期限，取第二份回复中的百分比与在座/充电标志。导出遮蔽其他响应字段。[协议字段](https://github.com/Sapd/HeadsetControl/blob/master/lib/devices/logitech_astro_a50.hpp) · [公开硬件验证](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/174)

MSI VERSA 300 ELITE WIRELESS 的 `0DB0:9E22` 使用同样的 `0F 20` 查询，单独核对 MI_01 `FF0D:00B0` 集合。回放从第二份应答复算 1–100% 的电量。未实测的充电位在导出时归零。[公开协议](https://github.com/maoleng/Wireless-Device-Battery-Monitor/blob/main/src/drivers/msi.cpp#L511-L539)

HyperX Pulsefire Saga Pro 的 `03F0:06BF` 诊断保留同一接收器上的两次 `50 02` 请求及 `51 02` 应答。脱敏应答保留命令、百分比与充电状态，温度、电压和其他字段归零。回放要求唯一有效的 HID 集合以及完整的两轮记录。[Windows 实机验证](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/553)

北通鲲鹏70 的 `20BC:5130` 诊断保留同一接收器的 MI_01/COL_01 报告布局、两次 `02 15` 查询和 800 毫秒内的应答。导出只保留报文头和真实百分比字段，回放从第二份有效应答复算百分比。零值和充电位需要更多实机样本。[Windows 实机记录](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/212)

MSI CLUTCH GM31 LIGHTWEIGHT WIRELESS 的 `0DB0:0D3C` 回放核对同一接收器上的两次 `0F 20` 请求及各自 1 秒内的应答。导出只保留应答帧头和电池状态字节。接收器的 HID 产品字符串可能是序列号，报告以机型接收器名称代替。[公开协议与实机样本](https://github.com/maoleng/Wireless-Device-Battery-Monitor/blob/main/src/drivers/msi.cpp#L448-L473)

FNATIC BOLT 的 `2F0E:0203` 回放核对同一接收器的 MI_01 `00FF:0001` 无编号双向报告、两次 `00 0C` 电量请求及 1.2 秒内的对应应答。导出保留响应命令和百分比，其他字节归零。回放取第二份 1–100% 的有效百分比，充电状态留空。[公开协议证据](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/48/files)

Sony INZONE H9 II 的 `054C:0FA8` 报告保留同一接收器上两次只读 Power Status 请求及对应回复。回放核对唯一的 MI_05 集合、双向 Report `02`、请求字节、回复校验和、事务序号与 1.5 秒单次期限，从第二份有效回复复算百分比。充电字段及帧尾填充在导出前归零，并重算校验和。空接收器、休眠或仅有一次回复时，回放电量留空。[公开 Windows 报文](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/797) · [命令与字段](https://github.com/marcinjakubowski/zoneout/blob/49ebedb178f10c84c7e42e0e946c0ac971d08376/SPECS.md#request-3-power-status)

雷柏 VT3SE 的报告保留同一接收器的两个接口、两次电量请求及配对的脱敏应答。回放核对接口与报告编号、请求字节、应答顺序、时间窗以及百分比范围，从第二份应答复算电量。充电状态留空。协议依据见 [设备贡献者的 Windows 实机记录](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/804)。

雷柏 V700DIY-75 的报告保留监听起始时间，以及同一接收器的 `BD 01` 帧头、电源状态和电量，其他字节归零。回放在 5.5 秒监听窗内复算百分比和充电状态。

雷柏 VT3S V2 的报告保留 3.5 秒内收到的 Input `07`，仅导出鼠标 PID、连接方式、在线位、状态值和电量所需字段。回放先核对物理接收器和 HID 接口，再复算百分比。充电状态留空。[报文布局](https://github.com/pedro3z0/rapoo-software-linux/blob/main/docs/PROTOCOL.md#live-status-report-input-report-id-7-experimental)

雷柏 VT9 PRO 的 1K 接收器 `185A` 和 4K 接收器 `1601`、`1211` 报告保留监听时间、帧头、型号校验所需的标记及电量字段。回放核对同一物理接收器的唯一匹配集合、Input `BB` 描述符及 3.5 秒监听窗。`185A` 回放可复算充电状态，旧版脱敏报告仍可复算百分比。[1K 型号与证据](RAPOO-VT9-PRO-1K.md) · [4K 实机样本](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/11)

雷柏 VT3 V2、VT3 PRO V2 复用 VT3S V2 的 Input `07` 诊断格式，分别要求帧内 PID `4662`、`46A5` 及有效的无线在线位。VT3 PRO V2 的 100% 按帧内状态保留充电。`14A5` 旧主动查询不再用于这些设备的日常扫描。[VT3 V2 实机样本](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/890) · [VT3 PRO V2 实机样本](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/1146/files)

ATK CompX 8K `373B:111A` 回放要求同一物理接收器及其唯一的 MI_01 电量接口，以及 `03 → 10 → 04 → 10 → 03` 的完整请求与响应。报告保留在线位、CID/MID、百分比和充电位，并重算脱敏响应的校验和。运行时会对比回包提供的无线标识，导出时将其清除。只插接收器或身份读取失败时，接口和失败原因仍可在诊断中查看。[公开电量实机报文](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/1040) · [ATK HUB 设备与命令清单](https://bpcdn.atkgear.com/hub-v3/production/3.2.29/static/filter-BRWy5Cag.js)

Dark Project ME5 Pro 的 `3554:F5BC` 沿用上述事务结构，并独立核对接收器和 `6B:02` 配对身份。脱敏回放保留在线位、型号代码和百分比，电压、充电字段及无线标识清除。公开 Windows 报文用于验证 `03/04`，完整 `10` 应答使用按公开型号与布局构造的离线夹具。[Windows 实机报文](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/703/files) · [CompX 布局和实测型号](https://github.com/a-simeshin/compx-pair/blob/master/docs/protocol.md)

Attack Shark R11 Ultra 的 `3554:FB44` 以实机验证过的 `01` 握手替代 CompX `10` 身份请求。回放比对两次 `7C:03` 无线身份及在线状态。报告保留有效百分比字段和必要的布局位，其余握手数据、电压及充电字段归零并重算校验和。[实机协议](https://github.com/imAmachine/attackshark-linux-driver/blob/master/docs/PROTOCOL.md) · [Windows 帧结构](https://github.com/pixelinterest/AS-R11Ultra-Battery-Tray/blob/master/protocol.md)

[SCYROX 旧代 8K 接收器](SCYROX-V6-V8-LEGACY.md) 新报告支持完整在线/电量事务回放。地址遮蔽后生成的副本标为 `captured-redacted`；可复核导出字段，不代表能独立复核原始地址及原始校验。

迈从新反馈版本进一步支持 V9 Pro 精确布局的两次官方固定电量查询回放，并为 MchoseBy 校验包长及尾字节、解析充电状态。旧版被动 V9 报告没有输入时继续保持 unavailable，不由新实现反推成功。

2026-11-15 增加 [G89 / V9 Pro / VT3 MAX](G89-V9PRO-VT3MAX.md) 的三组精确报告布局回放。新被动路径须记录清队列、两份有效新通知及事务完成，G89 须记录两组正确请求/响应。没有样本的旧报告继续保持未知。

```powershell
Start-Process -FilePath '.\MouseDock.exe' -Wait -ArgumentList '--replay-report ".\报告.zip" ".\重放结果.json"'
```

支持完整 ZIP 和单轮 JSON。ZIP 会重放其中所有标准轮次，旧版单轮文件仍可读取。重放只读文件，不访问硬件。当前支持 SC580、SC630 Pro、Neon 75 Air、IN9、IN9 Pro，以及通过 Omni 接收器连接的 ROG 游侠2 RX 98 无线版。结果中的 `captured` 仅表示已用解析器复核采样值，无法独立确认固件报告值与实际电池状态一致。
