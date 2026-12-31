# Studio Display Control

**在 Windows 上调节 Apple Studio Display 的硬件亮度。** 拖动滑块，或用 `Ctrl + Alt + PgUp` / `PgDn` 调节。应用可以收起到系统托盘，切回 Windows 后会读取显示器当前的亮度。

A portable Windows utility for Apple Studio Display and Studio Display XDR. It controls hardware brightness over USB HID, with separate audio controls, four scenes and a night schedule. The interface is in Simplified Chinese. Hardware testing so far covers **Studio Display XDR only**.

[下载 Windows x64 便携版](https://github.com/xiaohou521/studio-display-control/releases/latest/download/StudioDisplayControl-windows-x64.zip) · [版本记录](https://github.com/xiaohou521/studio-display-control/releases) · [反馈兼容性](https://github.com/xiaohou521/studio-display-control/issues) · [MIT License](LICENSE)

## 界面

| 控制中心 | 显示模式 | 偏好设置 |
| :---: | :---: | :---: |
| [![亮度、冷暖、扬声器和麦克风](docs/screenshots/home.png)](docs/screenshots/home.png) | [![参考模式、刷新率和 HDR 状态](docs/screenshots/picture.png)](docs/screenshots/picture.png) | [![夜间定时、快捷键和登录启动](docs/screenshots/settings.png)](docs/screenshots/settings.png) |

截图来自连接 Studio Display XDR 的 Windows 电脑。点击图片可查看大图。可用功能随显示器型号、连接方式和显卡驱动变化。

## 兼容性

| 显示器 | USB VID:PID | 测试情况 |
| --- | --- | --- |
| Studio Display (2022) | `05AC:1114` | 已适配独立的亮度接口和 Apple Display 通用模式，模拟测试通过，待实机验证 |
| Studio Display (2026) | `05AC:1118` | 实验性识别，只有匹配亮度报告时才开放调节，待实机验证 |
| Studio Display XDR (2026) | `05AC:1116` | 已实机验证亮度读写、扬声器音量、SDR 冷暖和参考模式列表读取 |

目前面向**单台** Apple Studio Display。Pro Display XDR 是另一款设备，当前版本未适配。普通版不显示 120 Hz 选项，HDR 切换只在 XDR、通用参考模式和 Windows 均支持时开放。

亮度要求 USB 数据通路。只有视频信号的转接线可能可以显示画面，却无法控制背光。软件检测 Apple 设备的 HID 亮度字段（使用页 `0x82`，用途 `0x10`），验证字段长度与范围后再读写。不同机型的接口编号和报告长度可以不同。

## 快速开始

1. 使用支持数据传输的连接将显示器接到 Windows 11 x64 电脑。若通过扩展坞或 KVM 连接，请确认 USB 设备也切换到了这台电脑。
2. 从 [Releases](https://github.com/xiaohou521/studio-display-control/releases/latest) 下载并解压 `StudioDisplayControl-windows-x64.zip`，运行 `StudioDisplayControl.exe`。程序未做代码签名。发布页提供 SHA-256 校验文件。
3. 在「控制中心」拖动亮度，右键选择 15%、30%、50%、75% 档位。「恢复原亮度」会恢复本次连接时的设备读数。
4. 最小化或按 Esc 收起到托盘。再次运行可打开同一窗口。点击 × 退出。

不需要安装附加驱动。应用不联网，也不修改 EDID。登录启动和定时切换默认关闭。

## 常用操作

- **场景** · 办公、影音、游戏、深夜分别保存亮度和冷暖。调整后点「保存当前设置」覆盖一个场景。切换场景不会改变音量。
- **冷暖** · 向左偏冷，向右偏暖。双击恢复原色。使用显卡的 SDR 色彩曲线，正常退出时尝试恢复原曲线。与其他校色软件同时使用可能互相影响。此功能不实现 True Tone。
- **声音** · 点击滑块左侧图标切换静音。程序只控制 Studio Display Audio 的扬声器和麦克风，不改变系统默认设备，也不录音。
- **深夜定时** · 用本地时间设置时段，可跨午夜。程序需保持运行。结束时恢复之前的亮度和冷暖。
- **参考模式** · 从显示器读取预设。部分专业模式会锁定亮度，日常使用可选 Apple Display 或 Apple XDR Display 通用模式。详见 [Apple 参考模式说明](https://support.apple.com/zh-cn/108321)。
- **画面切换** · 刷新率和 HDR 取决于当前视频输出。切换时可能短暂黑屏，15 秒内未确认会尝试还原。还原依赖程序仍在运行且设备可访问。已验证倒计时逻辑和驱动的刷新率测试，未在实机上切换 HDR、参考模式或刷新率。

## 故障排查

- **等待连接** · 检查 Windows 设备管理器能否看到 Studio Display 的 USB 设备。先绕过扩展坞试接，再点「显示模式 → 重新检测」。
- **可以调亮度，不能调冷暖或刷新率** · Windows 需要识别独立的视频输出。复制显示、HDR、参考模式或驱动限制可能让部分功能不可用。
- **声音未变化** · 在 Windows 声音设置中确认正在使用 Studio Display Audio。输入与输出分别控制。
- **升级或卸载** · 先退出旧版以释放快捷键。卸载前关闭登录启动并退出，然后删除程序。可选删除本地配置 `%LOCALAPPDATA%\StudioDisplayControl\preferences.xml`。

欢迎普通版用户通过 [Issues](https://github.com/xiaohou521/studio-display-control/issues/new) 反馈型号、年份、Windows 版本、接线方式、USB VID/PID 和实际可用的控件。请隐去序列号、账户名和完整的设备实例路径。

## 从源代码构建

在安装 .NET Framework 4.8 的 64 位 Windows 上，使用 Windows PowerShell 5.1。构建使用系统自带 C# 编译器和 WPF，无需 NuGet 包。

```powershell
.\build.cmd
.\Test.ps1
.\StudioDisplayControl.exe
```

默认测试使用模拟设备信息，检查型号识别、HID 字段校验、亮度曲线、定时和界面状态。连接支持参考模式与音频的显示器后，使用 `.\Test.ps1 -Connected` 检查设备读取及界面流程。`.\Test.ps1 -ExerciseHardware` 还会短暂调低亮度和扬声器各一格并尝试恢复。

## 参考与许可

- [Studio Brightness++ 的 HID 接口记录](https://github.com/LitteRabbit-37/Studio-Brightness-PlusPlus/blob/main/docs/hid-map.md) 提供了不同型号的亮度用途和参考模式报告资料。
- Windows API 文档提供了[刷新率测试](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-changedisplaysettingsexw)及[色彩曲线限制](https://learn.microsoft.com/en-us/windows/win32/api/wingdi/nf-wingdi-setdevicegammaramp)的说明。

本项目采用 [MIT 许可证](LICENSE)。这是独立开发的 Windows 工具，与 Apple 无隶属关系。
