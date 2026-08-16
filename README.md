# VoiceHub

VoiceHub is a Windows-local voice routing hub. It captures microphone audio,
transcribes it with a selectable ASR plugin, and dispatches final recognition
segments to independent output plugins.

The initial built-in pipeline is:

```text
microphone -> Windows / Vosk / Sherpa-ONNX -> scheduler
                                      |-> BiliVoice TTS queue
                                      `-> Echo-Live subtitle WebSocket
```

The project is released under the MIT License.

## Why the scheduler exists

Each recognition segment receives a `job_id`. Every output has its own state:

```text
pending -> playing -> done
             `------> cancelled / failed
```

BiliVoice returns a `tts_key`. VoiceHub joins that key with the job and listens
on the BiliVoice WebSocket using the same `room_id`. When the matching task
reaches `playing`, VoiceHub sends the subtitle to Echo-Live. A missing terminal
status is converted to `failed` after `ttsStatusTimeoutSeconds`.

`playing` means BiliVoice has finished synthesis and is about to start local
playback. It does not interrupt an item that is already playing.

## Run

1. Install the .NET 8 SDK and restore packages.
2. Put the Sherpa model in a configured directory, or in `models/sherpa-default`.
3. Start VoiceHub and configure the microphone, ASR, output services, and managed programs in the UI.
4. Ensure Echo-Live WebSocket is enabled in the Echo-Live settings.
5. Run VoiceHub:

```powershell
dotnet run --project .\VoiceHub.csproj
```

VoiceHub opens its Windows configuration UI before its dependencies are ready.
Use **Save** to persist changes or **Apply and restart** to rebuild the active
voice pipeline immediately. Programs with `autoStart: true` are launched in the
background; other enabled programs can be started from the **Programs** tab.

An unavailable ASR model or output service is reported as a degraded component
and does not stop the Hub. The BiliVoice status WebSocket reconnects in the
background.

The source checkout does not include model files or native runtime assets.

## Configuration

`asr.engine` accepts `windows`, `vosk`, `sherpa-onnx`, and external plugin IDs.
The built-in ASR implementations use the same 16 kHz microphone pipeline as
Ucantalk. `sherpaProvider` accepts `cpu`, `cuda`, or `dml`.

`asr.activationMode` controls the global recognition hotkey: `hold` recognizes
only while the key is held, `toggle` switches recognition on each press, and
`always` keeps recognition enabled. `asr.activationKey` accepts any Windows key
name and defaults to `=`; it can also be captured directly in the "语音识别"
tab. The default mode is `hold`.

The Echo-Live `username` may be empty. It controls only the speaker name shown
with subtitles; VoiceHub keeps a stable WebSocket client identity separately.

BiliVoice requires the enqueue URL and a status WebSocket URL containing the
same room ID that is sent in the HTTP body. This ID is the real Bilibili live
room number: BiliVoice uses it both to connect to that room's danmaku stream and
as the channel on which it broadcasts TTS status. Its endpoints are normally:

```text
POST http://127.0.0.1:5176/api/tts/enqueue
WS   ws://127.0.0.1:5176/ws/danmaku?room_id=<your-live-room-number>
```

The BiliVoice launcher can move to another port when `5176` is occupied, so
keep both URLs configurable.

## Managed programs

`managedPrograms` is a generic local process launcher. Each entry supports:

- `enabled`: expose the program to the Hub.
- `autoStart`: launch it automatically after the Hub starts.
- `fileName`, `workingDirectory`, and `arguments`: define the entry point.
- `processName`: optional duplicate-process detection for executables.
- `useShellExecute`: use `true` for HTML/URLs; use `false` to start EXE files
  directly without a Windows Shell confirmation step.
- `startupDelaySeconds` and `windowStyle`: control startup timing and window state.

The sample configuration launches `bili_voice.exe`, starts `Echo-Live WebSocket
Server.exe`, and then opens Echo-Live's `live.html`. The server reads
`server_config.json` from its working directory and normally listens on port
`3000`.

## Plugins

The contracts are in `Core/Contracts.cs`:

- `IAsrPlugin` publishes `AsrResult` values.
- `IOutputPlugin` accepts a `DispatchJob` and publishes `OutputStatusUpdate`.
- `IVoiceHubPluginModule` registers factories without changing the host.

Place a plugin assembly in the output `plugins` directory. The assembly must
reference the VoiceHub assembly and expose a public parameterless module type:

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

External plugins should keep network calls and device callbacks asynchronous;
the ASR audio callback must never wait on an output API.
