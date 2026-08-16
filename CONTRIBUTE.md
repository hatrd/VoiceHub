# VoiceHub 开发指南

这份文档记录本项目的本地开发环境、构建命令和插件开发入口。

## 开发环境

- Windows 10 1809（版本 `10.0.17763`）或更高版本；推荐使用 Windows 10/11。
- .NET 8 SDK（不是只安装 .NET Runtime）。项目目标框架为 `net8.0-windows10.0.19041.0`。
- Git，以及可正常访问 NuGet 的网络环境。
- 麦克风设备；运行 ASR 时使用 16 kHz 音频输入。

可以使用 Windows Package Manager 安装 SDK：

```powershell
winget install Microsoft.DotNet.SDK.8
```

安装后请重新打开终端，让新的 `dotnet` PATH 生效。

确认 SDK 是否安装：

```powershell
dotnet --info
dotnet --list-sdks
```

输出中应包含 `8.x` SDK。只有 `8.0.x` Runtime 不能执行还原、编译和发布。

## 获取、还原和运行

在 `VoiceHub` 目录执行：

```powershell
dotnet restore
dotnet build
dotnet run
```

首次还原会下载 NAudio、Vosk、Sherpa-ONNX、Newtonsoft.Json 和 System.Speech 等 NuGet 依赖。构建输出位于 `bin/Debug/net8.0-windows10.0.19041.0/`。

发布 Windows x64 版本：

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -o .\artifacts\win-x64
```

如果目标机器没有安装 .NET 8 Runtime，可改用 `--self-contained true`，发布包会更大。ARM64 发布时将 `win-x64` 替换为 `win-arm64`。

## ASR 模型和本地服务

模型文件和原生运行库不随源码提交，请自行准备并通过 `appsettings.json` 配置：

- Sherpa-ONNX：将模型目录填入 `asr.sherpaModelPath`；未填写时会尝试 `models/sherpa-default`。目录至少要包含 `tokens.txt` 和对应的 `.onnx` 文件。
- Vosk：将模型目录填入 `asr.voskModelPath`，并把 `asr.engine` 设为 `vosk`。
- Windows：把 `asr.engine` 设为 `windows`，使用系统语音识别能力。

`asr.activationMode` 控制全局识别热键：`hold` 为长按生效，`toggle` 为按键切换，
`always` 为一直生效。`asr.activationKey` 保存按键名称，默认是 `=`，也可在
“语音识别”页直接录入任意按键。缺省模式为 `hold`，缺少这些字段的旧配置也会采用此默认值。

模型通常较大，建议放在本机的 `models/` 目录；不要把模型、`.onnx`、`.ckpt` 或 `.pth` 文件提交到 Git。

Windows 从浏览器下载的 ZIP 可能带有互联网区域标记。建议在解压前右键 ZIP → 属性 → “解除锁定”，或执行 `Unblock-File <zip路径>`。如果已经解压且 EXE/DLL 被阻止，可以对明确的工具目录执行：

```powershell
Get-ChildItem -LiteralPath "C:\path\to\tool" -Recurse -File | Unblock-File
```

这类锁定会导致未签名 EXE 弹出确认，也可能让 BiliVoice 的 `Python.Runtime.dll` 加载失败。

要联调完整链路，还需要：

1. 确认 BiliVoice 的 HTTP 入队地址，并填写真实的 B 站直播间号；HTTP 请求和状态 WebSocket 必须使用同一个 `room_id`。BiliVoice 会用它连接该直播间的弹幕流，同时把 TTS 状态广播到这个号码对应的 WebSocket 通道。
2. 确认 Echo-Live-WebSocket-Server 的 `server_config.json` 端口，并让 Echo-Live 连接到 `ws://127.0.0.1:3000`（或实际端口）。示例 `managedPrograms.echoLiveServer` 会自动启动它。
3. 在 `appsettings.json` 中启用对应输出插件并填写地址。Echo-Live 字幕默认等 BiliVoice 状态变为 `playing` 后才发送。

`managedPrograms` 可以配置 Hub 自动或手动拉起这些本地程序。`autoStart` 为 `true` 时随 Hub 自动启动；设为 `false` 后，可在 UI 的“程序管理”页手动启动。外部服务暂时不可用不会导致 Hub 退出。

## 插件开发

核心契约位于 `Core/Contracts.cs`：

- `IAsrPlugin`：启动/停止音频识别并发布 `AsrResult`。
- `IOutputPlugin`：接收 `DispatchJob`，报告 `pending`、`playing`、`done`、`cancelled`、`failed` 等状态。
- `IVoiceHubPluginModule`：向宿主注册 ASR 或输出插件工厂。

开发外部插件时，创建一个 class library，引用 VoiceHub 项目或稳定的契约程序集，实现一个公共的无参模块类型，然后复制生成的 DLL 到运行目录的 `plugins/`：

```csharp
public sealed class ExampleModule : IVoiceHubPluginModule
{
    public string Id => "example";

    public void Register(PluginRegistry registry)
    {
        registry.AddAsr("example-asr", options => new ExampleAsr(options));
        registry.AddOutput("example-output", options => new ExampleOutput(options));
    }
}
```

插件中的网络请求、设备回调和音频处理应保持异步，不能在麦克风回调里同步等待 TTS 或字幕接口。插件 ID 写入 `appsettings.json` 后即可由宿主选择。

## 常见问题

- `dotnet restore` 找不到包：检查 NuGet 源、代理和网络；不要把仅安装 Runtime 当作 SDK。
- `dotnet build` 找不到 Windows 目标框架：确认使用 .NET 8 SDK，并在 Windows 上构建。
- ASR 启动失败：检查模型目录、模型文件完整性、麦克风权限和 `asr.engine` 拼写。
- BiliVoice 一直是 `pending`：检查配置的 `room_id` 是否为真实 B 站直播间号、是否与状态 WebSocket URL 一致，且 BiliVoice 正在运行。
- Echo-Live 没有字幕：确认 WebSocket Server 正在监听，且 BiliVoice 对应任务先收到 `playing`；该状态表示合成完成并即将播放。

## 许可

VoiceHub 自身使用 MIT License，详见 `LICENSE`。提交新插件或依赖时，请同时确认其代码、模型和原生运行库的第三方许可，并在必要时补充许可证和归属信息。
