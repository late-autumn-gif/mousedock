# 迈从 K87 2.4G 电量

用户的 MouseDock 1.2.7 报告识别到 `05AC:024F` 接收器，USB 修订版 `3000`，产品串为 `MCHOSE 2.4G Wireless`。三轮均枚举到七个 HID 集合，厂商查询为零，电量为未知。现有 K87 V3 使用 `3837:1015` 的 QHW 通道。

本次限定报告中的 BY 布局。`MI_01/COL_01` 为 `FF02/0002`，输入和输出均为唯一的 20 字节 Report `13`。同一物理实例还须有 `MI_01/COL_06` 的 `FF04/0002`、8 字节 Feature 集合。读取器只通过前者查询，安全模式沿用现有查询门禁。

在本地厂商网页驱动 `main-DCRwBIvm.js` 中核对了型号表、`getPassWord`、`getBattery` 和无线解析。使用只读命令 `05` 核对六字节公开型号代码 `03 00 00 00 01 35`，读取两份 `4A` 电量应答后再次核对型号。百分比为单帧载荷第一个字节，状态字节高半字节表示充电，低半字节为满电标志。零尾字节兼容规则依据开源实现，并同时要求单帧结构及有效载荷。任何一步失败都保留未知。[M HUB 官方入口](https://www.mchose.com.cn/#/connectDevice) · [BY 接收器协议参考](https://github.com/notjiccu/wireless-device-battery-monitor/blob/main/src/drivers/aula.cpp)

执行 `dotnet run --project tests/MouseDock.ProtocolTests -c Release`，39,694 条离线协议与集成断言通过，另有旧偏好 10 项和 K87 V3 发现回归 13 项通过。原 ZIP 通过回放工具读取，三轮都没有可回放的厂商事务。新事务回放测试使用合成回包，覆盖型号切换、其他型号、超时、错误长度、异常电量、充电位、校验和及跨实例拒绝。现有 K87 V3 的桌面检查 5/5 通过。

待确认目标接收器的实际型号回包、电量及充电切换。范围为报告中的 2.4G 接收器，有线和蓝牙未验证。
