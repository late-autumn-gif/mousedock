# 支持设备

2026-11-15：[Xbox 无线适配器系统电量](XBOX-WIRELESS.md)（用户报告 `045E:0B00`）已实现系统相对读数显示及独立系统身份回退，离线测试通过，待目标机器实测。只提供档位的读数不显示百分比；未证明同源的 HID / 系统记录不强行合并。

> v1.1.1 当前启用范围以 [识别策略](RECOGNITION-1.1.1.md) 和 [六款已验证参考设备移植矩阵](REFERENCE-1.0.2-PORT.md) 为准。下文历史适配列表包含尚未重新启用的协议，不能作为当前运行时支持承诺。

判定说明：

- **识别**：设备能出现在面板上并且名称正确
- **电量**：能读出真实百分比（`—` 表示当前未取得有效读数，不等同于硬件不支持）

下表混合历史实测、静态协议与待核验条目，逐行备注才是证据范围，不能统称实测支持。VID/PID 与协议的全量清单（含还没支持的）在 [device-db](device-db/README.md)，四份文件：给人看的 md、给程序吃的 json/csv、以及能直接并库的 `devices-merged.json`。

## 狼蛛 WIN60

**已通过用户实机测试**。用户使用 1.3.3 WIN60 电量充电专项便携包，确认 2.4G 正常使用与充电时百分比、充电标志均正确。未提供逐次对照数值、固件版本和测量时间。1.3.4 为集成后的本地测试版，单独记录离线回归结果。USB 直连、蓝牙及其他接收器不纳入此次实机结论。

- MINI60HE MAX Dongle 使用 0C45:FEFC，与多款键盘共用编号。只匹配产品串及同一实例唯一的 MI_02、FF80/0001 无编号集合，输入输出各 33 字节，无 Feature。排除相邻 65 字节集合。
- 对 AA 10 设备信息按 24、24、8 字节读取两轮。校验响应地址、长度、键盘本体 0C45:80A1 与两轮身份一致性。按从零开始的索引使用第 17 字节的 0–100 百分比，第 18 字节为 0 时未充电，1 或 2 时显示充电。保留真实 0%，充电不强制满电。
- 安全模式跳过主动查询。超时、断开、非法数值或身份冲突不给出新的有效电量。反馈回放只记录校验通过的百分比及充电标志，省略含设备身份的整块响应。

## 卓威无线鼠标

下列路径仅经 MouseDock 离线测试。固件静态核对、公开回包与合成测试均未替代本机实测。表中版本号与设备编号均为十六进制。

| 型号 | 接口 | 鼠标识别 | 支持读数 |
|---|---|---|---|
| EC1-DW、EC2-DW、EC3-DW | `04A5:800A` | 右键选型号 | 缓存电压，选型后以 3.76 V、3.89 V 为中档和高档起点，3.88 V 只显示电压 |
| FK2-DW、S2-DW、ZA13-DW、U2-DW | `04A5:800A` | 右键选型号 | 缓存电压，选型后以 3.74 V、3.81 V 为中档和高档起点 |
| FK1-DW、ZA12-DW | `04A5:800A` | 右键选型号 | 仅缓存电压，未取得独立的固件阈值 |
| 初代 U2 配 ER2-80 | `04A5:800A` | 鼠标版本 `2511` 时仅可选 U2 | 缓存电压，选型后以 3.74 V、3.81 V 为中档和高档起点 |
| EC1-CW、EC2-CW、EC3-CW | `04A5:8006` 无线、`04A5:8005` USB | 右键选型号 | 上报百分比及毫伏，直连标注 USB 供电，充电状态未知 |
| 初代 U2 | `04A5:8007` USB | 限 `2511` | 有线电压、供电模式、估算档位和只读 DPI |
| FK、S2、ZA、EC、U2-DW | `04A5:8009/800B/800C/800D/800E` USB，依次对应 | 限 `2519/2523/2524/2526`，FK、ZA、EC 手选具体型号 | 有线电压、供电模式、估算档位和只读 DPI。FK1、ZA12 仅为同族选项，未证实可用 |
| U2-EW | `04A5:8020`、`04A5:8021` | 校验配对型号 `22` | 上报百分比、电压、独立充电标志和当前 DPI。`8021` 仅有同协议资料 |
| U2-EW | `04A5:8022` USB | 直连 PID、报告与两次电池应答 | 上报百分比、电压、充电位与当前 DPI，基于官方共用命令，未取得直连抓包 |
| 初代 U2 原装接收器 | `04A5:8008` | 仅接收器版本 `8027` | 仅缓存电压，鼠标在线状态及采样时间未知 |

在「设置 → 我的设备」右键选择「选择卓威型号」。DW 和 EC-CW 的回包无法区分所有具体型号。选择按 USB 物理实例保存在本地，不改变硬件配对，也不会覆盖自定义名称。更换配对鼠标后需重新选择，换到另一个 USB 端口也可能生成新的实例。选择「不指定型号」可清除该实例的偏好。手动选择不会写入诊断的硬件确认型号。

### 读数依据与手动测量（2026-12-21）

