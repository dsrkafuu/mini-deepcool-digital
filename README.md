# Mini DeepCool Digital

适用于 Windows 的 CH270 DIGITAL 数显托盘程序。无需打开主窗口，即可在机箱数显上查看 CPU 或 GPU 的温度、功耗、使用率和频率。

## 功能

- 在托盘切换 CPU、GPU 显示模式，并选择 GPU 来源
- 选择 1、3、5 秒更新频率，默认 1 秒
- 暂停或恢复数显更新，按需开启开机启动
- 设备断开后自动重连

目前仅在 CH270 DIGITAL 上经过实机验证。

## 运行要求

- Windows 10/11 x64 与 .NET 10 Desktop Runtime x64
- [PawnIO](https://pawnio.eu/) 驱动，用于读取 CPU 传感器数据
- CH270 DIGITAL 数显设备

安装运行依赖后，将 `MiniDeepCoolDigital-v<版本号>-win-x64.exe` 放到固定目录并启动，按提示授予管理员权限。在系统托盘中右键程序图标，直接选择 CPU 或 GPU 即可切换显示模式。暂停更新后，CH270 会在等待片刻后自行熄屏。

如果已开启开机启动，升级或移动目录后，先退出旧程序，再从新位置运行一次。程序会自动更新计划任务中的程序路径和工作目录。

## 开发与构建

使用 [mise](https://mise.jdx.dev/) 管理 .NET 10 SDK（`mise use -g dotnet@10`），在仓库根目录构建并运行单元测试。系统已能直接找到 SDK 时可省略 `mise exec --`。

```powershell
mise exec -- dotnet build -c Release
mise exec -- dotnet test -c Release --no-build
```

日常构建产物位于 `src/MiniDeepCoolDigital/bin/Release/net10.0-windows/win-x64/`。实现细节见[技术方案](docs/technical-plan.md)。

修改 `assets/DeepCool-original.png` 后，运行 `./tools/generate-icons.ps1` 重新生成应用和托盘共用的多尺寸图标。

发布时运行 `./package-release.ps1`，使用 mise 时可运行 `./package-release.ps1 -Dotnet (mise which dotnet)`。脚本生成 `src/MiniDeepCoolDigital/bin/MiniDeepCoolDigital-v<版本号>-win-x64.exe`，内嵌图标和硬件访问库，使用系统安装的 .NET 10 Desktop Runtime x64。

## 添加新设备

本项目目前只适配并实机验证了 CH270 DIGITAL。添加其他型号时，可以参考 [deepcool-digital-linux 的设备列表](https://github.com/Nortank12/deepcool-digital-linux/blob/main/device-list/README.md)及其[协议映射表](https://github.com/Nortank12/deepcool-digital-linux/tree/main/device-list/tables)，先确认 VID/PID、报文格式和设备支持的显示模式。上游项目用于协议研究，本项目独立实现 Windows 通信，不直接复制其代码。

1. 参考 [Ch270Device.cs](src/MiniDeepCoolDigital/Devices/Ch270Device.cs) 和 [Ch270Protocol.cs](src/MiniDeepCoolDigital/Devices/Ch270Protocol.cs)，为新设备实现识别、连接和报文编码；不要仅凭相同品牌或系列复用 CH270 报文。
2. 在 [DisplayWorker.cs](src/MiniDeepCoolDigital/Display/DisplayWorker.cs) 中接入新设备的枚举与写入，并让托盘设备菜单显示正确型号。只有设备确实支持的模式才应发送。
3. 在 [tests/MiniDeepCoolDigital.Tests/](tests/MiniDeepCoolDigital.Tests/) 加入报文字段与校验测试，再用真实设备确认显示内容、模式切换和断线重连。未经实机验证的型号应明确标为“未实机验证”。
