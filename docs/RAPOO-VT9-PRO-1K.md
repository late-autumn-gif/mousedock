# 雷柏 VT9 PRO 1K 接收器

雷柏官方为初代 VT9 PRO 提供 GameDev 系列桌面驱动。分析本机的 `RapooGameDev.exe` x86 文件，SHA-256 为 `ff11081104c9e6dd51a10fef49f4f343cb00ac58b5bb29400531c60827acba5b`。PE 时间戳为 2025-10-10。下列地址是该文件的静态虚拟地址。驱动下载页列出 1.6.29。[官方软件下载](https://shop.rapoo.com/pages/software-download)

| PID | 驱动映射 | 静态指令地址 |
| --- | --- | --- |
| `185A` | `VT9PRO_WIRELESS` | `0x0040DFDE`，字符串 `0x0306EE6C` |
| `418A` | `VT9PRO` | `0x0040DF96`，字符串 `0x0306EE64` |
| `1851` | `VT9S_WIRELESS` | `0x00401720`，字符串 `0x03070300` |
| `1849` | `VT9_WIRELESS` | `0x0040DEBE`，字符串 `0x0306EE48` |
| `1861` | `VT9PRO_MINI_WIRELESS` | `0x0040E18E`，字符串 `0x0306EEBC` |

同类 PID/名称表中的 `185A` 均指向 `VT9PRO_WIRELESS`。这证实该版本驱动的型号归属。两份公开 Windows 记录也将该接收器与 VT9 PRO 实机的电量对照，其中一份独立记录了有线 `418A`。因此本次使用官方独立 PID、USB 父实例、已记录的 HID 集合和实时上报确认正常连接下的 VT9 PRO。有线 `418A` 只作身份交叉核对。两个 USB 设备同时出现无法证明彼此配对。跨型号重配后的固件行为尚无实机证据。[21% 采样](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/374) · [21% 与 37% 对照](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/714) · [独立抓包与有线记录](https://github.com/HeyOkay/HaloBattery/issues/109)

MouseDock 只在同一物理父设备上打开唯一匹配的 MI_01 `FF00:0002` 集合。Windows 能力必须为输入 7、输出 7、Feature 0，并证实 7 字节 Input `BB`。接收器约每 3 秒上报一次，程序按轮监听最多 3.5 秒，只读验证 `BB B0` 和末字节的 1–100%。21%、37% 和 100% 均有公开报文。后续实机样本确认第 5 偏移的 01 为电池供电，02 为充电。只在型号帧标记 42 与对应状态有效时显示充电信息。0% 和唤醒行为待验证。[插拔实机记录](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/897)只发现接收器、描述符歧义或无有效首帧时，设备列表空缺，接口仍可导出用于诊断。
