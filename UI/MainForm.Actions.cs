using System.Drawing;
using System.Net.WebSockets;
using System.Text.Json;
using NAudio.Wave;
using VoiceHub.Core;
using VoiceHub.Plugins.Asr;

namespace VoiceHub.UI;

public sealed partial class MainForm
{
    private async Task SaveConfigurationAsync(bool restart)
    {
        SetCommandBusy(true);
        try
        {
            var options = ReadOptionsFromFields();
            await _store.SaveAsync(options);
            _options = options;
            UpdateOverviewConfiguration(options);
            RuntimeLog.Info($"Configuration saved: {_store.FilePath}");

            if (restart)
            {
                StopMicrophoneTest();
                await _runtime.RestartAsync(options);
                RuntimeLog.Info("Saved configuration was applied.");
            }
        }
        catch (Exception ex)
        {
            RuntimeLog.Error(restart ? "Configuration could not be applied." : "Configuration could not be saved.", ex);
            MessageBox.Show(
                this,
                $"{(restart ? "保存或应用" : "保存")}失败：\n{ex.Message}",
                "VoiceHub",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        finally
        {
            SetCommandBusy(false);
            UpdateRuntimeState(_runtime.State);
        }
    }

    private async Task StartRuntimeAsync()
    {
        if (_runtime.State is VoiceHubRuntimeState.Running or VoiceHubRuntimeState.Starting) return;
        try
        {
            await _runtime.StartAsync(_options);
            _runtime.SetAsrInputEnabled(_asrInputEnabled);
        }
        catch (Exception ex)
        {
            RuntimeLog.Error("VoiceHub runtime could not start.", ex);
            MessageBox.Show(this, $"运行管线启动失败：\n{ex.Message}", "VoiceHub", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void StartAsrHotkeyHook()
    {
        try
        {
            _keyboardHook.Start();
            _asrHotkeyAvailable = true;
            RuntimeLog.Info("Global ASR hotkey listener started.");
        }
        catch (Exception ex)
        {
            _asrHotkeyAvailable = false;
            RuntimeLog.Error("Global ASR hotkey listener could not start.", ex);
        }
        UpdateAsrActivationUi();
    }

    private async Task ToggleRuntimeAsync()
    {
        _runtimeButton.Enabled = false;
        try
        {
            if (_runtime.State == VoiceHubRuntimeState.Running)
            {
                await _runtime.StopAsync();
            }
            else if (_runtime.State is VoiceHubRuntimeState.Stopped or VoiceHubRuntimeState.Faulted)
            {
                await StartRuntimeAsync();
            }
        }
        finally
        {
            UpdateRuntimeState(_runtime.State);
        }
    }

    private void RuntimeStateChanged(object? sender, VoiceHubRuntimeState state) =>
        RunOnUi(() => UpdateRuntimeState(state));

    private void UpdateRuntimeState(VoiceHubRuntimeState state)
    {
        var (text, color) = state switch
        {
            VoiceHubRuntimeState.Starting => ("正在启动语音管线", UiColors.Secondary),
            VoiceHubRuntimeState.Running => ("运行中", UiColors.Accent),
            VoiceHubRuntimeState.Stopping => ("正在停止", UiColors.Warning),
            VoiceHubRuntimeState.Faulted => ("启动失败", UiColors.Error),
            _ => ("已停止", UiColors.Muted),
        };
        _runtimeStateLabel.Text = text;
        _runtimeStateLabel.ForeColor = color;
        _overviewStateValue.Text = text;
        _overviewStateValue.ForeColor = color;
        _runtimeButton.Text = state == VoiceHubRuntimeState.Running ? "停止" : "启动";
        _runtimeButton.Enabled = state is VoiceHubRuntimeState.Running or VoiceHubRuntimeState.Stopped or VoiceHubRuntimeState.Faulted;
        if (state == VoiceHubRuntimeState.Running) _runtime.SetAsrInputEnabled(_asrInputEnabled);
        UpdateAsrActivationUi();
    }

    private void RuntimeJobChanged(object? sender, JobSnapshot snapshot) =>
        RunOnUi(() => UpdateJobRow(snapshot));

    private void UpdateJobRow(JobSnapshot snapshot)
    {
        if (!_jobRows.TryGetValue(snapshot.Job.Id, out var row))
        {
            _jobsGrid.Rows.Insert(0, new object?[]
            {
                snapshot.Job.CreatedAt.LocalDateTime.ToString("HH:mm:ss"),
                snapshot.Job.Text,
                snapshot.Job.SourceEngine,
                "-",
                "-",
            });
            row = _jobsGrid.Rows[0];
            row.Tag = snapshot.Job.Id;
            _jobRows[snapshot.Job.Id] = row;

            while (_jobsGrid.Rows.Count > 200)
            {
                var last = _jobsGrid.Rows[^1];
                if (last.Tag is string id) _jobRows.Remove(id);
                _jobsGrid.Rows.Remove(last);
            }
        }

        row.Cells["BiliVoice"].Value = SnapshotStatus(snapshot, "bili_voice");
        row.Cells["EchoLive"].Value = SnapshotStatus(snapshot, "echo_live");
    }

    private static string SnapshotStatus(JobSnapshot snapshot, string outputId)
    {
        if (!snapshot.Outputs.TryGetValue(outputId, out var status)) return "-";
        return status switch
        {
            OutputStatus.Pending => "等待中",
            OutputStatus.Playing => "播放中",
            OutputStatus.Done => "已完成",
            OutputStatus.Cancelled => "已取消",
            OutputStatus.Failed => "失败",
            _ => status.ToString(),
        };
    }

    private void RuntimeLogEntryWritten(object? sender, RuntimeLogEntry entry) =>
        RunOnUi(() => AppendLog(entry));

    private void AppendLog(RuntimeLogEntry entry)
    {
        if (_logBox.TextLength > 250_000)
        {
            _logBox.Select(0, _logBox.TextLength - 180_000);
            _logBox.SelectedText = string.Empty;
        }

        _logBox.SelectionStart = _logBox.TextLength;
        _logBox.SelectionLength = 0;
        _logBox.SelectionColor = entry.Level switch
        {
            "ERROR" => Color.FromArgb(255, 143, 148),
            "WARN" => Color.FromArgb(245, 190, 112),
            _ => UiColors.LogText,
        };
        _logBox.AppendText(entry + Environment.NewLine);
        _logBox.SelectionStart = _logBox.TextLength;
        _logBox.ScrollToCaret();
    }

    private void StatusTimerTick(object? sender, EventArgs e)
    {
        var snapshots = _runtime.GetProgramSnapshots()
            .ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        foreach (DataGridViewRow row in _programsGrid.Rows)
        {
            var id = CellText(row, "Id");
            row.Cells["Status"].Value = snapshots.TryGetValue(id, out var snapshot) && snapshot.IsRunning
                ? "运行中"
                : "已停止";
        }
    }

    private void ToggleMicrophoneTest()
    {
        if (_microphoneTest is not null)
        {
            StopMicrophoneTest();
            return;
        }

        try
        {
            var waveIn = new WaveInEvent
            {
                DeviceNumber = AudioDeviceResolver.Resolve(SelectedMicrophoneId()),
                WaveFormat = new WaveFormat(16000, 16, 1),
                BufferMilliseconds = 80,
            };
            waveIn.DataAvailable += MicrophoneTestDataAvailable;
            waveIn.RecordingStopped += MicrophoneTestRecordingStopped;
            _microphoneTest = waveIn;
            waveIn.StartRecording();
            _testMicrophoneButton.Text = "停止测试";
            RuntimeLog.Info($"Microphone level test started: {_microphoneCombo.Text}");
        }
        catch (Exception ex)
        {
            StopMicrophoneTest();
            RuntimeLog.Error("Microphone level test could not start.", ex);
            MessageBox.Show(this, $"麦克风测试失败：\n{ex.Message}", "VoiceHub", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void MicrophoneTestDataAvailable(object? sender, WaveInEventArgs e)
    {
        var peak = 0;
        for (var index = 0; index + 1 < e.BytesRecorded; index += 2)
        {
            var sample = Math.Abs((short)(e.Buffer[index] | e.Buffer[index + 1] << 8));
            if (sample > peak) peak = sample;
        }
        var level = Math.Clamp((int)Math.Round(peak / 32767d * 120d), 0, 100);
        RunOnUi(() => _microphoneLevel.Value = level);
    }

    private void MicrophoneTestRecordingStopped(object? sender, StoppedEventArgs e)
    {
        RunOnUi(() =>
        {
            if (e.Exception is not null) RuntimeLog.Error("Microphone level test stopped with an error.", e.Exception);
            StopMicrophoneTest();
        });
    }

    private void StopMicrophoneTest()
    {
        var waveIn = _microphoneTest;
        _microphoneTest = null;
        if (waveIn is not null)
        {
            waveIn.DataAvailable -= MicrophoneTestDataAvailable;
            waveIn.RecordingStopped -= MicrophoneTestRecordingStopped;
            try { waveIn.StopRecording(); } catch { }
            waveIn.Dispose();
        }
        _microphoneLevel.Value = 0;
        _testMicrophoneButton.Text = "开始测试";
    }

    private async Task TestBiliVoiceAsync()
    {
        SynchronizeBiliRoomId();
        _testBiliButton.Enabled = false;
        _biliTestResultLabel.Text = "测试中";
        _biliTestResultLabel.ForeColor = UiColors.Secondary;
        try
        {
            if (CurrentBiliRoomId() <= 0) throw new InvalidOperationException("请先填写真实的 B 站直播间号。");
            ValidateUri(_biliEnqueueUrlText.Text.Trim(), "BiliVoice TTS 入队地址", "http", "https");
            ValidateUri(_biliStatusUrlText.Text.Trim(), "BiliVoice 状态 WebSocket", "ws", "wss");

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
            using var response = await http.GetAsync(BuildBiliHealthUri(_biliEnqueueUrlText.Text.Trim()), timeout.Token);
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            var (ready, backend) = ReadHealth(body);

            using var socket = new ClientWebSocket();
            await socket.ConnectAsync(new Uri(_biliStatusUrlText.Text.Trim()), timeout.Token);
            socket.Abort();

            _biliTestResultLabel.Text = ready
                ? $"已连接{(string.IsNullOrWhiteSpace(backend) ? string.Empty : $" · {backend}")}"
                : "服务在线，TTS 未就绪";
            _biliTestResultLabel.ForeColor = ready ? UiColors.Accent : UiColors.Warning;
        }
        catch (Exception ex)
        {
            _biliTestResultLabel.Text = "连接失败";
            _biliTestResultLabel.ForeColor = UiColors.Error;
            RuntimeLog.Warn($"BiliVoice connection test failed: {ex.Message}");
        }
        finally
        {
            _testBiliButton.Enabled = _biliEnabledCheck.Checked;
        }
    }

    private async Task TestEchoLiveAsync()
    {
        _testEchoButton.Enabled = false;
        _echoTestResultLabel.Text = "测试中";
        _echoTestResultLabel.ForeColor = UiColors.Secondary;
        try
        {
            ValidateUri(_echoUrlText.Text.Trim(), "Echo-Live WebSocket", "ws", "wss");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            using var socket = new ClientWebSocket();
            await socket.ConnectAsync(new Uri(_echoUrlText.Text.Trim()), timeout.Token);
            socket.Abort();
            _echoTestResultLabel.Text = "已连接";
            _echoTestResultLabel.ForeColor = UiColors.Accent;
        }
        catch (Exception ex)
        {
            _echoTestResultLabel.Text = "连接失败";
            _echoTestResultLabel.ForeColor = UiColors.Error;
            RuntimeLog.Warn($"Echo-Live connection test failed: {ex.Message}");
        }
        finally
        {
            _testEchoButton.Enabled = _echoEnabledCheck.Checked;
        }
    }

    private static Uri BuildBiliHealthUri(string enqueueAddress)
    {
        var builder = new UriBuilder(enqueueAddress)
        {
            Path = "/api/tts/health",
            Query = string.Empty,
        };
        return builder.Uri;
    }

    private static (bool Ready, string Backend) ReadHealth(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var ready = root.TryGetProperty("ready", out var readyNode) && readyNode.ValueKind == JsonValueKind.True;
            var backend = root.TryGetProperty("backend", out var backendNode) ? backendNode.GetString() ?? string.Empty : string.Empty;
            return (ready, backend);
        }
        catch
        {
            return (false, string.Empty);
        }
    }

    private void AddProgramRow()
    {
        var suffix = 1;
        string id;
        do { id = $"program{suffix++}"; }
        while (_programsGrid.Rows.Cast<DataGridViewRow>().Any(x =>
            string.Equals(CellText(x, "Id"), id, StringComparison.OrdinalIgnoreCase)));

        var index = _programsGrid.Rows.Add(id, "已停止", true, false, string.Empty, string.Empty, string.Empty, string.Empty, true, 0, "normal");
        _programsGrid.CurrentCell = _programsGrid.Rows[index].Cells["Id"];
        _programsGrid.BeginEdit(true);
    }

    private void RemoveSelectedProgram()
    {
        if (_programsGrid.CurrentRow is { } row) _programsGrid.Rows.Remove(row);
    }

    private void BrowseSelectedProgram()
    {
        if (_programsGrid.CurrentRow is not { } row) return;
        using var dialog = new OpenFileDialog
        {
            Title = "选择托管程序或页面",
            Filter = "程序和页面 (*.exe;*.cmd;*.bat;*.html)|*.exe;*.cmd;*.bat;*.html|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            InitialDirectory = Directory.Exists(CellText(row, "WorkingDirectory"))
                ? CellText(row, "WorkingDirectory")
                : AppContext.BaseDirectory,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        row.Cells["FileName"].Value = Path.GetFileName(dialog.FileName);
        row.Cells["WorkingDirectory"].Value = Path.GetDirectoryName(dialog.FileName) ?? string.Empty;
        row.Cells["UseShell"].Value = !string.Equals(Path.GetExtension(dialog.FileName), ".exe", StringComparison.OrdinalIgnoreCase);
    }

    private async void StartSelectedProgram()
    {
        if (_programsGrid.CurrentRow is not { } row) return;
        var id = CellText(row, "Id");
        if (string.IsNullOrWhiteSpace(id)) return;
        var started = await _runtime.StartProgramAsync(id);
        if (!started)
        {
            MessageBox.Show(
                this,
                "该程序不在当前已应用的配置中，或启动失败。请先保存并应用配置，然后重试。",
                "VoiceHub",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
        StatusTimerTick(null, EventArgs.Empty);
    }

    private void SetCommandBusy(bool busy)
    {
        _saveButton.Enabled = !busy;
        _applyButton.Enabled = !busy;
        _runtimeButton.Enabled = !busy;
        _asrActivationKeyText.Enabled = !busy;
        UseWaitCursor = busy;
    }

    private void RunOnUi(Action action)
    {
        if (IsDisposed || Disposing) return;
        if (InvokeRequired)
        {
            if (IsHandleCreated) BeginInvoke(action);
            return;
        }
        action();
    }
}
