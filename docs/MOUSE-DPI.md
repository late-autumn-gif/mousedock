# 主面板 DPI 验证记录

主面板的鼠标行显示当前硬件 DPI。设备支持写入时，点击 DPI 可选择已有档位或设备允许的 DPI。修改后需回读确认。数值未知时显示 `DPI —`，设备明确上报档位编号时可同时显示档位。

半宽小卡片只呈现当前 DPI 值徽标，指针停留 0.5 秒后提示完整设备名和当前值。点击徽标后，在其下方一竖列列出设备支持的 DPI 数值（例如 400、800、1600、3200），只显示纯数字，没有边框、底色或重复当前值；点击数值即切换并回读确认。未知、只读或安全模式不会开放写入。

## 瓦尔基里 VK M2 M2 PRO M3 M3 PRO M5 PRO

从设备卡片打开「DPI 设置」。窗口读出硬件当前档与档位表，支持切换已有档位。点击「保存并切到此档」会修改选中档位的 DPI 并启用该档。USB 和 2.4G 产品编号见[支持设备](SUPPORTED-DEVICES.md#瓦尔基里鼠标)。

Feature `03` 的配置块使用 `0A–0F / 4F / 40–45` 查询，每块校验成功状态、类型和探针回显，按顺序取十字节。档位表支持一到八个档。DPI 使用小端码，常规值按 `(code + 1) × 50` 解码。M2 PRO、M3 PRO、M5 PRO 只有在传感器标记为 `02` 时才开放 42000 DPI，超过 30000 的数值使用原值编码。常规模式开放 50–26000 DPI，编辑步进 50。

改值或切档前重新读取配置。`50 / 3A` 写帧沿用所选档的 RGB。只发送一次设置，然后回读活动档、所有启用的档值和颜色。写后不一致时报告未确认。2.4G 在读表前后均确认鼠标在线且型号编号匹配。

原厂 `DeviceDriver.exe` SHA-256 为 `040663E7F10722C55AB5B3198D13A834C67355D180E4A5D8492C97675DAB29D2`。读表构造位于 `0x410620`，档位数、数值及颜色分别在 `0x410A49`、`0x411349` 和 `0x411D71` 开始解析，单档写入位于 `0x417DFB`。离线使用按这些字段构造的档位页验证，真实固件应答及保存效果待实机复测。[原厂驱动](https://www.valkyrie.com.cn/) · [开源 Legacy64 交叉参考](https://github.com/IoriMaboroshi/vkdriver-winui3-unofficial/blob/8692126e158186928320110b69d4661dfd1821c8/VkDriver.Core/Protocols/RongYuanProtocol.cs)

## 瓦尔基里 VK HUB 鼠标

VK M1 PRO `A301`／`A302` 使用上一节的 Feature `03` 方案。其余九个版本使用 65 字节 Feature `00`。具体产品编号、鼠标内部编号和范围见[第二批鼠标清单](SUPPORTED-DEVICES.md#瓦尔基里第二批鼠标)。

按 `8F` 确认内部编号，`9F` 读取当前配置，`90` 读取该配置的活动档位、档数、X/Y 及 RGB。无线经在线 `F7` 状态、`F6/05` 鼠标通道选择和 `FC` 应答读取。Windows 缓冲区第一字节是报告 ID，它后面的 64 字节才是原厂帧。鼠标命令在原厂帧字节 7 填写校验值。

卡片直接点击已有档位切换。底层保存档值时保持活动档。`10` 原厂档位写入保留另行保存的 RGB 和其他档位。活动配置、型号或档位数据变化时取消写入。配置读回应答需要匹配命令和配置编号，保存后回读并核对档位、双轴及颜色。全黑颜色表只能读取，原厂未开放该配置的写入。

已核对 [VK HUB 主文件](https://vkhub.valkyrie.com.cn/js/index.1c4fc354.js)、[鼠标档位解析](https://vkhub.valkyrie.com.cn/js/7249fa02.js)和[桌面驱动 3.2.13 下载页](https://dl.valkyrie.com.cn/)。M5 Super 内部编号 3857，最多六档。常规扫描在电量身份核验后读当前配置、档位表、配置和身份。失败时保留先前已通过两次身份核验的电量，卡片不创建默认档。再次点开列表时独立重读。MouseDock 的 USB 和接收器设置以合成应答验证，待实机复测。

## 瓦尔基里 VK M2 1K 与 VK M3 单色版

`M183` 和 `E023` 的 `MI_02` 控制接口与 VK M3 Lite 共用 `10` 身份页、`13` 档位页和 `03 00 01 25` 写档位。写入前重读完整档位配置并确认原型号、固件字段、传感器及连接未变。保存指定档位保留当前档，切档保留 X/Y 值。写入后检查所有启用档位和保留槽。

- `M183` 针对已核对的 `11/05/04/10/12/35` 传感器路径设置范围。旧版驱动的 `11` 高区读写编码不一致，当前开放至 11800 DPI。
- `E023` 依据在线传感器选择编码，`95`、`96` 最高分别为 26000、38000 DPI，`19` 最高 30000 DPI。未知传感器不开放设置。
- `Valkyrie VK M2.exe` 1.0.0.6 SHA-256 为 `985CB3077566C6BAD9D7F7D560F1BB5E1BEDEF8CAC3C97A0EA1CE842C33BCAD0`，型号及电量页在 `0x449468`／`0x431ABE`，档位读取和写入分别在 `0x430D2B`／`0x4336F4`，DPI 编码和解码从 `0x41DB20`／`0x41DC50` 开始。
- `VK M3 Series.exe` 1.0.0.5 SHA-256 为 `4EFBF149DCA16EBE2B6177C2726286A5DB328AC67AD874BE0D57D9C87D9EFD3B`，电量调用在 `0x4322C1`，档位读写分别在 `0x432494`／`0x435014`，DPI 编码和解码从 `0x41DC70`／`0x41DE00` 开始。

上述两款用合成回复验证，真实固件的双向收发和保存效果待实机。 [原厂下载](https://www.valkyrie.com.cn/) · [同协议 M220 实机样本](https://github.com/yeiloo/valkey-mouse-macos/blob/3e34243e34dc722eebf72ced760dc2694a515df7/Tests/ValkyrieMouseCoreTests/ValkyrieProtocolTests.swift)

## 狼蛛 SC580 2.4G

从主面板的「DPI 设置」或设备右键菜单的「DPI 调节」打开窗口。接收器 `089D:062F` 需要同一物理实例唯一的 `FF02/0000` 集合，输入和输出均为 33 字节、报告 ID 0。通过 `0x30` 核对在线的 `M137`、固件和传感器。SC580 与 SC580X 共用 `M137`，该标记可以排除共享接收器上的 M230 和 M138，无法细分 SC580 与 SC580X。

用 `0x13` 读取活动档和历史实机样本中的连续单字节档位表，校验帧长、状态和负载累加和。3311（身份响应传感器字节 `0x11`）在档位表完整时支持切档和编辑。50–10000 DPI 按 50 递增，10100–12000 DPI 按 100 递增。修改时重新读取档位，核对两端身份，按官方驱动 `03 00 01 1B` 格式发送 27 字节负载。负载包含活动档和档数、六组小端 X/Y 槽及保留位。官方型号配置关闭独立轴，Y 槽为零。一次写入后回读身份和整张档位表，核对活动档及每个档值。未确认写入结果时，窗口提示重新读取。

3315 的身份响应传感器字节为 `0x15`。整张档位表都能确认时，可读取、切换和编辑 250–10000 DPI（步进 50）及 10100–15500 DPI（步进 100）。保存前后核对同一在线身份和整张表。不完整档位、保留区非零、校验失败或传感器变化均中止操作。设备卡片的 3315 DPI 也需要同一身份和校验通过。

官方 3315 配置覆盖 50–16000 DPI，默认第六档是 16000。`0x13` 的官方调用仅使用活动档索引，没能确认它如何返回超过一字节的档位码。15600–16000 的写入码为 `0x0100–0x0104`；单字节 `0x00–0x04` 可能是低档或截断值，不能用来重写整张表。如果窗口提示档值无法确认，可先在官方驱动将所有档位调至 250–15500 DPI，例如把默认第六档改为 15000，再回到 MouseDock 重新读取。若固件返回另一种表布局，仍需实际 `0x13` 响应确认，优先比较 200、15500、15600 和 16000 四个档值。

本轮使用合成应答验证，目标硬件实际收发、修改后保存及掉电保持待实机。`248A:5B2F` 公版 Feature 接收器、有线和蓝牙的 DPI 设置继续待取证。

帧构建可核对两版官方 `CBMouse.exe`。3311 版本 SHA-256 为 `987E339C7FE1333F96C4AF95CD3CD5A53B3032966D24FA83FD20D0146C894EDF`，写 DPI 调用在 `0x459E5D`。3315 版本 SHA-256 为 `E5E8BC06DBE53970F136E81B0B438D31F7CBF730AD179925EDCEC7993621D487`。传感器映射位于 `0x4175C0`，读档位调用位于 `0x458600`，写 DPI 调用位于 `0x45A1ED`，帧构建位于 `0x458A50`。档值换算取自两版随包的 `MS.ini`。 [狼蛛官方驱动](https://www.aulacn.com/index/index/search.html?keyword=%E7%8B%BC%E8%9B%9B) · [SC580 开源协议记录](https://github.com/Crucialjun/omarchy-aula-SC580/blob/main/PROTOCOL.md)

## 雷蛇 Viper Ultimate

无线接收器 `1532:007B` 和有线 `1532:007A` 使用系统鼠标集合上的 91 字节 HID Feature 报文。充电状态读取失败时保留有效电量。定期扫描同步当前 DPI，原生 DPI 窗口可以读取档位、修改档位数值和切换档位。写入保存至鼠标当前配置文件，随后回读确认。安全模式下跳过设备查询。

附件记录报告无线接收器曾读到 81% 电量、1200 DPI 和 5 个档位，并验证了修改档位、切换和恢复原值。本次合并使用合成报文做回归，有线连接待实机复测。休眠无应答时，移动鼠标后可重新读取。

## 雷蛇当前 DPI

根据 OpenMouse 的逐型号实机记录，下列 USB 产品使用 `0x1F` 事务号和 7 字节参数。查询 `04/85` 读取存储区 1 的当前 X/Y，`04/05` 将两轴同时设为输入值。写入前重读当前值，写入后独立回读两轴。DPI 窗口显示当前值，并提供 50 DPI 步进的数值编辑。

| 型号 | 有线 | 原装接收器 | 编辑范围 |
| --- | --- | --- | --- |
| Viper V2 Pro | `1532:00A5` | `1532:00A6` | 100–30000 |
| Naga V2 Pro | `1532:00A7` | `1532:00A8` | 100–30000 |
| DeathAdder V3 Pro | `1532:00B6` | `1532:00B7` | 100–30000 |
| Viper V3 HyperSpeed | — | `1532:00B8` | 100–30000 |
| Viper V3 Pro | `1532:00C0` | `1532:00C1` | 100–35000 |

Windows 侧使用同一物理实例唯一的 `MI_00`、`0001/0002` 鼠标集合，Feature 91 报告 ID 0。安全模式下停用。通用 HyperPolling 接收器及 Mouse Dock Pro 底座的配对型号需单独确认。档位表写入和本应用的 Windows 实机测试待验证。 [OpenMouse 雷蛇硬件记录](https://github.com/OpenMouse-Project/mouse-protocol/blob/main/docs/razer-testing.md) · [逐产品协议参数](https://github.com/OpenMouse-Project/mouse-protocol/blob/main/src/razer/devices.ts)

### 十款雷蛇鼠标的当前 DPI

下列十款共 17 个产品 ID。VID 均为 `1532`，设置步进为 50 DPI。每条路径只使用同一物理实例的唯一 `MI_00`、`0001/0002` 鼠标集合。Windows Feature 长度需为 91 字节，Input 非空且无 Output。只能修改当前 X/Y DPI，界面关闭切档。蓝牙、通用 HyperPolling 接收器、Mouse Dock Pro、其它产品编号及没有匹配接口的固件仍保留未知状态。

| 型号 | 有线 PID | 原装 2.4G PID | 调整范围 |
| --- | --- | --- | --- |
| DeathAdder V2 Pro | `007C` | `007D` | 100–20000 |
| Basilisk Ultimate | `0086` | `0088` | 100–20000 |
| Naga Pro | `008F` | `0090` | 100–20000 |
| Orochi V2 | — | `0094` | 100–18000 |
| Basilisk V3 Pro | `00AA` | `00AB` | 100–30000 |
| Cobra Pro | `00AF` | `00B0` | 100–30000 |
| Naga V2 HyperSpeed | — | `00B4` | 100–30000 |
| Basilisk V3 X HyperSpeed | — | `00B9` | 100–18000 |
| DeathAdder V3 HyperSpeed | `00C4` | `00C5` | 100–26000 |
| Basilisk V3 Pro 35K | `00CC` | `00CD` | 100–35000 |

- OpenRazer 在 USB 鼠标接口读取 `04/85`，请求长度字段为 7，存储参数 `00`。本轮采用同一参数读取大端 X/Y，先检查事务号、状态、长度、命令和异或校验和。DeathAdder V2 Pro 两个 PID 的事务号为 `3F`，其余为 `1F`。 [OpenRazer 型号和事务](https://github.com/openrazer/openrazer/blob/482fa7d66c7d63c295b2ebcf591aa799ba86eddf/driver/razermouse_driver.c) · [OpenRazer 报文构造](https://github.com/openrazer/openrazer/blob/482fa7d66c7d63c295b2ebcf591aa799ba86eddf/driver/razerchromacommon.c)
- 写入 `04/05` 前重读当前两轴，读数与窗口快照一致才提交。九款依据 OpenRazer 实际发送的字节使用存储参数 `01`；Orochi V2 采用独立实现使用的 `00`，每次发送后等待 400 毫秒再取应答。写后均重新读取并核对两个轴。修改当前值的持久性待硬件复测。 [Orochi V2 协议与时序](https://github.com/sanicxt/orochi-monitor/tree/51709dc82611de37f7bb9b34fd1c5265a2a453a8)
- DeathAdder V3 HyperSpeed 按厂商 26000 上限校验，Basilisk V3 Pro 和 35K 分别限至 30000 和 35000。Basilisk V3 Pro 的 Windows 公共资料证实其鼠标集合具有可用的 Feature 通道。 [DeathAdder V3 HyperSpeed 规格](https://www.razer.com/gaming-mice/razer-deathadder-v3-hyperspeed) · [Basilisk V3 Pro 系列规格](https://www.razer.com/gaming-mice/razer-basilisk-v3-pro-35k) · [Windows 通道观察](https://github.com/kev-landry/basilisk-configurator/blob/main/docs/protocol.md#transport)

使用合成链路通过 17 个 PID 的路由、范围、改值和回读检查。也覆盖同型号实例隔离、错误集合、错误事务号、超时和边界。新增设备的 MouseDock Windows 实机读写仍待验证。

### 补充五款雷蛇鼠标（1.3.0）

| 型号 | 有线 PID | 原装 2.4G PID | 调整范围 |
| --- | --- | --- | --- |
| Mamba Wireless（RZ01-0271） | `0073` | `0072` | 100–16000 |
| Pro Click Mini | — | `009A` | 100–12000 |
| Viper Mini Signature Edition | `009E` | `009F` | 100–30000 |
| Cobra HyperSpeed | `00DA` | `00DB` | 100–26000 |
| Viper V3 Pro SE | `00DE` | `00DF` | 100–35000 |

五款共 9 个 USB 产品 ID，VID 均为 `1532`。复用同物理实例唯一的 `MI_00`、`0001/0002` 和 91 字节 Feature 通道。以 `04/85`、存储参数 `00` 读取当前双轴。以 `04/05`、存储参数 `01` 修改当前两轴，设置步进 50 DPI。Mamba Wireless 使用事务号 `3F`，其余使用 `1F`。提交前重新读取并比对快照，随后回读两轴。范围上限来自对应厂商规格。 [OpenRazer 的 VID/PID 定义](https://github.com/openrazer/openrazer/blob/482fa7d66c7d63c295b2ebcf591aa799ba86eddf/driver/razermouse_driver.h) · [OpenRazer 的读写命令](https://github.com/openrazer/openrazer/blob/482fa7d66c7d63c295b2ebcf591aa799ba86eddf/driver/razermouse_driver.c) · [报文构造](https://github.com/openrazer/openrazer/blob/482fa7d66c7d63c295b2ebcf591aa799ba86eddf/driver/razerchromacommon.c)

OpenMouse 记录了 Viper V3 Pro SE 原装接收器在 `0001/0002` 集合返回 1600 DPI。九条 MouseDock 路径使用合成应答测试，仍待对应 Windows 设备验证描述符、唤醒、实际写入和重启后的设置。档位表、蓝牙、共享 HyperPolling 接收器和充电底座不开放。 [SE 原装接收器公开记录](https://github.com/OpenMouse-Project/mouse-protocol/blob/7b3b6579d557b912c2c70e6e2217491784c7b1c5/docs/razer-testing.md#what-a-0x00df-capture-settled-firmware-mouse-10-stock-hyperspeed-receiver)

厂商规格：[Mamba Wireless](https://dl.razerzone.com/master-guides/RazerSynapse3/MAMBAWIRELESS-00000115-en.pdf) · [Pro Click Mini](https://www.razer.com/br-pt/productivity/razer-pro-click-mini/5580657700) · [Viper Mini Signature Edition](https://www.razer.com/newsroom/product-news/razer-unveils-the-viper-mini-signature-edition-a-magnesium-alloy-gaming-masterpiece) · [Cobra HyperSpeed](https://www.razer.com/newsroom/product-news/razer-introduces-cobra-hyperspeed-lightweight-precision-for-next-gen-gaming) · [Viper V3 Pro SE](https://mysupport.razer.com/app/answers/detail/a_id/20579/kw/synapse%20configurator)

### 雷蛇 Viper Mini 与 Cobra

Viper Mini `1532:008A` 与 Cobra `1532:00A3` 都走有线 `MI_00` 的 `0001/0002` 鼠标集合，使用带报告 ID 共 91 字节的 Feature 报文。DPI 命令的事务号为 `FF`，读取 `04/85` 传 `00`，设置 `04/05` 传 `01`。MouseDock 提供 100–8500 DPI、50 DPI 步进，设置前复核当前值，设置后回读两轴。OpenMouse 已在两款鼠标上验证协议。MouseDock 使用合成链路通过回归，实际 Windows 描述符和读写待实机。 [公开实机记录](https://github.com/OpenMouse-Project/mouse-protocol/blob/main/docs/razer-testing.md#viper-mini-verified-on-hardware) · [Razer Cobra 规格](https://www.razer.com/gaming-mice/razer-cobra?page=tech-specs)

### 雷蛇 Viper V4 Pro

有线 `1532:00E5` 和原装 HyperSpeed 接收器 `1532:00E6` 使用同一物理实例内唯一的 `MI_03`、`000C/0001` 集合和 91 字节 Feature 报告 0。固件 1.1.1.0 的公开 Synapse 抓包确认 `04/86` 返回固定 80 字节载荷，读取的记录从 1 编号。设置 `04/06` 只发送当前档数对应的完整表，按从 0 起算的记录编号和从 1 起算的活动档编码。使用 100–50000 的整数 DPI，切档保持各档的 X/Y，改档值时将所选档的两轴设为输入值。写入前重新读取，写入后同时核对应答和完整档位表。

公开抓包中的有线四档和无线单档应答已用于离线回归，模拟链路覆盖切档、改档值、接收器离线、错误校验、旧状态和写后读数未变化。Windows 实机通信与设置持久性待 MouseDock 验证。 [OpenRazer 公开报文与描述符](https://github.com/openrazer/openrazer/issues/2760) · [OpenRazer Viper V4 Pro 适配](https://github.com/openrazer/openrazer/pull/2751)

### 雷蛇 DeathAdder V4 Pro

- 普通版原装 2.4G 接收器 `1532:00BF` 走 `MI_00`、`0001/0002`，Input 9、Output 0、Feature 91 字节。用事务号 `1F` 的 `04/85` 和 `04/05` 读取及调整当前 DPI，读写都用参数 `00`。设置为 100–45000、步进 50，仅调整当前运行值，写后回读 X/Y。依据为公开描述符和 OpenRazer 的无线实机测试。 [接收器描述符](https://github.com/openrazer/openrazer/issues/2506) · [OpenRazer DPI 支持](https://github.com/openrazer/openrazer/pull/2508) · [雷蛇普通版规格](https://www.razer.com/gaming-mice/razer-deathadder-v4-pro)
- Carbon Fiber Edition 原装 2.4G 接收器 `1532:00F0` 走 `MI_03`、`000C/0001` 的报告 0，Feature 91 字节。复用 `04/86` 读取板载档位，按表返回当前档和 X/Y，再用 `07/80` 复核在线，接收器的 `FF` 电量状态拒绝缓存档位。官方 Synapse Web 设备页的 `main.39f9e2d4.js`（SHA-256 `BFA2CCD228CA1010366F8D39BA5331C2629D8AC1D369B7FB8C9FFADE2088EA42`）确认该型号的报告族、`04/86` 和 50000 DPI 规格。因缺少该型号的档位写入回读样本，暂为只读。 [Synapse Web](https://synapse.razer.com/products/239/) · [雷蛇碳纤维版规格](https://www.razer.com/gaming-mice/razer-deathadder-v4-pro-carbon-fiber)

两款使用合成应答验证，MouseDock 实机与 `00BE`、`00EF` 有线 DPI 路由待验证。普通版仅启用已取得描述符的接口。

## 瓦尔基里 VK M3 Lite 2.4G

MouseDock 在确认 `249A:5C2F` 接收器背后的在线鼠标为 `M220` 后启用 DPI 设置。设置只使用同物理实例唯一的 MI_02、33 字节输入/输出、报告 ID 0 集合。打开窗口按需读取；写前再次核对身份和完整档位，写后重新读取。主面板「DPI 设置」和右键「DPI 调节」使用同一设置窗口。

协议依据为官方 VK M3 Series 1.0.0.5（EXE SHA-256 `4efbf149dca16ebe2b6177c2726286a5db328ac67ad874be0d57d9c87d9efd3b`）。`0x44C4E0` 选择在线的接收器句柄；`0x432494` 读取 `13` 页；`SetMouseDPIData`（`0x434FB0`）使用 `03 00 01 25` 写同一页。以下偏移均从去掉 Windows 报告 ID 后的载荷起算。

- `10` 身份页的 [10] 选择传感器换算曲线。公开 USB M220 样本在该处为 `11`。驱动 `0x41DC70` 与 `0x41DE00` 分别编码与解码。本实现支持 `11` 和 `05`，跨步进区间的输入须精确可表示。
- `13 00 01 19` 响应的 [4] 高半字节是从零起算的当前档位，低半字节是启用档数。自 [5] 起保留六组小端 X/Y 值。设置窗口显示已启用的档位，写回时保留其余槽位的原始内容。
- `11` 曲线最高 24000 DPI：50–10000 按 50，10100–12000 按 100，13000–24000 按 1000。`05` 曲线最高 12000 DPI：50–6400 按 50，6500–12000 按 100。
- 原始样本来自 [ValKey 协议测试](https://github.com/yangyiLTS/valkey-mouse-macos/blob/23ed3ab23ad1542b41291debbcfa6071becc6af1/Tests/ValkyrieMouseCoreTests/ValkyrieProtocolTests.swift)。按 Windows 驱动解析，样本有两个启用档，分别为 2600、4000 DPI。2.4G 写入与读回使用合成链路回归；接收器实机和掉电持久性待验证。

## 迈从 MHUB 4D

### A7 V3 Pro 当前档自定义数值（2026-12-19）

- 复核[迈从网页版 M HUB](https://www.mchose.com.cn/#/home) 的 `main-htgfHPtv.js`。A7 V3 Pro 型号表上限 42000，手输数值下限 200。联动轴手输回车提交路径使用 `setDpiInfo` 和 `dpiToArr`。本版本只允许 `3837:1018`、`MI_02/COL_02`、型号及能力表匹配、2.4G 身份通过、联动轴且完整有效的多档表。独立轴、有线和只读快照不开放数值写入。
- 用户明确点「应用」或回车才修改当前档。复查实例、接收器、在线状态、配置号、活动档和原有完整六槽。复制原表后只改活动档，使用同一 `4D/0103` 写入。回读 `0002/0003` 必须确认原配置、原活动档、联动模式、档数和目标六槽均一致。失败后需要重新读表，不把 ACK 作为成功依据。射频鼠标端的数值精度、固件步进和持久保存仍需实机核实。
- 轮盘按设备顺序显示，重复 DPI 额外标注档号，滑动时只预选。当前档和预选档用不同文字提示，预选时禁止自定义写入。停滚 320 ms 或松开滑条后切档。断线、关闭轮盘、丢失拖动捕获或重新读取时取消未提交预选。

官方网页驱动的 `readPerformanceInfo` 用 `0002` 取得配置编号，`readDpiInfo` 用 `0003` 获取档位。其 `setDpiInfo` 使用 `0103`，按配置号、轴、轴模式、档位数、所选档和 6 个小端数值编码。[MCHOSE M HUB](https://www.mchose.store/pages/mchose-hub)

MouseDock 在同一物理实例上完成现有的型号确认后，核对输入和输出能力表都声明报告 `4D`，再执行 DPI 请求。查询及写入校验命令、报告长度、状态、序列和 XOR。写入前重读配置与档位表。改档回读要求配置号、档位数和各档数值均一致。安全模式和设备识别关闭时跳过。独立 X/Y 配置显示 X 轴读数，切档入口关闭。在卡片内展开 DPI 时重读鼠标当前配置，按原序列出所有有效档位。实时档位表暂时无回应时，显示最近一次有效扫描读数并标注来源，不把扫描值当作实时档位表。无有效回复时关闭切档入口。

| 型号 | DPI 证据 |
| --- | --- |
| A7 V3 Pro（`3837:1018`，2.4G） | 2026-12-18 修复 4D 收发通道后本机只读复测，第 3 档 1600，完整表为 800、800、1600、3200、6400、42000。本轮切换以合成回复验证。此前本机读到档位 3 的 1600 DPI，切至档位 4 后回读 3200 DPI，再恢复 1600 DPI。当时的档位表为 400、800、1600、3200、6400、42000。2026-12-07 实机只读复测，当前配置 3 的六档为 800、800、1600、3200、6400、42000，活动档为第 3 档。 |
| A7 V3 Pro（`3837:4031`，有线） | 路由与合成报文回归通过，DPI 待读写实测。此前有线电量已通过。 |
| A7 V3、A7 V3 Pro+、A7 V3 Ultra、A7 V3 Ultra+、A7 V3-X、A7 V3 Magnetic | 逐型号通过合成报文的身份确认、DPI 读取、切档和回读。 |
| A5 V3 Pro、A5 V3 Ultra、A5 V3 Ultra+、A5 V3 Ultra+(3955) | 逐型号通过同一组离线事务，待实机。 |
| K7 V2 Pro、K7 V2 Pro+、K7 V2 Ultra、K7 V2 Ultra+ | 逐型号通过同一组离线事务，待实机。 |
| K5 V2、K5 Pro、K5 Ultra、R7 Ultra | 逐型号通过同一组离线事务，待实机。 |
| V7 Pro、V7、G3 V3、G3 S | USB 与 2.4G 使用同一档位协议。有效档位上限分别为 42000、26000、18000、18000 DPI。切换前复查型号、配置和各档数值。四款已通过合成回包测试（含六档配置分页读取与充电中的百分比字段），V7 Pro 另有实际接口记录，尚待真机读写。 | |
| A7 V2 Pro（`3837:100A`）、A7 V2 Ultra+（`3837:100B`） | 65 字节 Feature `12/98`，应答按字节取反：三帧中两帧匹配 `12 98`，档位索引取反后低四位，档数为取反值加一，各档为取反的小端 16 位。支持范围 Pro 50–26000、Ultra+ 50–42000。仅只读当前档位，不切档、不改写。 |
| VXE MAD R（USB `373B:103F`） | 电量来源确认为 `VXE MAD R` 且新鲜时读表，协议同上，只读当前 DPI；1K/8K 接收器不开放。 |
| ATK A9 Pro Max 2.0 NK、VXE R1 NK（USB） | 电量读取后按 ATK ZERO 的 `08` 只读块读取当前 DPI，超时或校验失败不影响已确认电量。 |

## 罗技 HID++ 2.0

| 型号 | DPI 路由及验证 |
| --- | --- |
| G Pro Wireless 初代 | `046D:C088` 有线和 `046D:C539` 接收器，离线通过。 |
| G PRO X SUPERLIGHT（GPW2） | `046D:C547` 接收器，离线通过。 |
| G603 | `046D:C539` 接收器，按实时型号识别，离线通过。 |

复用长报文的物理实例、配对槽位和型号检查。通过 HID++ Root 查找 `0x2201`，确认设备声明一个传感器，再读取传感器 0 的当前 DPI。设备处于主机模式，或明确未提供 `0x8100` 时，从 `0x2201` 的离散值或步进范围生成主面板候选项。写入前重查模式和可用值，写入后用新事务回读。板载模式、模式未知或能力不明时提供已确认的当前读数，关闭写入。应用不切换工作模式，也不写板载配置存储区。[Logitech DPI 功能规范](https://lekensteyn.nl/files/logitech/x2201_adjustabledpi.html) · [libratbag HID++ 实现](https://github.com/libratbag/libratbag/blob/master/src/hidpp20.c)

本机没有这些型号，三款均待实机。离线用例覆盖读数、改值、回读、错误软件 ID、型号变化、异常 DPI 列表及板载模式。其它 Logitech 通用接收器仍需单独验证身份和能力。

### G304／G305

原装接收器 `046D:C53F` 使用同一物理实例唯一的 `FF00/0002` 集合和双向 20 字节 `0x11`。配对槽 1 的 `0x0003` 须确认无线型号 `4074`。每次事务重新校验型号和设备标识，设备标识只在内存中参与前后比较。

`0x2201` 读取单传感器当前 DPI。`0x8100` 确认主机模式且设备声明完整的单段范围时，按设备步进修改和回读。板载或无法确认模式时显示只读，切档、切换工作模式和板载配置写入待独立研究。已使用合成链路跑过设置和回读，本应用仍待实机。 [罗技规格](https://www.logitechg.com/zh-cn/shop/p/g305-lightspeed-wireless-gaming-mouse) · [HID++ 功能文档](https://github.com/Logitech/cpg-docs/blob/master/hidpp20/README.rst) · [公开 G305 实机资料](https://github.com/pwr-Solaar/Solaar/issues/2603)

## ATK ZERO BITMOUSE

官方 ATK HUB 为 ZERO 使用报告 `08`。`0x09` 读取当前配置，`0x17` 分七段读取 DPI 档位，`0x02` 激活已有档位。MouseDock 校验应答的状态、命令、长度和分段地址。修改前重读配置和档位表，保留原有 X/Y 数值与档位颜色，随后回读配置和整张表确认切换。X/Y 数值不同或颜色包含额外数据时，只显示 X 轴读数。安全模式跳过厂商查询。[ATK V HUB 指南](https://www.atk.store/blogs/news/atk-v-hub-instructions) · [atkctl BITMOUSE 协议记录](https://github.com/cobanov/atkctl/blob/main/docs/PROTOCOL.md)

| 连接 | DPI 路由及验证 |
| --- | --- |
| 有线 `373B:1154` | 精确匹配 `ATK ZERO` 产品名。 |
| 2.4G `373B:1155`、`373B:124F` | 限定同一接收器实例，写入前后核对实时配对型号。 |

三个路由通过合成报文的读档、切档和回读测试，共新增 23 项断言。用例包含身份变化、错址、异常报文、无应答和改档回读不符。公开协议记录的硬件样本来自 A9 Plus NK。当前没有 ATK ZERO 的 DPI 实机回包，有线与 2.4G 均待实机验证。

## Scyrox V12M 2.4G

优先适配近期的 V12 系列。当前仅对已有电量支持的 `395A:0006` 接收器启用 DPI，限定同一实例内唯一的 `FF00/0002` 集合和双向 64 字节报告 `08`。S-Center 2.0 用 `0x2E` 读取在线状态与配对 VID/PID，`0x01` 返回配置流，`0x0A` 提交当前档位和已有数值。MouseDock 要求接收器返回在线的 `395A:0005`，等待配置流结束，再选择当前配置的数据。只在能确认配对身份和档位表时启用切档。配对身份用于内存中的一致性检查，不写入报告。 [Scyrox 官方驱动下载](https://www.scyrox.cn/download) · [S-Center 2.0](https://gaming.scyrox.net/)

读取 `0x25` 的独立轴标志，有独立轴时用 `0x23` 的 X 轴数值并关闭切档。写入前重读表，按官方格式原样提交现有数值。收到应答后回读配对身份、配置、档位和数值。出站帧使用官方加和校验，入站核对报告号、长度、命令及错误标志，切档结果由回读确认。安全模式和诊断回放不执行 DPI 事务。

协议依据为 S-Center 2.0 的 `index-CGLY9Ain.js`、`index-Dc7rvk5H.js`、`next-kzItA4cS.js`、`user-BnH2o-f-.js`。离线用例使用合成报文，覆盖多配置、配对更换、未终止的配置流、改档失败和主面板显示。待实机核对完整配置流和切档。有线及其他 V12 接收器仍待核对 HID 描述符。

本轮新增 24 项离线断言，总计 16,705 项通过。主面板 DPI 控件检查通过。用于核对配对状态解析的 `index-Dc7rvk5H.js` SHA-256 为 `449DAEC84D4CB3E4841C180E75F80A7F48534C670E5D4E0A5D21FBEB89B9990D`，用于核对配置流及写入格式的 `next-kzItA4cS.js` SHA-256 为 `78CF0D1BA04E1F86095B749DC4168755186F11523DFC7045B3B4F099B7BD4F20`。

## A7 Ultra、SC580 与月刃2 ACE

| 型号及连接 | DPI 实现与限制 |
| --- | --- |
| 迈从 A7 Ultra，`5253:1020` 2.4G | 用户实机报告的 `MI_02/COL_02` 声明 Feature `0x11` 和 `0x12`。同一实例通过 `11/F9` 确认在线型号 `0x0011` 后，用 M HUB 的 `12/67` 读表、`12/40` 切档，负载逐字节 XOR `FF`。按官方界面行为同步有线与无线索引，保留现有档位数值并回读。独立轴只显示 X 轴。 [MCHOSE M HUB](https://www.mchose.store/pages/mchose-hub) |
| 狼蛛 SC580，`089D:062F` 2.4G | 历史版本通过两次在线 Identify 后读取 `0x13`。当前切档和编辑条件见 [狼蛛 SC580 2.4G](#狼蛛-sc580-24g)。 |
| ROG 月刃2 ACE，`0B05:1ACE` Omni 2.4G | 仅限现有单一在线配对 `1B18`、同实例报告 3。`12/00/0000` 获取配置、当前档与档位数，`12/04/0002` 获取 X/Y 表，`51/31/0009` 只切档。切档前后核对在线配对、当前配置和 X/Y 表。独立轴只显示 X 轴。 [官方 Gear Link 月刃2 ACE 清单](https://gearlink.asus.com/view/6936/manifest.json) |

A7 Ultra 的官方 `main-DCRwBIvm.js` 解析器已用离线样本交叉检查，验证有线、无线索引和小端档位数值。SC580 的 `CBMouse.exe` 在 `0x00458600` 读取当前档位高半字节，`MS.ini` 的 `DPIRANGE` 核对了历史抓包中的分段换算。月刃2 ACE 的协议来自 Gear Link `1.00.04` 设备包 `6936-1781677222-d9d1be`。三款的本轮 DPI 功能均待实机验证。

新增 38 项离线断言，总计 16,743 项通过，覆盖范围、异常长度、身份变化、超时、独立轴、档位变化和写入回读。主面板 DPI 控件检查通过。

## 狼蛛 SC630 Pro 与 VGN 蜻蜓 F1 MOBA

| 型号及连接 | DPI 实现与限制 |
| --- | --- |
| 狼蛛 SC630 Pro，精确产品名、同实例唯一 `FF01/0001` Feature 6/41 | 官方 1.0.5 驱动 `0x004839AD` 的 `0x86` 读取 20 字节负载。原生帧 `[9]` 是启用位图，`[10]` 是从 1 起算的当前档位，`[11..26]` 是八个小端编码。写入路径 `0x00482B7E` 使用 `0x06`，只替换活动档位字节，原样保留其余 19 字节。读写前后检查在线与两次一致的配置应答。`DeviceFeature.ini` 含多套芯片换算表，传感器选择字段尚未确认，面板仅显示可核验的档位编号和 `DPI —`。 [狼蛛官方驱动](https://www.aulacn.com/index/index/driverdownload.html) |
| VGN 蜻蜓 F1 MOBA，`3554:F503` 2.4G | VGN HUB 的 `deviceMouse` 控制器列出该接收器和 `2,5`、`2,6`、`2,33` 三个 MOBA 配对型号。复用 `FF02/0002` 双向 17 字节报告 `08`。`0x0E` 查询配置，`0x08` 读取档位数量、当前档位和两轴数值，`0x07` 只写当前档位记录。校验帧、地址和记录校验字节，切档前后复核在线、配对地址、配置和档位表。独立 X/Y 只显示 X 轴 DPI。 [VGN HUB](https://hub.vgnlab.com/) |

两款均待实机验证。本轮使用合成应答新增 30 项离线断言，总计 16,773 项通过，主面板控件检查通过。VGN 静态证据来自 `index-CXdtZKh9.js`，SHA-256 `7267D067769DE9F003AAA39134D318096D139B39AC4628E6A269564DA40396A0`。SC630 Pro 的官方驱动版本与校验值见 [狼蛛适配记录](AULA-SC580-SC630PRO.md)。

### VGN 蜻蜓 F1 Pro、F1 Pro Max、F1 S

同一原装 `3554:F503` 1K 接收器可能连接不同 F1。VGN HUB `index-t0bwHwFj.js` 的 `deviceMouse` 路由匹配 `FF02/0002`，读取到 CID `2` 时用 F1 型号表解析 MID。F1 Pro 对应 `1/2/23/24`，F1 Pro Max 对应 `3/4/25/26`，F1 S 对应 `19/20/21/22`。同一实例确认在线并校验整张档位表后，可切换已有档位。回读核对活动档、配置、档值和配对地址。物理 DPI 键已经切档时，旧设置窗口的写入请求失效。

同一接收器也覆盖 F1 Pro Max Elden（MID `48`，驱动图案键 `TARNISHED`）和 F1 Pro Max JOJO（MID `52`，图案键 `CUJOH`）。独立轴时显示当前 X/Y。4K 接收器、有线通道和改写单档数值待单独核对。当前离线覆盖每个 MID 和型号切换，MouseDock 实机待验证。 [VGN HUB](https://hub.vgnlab.com/)

### VGN 蜻蜓 F2 Pro Max

`3554:FB3D` 有线及 `3554:FB3E` 2.4G 在 DPI 窗口按需读取。核对同一实例内唯一的 `FF02/0002`、17 字节双向 Report 08，以及 VGN HUB 的 CID `118` 和 MID `9–12`。读取前后复查传输模式、型号及在线地址。DPI 表按 `0x0E`、`0x08` 获取并校验，显示当前档位的 X/Y。F2 Ultra+ 的 MID `1/6/7/8` 与该路径独立。当前仅提供读取，Windows DPI 回包仍待实机。 [VGN HUB](https://hub.vgnlab.com/) · [F2 Pro Max 有线与接收器 USB 记录](https://github.com/zerobeyondlogic/vgn-battery/blob/main/src/DeviceCatalog.cs)

## 雷柏 VT7、VT3 MAX、VT3S V2、VT2 RT V2、VT2 RT MASTER V2

沿用现有电量读取器的状态通知。官方 A HUB 的 `hm` 和 LM20RT 的 `parseUserCustomData` 从 Input `07` 中读取小端 X/Y，含报告 ID 的 Windows 偏移分别为 3、5。只接受设备自身 PID、连接方式和在线状态匹配的通知。主面板显示相同或独立的两轴值，DPI 窗口显示最近有效的采集时间。异常 DPI 不影响电量读数。

| 型号 | 支持读取的连接 | 状态帧中的鼠标 PID | 证据 |
| --- | --- | --- | --- |
| VT7 | `24AE:1413` 2.4G、`24AE:4613` 有线 | `4613` | 官方驱动和合成报文 |
| VT3 MAX | `24AE:1417` 2.4G | `4617` | 官方驱动和合成报文 |
| VT3S V2 | `24AE:1464` 2.4G | `4664` | 公开实机帧解析为 X/Y 各 1200 DPI |
| VT2 RT V2 | `24AE:1B20` 2.4G | `4B20` | 官方 LM20RT 通知和合成帧 |
| VT2 RT MASTER V2 | `24AE:1B21` 2.4G | `4B21` | 官方 LM20RT 通知和合成帧 |

当前只读。VT3 MAX 的电量快照补偿不提供 DPI。VT2 两款按官方清单校验 1–40000，沿用两条新鲜电量通知的门槛，支持 19 字节及末尾零填充至 20 字节的状态帧。VT2 有线、其它配对接收器、切档和编辑待单独核验。 [雷柏 A HUB](https://shop.rapoo.com/pages/software-download) · [VT3S V2 实机样本](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/647)

## Keychron M5 8K 有线

`3434:D048` 限定同一物理实例的唯一 MI04 集合，Usage 为 1，Usage Page 为 `FF0A` 或 `FFC1`，最大双向报告长度 64，且同时声明 Output `B3/B5` 和 Input `B4/B6`。打开 DPI 窗口时发送 21 字节 `B5/02` 查询型号、版本和 USB 模式，通过 64 字节 `B3/06` 取得当前配置，按有线索引读取小端档值。固件声明独立轴时，用只读 `B3/49` 读取 X/Y 值。固件未应答、活动索引无效或 DPI 超出 Launcher 针对该 PID 声明的 50–30000 范围时，查询失败。 [Keychron M5 8K 的 Launcher 型号清单](https://launcher.keychron.com/static/device/875876424/json/v3.json)

字节布局取自 Keychron Launcher 的 `main.feac53d244a9d2a4.js`，SHA-256 `B3C701C200F531249045FB75E0587490AEE555A8C80F6066854FF4549EC10BC8`。离线测试使用 InputScout 的状态帧前缀和合成身份及独立轴回包。有线 Windows HID 描述符及 `B5/02` 的实际应答仍待实机确认。Ultra-Link `3434:D028` 已有 Windows 同集合读取电量和 `B5/03` 配对槽的记录，仍需验证多槽状态下 `B3/06`、`B3/49` 对应的是哪一只鼠标。档位写入、1K 和蓝牙待单独验证。 [Keychron Launcher](https://launcher.keychron.com/) · [官方 M5 规格](https://www.keychron.com/products/keychron-m5-wireless-ergonomic-mouse) · [InputScout 样本](https://github.com/SPDG/inputscout/blob/main/internal/keychron/protocol_test.go) · [Windows 接收器记录](https://github.com/zerobeyondlogic/vgn-battery#验证范围)

## Logitech G304 X／G305 X

原装 `046D:C547` 接收器从现有电量识别取得实时型号后，可打开 DPI 窗口。查询限定同一物理实例内唯一的 `FF00`、Usage 1 或 2、20 字节双向 Report `11` 集合和槽 1。先用 `0x0003` 按传输位顺序确认无线型号 `40BC`，读取 `0x2202` 的单传感器能力和当前轴值，随后复核同一单元。当前值为零时视为未知，默认档值不用于显示实时 DPI。G PRO X SUPERLIGHT 在同一接收器 PID 下继续使用已有适配。

本次开放读取。改档涉及主机和板载模式及不同配置格式，待分别验证。离线用例覆盖双轴、型号或单元变化、无效值、短帧和超时。公开研究已在 G304 X 上确认 `0x2202`，MouseDock 待实机。 [Logitech 官方规格](https://support.logi.com/hc/en-001/articles/36618872136983-What-does-the-DPI-switch-indicator-light-on-the-G304-X-G305-X-mean) · [Solaar 实机记录](https://github.com/pwr-Solaar/Solaar/pull/3345) · [OpenLogi 报文字段](https://openlogi.org/hidpp/features/x2202-extended-adjustable-dpi)

## Ninjutso Sora V3

`093A:E010` 有线及 `093A:EB02` 2.4G 使用同一物理实例内唯一的厂商集合，Usage 为 1，Usage Page 为 `FF00`、`FF01` 或 `FF02`，只声明 16 字节 Feature `06`。无线在读取前后通过 `0x13` 和 `0xA7` 确认在线及鼠标本体 PID `E010`。范围限于当前配置，按 `0x10`、`0x1E`、`0x1C`、`0x04` 读取配置、档数、选中档和档值。连续两档查询之间重新查询当前档，避免拿到同命令的旧应答。当前只显示设备报告的整数档值，固件上报小数值时保持未知。

离线覆盖两种连接、配对变更、配置变更、错帧、无效档位和 DPI 上下限。写档、切档及真实 Windows 回包待实机核对。 [Ninjutso 官方驱动](https://ninjutso.com/pages/download) · [OpenMouse 的 NinjaForce 报文实现](https://github.com/OpenMouse-Project/mouse-protocol/blob/main/src/drivers/ninjutso/hid.ts)

## 其他电量适配路线

| 当前已有电量支持的鼠标 | DPI 检查与缺口 |
| --- | --- |
| 迈从 G7、G7 Pro | 历史 Feature 与 AA30 通道单独处理。旧版 `12/67` DPI 读取代码已存在，仍缺本轮可核对的实机回包及改档证据。 |
| 罗技 HID++ 通用接收器路线 | 待验证实时型号、传感器和板载配置模式，避免将其它槽位的 DPI 归给当前鼠标。 |
| ATK ZERO COMPX `373B:11D8`、ATK F1 V3 Ultimate+、前行者 Z7 | 需分别核对各型号的 DPI 报文和接口能力。 |
| Ninjutso Sora V2、雷柏 VT9S V2 | 现有参考移植覆盖电量。完整档位读写分别缺少对应的实机报文。 |
| 凌豹 M9 Pro | 当前 `093A:522C` 的 Input9 证据覆盖电量。官方页面另列 M9 Pro Max，仍缺原版 LB-M9PRO 的 DPI 配置应答。 [凌豹驱动页](https://www.lingbaoes.com/hub) |
| 雷柏 VT9 PRO 1K | `24AE:185A` 和报文 `BB/B0` 可确认电量。DPI 档位需该型号的独立配置应答。 [型号与协议记录](RAPOO-VT9-PRO-1K.md) |
| IO Aurora | `3554:FB08/FB09` 的 Report 08 证据覆盖电量及充电。该型号的 DPI 表地址、编码和响应待核对。 |
| NZXT Lift Elite Wireless | `1E71:2101/2129` 的电量命令已知。官方手册的 DPI 预设不能代替设备当前设置，仍需 CAM 的读档应答。 [NZXT 手册](https://cdn-g.nzxt.com/dl/1738077622-peripherals_mouse_hypersonic_digital-manual_v2_240906.pdf) |
| 英菲克 IN9／IN9 Pro | 已核对 IN9 官方驱动的 `M909`、`M910`、`IN90` 变体和各自默认档位配置。默认值不能确定当前硬件 DPI。仍需按具体变体核对读档和切档应答。 [英菲克驱动页](https://www.inphic.cn/download) |
| 前行者 X23 SE、黑爵 AJ 系及其他通用电量路线 | 已有识别或电量证据，需分别核对 DPI 协议。 |
| BLE / 通用 HID 鼠标 | 标准电量路径不提供硬件 DPI 设置。需要按厂商确认专用通道。 |

本机可用的目标硬件为 A7 V3 Pro 2.4G。离线用例覆盖已接入的 19 个 MHUB 型号，以及配置变更、错误校验、独立轴和 ACK 无回读等边界。

本轮通过 16,630 项离线协议与集成断言，主面板启动与 DPI 选择控件检查通过。A7 V3 Pro 无应答时显示未知，唤醒后再次通过 1600 → 3200 → 1600 DPI 的写入、回读和恢复。Windows x64 测试包已构建并校验内容。

罗技扩展通过 16,658 项离线协议及集成断言，其中本轮新增 28 项。主面板可调、只读与未知状态测试通过。Windows x64 测试包构建并校验内容。