- **直连供电提示**。离线核对 21 份鼠标固件，覆盖五组 DW 的四个版本和初代 U2。对每份镜像分别组合 2 种供电状态、2 种满电引脚电平、2 种锁存值和 9 个 ADC 样本，共 1,512 组。常规灯态路径在充电模式且档位明确为低或中时提示「充电指示」。高档、可能跨档的临界电压和缺少阈值的型号只提示「充电或已满」。这些提示不设置充电标志，不产生充满通知，也不生成精确百分比。
- **标准电量字段**。CW、DW、初代 U2 先通过各自协议的身份和本轮读数校验。只有同一 USB 实例、固件修订和唯一匹配集合的 Feature 声明了 0–100 的 `85:64` 或 `06:20` 才允许补读。充电、放电、满电标志限同一报告、同一链接集合的 `85:44/45/46`。无线另需同报告 `85:D1` 确认电池存在。CW 的两路百分比必须相同。冲突、超时、停用或安全模式不会升级读数。字段定义见 [USB HID Usage Tables 1.5](https://www.usb.org/sites/default/files/hut1_5.pdf)。
- **证据边界**。上述 21 份鼠标和 8507、8511 两份接收器镜像的已核对描述符均无这组标准电量字段。补读路径仅有合成测试，不能用来宣称现有 DW 或初代 U2 支持精确百分比。EC-CW 充电标志和原生 DPI 仍无确认。FK1-DW 与 ZA12-DW 没有独立的固件样本。
- **手动测量**。协议没有给出当前 DPI 时，只有同一实例的唯一鼠标集合可以显示「测 DPI」。按住按钮或聚焦后按住空格，沿尺水平或竖直移动 50 mm，松开查看该轴的估算值。前台 [Raw Input](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-registerrawinputdevices) 的相对位移计数乘以 25.4 再除以 50，结果取整。移动距离误差直接影响估算。显著折返、偏离、多个鼠标混入、绝对坐标、失焦或超时均取消。输入已被其他组件使用时不抢占。结果保留 30 秒，不写入设备、配置或诊断，也不会用作原生 DPI。

### 读取与限制

- **DW** 使用同一实例唯一的 `FF03` 输出和 `FF04` 输入集合，报告号分别为 `08` 和 `09`，各 16 字节。依次查询接收器版本、鼠标版本、电压、鼠标版本。限定接收器 `8507/8511`、鼠标 `2519/2523/2524/2526` 或初代 U2 的 `2511`。前后版本不一致、清零或电压超界时丢弃读数。电压可能滞后，非零固件版本不能证明采样时间。所选档位显示为「≈低」「≈中」「≈高」，不参与百分比历史和低电量提醒，也不据此判断充电或满电。依据见 [U2-DW 关机对照记录](https://github.com/0Mercy/U2-dw-battery-monitor/blob/main/diagnostics/PROTOCOL.md)和[各系列的固件阈值](https://github.com/SHISGAY114514/pulse-wireless-battery/blob/main/docs/ZOWIE_SUPPORT.md)。
- **EC-CW** 限定[实测的 `00FF:0001` 集合](https://github.com/victorsalomao/peribattery/commit/bc1e689bf1a8d558dc8df8876849ef01595328d0)，Windows 无编号输入和输出各 65 字节。仅查询 `A5 03`，校验小端毫伏、百分比和 `EC` 标记，要求连续两轮百分比相同。仅相差 1% 时在原时限内补读一次。USB 供电不等于正在充电。[有线 PID 与字段资料](https://github.com/victorsalomao/peribattery/blob/887bae849f770ba508a61cb2c81c9caa66c3bcc4/src/devices/zowie.rs)。零电压不产生鼠标条目。依据见 [EC1-CW 公开协议](https://github.com/yleshchuk/zowie-battery)和 [EC2-CW 读取记录](https://github.com/victorsalomao/peribattery/commit/22514076474c29f723475007fb3710b852337a78)。
- **U2-EW** 使用同实例的 `FF03/FF04` 接口对，在电池查询前后分别检查连接和配对型号。仅接受在线的 `22` 型号、0–100% 和明确的 0/1 充电标志。含报告号的 `09 VH VL SOC CH C8` 中，电压为大端厘伏，SOC 是原生百分比，CH 为 1 才显示充电。USB 前两次百分比相差 1 点或充电位变化时，在同一时限内最多补查一次。前两帧差值大于 1 点，或后两帧的百分比、充电标志任一不同，均丢弃。无线 DPI 后若明确收到离线或型号变更回复，整轮失效。仅 DPI 超时则保留已核实电量。排除与配对短包前缀相同的延迟 DPI 回包。均为离线验证。依据见[卓威官方下载页](https://zowie.benq.com/en-us/support/products/mouse/u2-ew/download.html)及[公开实机回包](https://github.com/SHISGAY114514/pulse-wireless-battery/blob/main/docs/ZOWIE_SUPPORT.md)。

#### DW 和初代 U2 的 USB 直连证据

网页资料未能完整解释有线状态码，单独静态核对了[卓威官方 DW 2526/8511 更新包](https://esupportdownload.benq.com/esupport/GAMING%20GEAR%20PRODUCT/Firmware/EC1-DW/FW%20update%20tool%20for%20ZOWIE%20DW%20mouse%20%28optimize%20performance%20for%20reliability%29_v2526/v8511_Windows_260529082030.zip)。ZIP 的 SHA-256 是 `8d440c5013c854ea48643d682dfea5dc57d8b31e206248287b9280b8e553ad20`，内含更新器的 BenQ Corporation 签名有效。其中六个鼠标镜像的SHA-256 均与[公开镜像清单](https://github.com/SHISGAY114514/pulse-wireless-battery/blob/main/docs/firmware-evidence.json)一致。没有执行更新器或刷写。

- 镜像基址 `1000`。五组 DW 2526 的版本函数位于 `20E4`，电池处理位于 `211E`，电压编码位于 `3908`，状态函数位于 `395C`。初代 U2 分别为 `20C8/20E0/3580/35D4`。五组 DW 共用相同的查询分派、响应布局与 HID 报告描述符。
- DW 与初代 U2 直连仅连接同实例、唯一的 `FF03:0000` 输出和 `FF04:0000` 输入集合，分别为报告号 08、09，各 16 字节。依次只读 `08 B4 40`、`08 B4 15`、`08 B4 40`，版本须前后一致且符合对应 PID。电池回复 `09 VH VL S C8` 后须全零，电压按大端厘伏解释。排除饱和值和异常电压。S 取 0 显示「常规模式」，1 和 2 均显示「充电或已满」。诊断回放以 `ZowieChargeMode` 单独记录模式，Charging 和 Percent 仍为 null。
- 旧版 [DW 2524 更新包存档](https://www.touslesdrivers.com/index.php?v_code=84789&v_langue=en&v_page=23) 的 ZIP SHA-256 为 `5ca436e6372030ed2611a7a0eca064dcd7d0116037118e3968cc31e401711164`。厂商旧地址返回 404，存档中的更新器无签名，未运行。仅提取数据，五个鼠标镜像的 SHA-256 均与上述公开清单一致，逐一核对 USB 标识及报告描述符。版本和电池入口同 2526，编码和状态函数为 `38C0/3914`。只放行已核对的 DW 版本，查询期间即使切换为其他白名单版本也拒绝读数和后续 DPI 查询。
- 在 DW 2524、2526、U2 2511 中，状态函数按引脚 0 和连接状态返回 2、1 或 0。电源判断 `27CC/27E0/2784` 使用相同信号，防抖后进入指示灯选择器 `3454/347C/31B8`。进入充电模式时，独立引脚 9、采样值和持续计数参与满电判断。相同的 S 和电压能进入不同灯态，因此不显示充电动画或满电勾号。此结论限于上述直连固件，无法确认实际充电电流。
- 灯态分档按 ADC 阈值估算，回包将 `ADC × 0x3CA50 / 0x38000` 的毫伏取整后再向下取厘伏。EC 的 ADC 3590 和 3591 都上报 3.88 V。其余已知阈值的型号在 3.73 V 和 3.80 V 同样可能跨档。上述临界值仅显示电压。FK 和 ZA 直连须手选 FK2 或 ZA13 才显示估算档位，未给 FK1 和 ZA12 套用该阈值。
- 接收器缓存与直连电压分开。安全模式或停用识别时跳过主动查询。总时限 2100 毫秒，单包读取最多 900 毫秒。蓝牙、未列明的固件和其他配置读写均未接入。

### DW 旧版固件、无线统计及档位显示（2026-12-21）

- 仅提取[明基 2519 / 8507](https://esupportdownload.benq.com/esupport/GAMING%20GEAR%20PRODUCT/Firmware/EC1-DW/FW%20update%20tool%20for%20ZOWIE%20DW%20mouse_v2519/v8507_Windows_250515145017.zip) 和[明基 2523 / 8511](https://esupportdownload.benq.com/esupport/GAMING%20GEAR%20PRODUCT/Firmware/EC1-DW/FW%20update%20tool%20for%20ZOWIE%20DW%20mouse_v2523/v8511_Windows_251212161535.zip) 中的镜像，未启动更新器。ZIP SHA-256 依次为 `7f08a6209907978d01011c778c6a7c890722a16c62d339619a751ed44d0e2fe5`、`c73745d4ee6293bad9939727e2aa9f9e80a1b12c5b8caab64b7f0cad6f193a1b`。
- 五个系列各两版，USB 报告描述符一致，版本入口均为 `20E4`。按 2519、2523 顺序，分派入口为 `77B4/7A90`，电池处理 `20FC/211E`，状态 `3634/38E8`，灯态选择 `31E4/3428`，设置读取 `2220/2242`，DPI 表 `64CC/67C8`。回包中的 X、Y 与传给传感器的配置参数逐轴核对。未取得 FK1-DW 和 ZA12-DW 的独立镜像。
- DW 接收器 8507、8511 的 `21D4` 处理已通过无线校验的数据，累加样本并计数，仅特定帧更新电压。统计窗口结束时 `8C98/8CA0` 计算按包平均值，无样本则置零，随后清空计数。只在同实例 `FF03:0000`、`FF04:0000` 单向集合及版本和电压全部确认后追加一次 `08 B4 24` 补零读取，限时 80 ms，受原总时限约束。分派 `2F44/2F4C` 调用 `1D94`，返回 `09 XX 00 C8` 后补零。XX 非零只说明接收器有收包记录，不能确定采样时间、鼠标当前在线、DPI 或充电。统计超时不丢弃缓存电压。旧报告无需该字段。
- [DW 手册第 18 页](https://esupportdownload.benq.com/esupport/GAMING%20GEAR%20PRODUCT/UserManual/EC1-DW/UM_EN_260612083307.pdf#page=18)和[初代 U2 手册](https://esupportdownload.benq.com/esupport/GAMING%20GEAR%20PRODUCT/UserManual/U2/U2_UM_AR_CS_DA_DE_EN_ES_FI_FR_HU_IT_JA_KO_NB_NL_PL_PT_RO_RU_SK_SL_SV_TR_ZH-CN_ZH-TW_240426175341.pdf#page=2)给出电量灯区间。已确认阈值的型号用「≈0–25%」「≈26–50%」「≈51–100%」说明估算范围。上档包含无法区分的满电。仅直连常规模式且低于 3.68 V 时使用「≈0–10%」。对缓存和充电模式保留更宽的低档。临界值、未确认型号和 8008 均不显示范围。范围不写入电量百分比、历史记录或告警。

### 2026-12-20 只读 DPI 和充电路径

- [官方 Setting to Share 1.1.1.0](https://zowie.benq.com/en-us/support/products/mouse/u2-ew/download.html) 的 BenQ 签名有效，EXE SHA-256 为 `2edd5436b26f965ba0020133ec0077678913b96b408bd07e0be311bc211296b8`。仅静态查看。设备表为 U2-EW 直连 `8022` 与 EW 接收器 `8020/8021` 指定写 FF03、读 FF04。接收器必须额外核对在线与型号 22。USB 至少读两次 B415，末两帧的百分比与充电位须一致。该路径仍需直连实测，单凭 USB 供电不显示充电。
- EW 的 GetDpi 表 RVA `98E4C18`，构包 `9F8960`，解析 `9FAA00`，跳转表 `9FB3EC`。输出 `08 B4 35` 补零，输入 `09 档位 高 低 C8`。`20–25` 依次为 400、800、1000、1200、1600、3200。`26` 取大端自定义值，范围按[官方规格](https://zowie.benq.com/en-us/mouse/u2-ew.html)限定 100–42000。无线在 DPI 后复核在线与配对型号。
- DW 2519/2523/2524/2526 与初代 U2 2511 直连必须先通过上述电压及版本校验。只读设置命令 `08 B4 07` 中间补零、末字节 `44`，1–15 字节合计 FF。2524 的入口、读取分支与 DPI 表为 `7DA4/2242/6828`，2526 和 2511 的命令入口为 `7E94/7478`，读取分支 `2242/2204`，DPI 选择表 `6918/6240`。输入 `09 FF` 起始，字节 2 的 0–5 按上述六档显示，6 取字节 8–11 小端 X、Y。双轴各自须为 50–26000 且符合 50 步进，不同时分别显示 X、Y，任一无效则隐藏本轮 DPI，字节 5 为零、12 为 C8、尾部清零。显示的是配置值，未验证传感器实际位移。二十一份鼠标镜像的读取分支均在合成内存中离线执行过。
- [ER2 更新工具](https://zowie.benq.com/content/dam/game/en/product/mouse/er-2/software/zowie-mice-firmware-update-tool-v1.0.13.0.exe) 内的 8507 接收器镜像 SHA-256 为 `3fd4503766f2740be37bb12cd160fcc3c3b35b6a6964348533302ebdf903d093`。入口 `2F44` 的电池分支 `1CE0` 读取缓存且偏移 3 固定为零。离线模拟确认 07 不支持，未向实体接收器发送该命令。
- DW 8511 接收器固件 SHA-256 为 `8377885f2bcc4782cff0234f5ce4b00874ae8499334feca35f928c3cc0051488`。分派 `2FBC` 未见上述 DPI 查询，电池分支 `1CE0` 固定将偏移 3 写为零，不能确认充电。未将直连查询发送到该接收器。初代 U2 原装小接收器按[公开 8027 记录](https://github.com/SHISGAY114514/pulse-wireless-battery/blob/main/docs/U2_8008_INVESTIGATION.md)严格检查 `09 80 27 01 C8` 和零填充后才读取 B415。仅保留缓存电压，不推断百分比、充电、鼠标在线或档位。
- 可选 DPI 最多使用原时限内的 350 毫秒，超时或异常时只清空 DPI。断连清除整组旧值。诊断只保留只读 DPI 快照与失败原因，不包含设置原帧。未实现写入、切档、自动配对或固件更新。

## 迈从、VXE 与 Dark Project 鼠标

| 型号 | 有线 USB | 2.4G 接收器 | 已接入功能 |
| --- | --- | --- | --- |
| 迈从 V7 Pro | `3837:403E` | `3837:101D` | 电量、充电、DPI 读取与切换已有档位；六档回读与充电百分比离线回归 |
| 迈从 V7 | `3837:402A` | `3837:1016` | 电量、充电、DPI 读取与切换已有档位；六档回读离线回归 |
| 迈从 G3 V3 | `3837:4029` | `3837:101D` | 电量、充电、DPI 读取与切换已有档位；六档回读离线回归 |
| 迈从 G3 S | `3837:4041` | `3837:101D` | 电量、充电、DPI 读取与切换已有档位；六档回读离线回归 |
| 迈从 A7 V2 Pro | `3837:100A`（2.4G 接收器） | 同左 | 电量、充电；DPI 只读（当前档位） |
| 迈从 A7 V2 Ultra+ | `3837:100B`（2.4G 接收器） | 同左 | 电量、充电；DPI 只读（当前档位） |
| VXE MAD R | `373B:103F` | `373B:104D`（1K）、`373B:1040`（8K） | 电量；1K 与 USB 显示电压、充电已确认；8K 充电状态待确认；只读当前 DPI（仅 USB） |
| Dark Project Novus | 暂未接入 | `3554:FB0A` | 电量、充电 |

四款迈从的产品名、USB 与接收器编号、DPI 上限来自 [M HUB 网页驱动](https://www.mchose.com.cn/assets/main-BJ5gWLeC.js) 的 `newMouseWCH` 型号表。V7 Pro 用户报告中三轮均有唯一的 `FF01/0001` 集合，输入、输出、Feature 均为 64 字节，报告号 `4D`。旧版没有发送查询。新读取器需要产品名、USB 实例、双向报告号、连续两次 `0900` 响应中的本体编号、连接方式和 XOR 均匹配。无线零值按官方首页的断连标记处理，USB 直连允许 0%。DPI 仅切换已有档位，详见 [MHUB 4D](MOUSE-DPI.md#迈从-mhub-4d)。

**V7 Pro 无线识别（未发布）**　[公开实机样本](https://github.com/sdparklab/Voltide/pull/64)中，`3837:101D` 接收器返回本体 `3837:403E`，16 字节有效载荷的第 18–20 字节（从整帧的 0 开始计数）为 `01 02 64`。该鼠标当时通过 2.4G 在线、已充满且未在充电。1.3.3 要求无线链路为 `02`、充电字段为 `00` 或 `01`，导致此样本被丢弃，设备也随之消失。

当前代码仅对上述产品名、接收器、本体、有效载荷长度与零填充均匹配的 V7 Pro 兼容在线值 `01`。状态 `02` 仅在此格式同时上报 100% 时判为已充满。只有收到校验有效的单字节 `FF` 忙响应时，才按 M HUB 的 30 ms 间隔补查 `0900`，两轮合计最多补查两次。两轮仍各需取得独立有效回复。共用 `101D` 的 G3 V3 和 G3 S 沿用原规则。诊断只保存校验通过后脱敏的电量帧，保留原载荷长度以便复核。四款的六档 DPI 配置回读在离线测试中逐段覆盖，包括充电中的百分比字段。V7 Pro 等四款属于用户反馈设备，本机没有对应实机；真实切档、充电百分比精度仍需反馈用户回传数据。DPI 窗口打开时会对同一 4D 集合先做 `0900` 身份握手，再用 `0002/0003` 实时读回档位表（只读展示，写入仍只经设备卡片的 `MouseDpiChange` 校验路径），离线回归见 `ModernMouseRegression.VerifyModernEditor`。

迈从 A7 V2 Pro（接收器 `3837:100A`，本体 `4018`）与 A7 V2 Ultra+（`3837:100B`，本体 `4021`）在确认 Legacy `11/F9` 电量来源后，通过同一物理实例的 65 字节 Feature `12/98` 读取当前 DPI。应答按字节取反解析：三帧中至少两帧匹配 `12 98` 帧头，档位索引取反后的低四位，档位数为取反值加一（1–6），各档为取反后的小端 16 位，范围 50–26000（Pro）或 50–42000（Ultra+）。仅提供当前档位读数，不切档、不改写。MAD R 的 USB `373B:103F` 在电量来源为 `VXE MAD R` 且仍新鲜时复用同一配置读表，只读当前档位；1K 与 8K 接收器不开放 DPI。

MAD R 的 1K 与 8K 通道在读电量前后都要求链路在线，且两次配对身份一致。仅接受 [ATK Control 型号表](https://github.com/NasirA1991/atk-control/blob/main/atk_control/devices.py) 中标准版的 `02/31`（十六进制），不套用 Major、Plus 等型号。USB 直连要求产品串 `MAD R`。根据[公开的 CompX 充电记录](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/main/src/drivers/compx.rs)，插线时读数可能由 70% 迅速跳到 90% 以上。此时界面保留充电标志，百分比显示“—”，直到收到 100% 或退出充电。诊断保留设备上报的原值。USB 与 1K 接收器 `373B:104D` 的电量帧在长度字段为 2 或 4 时，第 8–9 字节为大端毫伏（限定 3000–4500），校验通过后作为状态栏电压显示（如“已连接 · 4.038 V”），不替代百分比；1K 接收器的充电位已由公开记录确认。8K 接收器 `373B:1040` 的充电位尚未确认，为零时只显示电量与电压。

Novus 要求[已记录的接收器名称](https://github.com/libratbag/libratbag/issues/1828) `Dark Project Novus Receiver`、唯一 `FF02/0002` 集合、双向 17 字节报告 `08` 和读数前后在线。充电位按[官方资料](https://github.com/libratbag/libratbag/issues/1828)确认后用于显示充电状态，充电中的百分比仍以设备上报为准。以上七款均待真机验证，本轮没有接入蓝牙通道。

## 五款鼠标的电量与充电

| 型号 | 本批连接方式 | 只读能力 |
| --- | --- | --- |
| ATK A9 Pro Max 2.0 NK | USB `373B:1264` | 估算电量、充电状态、电压；只读 DPI 与估算充电百分比 |
| VXE R1 NK | USB `373B:124C` | 估算电量、充电状态、电压；只读 DPI 与估算充电百分比 |
| G-Wolves VUK Mini | USB `33E4:2119` | 电量、充电状态 |
| G-Wolves Lupine II | USB `33E4:9929` | 电量、充电状态 |
| Alienware AW610M | USB `0461:4E9D`、2.4G `0461:4EC0` | 电量、充电状态 |

- ATK 与 VXE 的新 USB 路由核对本体应答后使用独立的电量和充电查询。VXE 的共用接收器 `373B:1216` 暂无本批型号路由。量产版本字节不小于 3 时，第 8–9 字节按小端毫伏解析，两次样本都有效才显示在状态栏；电压只作为补充，估算电量仍显示 `≈`。充电时估算不稳定则只保留充电标志并隐藏百分比；稳定时的百分比仍明确标注为估算。电量读取后按 ATK ZERO 的 `08` 只读块读取当前 DPI，超时或校验失败不影响已确认的电量。[ATK Control 型号表与实机记录](https://github.com/NasirA1991/atk-control#supported-hardware) · [FF05 报文](https://github.com/NasirA1991/atk-control/blob/main/docs/PROTOCOL.md#0xff05--64-byte-protocol)
- G-Wolves 两款按官方表的唯一 USB 直连编号识别，并使用原厂网页驱动的 CompX 报告 08、命令 04 读取电量和充电。共用编号 `33E4:3854` 不用于辨认这两款鼠标。以同协议鼠标的描述符为依据，读取通道限定为 `FF02:0002`、17 字节输入输出。两款的实机描述符仍待核对。[G-Wolves 官方型号表](https://mouse.xyz/Config/env-models.json) · [官方网页驱动](https://mouse.xyz/static/js/index-B050P_FS.js) · [同协议报文](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/gwolves.rs#L1265-L1275)
- AW610M 限定 `MI_02 / FF00:0001` 的 65 字节无编号输入输出报告。查询须收到两份有效响应。未就绪或仅枚举的接收器没有有效读数，有线和无线端点按各自物理实例处理。66% 与 67% 两个公开样本已与 Alienware Command Center 对照。[AW610M 描述符、报文和对照记录](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/1069)

## LAMZU、Logitech、Sony 各十五款设备

### LAMZU 鼠标

| 型号 | USB 直连 VID:PID |
| --- | --- |
| TACHI、INCA、Maya、THORN、THORN V2 | `37B0:0005/0009/0011/0017/0021` |
| Tachi Lite、MAYA X V2、Atlantis OG Champion、Atlantis Mini、MAYA M | `37B0:001C/001F/0025/0028/002C` |
| ORCUS、Atlantis Mini V2、Orcus V2、LX11、Inca V2 | `37B0:0042/0046/0056/0058/005A` |

使用 Aurora 的 Feature 0 `0x83` 读取当前电量与充电状态。发送前核对有线设备编号、厂商接口、报告长度和物理实例。需要两次有效回包，过滤零值占位。本表仅列 USB 直连端点，共用 1K／4K／8K 接收器不接入这组型号路由。[LAMZU 官方型号配置](https://lamzu.net/Config/env-models.json) · [Aurora 只读电量命令](https://github.com/OpenMouse-Project/mouse-protocol/blob/7b3b6579d557b912c2c70e6e2217491784c7b1c5/src/drivers/lamzu/hid.ts)

### Logitech 键盘

| 型号 | 接收器配对编号（WPID） | 读取方式 |
| --- | --- | --- |
| K340、MK700、K350、MK320、K800、K520 | `2007/2008/200A/200F/2010/2011` | HID++ 1.0，电量档位及可确认的充电状态 |
| K270、K230、K400、MK270、K830 | `4003/400D/400E 或 4024/4023/4032` | HID++ 2.0 读取电量，名称缺失时按配对编号识别 |
| K400 Plus、K780、K375s、Craft | `404D/405B/4061/4066` | 同上 |

配对寄存器仅用于 `046D:C52B/C532/C52E/C52F/C534` 的匹配接口。旧键盘须返回 HID++ 1.0 应答，读取前后复核配对槽、键盘类型及设备身份。接收器须能返回配对信息和扩展身份，且只能确认一台有实时读数的键盘。HID++ 1.0 的四档电量按 `≈5%／20%／50%／90%` 显示。[Solaar 型号和配对编号](https://github.com/pwr-Solaar/Solaar/blob/e7304c4c451cc9bb4f206a914844525e67856a28/lib/logitech_receiver/descriptors.py) · [接收器配对寄存器](https://github.com/pwr-Solaar/Solaar/blob/e7304c4c451cc9bb4f206a914844525e67856a28/lib/logitech_receiver/receiver.py) · [电量档位](https://github.com/HeyOkay/HaloBattery/blob/0a0fb7a2c324c8e8e3e044da44acb9f942bd4317/providers/logitech.py)

### Sony 耳机

| 型号 | 经典蓝牙电量 |
| --- | --- |
| WH-1000XM2、WH-CH700N、WH-H800、WH-H810、WH-H900N、WH-XB700、WH-XB900N | 耳机电量 |
| WI-1000X、WI-1000XM2、WI-C600N、WI-SP600N | 耳机电量 |
| WF-1000X、WF-SP700N、WF-SP800N、LinkBuds | 优先读取在线耳塞的最低电量 |

Windows 有电量时优先使用系统读数。经典蓝牙回退路径先用 MDR 握手确定命令表，握手不明或超时时停止该会话。仅用有效耳机回包更新电量，安全模式跳过厂商查询。[Sony 官方型号表](https://helpguide.sony.net/mdr/hpc/v1/en/contents/TP0001548861.html) · [Gadgetbridge Sony 兼容资料](https://gadgetbridge.org/gadgets/headphones/sony/) · [两代 MDR 握手记录](https://github.com/ncr/omarchy-headphones/blob/main/PROTOCOL.md)

以上路径已完成 MouseDock 离线回归，实际读数仍需逐台实机确认。

## G-Wolves、AULA、Sony 等六十款设备

本批新增或扩充 20 款鼠标、20 款键盘和 20 款耳机的只读电量通道。下表所列通道通过 MouseDock 离线验证，仍待实机验证。

### 鼠标

| G-Wolves 型号 | USB 直连 VID:PID |
| --- | --- |
| HTM Plus、HSK Pro 2.0、HTXU、Fenrir Pro | `33E4:3808/6808/5608/3608` |
| VUK、HT-S2、Fenrir Max、HTS Ultra、HTR | `33E4:3908/7904/3708/5308/7704` |
| Fenrir、HT-S2 Pro、HSK Pro、HTX Mini、HTX | `33E4:3508/7908/5808/2708/5708` |
| HSK Plus、HSK Lite、HTR Pro、HSK Pro ACE、HTX ACE、HSK Plus ACE | `33E4:5908/7204/7708/5804/5704/5904` |

型号按 USB 直连编号确定。两代命令分别读取电量及充电状态，要求厂商 HID 集合的 Feature Report 0 长度符合描述符，并校验有效状态与百分比。上述适配范围为表中的直连端点。[G-Wolves 官方型号表](https://mouse.xyz/Config/env-models.json) · [两代 G-Wolves 响应格式](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/gwolves.rs)

### 键盘

| 型号 | 连接和 USB VID:PID |
| --- | --- |
| AULA F75 HE | USB `38A6:2729/2742` |
| AULA MINI 60 HE PRO | USB `0C45:80A2/80B2` |
| AULA MINI 68 HE PRO | USB `38A6:2723` |
| AULA MINI60HE MAX、MINI68 HE MAX | USB `0C45:80A1`、`38A6:2724` |
| AULA F87 Pro V2 C／D／Z | USB `38A6:2738/2747`、`38A6:2711/2737/2746`、`38A6:2710/2736/2748` |
| AULA F108 Pro V2、F108 Pro V2 C | USB `38A6:271A/2739`、`38A6:273A/2749` |
| AULA NOVA75 Pro、EPOMAKER AULA F75 V2、AULA F75 V2 | USB `38A6:275C/273F/2768` |
| AULA NOVA98、F75 Master | USB `38A6:275D/2758` |
| VGN V98 Pro V4、V98 Pro V4 TIMI | USB `391D:200B/200C`、`391D:201C` |
| AJAZZ AK980 PRO | 2.4G `0C45:FEFE`，精确产品名 |
| Lofree Flow2 84 | USB `388D:0002`，需存在对应 SONiX 集合 |
| Lofree Flow Lite84 | 2.4G `3554:FA0A`，精确产品名 |

AULA 核对设备信息里的 USB 身份。VGN 使用描述符确认的 64 字节 Report 09。AJAZZ 支持 33 和 65 字节的接收器通道，两种 HFD 回包均核对本体编号与无线工作模式。Flow Lite84 在电量读取前后确认在线并读取充电位，其余本批键盘通道仅确认电量。部分已收录型号增加了有线端点、硬件版本或接收器通道。[AULA HUB](https://hub.aulacn.com/) · [AULA USB 报文与 VID/PID](https://github.com/wushuai0802/myfinder-device-battery/blob/61628447ef22a8bc6d51f985e964f2f786943d5c/engine/providers/aula_f87v2c.py) · [VGN V4 报文](https://github.com/wushuai0802/myfinder-device-battery/blob/61628447ef22a8bc6d51f985e964f2f786943d5c/engine/providers/vgn_v4_keyboard.py) · [AJAZZ 双通道实测记录](https://github.com/wushuai0802/myfinder-device-battery/blob/61628447ef22a8bc6d51f985e964f2f786943d5c/engine/providers/ajazz_ak980.py) · [Flow2 84 USB 编号](https://letmedrive.cn/en/k/lofree-flow-2-84) · [Flow Lite84 读数与接收器证据](https://github.com/HeyOkay/HaloBattery/blob/0a0fb7a2c324c8e8e3e044da44acb9f942bd4317/providers/lofree.py)

### 耳机

| Sony 型号 | 经典蓝牙电量 |
| --- | --- |
| WH-1000XM3、WH-1000XM4、WH-1000XM5、WH-1000XM6 | 耳机电量 |
| WH-CH720N、WH-CH520、WH-XB910N、ULT WEAR、WH-H910N、WI-C100 | 耳机电量 |
| WF-1000XM3、WF-1000XM4、WF-1000XM5、WF-1000XM6 | 优先读取在线耳塞的最低电量 |
| WF-C500、WF-C510、WF-C700N、WF-C710N、LinkBuds S、LinkBuds Fit | 优先读取在线耳塞的最低电量 |

仅在已配对且在线的经典蓝牙音频设备缺少 Windows 系统电量时，尝试 Sony Sound Connect 的两个已知 RFCOMM 服务。协议读数必须通过长度、校验和和应答命令验证。两侧读数可用时显示较低值，已确认的充电及满电状态随读数更新。安全模式跳过此查询，设备无有效应答时电量显示 `—`。[Sony 官方型号表](https://www.sony.com/electronics/support/wireless-headphones-bluetooth-headphones/wf-c710n/articles/00346846) · [Sony Sound Connect 协议库](https://github.com/mos9527/SonyHeadphonesClient) · [两代协议与公开 WH-1000XM5 报文](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/sony_mdr.rs)

## VAXEE PMO 与 HyperX 电量扩充

| 设备 | 连接与 USB VID:PID | 只读能力 |
| --- | --- | --- |
| VAXEE XE Wireless | USB `3057:1003` | 档位电量，独立查询充电 |
| ZYGEN NP-01S Wireless | USB `3057:1004` | 同上 |
| VAXEE AX Wireless | USB `3057:1005` | 同上 |
| ZYGEN NP-01 Wireless | USB `3057:1006` | 同上 |
| VAXEE XE-S Wireless、XE-S-L Wireless | USB `3057:1007`、`3057:1008` | 同上 |
| VAXEE x NINJUTSO Sora Wireless | USB `3057:1009` | 同上 |
| VAXEE E1 Wireless | USB `3057:1010` | 同上 |
| ZYGEN NP-01S V2 Wireless | USB `3057:1011` | 同上 |
| VAXEE XE V2 Wireless | USB `3057:1012` | 同上 |
| ZYGEN NP-01S Ergo Wireless | USB `3057:1013` | 同上 |
| PMO Aurora 80、WAVE 75 RGB、PMO 80、PMO P75 | USB `36B0:3004`、`36B0:3009`、`36B0:3012`、`36B0:302B` | PMO Hub 固件，确认设备信息后读取电量 |
| HyperX Cloud Stinger Core Wireless | 2.4G `0951:170B` | 电压估算电量、充电、满电 |
| HyperX Cloud Stinger Core Wireless（PlayStation） | 2.4G `0951:1713`、`03F0:0A93`、`03F0:0B93` | 同上 |
| HyperX Cloud Stinger Core Wireless DTS | 2.4G `03F0:0A8E` | 同上 |

- VAXEE 电量每 5 个百分点一档，显示 `≈`。充电短帧的零值和请求回显无法区分，保留未知。已知共享接收器 `3057:0005/1001/1002/2001/2002` 需要唯一的配对型号证据，接收器单独接入时隐藏外设条目。[直连型号与报告](https://github.com/stuffz/mouse-battery-monitor/blob/main/docs/VAXEE.md) · [VAXEE 长短帧格式](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/vaxee.rs)
- PMO 只使用只读会话，核对设备信息中的型号枚举或 USB 编号，确认后读两次电量，退出时关闭会话。共用 `36B0:3009` 的 TMKB T68E 候选设备缺少匹配身份时跳过电量。PMO 充电位仍待取证。[PMO Hub 型号表与实机样本](https://github.com/wushuai0802/myfinder-device-battery/blob/main/docs/compatibility.md) · [WAVE 75 官方资料](https://wiki.wobkey.com/en/products/pmokey-wave-75/user-manual)
- HyperX 在电量读取前后核对无线链路，过滤空闲帧和回显。百分比按公开充放电曲线换算并显示 `≈`，只有明确的满电状态显示满电。[HyperBatteryMonitor 读数与曲线](https://github.com/davidsantanaalves/HyperBatteryMonitor/blob/main/Devices/CloudStingerCoreWirelessDevice.cs) · [接收器版本依据](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/hyperx_legacy.rs)
- 既有 Logitech HID++ 键盘路由从同一配对槽读取型号与电量，在发布读数前复核设备身份。包含 MX Keys 系列、MX Mechanical 系列、ERGO K860、K380s 等离线名称样本。需要接收器上出现单个可确认的键盘且具备既有电量能力。名称分片和唯一身份字段从报文诊断中脱敏。[HID++ DEVICE NAME 读取](https://github.com/pwr-Solaar/Solaar/blob/master/lib/logitech_receiver/hidpp20.py) · [Solaar 型号表](https://github.com/pwr-Solaar/Solaar/blob/master/docs/devices.md)

## 共享接收器与有线电量扩充

本轮覆盖 14 款鼠标、12 款键盘和 15 款耳机，使用 31 个 USB VID:PID。已收录型号的新增连接方式和新增型号均列在下方。MouseDock 离线验证通过，目标设备仍待实机验证。

### 鼠标

| 型号 | VID:PID 和连接方式 |
| --- | --- |
| Endgame Gear OP1w 4k、OP1w 4k v2、XM2w 4k、XM2w 4k v2 | 3367:1970 2.4G。分别核对鼠标本体 PID 1972、1984、1968、1982 |
| SAVAGE SG5 Pro、SG6 Pro、SG7 Pro、SG5 Ultra Dock | 38C4:C746、C747、C748、C750 的 USB 通道 |
| HyperX Pulsefire Haste Wireless | 03F0:028E 2.4G、03F0:048E USB |
| HyperX Pulsefire Dart | 0951:16E1 2.4G |
| SteelSeries Aerox 3 Wireless CS2 Dragon Lore Edition | 1038:1878 2.4G、1038:187A USB |
| SteelSeries Aerox 5 Wireless Destiny 2 Lightfall Edition | 1038:185C 2.4G、1038:185E USB |
| SteelSeries Aerox 5 Wireless Diablo IV Edition | 1038:1860 2.4G |
| SteelSeries Aerox 9 Wireless World of Warcraft Edition | 1038:1874 2.4G |

Endgame Gear 在电量读取前后分别校验本体 PID。休眠、未知型号或本次配对发生变化时丢弃读数。SAVAGE 暂保留共享接收器 38C4:C795，待取得唯一型号字段。有线 SAVAGE 和 Endgame Gear 的充电状态留空，Aerox 五个百分点一档的电量显示为 ≈。 [Endgame Gear 报文与本体 PID](https://github.com/johanneszab/vole/blob/main/re/PROTOCOL.md)、[SAVAGE 协议依据](https://github.com/wushuai0802/myfinder-device-battery/blob/ffc9e429fb2fdf95e29ab294b6f51483a78da426/engine/families/builtin/savage_sg.json)、[Pulsefire 查询](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/hyperx_haste.rs)、[SteelSeries 的型号和报文](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/e429c70fbb457fae3e95b46f07aaf370cd1e4f97/src/drivers/steelseries.rs)。

### 键盘

| 型号 | VID:PID 和连接方式 |
| --- | --- |
| ROG Strix Morph 96 Wireless | 0B05:1ACE OMNI，本体 1CEA |
| ROG Strix Morph 96 X Wireless | 0B05:1ACE OMNI，本体 1E0C |
| ROG Strix Morph 96 Wireless Phantom Blade Zero Edition | 0B05:1ACE OMNI，本体 1E5D |
| ROG Azoth 96 HE | 0B05:1ACE OMNI，本体 1EC3 |
| ROG Azoth II | 0B05:1ACE OMNI，本体 1DA0 |
| ROG Falcata | 0B05:1ACE OMNI，本体 1C31 |
| ROG Falchion Ace 65 HE Wireless | 0B05:1ACE OMNI，本体 1DF1、1E3D、1E3E |
| ROG Falchion Ace TKL HE Wireless | 0B05:1ACE OMNI，本体 1E05、1E41、1E42 |
| ASUS TX75 Analog Gaming Keyboard | 0B05:1ACE OMNI，本体 1D6A |
| ROG Strix Scope NX Wireless Deluxe | 0B05:19F8 2.4G |
| ROG Azoth Extreme Edition 20 | 0B05:1DA2 USB |
| Razer BlackWidow V4 Low Profile HyperSpeed | 1532:02CC USB |

OMNI 新增型号依据配对表核对，充电字段待验证。配对表出现尚未唯一命名的 1C12 时，按型号未确认处理。 [GearLink 配对表与电量字段](https://github.com/wushuai0802/myfinder-device-battery/issues/1310)、[ROG 专用报告](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/e429c70fbb457fae3e95b46f07aaf370cd1e4f97/src/drivers/rog_azoth.rs)、[OpenRazer 接口](https://github.com/openrazer/openrazer/pull/2700)。

### 耳机

| 型号 | VID:PID 和连接方式 |
| --- | --- |
| Jabra Evolve 65 SE、Evolve 65 TE、Evolve2 Buds、Evolve2 55、Evolve2 65、Evolve2 65 Flex、Evolve2 75、Evolve2 85、Evolve3 75、Evolve3 85 | 0B0E:2E50、2E51、2E56、2E57 的 Link 390，通过 GNP 查询本体名称、电量和充电 |
| Audeze Maxwell | 3329:4B1A USB。集合产品名须为 Audeze Maxwell Headset |
| ASTRO A50 Gen 3 | 9886:0014、0018、001D、0026 USB 基座 |
| ASTRO A50 Gen 4 | 9886:002A、002D USB 基座 |
| Razer Kraken V4 | 1532:056B USB |
| Razer BlackShark V3 X HyperSpeed | 1532:057C USB |

Link 390 只显示实时确认的耳机型号，GNP 序号需与本次请求一致。Evolve3 75 有公开实机协议依据，其余型号在 Jabra 兼容表中，MouseDock 已离线验证同一读取通道，等待实机应答。Audeze Maxwell 有线、Kraken V4 有线与 BlackShark V3 X 有线只报告电量。Audeze 的有线和无线接口缺少可唯一绑定本体的共同标识，因此保持各自实例。 [Jabra Link 390 官方兼容表](https://www.jabra.com/accessories/jabra-link-390)、[GNP 的公开实机记录](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/jabra.rs)、[Maxwell 的有线实测](https://github.com/HeyOkay/HaloBattery/blob/0a0fb7a2c324c8e8e3e044da44acb9f942bd4317/providers/audeze.py)、[ASTRO USB 基座](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/astro_a50_gen4.rs)、[Razer 有线协议](https://github.com/wushuai0802/myfinder-device-battery/tree/ffc9e429fb2fdf95e29ab294b6f51483a78da426/engine/families/builtin)。

## 鼠标键盘耳机各二十款

本批各选择 20 款鼠标、键盘和耳机，涵盖 69 个 USB VID:PID。部分已收录型号补充有线、接收器或新固件通道。下列通道已通过 MouseDock 离线验证，实际连接、休眠和充电转换待实机核对。读不到电量时显示 —，有依据的档位或电压换算显示 ≈。

### 鼠标

| 型号 | VID:PID 和连接方式 | 读取范围 |
| --- | --- | --- |
| AUSDOM G02 | 363C:FD07 USB、363C:FD08 2.4G | HECHI |
| AUSDOM G02 Max | 363C:FD09 USB、363C:FD0A 2.4G | HECHI |
| AUSDOM G03 SE | 363C:FD01 USB、363C:FD02 2.4G | HECHI |
| AUSDOM G03 AIR | 363C:FF94 USB、363C:FF95 2.4G | HECHI |
| AUSDOM G03 Pro | 363C:FF98 USB、363C:FF99 2.4G | HECHI |
| AUSDOM G03 Ultra | 363C:FF9E USB、363C:FF9F 2.4G | HECHI |
| AUSDOM G04 AIR | 363C:FF93 2.4G | HECHI |
| AUSDOM G04 Pro | 363C:FF9A USB、363C:FF9B 2.4G | HECHI，证明 256 字节集合中的 64 字节报告 |
| AUSDOM G04 Ultra | 363C:FF9C USB、363C:FF9D 2.4G | HECHI |
| AUSDOM M05 Pro | 363C:EA03 2.4G | HECHI |
| AUSDOM M06 Pro | 363C:EA00 USB、363C:EA01 2.4G | HECHI |
| AJAZZ AJ200 | 363C:ED0A 2.4G | HECHI |
| AJAZZ AJ200P | 363C:ED1C 2.4G | HECHI |
| Xiaomi Gaming Mouse 2 | 2717:5110 USB、2717:5111 2.4G | 电量和充电，拒绝忙碌帧 |
| SteelSeries Aerox 3 Wireless | 1038:1838 2.4G、1038:183A USB | 5% 档位电量 |
| SteelSeries Aerox 3 Wireless Gen 2 | 1038:1890 2.4G、1038:1892 USB | 独立的百分比回复布局 |
| SteelSeries Aerox 5 Wireless | 1038:1852 2.4G、1038:1854 USB | 5% 档位电量 |
| SteelSeries Aerox 9 Wireless | 1038:1858 2.4G、1038:185A USB | 5% 档位电量 |
| SteelSeries Prime Wireless | 1038:1840 2.4G、1038:1842 USB | 5% 档位电量 |
| SteelSeries Prime Mini Wireless | 1038:1848 2.4G、1038:184A USB | 5% 档位电量 |

HECHI 按连接方式校验回复，无线充电状态留空。AUSDOM G03 GT 与 G03 MAX 共用的 FD05/FD06 仍需要能区分型号的身份数据。[AUSDOM 官方 HUB](https://ausdomhub.com/)、[AJ200P 公开协议](https://github.com/OpenMouse-Project/mouse-protocol/blob/main/docs/ajazz-aj200p.md)、[Xiaomi 鼠标报告](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/xiaomi_mouse.rs)、[赛睿鼠标设备表与帧格式](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/steelseries.rs)。

### 键盘

| 型号 | VID:PID 和连接方式 | 读取范围 |
| --- | --- | --- |
| GANSS GS3104T-PRO | 05AC:024F 2.4G | 精确产品名，Sonix/HFD |
| GANSS GS3108T-PRO | 05AC:024F 2.4G | 精确产品名，Sonix/HFD |
| LANGTU LT95 Pro | 05AC:024F 2.4G | 精确产品名，Sonix/HFD |
| LANGTU LT75 Pro | 05AC:024F 2.4G | 保留 Sonix，增加 HFD 通道 |
| LANGTU T88 | 05AC:024F 2.4G | 精确产品名，Sonix/HFD |
| 玄派 玄熊猫 PD100M | 05AC:024F 2.4G | 精确产品名，Sonix/HFD |
| AULA F-NB98 | 05AC:024F 2.4G | 精确产品名，Sonix/HFD |
| LANGTU T87 Ultra | 0C45:FEFC 2.4G | MI_03 的 FF80 集合 |
| 京造 JZ990 Pro V2 | 0C45:FEF9 2.4G | “JZ990 Pro”产品名，65 字节 HFD |
| ROG Azoth Extreme | 0B05:1B3F USB | 电量和充电 |
| ROG Azoth Extreme SE | 0B05:1CEF USB | 电量和充电 |
| ROG Strix Scope II 96 Wireless | 0B05:1AAE USB | 电量和充电 |
| ROG Strix Scope RX TKL Wireless | 0B05:1A07 USB | 电量和充电 |
| ZAP68 | 3151:502F 2.4G | 精确产品名，容源状态校验 |
| AJAZZ AK870 | 3151:4011 2.4G | 容源状态校验 |
| Razer BlackWidow V4 Low Profile HyperSpeed | 1532:02C9 2.4G | 相对电量及充电 |
| Corsair K65 PLUS Wireless | 1B1C:2B07 2.4G | MI_01 的 FF42 控制集合 |
| NuPhy Node 100 LP | 19F5:2620 2.4G | 增加接收器电量和充电 |
| Dark Project ALU87A Onionite | 342D:E410 USB | 增加有线电量 |
| DAREU EK75 Pro | 260D:0042 2.4G | 增加指定接收器的目标槽电量 |

[MyFinder 逐款设备证据](https://github.com/wushuai0802/myfinder-device-battery/blob/ffc9e429fb2fdf95e29ab294b6f51483a78da426/engine/upstream-protocols.md)、[ROG 有线报告](https://github.com/wushuai0802/myfinder-device-battery/blob/ffc9e429fb2fdf95e29ab294b6f51483a78da426/engine/families/builtin/asus_rog_keyboard.json)、[OpenRazer 键盘接口](https://github.com/openrazer/openrazer/pull/2700)、[Dark Project 电量协议](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/gsky.rs)。

### 耳机

| 型号 | VID:PID 和连接方式 | 读取范围 |
| --- | --- | --- |
| SteelSeries Arctis 1 Wireless | 1038:12B3 2.4G | 经典 Report 06 |
| SteelSeries Arctis 1 Wireless for Xbox | 1038:12B6 2.4G | 经典 Report 06 |
| SteelSeries Arctis 7P | 1038:12D5 2.4G | 经典 Report 06 |
| SteelSeries Arctis 7X | 1038:12D7 2.4G | 经典 Report 06 |
| SteelSeries Arctis 7 | 1038:1260 2.4G | 经典 Report 06 |
| SteelSeries Arctis 7 (2019 Edition) | 1038:12AD 2.4G | 先确认无线连接，再查询电量 |
| SteelSeries Arctis 9 | 1038:12C2 2.4G | 电量估算及充电 |
| SteelSeries Arctis Nova 7X | 1038:229E、1038:22AD 2.4G | 增加新固件百分比布局 |
| SteelSeries Arctis Nova 7 World of Warcraft | 1038:22AB 2.4G | 增加新固件百分比布局 |
| XIBERIA K03S | 36F9:C001 2.4G | 增加 Wireless 7.1 版通道，精确产品名 |
| XIBERIA K02S Pro | 36F9:C001 2.4G | 精确产品名 |
| XIBERIA S21 | 36F9:C001 2.4G | 精确产品名 |
| XIBERIA K02BS | 10D6:4801 2.4G | 精确产品名 |
| XIBERIA WG500S | 10D6:4801 2.4G | 精确产品名 |
| XIBERIA S21GS | 36F9:F039 2.4G | 精确产品名 |
| MCHOSE X9 | 3837:6045 2.4G | 精确产品名，仅采用有效在线百分比 |
| HyperX Cloud Flight (PlayStation) | 03F0:0C8C 2.4G | 指定 Report 06 电量 |
| HyperX Cloud Flight | 0951:16C4、0951:1723 2.4G | 放电时按电压估算，充电时电量未知 |
| HyperX Cloud Flight S | 0951:16EA 2.4G | 原生百分比，过滤开机 0% 占位 |
| Razer Kraken V4 Pro | 1532:0567 USB | 限频读取，校验异或和，充电状态未知 |

XIBERIA HUB 打开时暂停相关查询。部分 XIBERIA 充电帧缺少百分比，电量保留未知。[HeadsetControl](https://github.com/Sapd/HeadsetControl/tree/4303f5744de9cbeaee87c5ba85e8f37968865b5a/lib/devices)、[Linux SteelSeries 状态驱动](https://github.com/torvalds/linux/blob/master/drivers/hid/hid-steelseries-arctis.c)、[HyperX 旧款状态协议](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/hyperx_legacy.rs)、[MyFinder 耳机型号与抓包](https://github.com/wushuai0802/myfinder-device-battery/blob/ffc9e429fb2fdf95e29ab294b6f51483a78da426/engine/upstream-protocols.md)。

## 只读电量通道扩充（2026-12-10）

本轮涉及 8 款鼠标、5 款键盘和 10 款耳机，覆盖 29 个 USB VID:PID，包括部分已收录型号的新增连接方式。以下通道已通过 MouseDock 离线验证，目标硬件上的连接、休眠和充电转换仍待实机验证。无线接收器须通过当前物理实例的实时应答才显示型号。

### 鼠标

| 型号 | 本轮通道和 VID:PID | 适配范围 |
| --- | --- | --- |
| Darmoshark N5 | USB `1915:073C` | 校验和，两种位置的电量字段 |
| Darmoshark M3 PRO | 2.4G `1915:0725`、`1915:0734`，USB `1915:072D` | 只接受带校验和的固件回复，充电未知 |
| Orbital Pathfinder V1 | 2.4G `1915:0746`，USB `1915:0747` | 校验和、电量和充电状态 |
| Attack Shark R5 Ultra | 2.4G `373E:0047` | 指定 HID 集合的 Feature 电量，充电未知 |
| DAREU A980 Pro | USB `260D:1148` | Togran Feature 电量，充电未知 |
| Teevolution Terra Pro | 2.4G `3554:F523` | 要求 RapidSync 产品名，读取前后确认无线链路 |
| VGN Dragonfly 3 Pro | 2.4G `391D:1A03` | VGN HUB 查询，拒绝离线标记和零值占位 |
| ATK A9 Ultimate | USB `373B:11B6` | 有线 CompX 电量，保留共享 8K 接收器原有路由 |

### 键盘

| 型号 | 本轮通道和 VID:PID | 适配范围 |
| --- | --- | --- |
| AULA F87 Pro V2 C | USB `38A6:2712` | 校验产品名及回复中的键盘 VID:PID，保留已有 2.4G 通道 |
| AULA NOVA98 | USB `38A6:273B` | 校验产品名及回复中的键盘 VID:PID |
| NuPhy WH80 | 2.4G `19F5:8F01` | NuPhy IO 模式及电量回读，支持充电状态，按档位显示 ≈ |
| Razer BlackWidow V4 Low Profile Tenkeyless HyperSpeed | 2.4G `1532:02D2`，USB `1532:02D4` | 按连接方式核对接口与事务 ID，读取相对电量和充电 |
| Razer Joro | USB `1532:02CD` | 仅 USB，读取相对电量和充电 |

### 耳机

| 型号 | 本轮通道和 VID:PID | 适配范围 |
| --- | --- | --- |
| MCHOSE V9 Turbo | 2.4G `3837:600D` | 有效在线百分比，充电无有效读数时显示 — |
| ROG Cetra Open Wireless | 2.4G `0B05:1CAC` | 显示连接耳塞中的较低电量，盒内电量不参与，充电未知 |
| ROG Delta II Phantom Blade Zero Edition | 2.4G `0B05:1E6B` | 电量和充电 |
| ROG Pelta | USB `0B05:1B82` | 补充有线电量和充电 |
| SteelSeries Arctis 7P+ | 2.4G `1038:2212` | 五档电量，显示 ≈ |
| SteelSeries Arctis 7X+ | 2.4G `1038:2216` | 五档电量，显示 ≈ |
| SteelSeries Arctis 7+ Destiny 2 Edition | 2.4G `1038:2236` | 五档电量，显示 ≈ |
| SteelSeries Arctis Nova Pro Wireless | 底座 `1038:12E0` | MI_04 的 Report 06，九档电量，显示 ≈ |
| SteelSeries Arctis Nova Pro Wireless X | 底座 `1038:12E5`、`1038:225D` | MI_04 的 Report 06，九档电量，显示 ≈ |
| SteelSeries Arctis Nova Elite | 底座 `1038:2244`、`1038:2270` | MI_03 的 `01 B0` 直接状态回复，识别充电与掉线 |

公开依据包括 [Darmoshark 与 Orbital](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/darmoshark_m3pro.rs)、[HaloBattery HID 协议记录](https://github.com/HeyOkay/HaloBattery/blob/0a0fb7a2c324c8e8e3e044da44acb9f942bd4317/docs/protocols.md)、[MyFinder 键鼠协议及抓包](https://github.com/wushuai0802/myfinder-device-battery/blob/ffc9e429fb2fdf95e29ab294b6f51483a78da426/engine/upstream-protocols.md)、[OpenRazer 接口与 transaction ID](https://github.com/openrazer/openrazer/blob/master/driver/razerkbd_driver.c)、[ROG 耳机状态查询](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/rog_pelta.rs)、[OpenChatMix 赛睿底座通道记录](https://github.com/Swiftlyx/OpenChatMix)和 [Nova Pro 底座报告说明](https://github.com/dvalfrid/rigstats/blob/main/docs/control-architecture.md)。

Darmoshark `1915:0723` 的型号映射和 Attack Shark X820 Ultra 的共享 `3151:5006` 接收器尚缺少可唯一确认鼠标本体的响应。两项继续等待设备身份报文。

## 第四批六十款鼠标键盘与耳机

本批扩充鼠标、键盘、耳机各 20 款的只读电量通道。六款 VGN 鼠标强化了原有通道的具体型号识别，部分键盘补充了有线读取。设备按物理实例选接口，接收器须有有效应答。下表通过 MouseDock 离线检查，待目标 Windows 硬件复测。

### 鼠标

| 型号 | 本轮通道和 VID:PID | 适配范围 |
| --- | --- | --- |
| VGN Dragonfly F2 MasterGT | 2.4G `391D:102D` | 强化具体型号识别，保留两次电量确认 |
| VGN Dragonfly 3 MasterGT | 2.4G `391D:1A1A` | 强化具体型号识别，保留两次电量确认 |
| VGN Dragonfly Y2 V2 MasterGT | 2.4G `391D:1A2F` | 强化具体型号识别，保留两次电量确认 |
| VGN Dragonfly F2 Turbo | 2.4G `391D:1A30` | 强化具体型号识别，保留两次电量确认 |
| VGN Dragonfly F2 Turbo+ | 2.4G `391D:1A31` | 强化具体型号识别，保留两次电量确认 |
| VGN Dragonfly F1 V2 SE+ | 2.4G `391D:1A32` | 强化具体型号识别，保留两次电量确认 |
| Pulsar TenZ Signature Edition (XS-1) | 2.4G `3710:5406`、USB `3710:3415` | 具体型号和无线在线验证 |
| Hitscan Hyperlight X | USB `3770:0136` | Feature 电量，拒绝休眠和回显 |
| Hitscan Hyperlight N | USB `3770:0194` | Feature 电量，拒绝休眠和回显 |
| Royal Kludge MG6 Pro | 2.4G `2E3C:00A6`、2.4G `2E3C:00E6`、USB `2E3C:00A5`、USB `2E3C:00E5` | 按在线标志读取电量 |
| CHERRY XTRFY M50 Wireless | 2.4G `046A:01D3` | A0/A1 状态报文电量 |
| Cooler Master MM712 | USB `2516:0169` | 电量和充电 |
| Cooler Master MM731 | USB `2516:0167` | 电量和充电 |
| Glorious Model O Wireless | 2.4G `258A:2022`、USB `258A:2011` | Feature 电量，充电状态待取证 |
| Glorious Model D Wireless | 2.4G `258A:2023`、USB `258A:2012` | Feature 电量，充电状态待取证 |
| Glorious Model O- Wireless | 2.4G `258A:2024`、USB `258A:2013` | Feature 电量，充电状态待取证 |
| Glorious Model D- Wireless | 2.4G `258A:2025`、USB `258A:2014` | Feature 电量，充电状态待取证 |
| Glorious Model O PRO Wireless | 2.4G `258A:2027` | Feature 电量，充电状态待取证 |
| Glorious Model O 2 Wireless | 2.4G `258A:2033` | Feature 电量，充电状态待取证 |
| Glorious Model D 2 PRO | 2.4G `258A:2034`、2.4G `258A:2036`、USB `258A:201A` | Feature 电量，充电状态待取证 |

### 键盘

| 型号 | 本轮通道和 VID:PID | 适配范围 |
| --- | --- | --- |
| URX Core75 | 2.4G `36B0:3002` | 匹配完整产品名，读取 VIA 电量 |
| Alienware Pro Wireless Gaming Keyboard | 2.4G `413C:211D` | 电量和充电，校验 A1 回复 |
| ROG Falchion | 2.4G `0B05:193C`、2.4G `0B05:193E` | 电量和充电 |
| ROG Falchion RX Low Profile | 2.4G `0B05:1B04` | 电量和充电 |
| ROG Azoth | USB `0B05:1A83` | 电量和充电 |
| DAREU EK75 Pro | USB `260D:0046` | 有线电量与充电 |
| AJAZZ AK980 PRO | USB `0C45:8039` | 有线电量，校验返回的设备身份和模式 |
| SXS-W910 | 2.4G `B6A4:4101` | 宏键盘，电量和充电 |
| Razer BlackWidow V3 Pro | USB `1532:025A` | 估算电量 ≈，读取充电 |
| Razer DeathStalker V2 Pro | 2.4G `1532:0290`、USB `1532:0292` | 估算电量 ≈，读取充电 |
| Razer DeathStalker V2 Pro TKL | 2.4G `1532:0296`、USB `1532:0298` | 估算电量 ≈，读取充电 |
| Razer BlackWidow V3 Mini HyperSpeed | 2.4G `1532:0271`、USB `1532:0258` | 估算电量 ≈，读取充电 |
| Razer BlackWidow V4 Mini HyperSpeed | 2.4G `1532:02BA`、USB `1532:02B9` | 估算电量 ≈，读取充电 |
| Razer BlackWidow V4 Tenkeyless HyperSpeed | 2.4G `1532:02D5`、USB `1532:02D7` | 估算电量 ≈，读取充电 |
| VGN S99 | USB `320F:5055` | 补充 USB 电量，按产品描述消歧 |
| VGN V98 Pro | USB `320F:5055` | 补充 USB 电量与充电状态，按产品描述消歧 |
| VGN V98 Pro V2 | USB `320F:5055` | 补充 USB 电量，按产品描述消歧 |
| VGN N75 Pro | USB `320F:5055` | 补充 USB 电量，按产品描述消歧 |
| VGN VXE75 | USB `320F:5055` | 补充 USB 电量，按产品描述消歧 |
| VXE V87 | USB `320F:5055` | 补充 USB 电量，按产品描述消歧 |

### 耳机

| 型号 | 本轮通道和 VID:PID | 适配范围 |
| --- | --- | --- |
| JBL Quantum 520 Wireless | 2.4G `0ECB:218D`、USB `0ECB:218E` | HIDV3 电量与充电 |
| JBL Quantum 520X Wireless | 2.4G `0ECB:21A7`、USB `0ECB:21A9` | HIDV3 电量与充电 |
| JBL Quantum 650 Wireless | 2.4G `0ECB:2125`、USB `0ECB:2126` | HIDV3 电量与充电 |
| JBL Quantum 650X Wireless | 2.4G `0ECB:213B`、USB `0ECB:213D` | HIDV3 电量与充电 |
| JBL Quantum 850 Wireless | 2.4G `0ECB:219A`、USB `0ECB:219B` | HIDV3 电量与充电 |
| JBL Quantum 950 Wireless | 2.4G `0ECB:2127`、USB `0ECB:2128` | HIDV3 电量与充电 |
| JBL Quantum 950X Wireless | 2.4G `0ECB:213E`、USB `0ECB:2140` | HIDV3 电量与充电 |
| Skullcandy PLYR | 2.4G `34F0:3210` | Airoha RACE 电量，丢弃不变的控制通道快照 |
| Skullcandy Crusher PLYR 720 | 2.4G `34F0:5310` | Airoha RACE 电量，丢弃不变的控制通道快照 |
| ENDORFY Viro Wireless | 2.4G `3738:0072` | Airoha RACE 电量，丢弃不变的控制通道快照 |
| AKG N9 Hybrid | 2.4G `0ECB:20D9` | Airoha RACE 电量，丢弃不变的控制通道快照 |
| SteelSeries Arctis Nova 7 Gen 2 | 2.4G `1038:227E` | B0 状态查询与百分比 |
| SteelSeries Arctis Nova 7X | 2.4G `1038:2206`、2.4G `1038:22A4`、2.4G `1038:2258`、2.4G `1038:22A5` | B0 状态查询，按接收器编号读百分比或估算档位 |
| SteelSeries Arctis Nova 7P | 2.4G `1038:220A`、2.4G `1038:22A7` | B0 状态查询，按接收器编号读百分比或估算档位 |
| SteelSeries Arctis Nova 7 Diablo IV | 2.4G `1038:223A`、2.4G `1038:22A9` | B0 状态查询，按接收器编号读百分比或估算档位 |
| SteelSeries Arctis Nova 7 World of Warcraft | 2.4G `1038:227A` | B0 状态查询，按接收器编号读百分比或估算档位 |
| SteelSeries Arctis Nova 5 | 2.4G `1038:2232` | B0 状态查询及充电 |
| SteelSeries Arctis Nova 5X | 2.4G `1038:2253` | B0 状态查询及充电 |
| SteelSeries Arctis Nova 3X Wireless | 2.4G `1038:226D` | B0 状态查询及充电 |
| SteelSeries Arctis GameBuds X | 2.4G `1038:2317` | 读取在线耳塞最低电量 |

### 协议证据与限制

- 六款 VGN 鼠标保留两次电量查询，查询前后检查无线在线位。Cooler Master `2516:01B7` 与 Hitscan `3770:0300` 为共享接收器，本批接入可辨认具体型号的有线编号。[VGN 型号表](https://github.com/wushuai0802/myfinder-device-battery/blob/ffc9e429fb2fdf95e29ab294b6f51483a78da426/engine/providers/pulsar.py) · [Glorious 协议](https://github.com/HeyOkay/HaloBattery/blob/0a0fb7a2c324c8e8e3e044da44acb9f942bd4317/providers/glorious.py) · [Hitscan 报文](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/hitscan.rs)
- URX Core75 按完整产品字符串消歧，拒绝把 EVO75 识别为 URX。Razer 的 0–255 电量比例转换为百分比后显示 `≈`。Alienware 的公开报文样本对应 37%。[URX 固件](https://github.com/URX-keyboard/qmk_firmware/blob/fd1af64ccd362bcc485758cb950755e5618951f4/keyboards/urx/core75/keymaps/default/keymap.c#L167-L169) · [OpenRazer 键盘驱动](https://github.com/openrazer/openrazer/blob/master/driver/razerkbd_driver.c) · [Alienware 抓包记录](https://github.com/HeyOkay/HaloBattery/issues/287)
- JBL HIDV3 核对 Feature 请求、Input 应答和电量字段长度。Airoha RACE 按声明长度重组分片，旧快照不会当作当前电量。赛睿按接收器型号处理直接百分比、估算档位和耳塞状态。[JBL HIDV3](https://github.com/HeyOkay/HaloBattery/blob/0a0fb7a2c324c8e8e3e044da44acb9f942bd4317/providers/jbl_hidv3.py) · [Skullcandy 公开报文](https://github.com/HeyOkay/HaloBattery/issues/104) · [赛睿型号与布局](https://github.com/HeyOkay/HaloBattery/blob/0a0fb7a2c324c8e8e3e044da44acb9f942bd4317/providers/steelseries.py)

## 六十款鼠标键盘与耳机

本批各接入 20 款鼠标、键盘和耳机的只读电量通道。BlackShark V3、HECATE G5 Max 和 EPOS H3PRO Hybrid 补充 USB 通道。设备列表使用具体型号，接收器须提供有效应答才确认外设。下表全部通过 MouseDock 离线测试，待目标型号的 Windows 实机验证。

### 鼠标

| 型号 | 支持的通道和 VID:PID | 适配范围 |
| --- | --- | --- |
| VGN Dragonfly 3 Turbo | 2.4G `391D:1A20` | KC2 设备信息，电量 |
| VGN Dragonfly 3 Turbo+ | 2.4G `391D:1A21` | KC2 设备信息，电量 |
| VGN Dragonfly F1 V5 Turbo | 2.4G `391D:1A22` | KC2 设备信息，电量 |
| VGN Dragonfly F1 V5 Turbo+ | 2.4G `391D:1A23` | KC2 设备信息，电量 |
| VGN Dragonfly 3 MINI Turbo | 2.4G `391D:1A35` | KC2 设备信息，电量 |
| VGN Dragonfly 3 MINI Turbo+ | 2.4G `391D:1A36` | KC2 设备信息，电量 |
| VGN Dragonfly F1 V5 Air Turbo | 2.4G `391D:1A3B` | KC2 设备信息，电量 |
| VGN Dragonfly F1 V5 Air Turbo+ | 2.4G `391D:1A3C` | KC2 设备信息，电量 |
| VGN Dragonfly 3 RT+ | 2.4G `391D:1A3E` | KC2 设备信息，电量 |
| ATK A9 Air+ | 2.4G `373B:1279` | CompX 电量，查询前后检查无线在线位 |
| ATK X1 Ultimate | 2.4G `373B:1286` | CompX 电量，查询前后检查无线在线位 |
| ATK Dragonfly A9 NB Ultra | 2.4G `373B:11F4` | CompX 电量，查询前后检查无线在线位 |
| VGN UFO Ultra | 2.4G `3554:FB4B` | CompX 电量，查询前后检查无线在线位 |
| VGN Y2 Master | 2.4G `3554:FB52` | CompX 电量，查询前后检查无线在线位 |
| VGN Y2 Pro Max | 2.4G `3554:FB54` | CompX 电量，查询前后检查无线在线位 |
| VGN Dragonfly 3 MINI SE+ | 2.4G `391D:1039` | CompX 电量，查询前后检查无线在线位 |
| Corsair SABRE v2 PRO Ultralight Wireless | 2.4G `1B1C:2B2A` | CompX 电量，查询前后检查无线在线位 |
| Corsair SABRE v2 PRO MG Wireless | 2.4G `1B1C:2B34` | CompX 电量，查询前后检查无线在线位 |
| ENDORFY LIV Wireless | 2.4G `3738:00B0` | CompX 电量，查询前后检查无线在线位 |
| MPandaMouse 4K | 2.4G `3554:F5AC` | CompX 电量，查询前后检查无线在线位 |

### 键盘

| 型号 | 支持的通道和 VID:PID | 适配范围 |
| --- | --- | --- |
| Kafka108 | USB `320F:5055` | 按 USB 产品名区分，电量及可确认的充电状态 |
| VXE V75 Pro | USB `320F:5055` | 按 USB 产品名区分，电量及可确认的充电状态 |
| VGN VXE75 V2 | USB `320F:5055` | 按 USB 产品名区分，电量及可确认的充电状态 |
| Red Square Alumix TKL | 2.4G `342D:E411` | 报告 07，产品字符串须为 RSQ_20055_2.4G |
| Attack Shark X66 | 2.4G `0C45:FEFE` | Sonix 电量，按产品字符串区分接收器 |
| GANSS GS3075T | 2.4G `0C45:FEFE` | Sonix 电量、充电和满电，按产品字符串区分接收器 |
| Royal Kludge T98 | 2.4G `19F5:8F0B` | NuPhy IO 电量和充电 |
| Kokomi Keyboard 108 | USB `320F:5055` | 按 USB 产品名区分，电量及可确认的充电状态 |
| Acheron Keyboard 108 | USB `320F:5055` | 按 USB 产品名区分，电量及可确认的充电状态 |
| Acheron Keyboard 87 | USB `320F:5055` | 按 USB 产品名区分，电量及可确认的充电状态 |
| Shenhe Keyboard 108 | USB `320F:5055` | 按 USB 产品名区分，电量及可确认的充电状态 |
| Kafka87 | USB `320F:5055` | 按 USB 产品名区分，电量及可确认的充电状态 |
| NuPhy WH80 | USB `19F5:A011` | 设备以 10% 档位上报，显示 ≈，支持充电 |
| NuPhy Node 100 LP | USB `19F5:1037` | NuPhy IO 电量和充电 |
| Attack Shark X98 | USB `1A2C:A034` | Semico 电量，检查在线状态码 |
| AJAZZ AK820 Max Plus | USB `1A2C:A036` | Semico 电量，检查在线状态码 |
| WOBKEY Rainy75 V2 | 2.4G `36B0:3071`、USB `36B0:3075` | 电量、充电和满电 |
| ENDORFY Celeris 1800 | 2.4G `3738:00BB` | Evision 电量，充电状态待取证 |
| AJAZZ AK992 | 2.4G `320F:50C3` | Evision 电量及可确认的充电状态，匹配 2.4G Receiver |
| CHERRY XTRFY K63W Pro | 2.4G `046A:0144` | 先查无线在线标志，再读电量和充电 |

### 耳机

| 型号 | 支持的通道和 VID:PID | 适配范围 |
| --- | --- | --- |
| AULA G7 V2 | 2.4G `38A6:0025` | 电量、可确认的充电和满电 |
| AULA G7 Max | 2.4G `38A6:0027` | 电量、可确认的充电和满电 |
| AULA G7L | 2.4G `38A6:0029` | 电量、可确认的充电和满电 |
| XIBERIA K03S | 2.4G `36F9:F016` | 报告 55 电量，按 USB 产品名匹配 |
| Razer Barracuda X Chroma | 2.4G `1532:0574` | 电量和充电，校验 MediaTek 属性及 XOR |
| Razer BlackShark V3 | USB `1532:0579` | 新增 USB 电量，校验 MediaTek 命令及 XOR |
| Razer BlackShark V3 Pro for Xbox | 2.4G `1532:0A55` | Xbox 接收器，读取电量，每实例主动轮询间隔至少 60 秒 |
| HECATE G5 Max | USB `35BB:A211` | 新增 USB 电量和充电 |
| EPOS H3PRO Hybrid | USB `1395:0101` | 新增 USB 电量，校验 CRC |
| Logitech G533 | 2.4G `046D:0A66` | 按公开电压曲线估算电量，显示 ≈ |
| Corsair VIRTUOSO RGB Wireless XT | 2.4G `1B1C:0A64` | 核对配对耳机编号、电量、充电和满电 |
| Corsair VIRTUOSO RGB Wireless SE | 2.4G `1B1C:0A3E` | 核对配对耳机编号、电量、充电和满电 |
| Corsair VIRTUOSO RGB Wireless | 2.4G `1B1C:0A42` | 核对配对耳机编号、电量、充电和满电 |
| Corsair HS80 RGB Wireless | 2.4G `1B1C:0A6B` | 核对配对耳机编号、电量、充电和满电 |
| Corsair HS80 MAX Wireless | 2.4G `1B1C:0A97` | 核对配对耳机编号、电量、充电和满电 |
| Audeze Maxwell (Xbox) | 2.4G `3329:4B18` | 按接收器当前产品字符串和新电量分片确认在线 |
| Audeze Maxwell 2 | 2.4G `3329:4B29` | 按接收器当前产品字符串和新电量分片确认在线 |
| Audeze Maxwell 2 (Xbox) | 2.4G `3329:4B28` | 按接收器当前产品字符串和新电量分片确认在线 |
| ROG Strix Go 2.4 | 2.4G `0B05:18D6` | 按 Armoury Crate 电压档位估算，显示 ≈，读取充电 |
| ROG Strix Go 2.4 Electro Punk | 2.4G `0B05:194F` | 按 Armoury Crate 电压档位估算，显示 ≈，读取充电 |

### 协议证据与限制

- VGN KC2 只发送设备信息查询，并对目标 Input/Output 报告逐 ID 验证长度。蜻蜓 3 Turbo 的公开报文回放为 63%。其他鼠标使用 CompX 已知接口，前后都检查无线在线位。充电字段在本批鼠标上暂未知。[VGN KC2 协议记录](https://github.com/wushuai0802/myfinder-device-battery/blob/ffc9e429fb2fdf95e29ab294b6f51483a78da426/engine/providers/vgn_kc2.py) · [蜻蜓 3 Turbo 公开报文](https://github.com/wushuai0802/myfinder-device-battery/issues/856) · [CompX 型号与协议](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/compx.rs)
- `320F:5055`、`342D:E411` 与 `0C45:FEFE` 的键盘按具体产品字符串选择读取器。`19F5:2620` 与 `1A2C:8FFF` 缺少唯一型号证据，本批仅接入已确认的独立产品编号。Semico 在线状态码无法区分充电。[ATK HUB 有线型号表](https://github.com/wushuai0802/myfinder-device-battery/blob/ffc9e429fb2fdf95e29ab294b6f51483a78da426/engine/providers/vgn_keyboard_wired.py) · [HaloBattery 的 Alumix、X66、GANSS 记录](https://github.com/HeyOkay/HaloBattery/blob/main/docs/protocols.md) · [NuPhy IO 证据](https://github.com/wushuai0802/myfinder-device-battery/blob/ffc9e429fb2fdf95e29ab294b6f51483a78da426/engine/providers/nuphy_io.py)
- Corsair Bragi 当前查询接收器第一配对槽，须核对读电量前后的子设备编号一致。其他配对槽待取证。AULA `38A6:001A` 的型号存在重叠，保持待核验。Strix Go 的供电档位和 Logitech G533 的电压插值按 `≈` 显示。USB 插线本身不提供充电结论。[Corsair Bragi](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/corsair_bragi.rs) · [Strix Go](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/rog_strix_go.rs) · [G533](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/logitech_g533.rs) · [Maxwell 与 Maxwell 2 报文](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/audeze.rs)

## 第二批三十款鼠标键盘与耳机

本批表列 30 款设备和各自的 USB 产品编号。扫描先确认同一物理实例和所需报告，再执行只读电量查询。无线接收器单独插入或无有效回复时，保持外设未确认。未在表中列出的连接和充电状态留待对应型号取证。

### 鼠标

| 型号 | 2.4G VID:PID |
| --- | --- |
| HATOR Pulsar 3 Ultra | `379A:3901` |
| HATOR Pulsar 3 PRO | `379A:3904` |
| HATOR Quasar 3WL | `379A:0CF0` |
| DAREU CM610 MAX | `260D:1156` |
| DAREU AE6 V2 | `260D:1261` |
| DAREU A950 Wing | `260D:1154` |
| AJAZZ AJ179 V2 | `3554:F514` |
| GravaStar Mercury M1 Pro | `3554:F548` |
| Pwnage Symm 3 | `3662:2012` |
| VGN UFO Pro | `3554:FB4A` |

限定 `FF02:0002` 双向 17 字节报告 `08`。读数必须通过 CompX 校验和，并在查询前后确认无线在线。本批鼠标只接入电量，充电和 DPI 待对应型号验证。[上游 CompX 设备表](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/compx.rs)

### 键盘

| 型号 | 2.4G VID:PID | 协议 |
| --- | --- | --- |
| MonsGeek M1 V5 VIA | `342D:E4C2` | Sonix |
| MSI FORGE TKL W FRIEREN EDITION | `0DB0:0CA0` | Sonix |
| Essential75 | `36B0:30BD` | Sonix |
| Spade65 | `342D:E49F` | Sonix |
| CM81 Zeno | `FFFE:003D` | Sonix |
| ATK MAD60 | `373B:1053` | Sonix |
| Meletrix Zoom75 | `6D66:8888` | Sonix |
| JZM5 | `362D:D107` | Sonix |
| CHERRY MX 3.0S Wireless Pokémon Edition | `046A:01CF` | Cherry |
| Dark Project ALU87A Onionite | `342D:E411` | Gsky |

Sonix 和 Gsky 限定 `FF60:0061` 的 33 字节无编号报告，并要求两次有效非零电量。Dark Project Onionite 须同时匹配产品串 `ONIONITE87_2.4G`，排除使用同一个编号的 Red Square 等键盘。CHERRY 宝可梦版用 64 字节 Report `04`，外接电源位保留为充电未知。[Sonix 设备表](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/sonix.rs) · [Gsky 协议](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/gsky.rs) · [CHERRY 协议](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/cherry.rs)

### 耳机

| 型号 | VID:PID | 通道和读取范围 |
| --- | --- | --- |
| Logitech G PRO X 2 LIGHTSPEED | `046D:0AF7` | 2.4G，Centurion Report `51`，电量和充电 |
| Logitech G522 LIGHTSPEED | `046D:0B18` | 2.4G，Centurion `50 23`，电量和充电 |
| Logitech ASTRO A20 X | `046D:0B35` | 2.4G，MI_05，Centurion `50 23`，电量和充电 |
| ASTRO A50 Gen 4 | `9886:002C` | USB 基座的 PC 模式，电量和充电 |
| ASTRO A50 Gen 3 | `9886:0015` | USB 基座，电量和充电，当前仅覆盖表列编号 |
| Razer Kraken V4 | `1532:056C` | 2.4G，Report `02` 序号和 XOR 匹配，电量和充电 |
| Razer BlackShark V3 X HyperSpeed | `1532:057D` | 2.4G，MI_00，Report `07` Feature，电量和充电 |
| Razer Nari Essential | `1532:051E` | 2.4G，Feature `FF`，设备上报电量档位。充电时百分比未知 |
| Razer Barracuda 2.4 | `1532:053C` | 2.4G，PA 电量查询，每轮还原查询所用转发会话。充电未知 |
| DARKRIM SHADOW | `3654:6901` | 2.4G，RCSP 序号和 CRC 匹配，电量和充电 |

Centurion 仅接受当前查询所用的软件标识，跳过 G HUB 应答及接收器 ACK。ASTRO 基座须在读取前后确认耳机在线。DARKRIM 回放仅保留电量 TLV。Nari Essential 和 A50 Gen 3 目前以公开同族协议和型号资料为依据，其实际回包待目标硬件确认。[Centurion 公开实现及实机证据](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/logitech_prox2.rs) · [ASTRO 基座协议](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/astro_a50_gen4.rs) · [Razer 和 DARKRIM 证据索引](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/main/README.md)

## 三十款鼠标键盘与耳机

本批覆盖 30 个型号和 32 个 USB 产品编号。只读查询由正常设备扫描触发，每次限定到同一物理实例和唯一匹配的 HID 集合，安全模式跳过厂商查询。未获得有效应答的接收器不会单独显示为外设。当前状态为离线验证，MouseDock 实机验证待完成。

### 十款鼠标

| 型号 | 2.4G VID:PID | USB 有线 VID:PID | 读取范围 |
| --- | --- | --- | --- |
| Kysona M600 | `3554:F57C` | `3554:F57D` | 电量 |
| Dark Project Nexus | `3554:F53E` | — | 电量 |
| ARDOR GAMING Alpha | `3554:F539` | — | 电量 |
| AJAZZ AJ199 4K | `3554:F567` | — | 电量 |
| Lofree Hypace | `3554:FB16` | `3554:FB14` | 电量，2.4G 充电状态 |
| Kreo Anzu | `3554:FB5C` | — | 电量 |
| HATOR Quasar 3 PRO | `379A:3328` | — | 电量 |
| HATOR Quasar 3 Ultra | `379A:0CEC` | — | 电量 |
| HATOR Quasar 3 Ultima | `379A:3319` | — | 电量 |
| DAREU A950 PRO | `260D:1115` | — | 电量 |

鼠标走 CompX 的 `FF02:0002`、双向 17 字节 Report `08`，校验和为 `0x55`。2.4G 要求电量查询前后均有在线应答。Lofree Hypace 的充电位限定在已公开取证的 2.4G 通道。有线及其他鼠标的充电状态保留未知。这批鼠标的 DPI 设置待对应协议确认。见[上游 CompX 设备表](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/compx.rs)、[Lofree Hypace 实机反馈](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/1169)与 [DAREU A950 PRO 报文](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/1027)。

### 十款键盘

| 型号 | 2.4G VID:PID |
| --- | --- |
| Meletrix Zoom64 | `6D66:8572` |
| Lucky65 V2 | `342D:E407` |
| SKN Qinglong | `362D:D028` |
| W-SOFLE | `55D4:0664` |
| Vortex NS75 | `FFFE:0047` |
| REKT Hiro 60 | `373B:1193` |
| IO Custom 68 | `342D:EA80` |
| ATK A87 Pro | `373B:111F` |
| ATK A98 Pro | `373B:1151` |
| ATK YOGO 75 PRO | `373B:11FF` |

键盘走 Sonix 的 `FF60:0061` 33 字节无编号 HID 报告。接受两次有效、非零的 `20 01` 电量回复，充电状态保留未知。设备编号与协议来自公开设备表，其中这些型号的硬件读数仍待核验。见[上游 Sonix 设备表](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/sonix.rs)。

### 十款耳机

| 型号 | 2.4G VID:PID | 读取范围与证据 |
| --- | --- | --- |
| JBL Quantum 350 Wireless | `0ECB:206B` | 电量，MI_03 的 `0001:0000` |
| JBL Quantum 360 Wireless | `0ECB:2115` | 电量，MI_05 的 `0001:0000` |
| JBL Quantum 610 Wireless | `0ECB:205C` | 电量，MI_05 |
| JBL Quantum 810 Wireless | `0ECB:2069` | 电量，MI_05 有公开实机对照 |
| Fractal Scape | `36BC:0001` | 电量，`FF00:0001` 上的 `02 F1 21`。[Adjust Pro 协议记录](https://github.com/charlietran/scapectl) |
| Logitech G321 LIGHTSPEED | `046D:0B39` | 电量，`MI_03/COL_02`、`FF00:0212`，Feature `24` 发出查询，Input `27` 返回状态。[G321 Studio](https://github.com/gleyssonsc/g321-studio) |
| Logitech G325 LIGHTSPEED | `046D:0B21` | 电量和充电状态，`MI_03`、`FFA0:0001`，校验 `50 23` 电量应答。[G HUB 对照样本](https://github.com/Sapd/HeadsetControl/issues/581) |
| AULA A7 Pro | `38A6:0001` | 电量，`MI_00`、`FF90:0001`，仅产品串 `AULA-A7Pro`，排除复用编号的 A700。只在确认使用电池时标注未充电。[上游报告](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/headsets_55.rs) |
| Razer Nari | `1532:051C` | 设备上报的电量档位与充电状态，`MI_05`、`FF00:0001`，64 字节 Feature `FF`。[Synapse 抓包](https://github.com/Modzeleczek/RazerNariBatteryLevel) |
| Razer Barracuda X (2021) | `1532:0536` | 同族的电量档位和状态读取，`FF00:0001`，64 字节 Feature `FF`，该型号待实机验证。[上游型号及报文](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/razer_nari.rs) |

四款 JBL 先后读取 Feature `68 → 49 → 68`，两次连接状态均在线才接收电量。两款 Razer 仅接受新状态；充电帧不提供可确认的档位百分比，界面可显示充电状态并保持电量未知。耳机诊断回放保留命令和电量所需内容，G321 等应答中的配对地址和固件版本不写入回放。见 [JBL HIDV1 设备表](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/jbl_hidv1.rs)。

## 1.3.1 新增十款鼠标和十款键盘

这 20 款接入只读电量查询。每轮只打开同一物理 USB 实例内唯一匹配的 HID 集合，安全模式跳过查询。无线鼠标在电量查询前后都要通过链路检查。无线键盘须返回两次有效电量。没有有效回复时，接收器单独出现不会新增外设卡片。对有多型号复用证据的接收器，不用 VID/PID 单独推定鼠标型号。

### 鼠标

| 型号 | VID:PID | 通道 | 设备证据 |
| --- | --- | --- | --- |
| Akko Pulse01 | `3554:FB2A` | 2.4G | [公开电量测试](https://github.com/wushuai0802/myfinder-device-battery/issues/1419) |
| 玄派 玄熊猫 P1 | `3554:F5A2` | 2.4G | [公开电量与电压样本](https://github.com/wushuai0802/myfinder-device-battery/issues/1451) |
| 雷神 ML6 PRO | `3554:F54F` | 2.4G | [设备与描述符反馈](https://github.com/wushuai0802/myfinder-device-battery/issues/1234) |
| IROK HE3 | `3554:F5E1` | 2.4G | [原始设备反馈](https://github.com/wushuai0802/myfinder-device-battery/issues/2093) |
| Red Square Kiro | `3554:FB5A` | 2.4G | [设备描述符](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/153) |
| ARDOR GAMING Phantom Pro | `3554:F5C4` | 2.4G | [原版接收器描述符](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/181) |
| VGN Dragonfly 3 Master+ | `391D:1005` | USB 有线 | [USB 产品身份](https://github.com/wushuai0802/myfinder-device-battery/issues/1403) |
| Teevolution Terra Pro | `3554:F520` | 2.4G | [1K 接收器电量记录](https://github.com/HeyOkay/HaloBattery/issues/448) |
| Zenith Pro | `260D:1114` | 2.4G | [2.4G 电量记录](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/main/README.md) |
| ENDORFY LIV Plus Wireless | `3299:00A7` | 2.4G | [上游专用产品编号和协议](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/compx.rs) |

鼠标使用 `FF02:0002` 上双向各 17 字节的 Report `08`，并验证 `0x55` 校验和。有证据的型号另限定 `MI_01`。VGN Dragonfly 3 Master+ 本项仅适配 `391D:1005` 的有线连接。Zenith Pro 当前表仅含公开验证过的无线编号。其余连接方式、充电状态和本批鼠标的 DPI 均待对应设备取证。

### 键盘

| 型号 | 2.4G VID:PID | 读取协议 |
| --- | --- | --- |
| EPOMAKER P75 | `342D:E479` | Sonix |
| EPOMAKER TIDE 75 | `342D:E471` | Sonix |
| Redragon Arlokks K742B | `342D:E4BC` | Sonix |
| Royal Kludge R75 | `342D:E485` | Sonix |
| WEIKAV MAX102 | `342D:E537` | Sonix |
| MSI FORGE GK600 TKL WIRELESS | `0DB0:8A8F` | Sonix |
| CIDOO QK104 PRO | `36B0:3122` | Sonix |
| Lofree Flow2 | `388D:0003` | Sonix |
| CIDOO QK61 | `36B0:3035` | Sonix |
| CHERRY XTRFY MX 8.2 TKL Wireless XAGA | `046A:01C3` | Cherry |

Sonix 设备使用 `FF60:0061` 的 33 字节无编号报告，读 `20 01` 的非零电量回复。该命令不提供充电状态。CHERRY XAGA 使用 `FF1C:0092` 上的 64 字节 Report `04`。其外部电源位无法确认正在充电或已充满。见 [Sonix 设备表及硬件状态](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/main/README.md)和 [CHERRY 接收器协议表](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/cherry.rs)。

离线专项运行 `dotnet run --project tests/MouseDock.ProtocolTests -c Release -- --verify-peripheral-power`。公开资料包含部分型号的硬件读数。MouseDock 的离线测试与公开读数的证据范围各见上表，本项目实机验证仍待完成。

## 五款鼠标和五款键盘的电量读取

这批适配覆盖 10 个型号和 13 个 USB 产品编号。电量来自设备上报的百分比。每次查询限定在同一物理 USB 实例的唯一 HID 集合，按描述符核对报告号和长度。2.4G 鼠标在电量读取前后均须报告在线。接收器单独插入、设备休眠或回复无效时，本轮不给接收器创建外设卡片。

| 型号 | 2.4G VID:PID | USB 有线 VID:PID | 充电状态与证据 |
| --- | --- | --- | --- |
| Force One Phantom PRO | `3554:F5CC` | `3554:F5CA` | 电量和 CompX 充电位，参考[上游双通道适配](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/624) |
| VGN DragonFly F1 SE | `3554:FB50` | — | 电量和充电位，[公开实机充放电与休眠抓包](https://github.com/wushuai0802/myfinder-device-battery/issues/509) |
| VGN DragonFly F2 Ultra+ | `3554:FB49` | — | 仅电量，[型号与协议证据](https://github.com/wushuai0802/myfinder-device-battery/issues/1217) |
| GravaStar Mercury X | `3554:F575` | — | 仅电量，[设备描述符和上游反馈](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/170) |
| ARDOR GAMING Phantom Pro V2 | `3554:F52D` | — | 仅电量，[设备描述符](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/185) |
| CHERRY MX 3.0S Wireless | `046A:00EA` | `046A:00E3` | 电量及断开 USB 电源，[上游设备记录](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/main/README.md) |
| CHERRY XTRFY MX 8.3 TKL Wireless | `046A:01DB` | `046A:01DA` | 电量及断开 USB 电源，[有线抓包和接收器记录](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/1050) |
| EPOMAKER Galaxy100 | `342D:E489` | — | 仅电量，[上游 Sonix 设备表](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/sonix.rs) |
| NuPhy Air75 V2 | `19F5:3245` | — | 仅电量，[上游 Sonix 设备表](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/sonix.rs) |
| NuPhy Halo75 V2 | `19F5:32F5` | — | 仅电量，[上游 Sonix 设备表](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da506cb7bb12904d1a8e988191854e781ede/src/drivers/sonix.rs) |

- CompX 限定 `MI_01`、`FF02:0002` 和 17 字节 Report `08`，发送只读命令 `03` 和 `04`，校验回包和百分比。两款有充电证据的鼠标读取同一个电量字段，界面沿用通常的充电显示。100% 本身无法确认充电器仍连接。
- CHERRY 限定 `FF1C:0092` 的 64 字节 Report `04`，只做 `1A` 查询。无线零值和查询回显无效；接入 USB 时，当前回包无法区分充电中和充满。
- Sonix 限定 `FF60:0061` 的 33 字节无编号 HID 报告，Galaxy100 另限定 `MI_02`。只发 `20 01` 查询，回复零值视为本轮无有效读数；该命令只提供电量。
- 支持状态为离线测试通过，当前环境未连接目标设备。鼠标 DPI 设置及表外连接方式仍需对应型号与通道的协议证据。诊断回放仅保留命令、状态和电量等解析所需字段。可运行 `dotnet run --project tests/MouseDock.ProtocolTests -c Release -- --verify-ten-peripherals` 重跑离线专项，其中包含安全模式、同型号实例隔离、接收器离线、回显、无效长度、校验和、超时及脱敏回放。

## 瓦尔基里鼠标

覆盖原厂桌面驱动 Valkyrie VK 1.0.4.5 所列的五款鼠标，VID 均为 `374A`。无线电量读取前后均校验连接状态以及配对鼠标的型号编号。接收器单独插入、设备休眠或型号不符时，本轮没有鼠标在线读数。已确认在线的鼠标可以显示未知电量并使用 DPI 设置。

| 型号 | USB 有线 PID | 2.4G PID | 型号编号 |
| --- | --- | --- | --- |
| VK M2 | `A304` | `A305` | `09000000000D` |
| VK M2 PRO | `A307` | `A308` | `090000000003` |
| VK M3 | `A312` | `A313` | `09000000001E` |
| VK M3 PRO | `A315` | `A316` | `090000000022` |
| VK M5 PRO | `A324` | `A325`、`A327` | `09000000005D` |

- 读取器只从同一 USB 父实例的唯一 `FF00/0001` 或 `FF06/0001`、64 字节 Feature `03` 集合发起查询。有效电量回复的字节 6 低七位为百分比，高位为充电中。无效回复或尚不能确认语义的未充电 0% 显示未知。
- `A308` 固件 v111 的 2.4G 电量和充电位已用公开 Windows 实机样本回放。其余产品编号、全部 USB 有线读数及五款 DPI 写入仍待 MouseDock 实机复测。范围限表内 USB 通道。`A328`、`A329` 和蓝牙使用其他通道。
- [原厂驱动](https://www.valkyrie.com.cn/) · [VK M2 PRO 实机报文](https://github.com/wushuai0802/myfinder-device-battery/pull/1440) · [DPI 帧与验证](MOUSE-DPI.md#瓦尔基里-vk-m2-m2-pro-m3-m3-pro-m5-pro)

## 瓦尔基里第二批鼠标

VID 均为 `374A`。VK M5 PRO 新版沿用产品名称，USB 和接收器编号与前一批的旧版不同。

| 型号 | USB PID | 2.4G PID | 鼠标内部编号 | DPI 可设置范围 |
| --- | --- | --- | --- | --- |
| VK M1 PRO | `A301` | `A302` | `090000000009` | 50–26000，确认高档传感器模式时 50–42000 |
| VK M5 Lite | `A318` | `A319` | 3090 | 50–24000 |
| VK M5 | `A321` | `A322` | 2914 | 50–26000 |
| VK M5 PRO 新版 | `A328` | `A329` | 3395、3572 | 50–42000 |
| VK M5 EVO | `A333` | `A334` | 3855 | 50–42000 |
| VK M5 Super | `A336` | `A337` | 3857 | 50–42000 |
| VK M5 MAX | `A339` | `A340` | 4099 | 1–65000 |
| VK M4 | `A345` | `A346` | 4155 | 50–42000 |
| VK M5 Ultra | `A351` | `A352` | 4118 | 50–65000 |
| VK M7 PRO | `A354` | `A355` | 3941 | 50–65000 |

VK M1 PRO 沿用原厂桌面驱动的 Feature `03` 电量帧，百分比和充电位同时读取，充电中的百分比取同一帧的低七位。`A301`／`A302` 待实机验证。[原厂下载](https://www.valkyrie.com.cn/) · [VK M1 PRO 规格](https://www.my-valkyrie.com/products/valkyrie-m1-pro-gaming-mouse)

**VK M5 Super 的证据范围（2026-12-18）**。反馈报告仅证实 A337 的 2.4G 接口形态，没有电量应答。对照[官网桌面版 3.2.13](https://dl.valkyrie.com.cn/) 和 [VK HUB 网页驱动](https://vkhub.valkyrie.com.cn/js/index.1c4fc354.js)，两者的 `___dongleCheck24GStatusByF7` 均取去掉报告号后的 `[2]`（Windows 缓冲区 `[3]`）。`[1]` 属于键盘。要求 `[6]=2/3`、`[4]=0`、非 RF Boot 和前后相同的 3857 身份。接收器首次等候超时允许一次 500 ms 唤醒补查。USB 构造时的 100 和配置中的 `chargingSwitch` 均不作为实测值。A336 在同一 USB 实例确有标准 Feature 时才读 Battery Strength 或 [RelativeStateOfCharge 85:64](https://www.usb.org/sites/default/files/pdcv10.pdf)，Charging 85:44 必须来自同报告同链接集合。不跨接收器和 USB 复制读数。未实测鼠标是否提供这些字段。

九个 VK HUB 硬件版本使用同一 USB 父实例下的唯一 `MI_02/FFFF:0002` 65 字节 Feature `00` 集合。先读鼠标本体的内部编号，接收器的 `F7` 状态仅在该鼠标在线时提供实际百分比。读取前后身份须一致。充电状态及充电中百分比的专用字段待取证。有线状态中原厂界面使用的固定 100% 不进入应用；若同一已确认鼠标提供标准 HID 电量字段，应用取该字段。此路径目前采用离线验证，未覆盖蓝牙、替换接收器或充电仓备用电池。[原厂 VK HUB](https://vkhub.valkyrie.com.cn/) · [容源公开实现](https://github.com/Xunflash/valkyrie-driver-linux/tree/d2eb61ad52c698b2ff7ceb9f4c1100698c6e0d2c) · [DPI 验证](MOUSE-DPI.md#瓦尔基里-vk-hub-鼠标)

## 瓦尔基里 VK M2 1K 与 VK M3 单色版

| 型号 | 鼠标实时型号 | USB 有线 | 2.4G |
| --- | --- | --- | --- |
| VK M2 1K | `M183` | `248A:5C2E`、`248A:5D2E`、`248A:5E2E` | `248A:5C2F`、`249A:5C2F` |
| VK M3 黑白单色版 | `E023` | `248A:5C2E`、`248A:5D2E`、`248A:5E2E` | `249A:5C2F` |

原厂配置列出的产品编号只用于筛选通道。读取限定在同一物理 USB 实例的唯一 `MI_02`，要求双向 33 字节无编号报告。两轮 `10` 应答须校验通过并具有相同的在线鼠标型号。去掉 Windows 的报告 ID 后，索引 12 是状态，值 `1` 表示充电中。索引 13 是设备报告的百分比，充电中沿用该读数。通用接收器单独插入或鼠标离线时不生成鼠标卡片。其他共用编号的设备须通过它们自身的识别逻辑。

离线测试通过。`M183` 和 `E023` 样本依据原厂字段构造，两款均待实机验证。当前范围覆盖表内通道。 [原厂驱动](https://www.valkyrie.com.cn/) · [DPI 与协议证据](MOUSE-DPI.md#瓦尔基里-vk-m2-1k-与-vk-m3-单色版)

## Arbiter Studio Akitsu 三款鼠标

| 型号 | USB 有线 | 原装 8K 接收器 | DPI |
| --- | --- | --- | --- |
| Akitsu 3395（知雨 3395） | 373E:0009 | 373E:000A | 50–26,000，50 步进，最多五档 |
| Akitsu 3950（知雨 3950） | 373E:0038 | 373E:0039 | 50–30,000，50 步进，最多五档 |
| Akitsu Medium 3950 | 373E:0066 | 373E:0067 | 50–30,000，50 步进，最多五档 |

三款在有线和 2.4G 通道均接入百分比、已确认的充电状态、DPI 档位读取、切换与编辑。查询在物理 USB 实例的唯一 FFFF:0000、65 字节 Feature 00 集合上进行。读取电量或 DPI 前后都检查鼠标自身 PID。接收器返回的 0% 可能是离线占位，本轮显示未知。有线 0% 在设备身份和应答均有效时可显示。遇到缺少鼠标型号字段的旧固件时，本轮无法确认身份。

编辑 DPI 只改所选档位，切档单独修改激活档位，均重新读取完整档位表确认。按 Windows 实例保留同型号的多只鼠标。若有线与接收器同时返回同型号，仍需共同的实例证据才能合并。

MouseDock 离线回归覆盖六个产品编号。Medium 3950 的公开有线和无线样本来自实机，另有改值回读记录。3395 与 3950 使用官方 Web HUB 的设备表与共用 DPI 请求，三款仍待 MouseDock Windows 实机验证。 [官方设备表](https://webapp.arbiterstudio.com/Config/env-models.json) · [官方 Web HUB](https://webapp.arbiterstudio.com/) · [Medium 公开实机记录](https://github.com/OpenMouse-Project/mouse-protocol/blob/7b3b6579d557b912c2c70e6e2217491784c7b1c5/docs/vancer-akitsu.md)

## 2.4G

Sprime PM1 先接入 `1915:AC1C` 接收器。只读取本实例唯一匹配的 `FFA0/0001` 集合，使用 HID Feature Report `05`。命令 `22` 在电量查询前后确认同一配对型号（`AC11`、`AC12` 或 `AC13`），命令 `15` 的 Windows 报文第 9–12 字节分别给出百分比、充电、充满和在线状态，索引含报告 ID，从 0 开始。离线或应答无效时本轮电量未知。其他接收器和有线通道待核验。依据 [Sprime 官方设备列表](https://sprime.pro/assets/index-1cf1415d.js)、[官方状态查询](https://sprime.pro/assets/customization-e7cb74d8.js)、[官方宏报文布局](https://sprime.pro/assets/macro-48bacb48.js)及 [BatteryHub 的 2.4G 实机记录](https://github.com/maoleng/Wireless-Device-Battery-Monitor/blob/22e3e8528f8415e656d4ef7830213a7c4ec0b594/README.md)。MouseDock 已通过 29 条离线断言，待 Windows 实机复测。

2026-11-15：[SCYROX V6/V8 旧代 8K 接收器](SCYROX-V6-V8-LEGACY.md) `3554:F5F7` 的精确报告布局新增独立只读查询与脱敏回放，离线测试通过，待目标机器实测；不能与 V12 `395A` 协议或有线通道混用。

2026-11-15：[G89 / V9 Pro / VT3 MAX](G89-V9PRO-VT3MAX.md) 的当前报告布局已完成离线验证，均待实机电量验证；VT3 MAX 仅新增 `24AE:1417`、V9 Pro 新增只读通知例外，不能据此宣称全固件支持。

| 设备 | VID:PID | 识别 | 电量 | 备注 |
|---|---|---|---|---|
| MCHOSE A7 Ultra | `5253:1020` | ✅ 实机报告确认 | ✅ 反馈者实机通过 | 精确集合 Feature `11/F9`；见 [复测记录](A7-ULTRA-M2-V5-HE.md) |
| MCHOSE A7 V3 Pro | `3837:1018`（2.4G）/ `3837:4031`（有线） | ✅ 精确产品名及实测描述符 | ✅ 本机 2.4G 96%、有线 97% 充电中 | 实测本体与接收器的 `0900` 回复均报 `4026`，限定型号、接口和连接字段后兼容；见 [实测记录](MCHOSE-MODERN-SCOPED.md) |
| MonsGeek M2 V5 HE | `3151:5038` | ✅ 实机报告与用户型号 | ✅ 反馈者实机通过 | F7 合格读数标为待刷新，充电状态未知；见 [复测记录](A7-ULTRA-M2-V5-HE.md) |
| MCHOSE A7 V3 | `3837:1018` / `3837:1014` | ✅ 报告确认 | ⚠️ 已实现，待实机验证 | 本实例MHUB4D/0900已启用；19款精确配置、双响应身份与校验检查，仍待实机；见[当前边界](MCHOSE-MODERN-SCOPED.md) |
| MCHOSE A7 V2 Ultra+ | `3837:100B` | ✅ 需产品名 | ✅ 实机 85% | Legacy Feature `11/F9`，型号 `4021`，65 字节 `FF01/0001`；官方 10 档显示 90%；见 [适配记录](MCHOSE-A7-V2-ULTRA-PLUS.md)；2026-11-08 复核：官网网页驱动不含该帧，待 asar 复核 |
| MCHOSE A7 V2 Pro | `3837:100A` | ✅ 需产品名 | ✅ 本机 83% | 同一条 Legacy `11/F9`，型号 `4018` 与接收器 PID 绑定；鼠标集合 MI_00 常被 RealTek 驱动独占（Win32=5），分类按 PID 归鼠标、通道 2.4G |
| 兰族 LAMZU Paro Aurora | `37B0:000D`（1K）、`37B0:000E`（8K）、`37B0:0007`（USB） | 无线读取前后均须确认配对鼠标为 `37B0:0007` | 离线测试通过，待 Windows 实机验证 | 本实例必须有唯一匹配的 65 字节 Feature `00` 厂商集合。状态 `83` 读取充电及百分比，配对查询 `8B` 校验厂商和产品编号。电量 0 表示本轮无可靠读数。通用接收器 `0001`／`0003` 单独待核验。见 [Aurora 官方设备表](https://lamzu.net/Config/env-models.json)、[Aurora 官方驱动](https://lamzu.net/static/js/index-ByCqgqBi.js)和 [Paro 协议记录](https://github.com/OpenMouse-Project/mouse-protocol/pull/172)。 |
| ROG 夜魔 X（Omni 接收器 0B05:1ACE） | `0B05:1ACE`，配对型号 `1B7A`（游侠2 RX 98）/ `1C25`（夜魔 X） | ✅ 配对表型号 | ✅ 本机 50%（1C25） | MI_02 col01 发 `01/A0/00` 读配对表，col02 发 `02/12/01` 取 `[6]` 百分比；`1C25` 依据 ASUS AZOTH-X 官方插件设备表（设备 ID 7205），未知型号或已知型号出现两次以上不读 |
| 前行者 EWEADN X23 SE | `A8A4:2255` 有线 / `A8A5:2255` 2.4G，产品串 `EWEADN X23SE` | ✅ 需产品名 | ⚠️ 已实现，待实机验证 | FREQ SDK `0x30` 查询，`FF01/0010`；方案 `dual`（64/64 F0 布局先只读 `0x52` 一代信息查询），报告编号从 HID 描述符读，应答 `AA/F0 30` 标记后 `+8` 电量、`+9` 充电；同号还挂着名龙星球等别家，产品名不匹配一律不读 |
| MCHOSE G7 / G7 Pro | `3837:1014`/`1018`（2.4G）/ `A8A4:2255`（有线） | ✅ 完整产品名与精确集合 | ⚠️ 专用路径已启用，待实机 | FF01/0010原生65/65集合，两次有效响应，实例隔离；不扩展到G7 MAX，见[MCHOSE说明](MCHOSE-G7-V9PRO.md) |
| MCHOSE V9 Pro | Windows音频端点名称；USB共享`291D:385D`不单独确认型号 | ✅ 原始音频名称 | ❌ 按用户选择关闭 | 仅音量、麦克风静音；支持扬声器类型的完整V9 Pro端点名，不强认共享S9/G9 |
| 狼蛛 AULA SC580 | `089D:062F` + FF02/0000 33/33 | ✅ 两次实时 M137 身份 | ✅ 独立 Identify | 本轮实机两次应答 82%、未充电；公共 ID 不直接命名为 SC580，休眠字段不作为新电量；2026-11-08 复核：官方 MS.ini `Protocol=3`/`089D:062F`/`Identify=4d,31,33,37` 与代码一致 |
| AULA 其它接收器 | `3554:FA09` | ✅ | ⚠️ 待验证 | 同系列协议，多数可用 |
| 狼蛛 AULA F99 | `3554:FA09` 2.4G / `258A:010C` 有线 | ✅ 仅能按产品名 | ❌ 2.4G 读不到 | 520 字节 Feature 已由 OemDrv.exe `FUN_00491210` 证实（`09 chk 09 01 01 seq len`，reply[8] 电量）；但实机 2.4G 接收器 3554:FA09 的 HID 集合最大 Feature 只有 8 字节，没有 520 字节集合；有线 258A:010C 待实机 |
| 狼蛛 AULA SC630 Pro | 精确产品串 `AULA-SC630Pro Gaming Mouse` | ✅ 需匹配专用集合 | ⚠️ 已启用，待实机验证 | FF01/0001，41 字节 Feature 6，命令 `81` + seq，`[10]&0x7F` 电量、bit7 充电；两次有效响应，拒绝错误非零 seq，兼容零回显并记录诊断；连接模式不猜 |
| VGN Neon75 Air | `391D:2A05` | ✅ | ✅ F7 状态查询 | 本机 2.4G 已读到 82%、100% 和 99%，连续两帧确认休眠时调暗上次读数。充电精度待测。见 [协议说明](VGN-NEON75-AIR.md) |
| WOB Rainy 75 | `320F:5055` 有线 / `320F:5088` 2.4G | ✅ 明确名称确认型号；泛称保留原名 | ⚠️ 专用路径启用，待实机 | FF1C/0092 64/64/0；两次有效电量；[8]百分比、[9]==1充电，响应校验和不要求回显20；共享电量响应不确认型号，见[说明](ATK-ZERO-RAINY75.md) |
| ATK V75X | `320F:5088` 2.4G / `320F:5055` 有线 | ✅ 需产品名 | ⚠️ 已实现，待实机验证 | FF1C/0092，`04 lo hi 1A`；应答 `[8]` 电量、`[9]==2` 充电；与 Rainy/VGN 共用号 |
| ATK ZERO | `373B:1154` 有线 / `373B:1155`、`124F` 接收器 | ✅ 接收器两次身份确认 | ⚠️ 专用路径启用，待实机 | FF05/0001 64/64/0 report08；两次0x89 CID/MID=1/1后两次电量，充电独立，未就绪帧跳过；11D8参考COMPX路径保持 |
| ATK U2 Ultra（公开样本） | `373B:111A`，共享 2.4G 8K 接收器 | 同一 USB 实例的 MI_01 `FF02:0002`，双向 Report `08`，各 17 字节；配对 CID/MID 决定型号 | 离线验证，待 MouseDock 实机验证 | 链路与身份在电量查询前后必须一致。未在线、型号未收录或接收器单独插入时仅保留接口诊断。ATK HUB 定义只读身份命令 `10`，公开 Windows 实机记录提供在线 `03` 与放电 30%、充电 50% 的电量 `04` 响应。[实机线程](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/1040) · [公开实现](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/1041) |
| HyperX Pulsefire Saga Pro | `03F0:06BF` 2.4G 接收器 | 唯一 `FF00:0001` 集合，Output `50` 与 Input `51`，两次 `51 02` 应答 | 离线验证，待 MouseDock 实机验证 | 公开 Windows 实测在 NGENUITY 对照为 7%，插线时充电标志有效。只接入此原装接收器，无有效应答时等待下一轮。充电错误或状态未知时保留百分比。 [HyperX 官方型号](https://supportcenter.hyperx.com/categories/pulsefire-saga-pro/68d68c75330ea216dfab76ec?page=1) · [公开 Windows 实机记录](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/553) |
| 北通鲲鹏70 | `20BC:5130` 2.4G XInput 接收器 | MI_01/COL_01 `00FF:0003`，64 字节双向 Report `02`，两次 `15` 应答 | 离线验证，待 MouseDock 实机验证 | 已复算公开的 90%、95% 实机样本。Windows 以同一 VID/PID 枚举时由专用路由去重。零值、充电、其他连接方式以及各固件上的实际去重待实测。[北通官方型号](https://www.beitongglobal.com/products/beitong-kunpeng-70ai-intelligente-steuerung-flaggschiff-spielecontroller) · [实机报告](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/212) |
| IO Aurora | `3554:FB08` 原装 2.4G 接收器，`3554:FB09` 有线 | 产品串分别为 `IO Aurora Receiver` 与 `IO Aurora`，MI_01 `FF02:0002`，17 字节双向 Report `08` | 离线验证，待 MouseDock 实机验证 | 两次 `04` 电量应答后显示百分比。充电与满充来自报文，状态 3 保留百分比并将充电标为未知。两种连接按各自物理实例管理。当前适配要求实时 Input，应答仅在 Feature 中的固件待验证。[设备实测](https://github.com/HeyOkay/HaloBattery/issues/493) · [协议与通道](https://github.com/HeyOkay/HaloBattery/blob/main/docs/protocols.md#io-aurora) |
| MSI VERSA 300 ELITE WIRELESS | `0DB0:9E22` 2.4G 接收器 | MI_01 `FF0D:00B0`，65 字节无编号双向报告，两次 `0F 20` 应答 | 离线验证，待 MouseDock 实机验证 | 每个接收器实例独立跟踪。零值留空，充电状态待实机核验。[MSI 官方型号](https://www.msi.com/Gaming-Gear/VERSA-300-ELITE-WIRELESS) · [公开实机验证记录](https://github.com/maoleng/Wireless-Device-Battery-Monitor#tested-on-real-hardware) |
| MSI CLUTCH GM31 LIGHTWEIGHT WIRELESS | `0DB0:0D3C` 2.4G 接收器 | MI_01 `FF00:0001`，65 字节无编号双向报告，两次 `0F 20` 应答 | 离线验证，待 MouseDock 实机验证 | 公开实机的 86% 与 MSI Center 一致。百分比与充电标志共用字节 14，未充电且零值时视为无实时电量。仅覆盖 2.4G，待实机核对充电切换和休眠唤醒。[MSI 官方型号](https://www.msi.com/Gaming-Gear/CLUTCH-GM31-LIGHTWEIGHT-WIRELESS/Overview) · [公开实机样本](https://github.com/maoleng/Wireless-Device-Battery-Monitor/blob/main/src/drivers/msi.cpp#L448-L473) |
| Attack Shark R11 Ultra | `3554:FB44` 2.4G 8K 接收器 | 唯一 `FF02:0002` 集合，17 字节双向 Report `08`，两次实测类型 5 与 CID/MID `7C:03` | 离线验证，待 MouseDock 实机验证 | 电量查询前后复核无线链路和型号。多个物理接收器各自隔离。握手没有可用的鼠标序列号，同一接收器重新配对另一只同型号鼠标时无法区分。充电、休眠唤醒与重插待实际复测。[实机身份](https://github.com/imAmachine/attackshark-linux-driver/blob/master/docs/PROTOCOL.md) · [Windows 电量布局](https://github.com/pixelinterest/AS-R11Ultra-Battery-Tray/blob/master/protocol.md) |
| FNATIC BOLT | `2F0E:0203` 2.4G 接收器 | MI_01 `00FF:0001`，双向 65 字节无编号报告，两个有效 `0C` 应答 | 离线验证，待 MouseDock 实机验证 | 两次只读查询取最新百分比。因零值可能为查询回显，暂在有效范围内显示 1–100%。`2F0E:0204` 有线曾误报 100%，充电状态待实测。[Fnatic 官方说明](https://help.fnatic.com/support/solutions/articles/77000526559-bolt-firmware-update-guide) · [公开抓包适配](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/48/files) |
| Dark Project ME5 Pro | `3554:F5BC` 2.4G 8K 接收器 | MI_01 `FF02:0002`，17 字节双向 Report `08`，无线在线且配对 CID/MID 为 `6B:02` | 离线验证，待 MouseDock 实机验证 | 在同一接收器上、读取前后分别复核配对身份和在线状态。同款有线 `FB2D` 与 1K `F5B9` 是独立通道。本机完整事务与充电状态待实测。[Windows 电量报文](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/703/files) · [配对型号实测](https://github.com/a-simeshin/compx-pair/blob/master/docs/protocol.md#verified-on-hardware) |
| VXE R1 SE+ | `373B:1085` 2.4G | 实时配对型号确认 | 离线测试通过，待实机验证 | COMPX `FF02/0002`、17 字节输入输出、Report `08`。在同一接收器上读取前后校验配对身份，解码电量与充电状态。见 [PR #61](https://github.com/late-autumn-gif/mousedock/pull/61)。 |
| 瓦尔基里 VK M3 Lite | `249A:5C2F`、MI_02、实时 `M220` | 协议实现 | 离线测试通过，2.4G 待实机验证 | 官方 VK M3 Series 1.0.0.5 的 config.xml 区分 M220 与 E023；GetDeviceInfo 发出 33 字节命令 10，去掉报告编号后 [12] 为充电状态、[13] 为百分比。接受两轮同型号、在线、校验和有效的响应。公开 USB 握手样本见 [ValKey 协议测试](https://github.com/yangyiLTS/valkey-mouse-macos/blob/23ed3ab23ad1542b41291debbcfa6071becc6af1/Tests/ValkyrieMouseCoreTests/ValkyrieProtocolTests.swift)。 |
| 英菲克 IN9 | `248A`/`249A`: `5C2E`/`5D2E`/`5E2E`/`5C2F` | ✅ 需型号串 | ⚠️ 已实现，待实机验证 | 老驱动 `10 00` 32 字节；型号 `M909`/`M910`/`IN90`/`M900`，电量 `[13]`、充电 `[12]` |
| 狼蛛 F75 | `3554:FA09`，产品串 `2.4G Wireless Receiver` | ✅ 需精确产品串 | ⚠️ 已接入，待本机确认 | FF02/0002 20/20，帧 `13 <cmd>`、`[19]=sum([0..18])`；命令 5 身份 `0300000000CD`、74 电量 `[5]`；充电状态未确认。官方驱动界面 `ShowPower=0`，走的是固件通道；协议来自用户构建 `F75Protocol` 反编译 |
| VGN 蜻蜓 F1 MOBA | `3554:F503`，产品串 `VGN Mouse 2.4G Receiver` | ✅ 需精确产品串 | ✅ 用户构建验证过 | FF02/0002 17/17，帧 `08 <cmd>`、`[16]=0x55-sum([0..15])`；命令 1 取 CID/MID（`2,5`/`2,6`/`2,33` 判 MOBA）、3 在线、4 电量、3 复核配对地址；协议来自用户构建 `VgnF1Protocol` 反编译 |
| 凌豹 M9 Pro | `093A:522C`，FF00/0001 Feature 64 | ✅ 路由固定 | ⚠️ 已接入，待实机 | RealTek 系 `0x11 0x06`（21 字节 Feature），回包剥两字节命令头、逐字节取反后读 `batteryLevel`/`chargeStatus`；依据迈从官方网页驱动 `mouseDeviceReadParser`，只放行这一个号段 |
| 罗技 HID++ 通用接收器 | `046D` 非 GPW 型号（如 `C53F` G304） | ✅ 品牌 | ⚠️ 已启用，待实机 | HID++ `0x1000`/`0x1001`；此前被 `IsKnown` 挡死，2026-11-08 修好并放行；GPW 初代仍走专用路径 |
| 狼蛛 SC580 / 黑爵 AJ 系接收器 | `248A:5B2F` + 产品串 `Wireless-Receiver` | ✅ 官方 GetInfo 身份 | ⚠️ 已接入，待实机 | 33 字节 Feature、report id 12、帧 `12 01 20 00 seq`；身份 `[8..11]`、电量 `[18]`；M137=狼蛛 SC580、M139=AJ139 Pro、M620=AJ159、M184=AJ179；依据 PR #8 的 AJAZZ Driver (X) 1.0.5.3 反汇编，见 [复核矩阵](VERIFICATION-20260808.md) |
| 雷柏 VT7 | `24AE:4613` 有线 / `24AE:1413` 2.4G | ✅ | ⚠️ 已实现，待实机验证 | 纯被动 Report 07。2.4G 的 MI_01 FF00/0002 使用 19/19/0，收两份新报文。报告只证实接口门禁失败，尚无真实电量帧 |
| 雷柏 VT9 PRO | `24AE:185A` 1K 2.4G 接收器 | GameDev 型号表 + 同一物理接收器的 MI_01 `FF00:0002`、7/7/0、Input `BB` | 离线验证，待 MouseDock 实机验证 | 对照 21%、37%、100% 实机帧。仅监听 3.5 秒内的有效 `BB B0` 上报。充电状态由已验证的 01／02 上报区分。0% 与有线待验证。详见[型号与报文证据](RAPOO-VT9-PRO-1K.md)。 |
| 雷柏 VT9 PRO | `24AE:1601` 和 `24AE:1211` 4K 接收器 | MI_01 `FF00:0002`、7/7/0，Input `BB`。按 PID 分别校验帧标记 `43`、`51` | 公开采样离线验证，待 MouseDock 实机 | `1601` 样本与官方软件的 85% 值一致。`1211` 抓包中 MI_01 的 0x84 IN 端点有 17 条 38% 状态帧，间隔多为 3.189 秒。官方界面数字与关闭驱动后的表现待核对。两款的充电状态待采样。 [实机记录与抓包](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/11) |
| 雷柏 VT3 V2 | `24AE:1462` 2.4G 接收器 | MI_01 `FF00:0002`，19 字节 Input `07`，帧内鼠标 PID `4662` | 公开采样离线验证，待 MouseDock 实机 | 样本覆盖电池供电 100%。充电状态待采样。 [Windows 状态报文](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/890) |
| 雷柏 VT3 PRO V2 | `24AE:14A5` 2.4G 接收器 | MI_01 `FF00:0002`，19 字节 Input `07`，帧内鼠标 PID `46A5` | 公开采样离线验证，待 MouseDock 实机 | 电池供电 84%、充电 85% 及插线 100% 均有公开实机报文。100% 时按设备上报显示充电。 [Windows 状态报文](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/1146/files) |
| 雷柏 VT3SE | `24AE:189F` 2.4G 接收器 | HID 接口匹配及读数确认 | 已实现，待 MouseDock 实机验证 | 通过同一 USB 实例的 MI_02 `FF02:0001` 触发电量查询，在 MI_01 `FF01:0001` 接收 `06 56` 状态帧。电量为设备上报百分比，充电状态未知。协议证据来自 Windows 实机对照与官方软件通信记录。[设备贡献者记录](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/804) |
| 雷柏 V700DIY-75 | `24AE:1907` 2.4G 接收器 | 产品串 `Rapoo 2.4G Wireless Device`，MI_02 `FF00:0002` | 已实现，待 MouseDock 实机验证 | 只读监听 24 字节 `BD 01` 通知。偏移 7 为电源状态，偏移 8 为设备上报的 1–100% 电量。监听至多 5.5 秒，0% 与未识别状态仍待样本确认。[设备贡献者的实机记录](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/1016) |
| 雷柏 VT3S V2 | `24AE:1464` 2.4G 接收器 | MI_01 `FF00:0002`，状态帧中的鼠标 PID `4664` | 已实现，待 MouseDock 实机验证 | 只监听 19 字节 Input `07`。要求无线在线位有效、状态字节为已观察到的 1，读取偏移 8 的 1–100%。充电与有线模式待实机采样。[80% 实机状态帧](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/647) · [公开适配验证](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/1037) |
| 罗技 GPW（G Pro Wireless 初代） | `046D:C088` 直接USB / 无线型号 `4079`；2.4G 经 `046D:C539` | ✅ 已接入，须确认身份 | ⚠️ 专用路径已启用，待实机 | 实时完整名称或两次0x0003型号身份，严格20字节HID++事务与实例隔离；0x1001大端电压的两次有效响应按已有GPW模型估算，充电平台不唯一时未知；2026-11-08 复核：代码放电表与官方 `battery.xml` 707 样本首尾一致。详见 [适配边界](ORIGINAL-GPW.md) |
| 英菲克 IN9 Pro | `1D57:FA60` / `FA65`；`248A`、`249A`: `5C2E`/`5D2E`/`5E2E`/`5C2F` | ✅ | ⚠️ 待验证 | 接收器主动上报 `[机型][40\|41][状态][电量]`；见 [协议逆向](inphic-protocol.md) |
| 英菲克 IN9 Pro 蓝牙 | BLE 服务 `6e3bb679-…` 特征 `FEE4` | ✅ | ⚠️ 待验证 | GATT 电池服务读不到时才订阅；UUID 无官方出处 |
| 维咖 WEIKAV | `0C45`: `880C`/`80D3`/`8802`/`800E`/`FEF9`/`FEFA`；`342D`: 14 组 | ✅ 需产品名 | ⚠️ 待验证 | DriveAll `GET_DEVICE_INFO`，`AA 10`，电量在 reply[26] |

通用 4K／8K 接收器的轮询率和 HID 集合数量不足以确认外设。只有通用接收器名称且缺少型号和专用路由时，接口仅供诊断。精确排除用户报告的 HM Lab 扩展坞切换 HID `C019:0401`。详见 [设备识别审计](SUPPORT-AUDIT-20261106.md)。

## USB 耳机

Corsair 仅在本接收器唯一的 `MI_03 FFC5:0001` 集合上发送 `C9 64` 状态查询。断连报告不提供新电量。百分比按设备上报显示，VOID 充电时读数可能偏高。HS70 两款的状态 `04` 只显示电量，充电状态待实机确认。[Linux 驱动](https://github.com/torvalds/linux/blob/292ac9b693fa0ccb541abb54c60a8507507ce364/drivers/hid/hid-corsair-void.c) · [HeadsetControl](https://github.com/Sapd/HeadsetControl/blob/4303f5744de9cbeaee87c5ba85e8f37968865b5a/lib/devices/corsair_void_rich.hpp)

| 设备 | VID:PID | 识别 | 电量 | 备注 |
|---|---|---|---|---|
| Logitech ASTRO A50 X | `046D:0B0B` USB 基座 | MI_08 `FF32:0074`，64 字节双向 Report `02`，两次有效电量应答 | 离线验证，待 MouseDock 实机验证 | 与 A50 Gen 5 按基座编号区分。读取百分比和在座/充电标志，基座单独存在时等待实时耳机应答。[Logitech 官方型号](https://www.logitechg.com/en-us/shop/p/a50-x-astro-wireless-headset) · [实机接口清单](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/105) · [协议实现](https://github.com/symNistaken/TaskbarVitals/blob/main/src/drivers/astro.cpp#L1116-L1184) |
| Logitech ASTRO A50 Gen 5 | `046D:0B1C` USB 基座 | MI_08 `FF32:0074`，64 字节双向 Report `02`，两次有效电量应答 | 离线验证，待 MouseDock 实机验证 | 读取耳机百分比及在座/充电标志。未在基座上且报零时等待新数据。仅覆盖此基座在 Windows 上的 USB 通道，休眠、唤醒和重插待复测。[Logitech 官方规格](https://support.logi.com/hc/en-001/articles/23905995438231-Specification-Logitech-G-A50) · [公开实机验证](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/174) |
| Sony INZONE H9 II（WH-G910N） | `054C:0FA8` 原装 2.4G 接收器 | MI_05 `FF04:0001`，64 字节双向 Report `02`，两次序号匹配的在线回复 | 离线验证，待 MouseDock 实机验证 | 显示精确型号。接收器单独插入、无回复或回复电量字段 `FF` 时等待有效应答。充电、休眠唤醒与重插待实机核对。[Sony 官方型号](https://www.sony.com/electronics/support/headphones-gaming-headphones/wh-g910n) · [Windows 实机样本](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/797) |
| iKF V11 Pro 自研驱动版／V11 Pro 2.0（Pro⁺） | `38B1:3411`／`38B1:3419` | 2.4G，无线连接状态与实时型号分别校验 | 离线测试通过，待实机验证 | 同一 USB 接收器的唯一 `FF00/0001` 集合，64 字节 Output `02`、Input `03`。读取 LinkCodec 电量属性 `0C`，拒绝 0 占位及错误身份。充电状态未知。见 [iKF 自研驱动](https://www.ikeepfun.com/h-col-126.html)、[官方型号表](https://app.ikeepfun.com/app/pcGameProduct/list)及 [Pro⁺ 接收器实测描述符](https://github.com/wushuai0802/myfinder-device-battery/issues/1219)。 |
| HyperX 飓风与其他 Cloud 无线耳机 | [型号与接收器编号](#hyperx-cloud-无线耳机) | 原装接收器的专用电量集合 | 十款离线通过，待 MouseDock 实机验证 | 读取真实百分比，部分型号支持充电或充满状态。 |
| Alienware、Audeze、FIFINE、JBL、联想五款耳机 | [型号与接收器编号](#五款品牌无线耳机) | USB 接收器的专用电量集合 | 五款离线通过，待 MouseDock 实机验证 | 五款均可读取设备百分比，Alienware 与 FIFINE 另外解析已确认的充电状态。 |
| Corsair VOID RGB Wireless | `1B1C:0A2B` | 2.4G 接收器与在线报告 | ⚠️ 待实机验证 | 电量、充电、充满 |
| Corsair VOID PRO RGB Wireless | `1B1C:0A14` | 2.4G 接收器与在线报告 | ⚠️ 待实机验证 | 电量、充电、充满 |
| Corsair VOID RGB ELITE Wireless | `1B1C:0A51` / `0A55` | 2.4G 接收器与在线报告 | ⚠️ 待实机验证 | 电量、充电、充满 |
| Corsair HS70 Wireless | `1B1C:0A38` | 2.4G 接收器与在线报告 | ⚠️ 待实机验证 | 电量与已确认的充电状态 |
| Corsair HS70 PRO Wireless | `1B1C:0A4F` | 2.4G 接收器与在线报告 | ⚠️ 待实机验证 | 电量与已确认的充电状态 |
| 竹林鸟玄武及共享USB音频设备 | `4C4A:4155` 不确认品牌 | 系统音频原名 | ❌ 按用户选择关闭 | 删除公共编号的无条件品牌命名，不把其他人的耳机改名为竹林鸟 |
| 赛睿 Arctis 7+ | `1038:220E` 2.4G | 专用接收器 | 五档换算，待实机验证 | 以约 0%、25%、50%、75%、100% 显示。 |
| 赛睿 Arctis Nova 3P Wireless | `1038:2269` 2.4G | 专用接收器 | 百分比，待实机验证 | 须有在线状态和有效百分比。 |
| 赛睿 Arctis Nova 7 | `1038:2202`／`1038:22A1` 2.4G | 分固件编号 | 五档／百分比，待实机验证 | `2202` 显示档位换算，`22A1` 显示设备百分比。充电码 `02` 暂保留为未知。 |
| 赛睿 Arctis Nova Pro Omni | `1038:2290` GameHub | 专用基站 | 百分比，待实机验证 | 读取无线在线耳机的主电池。 |
| 赛睿 Arctis GameBuds | `1038:230A` 2.4G | 专用接收器 | 百分比，待实机验证 | 显示在线耳塞中的较低读数。充电盒电量与耳塞充电状态待核验。 |

赛睿五款使用接收器同一 USB 实例的唯一 MI_03、`FFC0/0001` 集合，每轮仅发一条 `B0` 状态查询。Omni 用报告 `01`，其余用无编号报告 `00`。离线或报文无效时本轮电量未知。协议依据 [HeadsetControl 设备实现](https://github.com/Sapd/HeadsetControl/tree/4303f5744de9cbeaee87c5ba85e8f37968865b5a/lib/devices)、[Nova 7 的 USB 抓包](https://aarol.dev/posts/arctis-hid/)、[Omni 的 Windows 实机记录](https://github.com/Sapd/HeadsetControl/pull/584)和 [Arctis Sound Manager 设备描述](https://github.com/loteran/Arctis-Sound-Manager/tree/main/src/arctis_sound_manager/devices)。

耳机音频功能包括端点名称、播放音量与麦克风静音。音频操作使用实际选中的 Windows 端点，关联证据不足时可手动选择麦克风。V11 Pro 和下列 HyperX 设备从各自的专用 HID 通道读取 2.4G 电量。

### HyperX Cloud 无线耳机

| 型号 | 2.4G 接收器 | 本次改动 | 电量与充电 |
| --- | --- | --- | --- |
| Cloud III Wireless（飓风 III） | 03F0:05B7 / 0C9D / 0FCC | 补强 | 报告 66 百分比。Output 通道另查 8A 充电状态。 |
| Cloud III S Wireless（飓风 III S） | 03F0:02CC / 06BE | 复核原有路由 | 保留 MI_03 的 01C0:0001 集合与 0C 查询，校验真实应答并回放电量及已知充电状态。 |
| Cloud II Wireless（HP 版） | 03F0:018B / 0696 | 扩充接收器 | 报告 06 百分比与充电状态。 |
| Cloud II Core Wireless | 03F0:069F / 0995 | 补强 | 报告 66 百分比。Output 通道另查充电状态，Feature 专用通道读取电量。 |
| Cloud Alpha Wireless | 03F0:098D | 新增 | 报告 21 先查连接，再读百分比与充电状态。 |
| Cloud Alpha 2 Wireless | 03F0:08BE | 修正 | 底座控制集合先确认无线耳机在线，以 51 02 回复的状态字节区分放电、充电、充满和未知。 |
| Cloud Stinger 2 Wireless | 03F0:0D93 | 新增 | 报告 06 先查连接，再读百分比、充电或充满状态。 |
| Cloud Stinger 3 Wireless | 03F0:01C6（PC）/ 03C6（PlayStation）/ 0DC5（Xbox） | 新增 | 报告 0C 读取在线百分比。同一轮收到明确的 0D 充电事件才显示充电状态。 |
| Cloud MIX 2 | 03F0:0FAE | 新增 | MI_03/COL_06 读取在线百分比，充电状态保留未知。 |
| Cloud Flight 2（Xbox） | 03F0:0CC1 | 新增 | 专用接收器先查连接，再读百分比、充电或充满状态。 |

仅在同一物理 USB 实例上匹配唯一控制集合。接收器无有效应答、明确报告离线或安全模式跳过查询时，本轮不生成已确认的耳机电量。表中未列出的接收器、直连、蓝牙与共享接收器没有接入这批私有协议。Cloud Flight 2 标准接收器 03F0:0AC1 有独立的被动上报证据，当前仍走 Windows 音频端点。全部十款通过离线测试，MouseDock 实机充放电和固件差异仍需验证。

协议依据和公开实测可见 [HyperBatteryMonitor Windows 设备实现](https://github.com/davidsantanaalves/HyperBatteryMonitor/tree/9571f6b/Devices) · [HeadsetControl 设备实现](https://github.com/Sapd/HeadsetControl/tree/4303f57/lib/devices) · [Stinger 3 PlayStation 电量实机记录](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/313) · [Flight 2 标准版被动上报](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/1014)。

### 五款品牌无线耳机

| 型号 | USB 接收器与 HID 集合 | 电量与充电 |
| --- | --- | --- |
| Alienware AW920H | 413C:A515，MI_05 FF13:0001，62 字节 Output 06 / Input 07 | 读取电量和充电。校验状态命令及 XOR，低电状态读取对应电量字段，过滤无应答占位。 [公开 Windows 实机记录](https://github.com/gonjitti/wireless-device-battery-monitor) · [协议与报文](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da5/src/drivers/alienware.rs) |
| Audeze Maxwell（首代 PC/PS 版） | 3329:4B19，FF13:0001，62 字节 Output 06 / Input 07 | 读取电量，充电未知。仅允许产品串为 Audeze Maxwell HID 的在线接收器，校验同轮查询确认和电量结果。USB-C 有线与 Xbox 版未纳入。 [Windows 实测](https://github.com/Sapd/HeadsetControl/issues/460) · [在线产品串与旧值行为](https://github.com/HeyOkay/HaloBattery/blob/main/docs/protocols.md#audeze-maxwell) |
| FIFINE HT6 Wireless | 3142:00C3，FF90:0001，64 字节双向 Report 55 | 读取电量及可确认的充电状态，过滤关机报告、无线断连和请求回显。公开实测涵盖接收器固件 1.8、耳机固件 4.2。 [实机记录](https://github.com/th0rrrn/fifine-ht6-linux) · [状态帧证据](https://github.com/Sapd/HeadsetControl/pull/628) |
| JBL Quantum 800 | 0ECB:203E，MI_05 FF00:0001，64 字节 Feature 68 / 49 | 只读 Feature。读取电量前后核对连接状态，充电未知。 [实机协议记录](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/7f78da5/src/drivers/jbl_quantum800.rs) |
| Lenovo Wireless VoIP Headset | 17EF:A07D，MI_03 FF07:0222，61 字节 Feature 24 / Input 27 | 按联想 USB 蓝牙音频接收器读取电量，状态错误时拒绝读数，充电未知。 [联想适配器规格](https://support.lenovo.com/ao/en/accessories/acc500327-lenovo-wireless-voip-headset-teams-overview-and-service-parts) · [状态协议](https://github.com/Sapd/HeadsetControl/blob/4303f57/lib/devices/lenovo_wireless_voip.hpp) |

上述五款按物理 USB 实例匹配唯一控制集合。连接证据和有效电量都具备时才确认耳机。诊断仅保留本轮状态查询及解析所需的字段。直接蓝牙接口和 USB 音频端点继续走系统识别。

## 蓝牙
| 设备 | 识别 | 电量 | 备注 |
|---|---|---|---|
| BLE 鼠标/键盘（含 AULA-SC580 蓝牙模式） | ✅ | ✅ GATT `0x180F` | 实测 43% |
| 经典蓝牙耳机（A2DP/HFP） | ✅ | — | 见下 |
| ROSE Ceramics U | ✅ 报告确认 | ⚠️ 待实机验证 | 优先读取 Windows 系统电量属性；未确认该耳机的私有协议 |

### 蓝牙耳机边界

本表中的蓝牙耳机主要使用 Windows 音频名称与控制。各机型的 2.4G USB 接收器电量支持见上表。旧报告中的系统电量属性或协议尝试不作为当前耳机电量支持承诺。

## 有线

`4C4A:4155` 为共享USB音频编号，不再按该编号命名为竹林鸟玄武。名称来自实际Windows音频端点，电量功能关闭。

| 情况 | 识别 | 电量 |
|---|---|---|
| USB 有线键鼠 | ✅ 通道显示「有线」 | — 标准 HID 无电量上报 |

有线设备若厂商在私有 HID 集合里提供电量，可以按厂商协议接入（同 AULA 的方式）。



