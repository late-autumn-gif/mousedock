# 耳机：名称、音量与麦克风

## 卡片窗的输入设备和输出设备

耳机电量卡片下方只有一条音频切换栏。左侧「输出设备」使用扬声器图标，右侧「输入设备」使用麦克风图标。点击或拖动到对应档位可打开 Windows 设备列表，勾选项是该方向的当前默认设备。只有选择列表中的设备才会修改 Windows 默认项，卡片下方同步显示所选方向的当前设备。两个箭头收起时朝右，展开对应列表时转向下。

输入和输出共用一次设备读取。同一次运行中再次打开列表时直接使用已有结果。设备插拔、启用状态或 Windows 默认端点变化后，列表和勾选项会更新。

## 旧版独立耳机控制页

旧版可从右键菜单的「耳机控制…」打开独立控制页。1.2.5 起，托盘右键菜单的音频快捷操作使用下文的输入和输出设备切换菜单。

1. 选择播放设备。名称原样来自 Windows，不通过 VID/PID 替换品牌或型号。
2. 拖动音量条调节 0–100%。作用于所选播放设备，不切换系统默认设备。
3. 选择对应麦克风，点击“麦克风静音”或“恢复麦克风”。

部分 USB 耳机会被 Windows 命名为“扬声器”，可勾选“显示其他音频输出”后选择。显示这些输出是方便用户选择，不代表程序确认它们全部属于耳机。

麦克风禁用采用 Windows 音频端点的静音开关，属于可恢复的系统静音。它不修改驱动、系统设备启用状态或隐私权限。关闭 MouseDock 不会自动恢复用户设置的系统静音。

## 切换默认设备

卡片窗可以分别选择 Windows 默认输入与输出。也可以在「设置 → 常驻与交互 → 音频快捷键」中录入两个独立的全局快捷键。绑定默认留空，支持 Ctrl 或 Alt 加字母、数字或方向键，也可使用功能键（F12 除外）。按 Esc 取消录制。快捷键保存失败或已被占用时保留原绑定，退出后释放，重启后尝试恢复。

每次按键时重新枚举对应方向的可用端点，按名称和端点 ID 排序，从当前多媒体默认设备切到下一项，末尾回到第一项。按住不连续切换。没有可切换设备时给出提示。仅切换该方向的 Console、Multimedia 和 Communications 默认角色，另一个方向保持不变。使用固定音频设备的应用仍可沿用原选择。

程序通过 Core Audio 读取状态，按完整端点 ID 检查方向和可用性。切换使用 Windows 桌面兼容接口 IPolicyConfig，完成后回读三个角色，发生部分失败时尝试恢复本次更改。 [Microsoft 默认端点文档](https://learn.microsoft.com/en-us/windows/desktop/api/Mmdeviceapi/nf-mmdeviceapi-immdeviceenumerator-getdefaultaudioendpoint) · [桌面兼容接口定义](https://github.com/frgnca/AudioDeviceCmdlets/blob/master/SOURCE/IPolicyConfig.cs)

## 设备与状态处理

- 只读取音频端点的名称、设备属性、音量和静音状态，不打开录音流，不读取或上传声音。
- 音频端点控制与电量扫描各自运行。iKF V11 Pro 自研驱动版和 Pro⁺ 的 2.4G 电量使用 [专用 HID 通道](SUPPORTED-DEVICES.md#usb-耳机)。
- Windows 将 iKF V11 Pro、Pro 2.0／Pro⁺ 或 Pro (7.1) 的播放端点标为「扬声器」时，可按完整型号识别耳机。音量、麦克风静音和切换仍由 Windows 端点处理。
- 播放与录音操作使用各自的完整 Windows 端点 ID，操作前重新确认方向及在线状态，完成后读取实际值。
- 自动关联麦克风要求同一有效 Container ID、唯一录音端点，且 Windows 明确将其中一个端点描述为 Headset。普通声卡的耳机插孔不会仅凭同一声卡就关联电脑内置麦克风。
- 无法确认时需要用户选择；用户选择按端点 ID 记住。已选麦克风断开后不回退到其他麦克风；已选耳机断开后不会自动切换到另一副。
- 耳机页可见时每两秒刷新状态；切换设备和刷新不触发音量/静音写入。关闭页面停止轮询与待执行音量调节。
- 快速拖动保留最后一次音量选择；旧刷新结果不能覆盖刚确认的控制结果。读取失败时禁用旧控件，避免显示操作成功。
- 音频设置保存播放设备、麦克风映射及用户绑定的快捷键，不保存并回写音量或静音值。启动程序不会替用户恢复、静音或调节任何设备。

## 验证

- 5830 条离线协议/集成断言通过。
- 17 项耳机界面与控制检查通过：使用模拟后端覆盖目标隔离、静音/恢复、失败提示、拔插、快速音量操作、刷新竞态和深浅主题布局，没有执行系统音频写入。
- 45 项设备管理检查通过。
- 真实 Windows 设备仅做名称、端点方向、音量及静音状态的只读检查；没有为测试更改用户当前音量或麦克风状态。

## 实现依据与依赖

使用固定版本 NAudio.Wasapi / NAudio.Core 2.2.1 调用 Windows Core Audio。许可及 CoreAudio 包装代码归属见 [第三方声明](../THIRD-PARTY-NOTICES.md)。

- [Windows 音量标量接口](https://learn.microsoft.com/en-us/windows/win32/api/endpointvolume/nf-endpointvolume-iaudioendpointvolume-setmastervolumelevelscalar)
- [Windows 麦克风／音频端点静音接口](https://learn.microsoft.com/en-us/windows/win32/api/endpointvolume/nf-endpointvolume-iaudioendpointvolume-setmute)
- [Windows 音频端点 Container ID](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/audio-endpoint-container-id)
- [NAudio 2.2.1 MMDevice](https://github.com/naudio/NAudio/blob/v2.2.1/NAudio.Wasapi/CoreAudioApi/MMDevice.cs)


## 耳机电量环

耳机的三段电量弧使用同一颜色，电量下降时依次消耗左侧、底部和右侧。Windows 播放音量可在耳机控制窗调节。
