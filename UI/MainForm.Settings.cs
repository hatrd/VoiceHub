using System.Drawing;
using VoiceHub.Configuration;
using VoiceHub.Core;
using VoiceHub.Plugins.Asr;

namespace VoiceHub.UI;

public sealed partial class MainForm
{
    private void ConfigureActions()
    {
        _saveButton.Click += async (_, _) => await SaveConfigurationAsync(false);
        _applyButton.Click += async (_, _) => await SaveConfigurationAsync(true);
        _runtimeButton.Click += async (_, _) => await ToggleRuntimeAsync();
        _refreshMicrophonesButton.Click += (_, _) => RefreshMicrophones(SelectedMicrophoneId());
        _testMicrophoneButton.Click += (_, _) => ToggleMicrophoneTest();
        _asrEngineCombo.SelectedValueChanged += (_, _) => UpdateAsrControlState();
        _asrActivationModeCombo.SelectedValueChanged += (_, _) => AsrActivationModeChanged();
        _asrActivationKeyText.Enter += (_, _) => BeginAsrHotkeyCapture();
        _asrActivationKeyText.Leave += (_, _) => EndAsrHotkeyCapture();
        _asrActivationKeyText.PreviewKeyDown += (_, e) => e.IsInputKey = true;
        _asrActivationKeyText.KeyDown += AsrActivationKeyTextKeyDown;
        _biliRoomNumber.ValueChanged += (_, _) =>
        {
            if (!_loadingFields) SynchronizeBiliRoomId();
        };
        _biliRoomNumber.TextChanged += (_, _) =>
        {
            if (!_loadingFields) SynchronizeBiliRoomId();
        };
        _biliEnabledCheck.CheckedChanged += (_, _) => UpdateOutputControlState();
        _echoEnabledCheck.CheckedChanged += (_, _) => UpdateOutputControlState();
        _testBiliButton.Click += async (_, _) => await TestBiliVoiceAsync();
        _testEchoButton.Click += async (_, _) => await TestEchoLiveAsync();
    }

    private async Task LoadConfigurationAsync()
    {
        try
        {
            _options = await _store.LoadAsync();
            PopulateFields(_options);
            RuntimeLog.Info($"Configuration loaded: {_store.FilePath}");
        }
        catch (Exception ex)
        {
            _options = new VoiceHubOptions();
            _options.Normalize();
            PopulateFields(_options);
            RuntimeLog.Error("Configuration could not be loaded; defaults are shown.", ex);
            MessageBox.Show(this, $"配置读取失败：\n{ex.Message}", "VoiceHub", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void PopulateFields(VoiceHubOptions options)
    {
        _loadingFields = true;
        try
        {
            SelectChoice(_asrEngineCombo, options.Asr.Engine);
            SelectChoice(_asrActivationModeCombo, options.Asr.ActivationMode);
            _asrInputEnabled = options.Asr.StartsInputEnabled;
            _asrActivationKey = ParseAsrActivationKey(options.Asr.ActivationKey);
            RefreshMicrophones(options.Asr.MicrophoneDeviceId);
            _voskModelPathText.Text = options.Asr.VoskModelPath;
            _sherpaModelPathText.Text = options.Asr.SherpaModelPath;
            _sherpaProviderCombo.SelectedIndex = options.Asr.SherpaProvider switch
            {
                "cuda" => 1,
                "dml" => 2,
                _ => 0,
            };
            _sherpaThreadsNumber.Value = Clamp(options.Asr.SherpaNumThreads, _sherpaThreadsNumber);
            _sherpaHotwordsText.Lines = options.Asr.SherpaHotwords;
            _hotwordScoreNumber.Value = options.Asr.SherpaHotwordScore;
            _saveSamplesCheck.Checked = options.Asr.SaveSherpaSamples;
            _sampleDirectoryText.Text = options.Asr.SampleDirectory;
            _sherpaDecodingCombo.SelectedIndex = options.Asr.SherpaDecodingMethod == "modified_beam_search" ? 1 : 0;
            _bufferMillisecondsNumber.Value = Clamp(options.Asr.BufferMilliseconds, _bufferMillisecondsNumber);

            _biliEnabledCheck.Checked = options.Outputs.BiliVoice.Enabled;
            _biliEnqueueUrlText.Text = options.Outputs.BiliVoice.EnqueueUrl;
            _biliRoomNumber.Value = Clamp(options.Outputs.BiliVoice.RoomId, _biliRoomNumber);
            _biliStatusUrlText.Text = options.Outputs.BiliVoice.StatusWebSocketUrl;
            _biliPriorityCombo.SelectedItem = options.Outputs.BiliVoice.Priority;
            if (_biliPriorityCombo.SelectedIndex < 0) _biliPriorityCombo.SelectedIndex = 0;
            _biliConnectTimeoutNumber.Value = Clamp(options.Outputs.BiliVoice.ConnectTimeoutSeconds, _biliConnectTimeoutNumber);
            _biliReconnectNumber.Value = Clamp(options.Outputs.BiliVoice.ReconnectDelaySeconds, _biliReconnectNumber);

            _echoEnabledCheck.Checked = options.Outputs.EchoLive.Enabled;
            _echoUrlText.Text = options.Outputs.EchoLive.WebSocketUrl;
            _echoUsernameText.Text = options.Outputs.EchoLive.Username;
            _echoWaitForTtsCheck.Checked = options.Outputs.EchoLive.WaitForBiliVoicePlaying;
            _echoTimeoutNumber.Value = Clamp(options.Outputs.EchoLive.ConnectTimeoutSeconds, _echoTimeoutNumber);
            _ttsStatusTimeoutNumber.Value = Clamp(options.Scheduler.TtsStatusTimeoutSeconds, _ttsStatusTimeoutNumber);
            _concurrentDispatchesNumber.Value = Clamp(options.Scheduler.MaxConcurrentDispatches, _concurrentDispatchesNumber);

            PopulateProgramRows(options);
            UpdateBiliRoomValidation();
            UpdateOverviewConfiguration(options);
        }
        finally
        {
            _loadingFields = false;
        }

        UpdateAsrControlState();
        UpdateAsrActivationUi();
        UpdateOutputControlState();
    }

    private VoiceHubOptions ReadOptionsFromFields()
    {
        _programsGrid.EndEdit();
        SynchronizeBiliRoomId();

        var engine = (_asrEngineCombo.SelectedItem as Choice)?.Value ?? "sherpa-onnx";
        var options = new VoiceHubOptions
        {
            Asr = new AsrOptions
            {
                Engine = engine,
                MicrophoneDeviceId = SelectedMicrophoneId(),
                ActivationMode = SelectedAsrActivationMode(),
                ActivationKey = AsrActivationKeyConfigName(_asrActivationKey),
                VoskModelPath = _voskModelPathText.Text.Trim(),
                SherpaModelPath = _sherpaModelPathText.Text.Trim(),
                SherpaProvider = _sherpaProviderCombo.SelectedIndex switch
                {
                    1 => "cuda",
                    2 => "dml",
                    _ => "cpu",
                },
                SherpaNumThreads = Decimal.ToInt32(_sherpaThreadsNumber.Value),
                SherpaHotwords = _sherpaHotwordsText.Lines,
                SherpaHotwordScore = _hotwordScoreNumber.Value,
                SaveSherpaSamples = _saveSamplesCheck.Checked,
                SampleDirectory = _sampleDirectoryText.Text,
                SherpaDecodingMethod = _sherpaDecodingCombo.SelectedIndex == 1
                    ? "modified_beam_search"
                    : "greedy_search",
                BufferMilliseconds = Decimal.ToInt32(_bufferMillisecondsNumber.Value),
            },
            Outputs = new OutputOptions
            {
                BiliVoice = new BiliVoiceOptions
                {
                    Enabled = _biliEnabledCheck.Checked,
                    EnqueueUrl = _biliEnqueueUrlText.Text.Trim(),
                    StatusWebSocketUrl = _biliStatusUrlText.Text.Trim(),
                    RoomId = CurrentBiliRoomId(),
                    Priority = _biliPriorityCombo.SelectedItem?.ToString() ?? "HIGH",
                    ConnectTimeoutSeconds = Decimal.ToInt32(_biliConnectTimeoutNumber.Value),
                    ReconnectDelaySeconds = Decimal.ToInt32(_biliReconnectNumber.Value),
                },
                EchoLive = new EchoLiveOptions
                {
                    Enabled = _echoEnabledCheck.Checked,
                    WebSocketUrl = _echoUrlText.Text.Trim(),
                    Username = _echoUsernameText.Text.Trim(),
                    WaitForBiliVoicePlaying = _echoWaitForTtsCheck.Checked,
                    ConnectTimeoutSeconds = Decimal.ToInt32(_echoTimeoutNumber.Value),
                },
            },
            Scheduler = new SchedulerOptions
            {
                TtsStatusTimeoutSeconds = Decimal.ToInt32(_ttsStatusTimeoutNumber.Value),
                MaxConcurrentDispatches = Decimal.ToInt32(_concurrentDispatchesNumber.Value),
            },
            ManagedPrograms = ReadManagedPrograms(),
        };

        ValidateOptions(options);
        options.Normalize();
        return options;
    }

    private Dictionary<string, ManagedProgramOptions> ReadManagedPrograms()
    {
        var programs = new Dictionary<string, ManagedProgramOptions>(StringComparer.OrdinalIgnoreCase);
        foreach (DataGridViewRow row in _programsGrid.Rows)
        {
            var id = Convert.ToString(row.Cells["Id"].Value)?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(id)) continue;
            if (programs.ContainsKey(id)) throw new InvalidOperationException($"程序 ID 重复：{id}");

            programs[id] = new ManagedProgramOptions
            {
                Enabled = CellBool(row, "Enabled", true),
                AutoStart = CellBool(row, "AutoStart", false),
                FileName = CellText(row, "FileName"),
                WorkingDirectory = CellText(row, "WorkingDirectory"),
                Arguments = CellText(row, "Arguments"),
                ProcessName = CellText(row, "ProcessName"),
                UseShellExecute = CellBool(row, "UseShell", true),
                StartupDelaySeconds = Math.Clamp(CellInt(row, "Delay"), 0, 120),
                WindowStyle = CellText(row, "WindowStyle", "normal"),
            };
        }
        return programs;
    }

    private static void ValidateOptions(VoiceHubOptions options)
    {
        if (options.Outputs.BiliVoice.Enabled)
        {
            ValidateUri(options.Outputs.BiliVoice.EnqueueUrl, "BiliVoice TTS 入队地址", "http", "https");
            ValidateUri(options.Outputs.BiliVoice.StatusWebSocketUrl, "BiliVoice 状态 WebSocket", "ws", "wss");
            if (options.Outputs.BiliVoice.RoomId <= 0)
            {
                throw new InvalidOperationException("启用 BiliVoice 时必须填写真实的 B 站直播间号。");
            }
            if (!BiliVoiceRoomRouting.MatchesStatusChannel(
                options.Outputs.BiliVoice.StatusWebSocketUrl,
                options.Outputs.BiliVoice.RoomId))
            {
                throw new InvalidOperationException("BiliVoice 状态 WebSocket 的 room_id 必须与 B 站直播间号一致。");
            }
        }

        if (options.Outputs.EchoLive.Enabled)
        {
            ValidateUri(options.Outputs.EchoLive.WebSocketUrl, "Echo-Live WebSocket", "ws", "wss");
        }
    }

    private void PopulateProgramRows(VoiceHubOptions options)
    {
        _programsGrid.Rows.Clear();
        foreach (var pair in options.ManagedPrograms.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            var value = pair.Value;
            _programsGrid.Rows.Add(
                pair.Key,
                "已停止",
                value.Enabled,
                value.AutoStart,
                value.FileName,
                value.WorkingDirectory,
                value.Arguments,
                value.ProcessName,
                value.UseShellExecute,
                value.StartupDelaySeconds,
                value.WindowStyle);
        }
    }

    private void RefreshMicrophones(string configuredId)
    {
        var devices = AudioDeviceResolver.GetDevices().ToList();
        if (!devices.Any(x => string.Equals(x.Id, configuredId, StringComparison.OrdinalIgnoreCase)))
        {
            devices.Add(new AudioInputDevice(configuredId, $"不可用的设备 ({configuredId})", false));
        }

        _microphoneCombo.DataSource = null;
        _microphoneCombo.DisplayMember = nameof(AudioInputDevice.Name);
        _microphoneCombo.ValueMember = nameof(AudioInputDevice.Id);
        _microphoneCombo.DataSource = devices;
        _microphoneCombo.SelectedValue = configuredId;
        if (_microphoneCombo.SelectedIndex < 0) _microphoneCombo.SelectedIndex = 0;
        UpdateOverviewConfigurationFromFields();
    }

    private string SelectedMicrophoneId() =>
        _microphoneCombo.SelectedValue?.ToString() ?? "default";

    private void UpdateAsrControlState()
    {
        var engine = (_asrEngineCombo.SelectedItem as Choice)?.Value ?? "sherpa-onnx";
        _voskModelPathText.Enabled = engine == "vosk";
        var sherpa = engine == "sherpa-onnx";
        _sherpaModelPathText.Enabled = sherpa;
        _sherpaProviderCombo.Enabled = sherpa;
        _sherpaThreadsNumber.Enabled = sherpa;
        _sherpaDecodingCombo.Enabled = sherpa;
        _sherpaHotwordsText.Enabled = sherpa;
        _hotwordScoreNumber.Enabled = sherpa;
        _saveSamplesCheck.Enabled = sherpa;
        _sampleDirectoryText.Parent!.Enabled = sherpa;
        UpdateOverviewConfigurationFromFields();
    }

    private string SelectedAsrActivationMode() =>
        AsrActivationModes.Normalize((_asrActivationModeCombo.SelectedItem as Choice)?.Value);

    private void AsrActivationModeChanged()
    {
        if (_loadingFields) return;
        _asrHotkeyPressed = false;
        SetAsrInputEnabled(AsrActivationModes.IsAlways(SelectedAsrActivationMode()));
    }

    private static Keys ParseAsrActivationKey(string? value)
    {
        if (string.Equals(value?.Trim(), "=", StringComparison.Ordinal)) return Keys.Oemplus;
        if (Enum.TryParse<Keys>(value, true, out var parsed))
        {
            var key = parsed & Keys.KeyCode;
            if (key != Keys.None) return key;
        }
        return Keys.Oemplus;
    }

    private static string AsrActivationKeyDisplayName(Keys key)
    {
        if ((key & Keys.KeyCode) == Keys.Oemplus) return "=";
        try
        {
            return new KeysConverter().ConvertToString(key) ?? key.ToString();
        }
        catch { return key.ToString(); }
    }

    private static string AsrActivationKeyConfigName(Keys key) =>
        (key & Keys.KeyCode) == Keys.Oemplus ? "=" : key.ToString();

    private void BeginAsrHotkeyCapture()
    {
        _capturingAsrHotkey = true;
        _asrHotkeyPressed = false;
        if (SelectedAsrActivationMode() == AsrActivationModes.Hold)
        {
            SetAsrInputEnabled(false);
        }
        _asrActivationKeyText.BackColor = Color.FromArgb(232, 237, 233);
        _asrActivationKeyText.SelectAll();
    }

    private void EndAsrHotkeyCapture()
    {
        _capturingAsrHotkey = false;
        UpdateAsrActivationUi();
    }

    private void AsrActivationKeyTextKeyDown(object? sender, KeyEventArgs e)
    {
        e.Handled = true;
        e.SuppressKeyPress = true;

        var key = e.KeyCode & Keys.KeyCode;
        if (key == Keys.None) return;
        _asrActivationKey = key;
        _asrHotkeyPressed = false;
        RuntimeLog.Info($"ASR activation hotkey changed: {_asrActivationKey}");
        UpdateAsrActivationUi();
        BeginInvoke(() => _asrActivationModeCombo.Focus());
    }

    private void GlobalKeyboardKeyStateChanged(object? sender, GlobalKeyStateChangedEventArgs e) =>
        RunOnUi(() => HandleGlobalKeyboardKeyStateChanged(e));

    private void HandleGlobalKeyboardKeyStateChanged(GlobalKeyStateChangedEventArgs e)
    {
        if (_capturingAsrHotkey || e.VirtualKey != ((int)_asrActivationKey & (int)Keys.KeyCode)) return;

        var mode = SelectedAsrActivationMode();
        if (mode == AsrActivationModes.Always) return;
        if (e.IsPressed)
        {
            if (_asrHotkeyPressed) return;
            _asrHotkeyPressed = true;
            if (mode == AsrActivationModes.Hold)
            {
                SetAsrInputEnabled(true);
            }
            else if (mode == AsrActivationModes.Toggle)
            {
                SetAsrInputEnabled(!_asrInputEnabled);
            }
        }
        else
        {
            if (!_asrHotkeyPressed) return;
            _asrHotkeyPressed = false;
            if (mode == AsrActivationModes.Hold) SetAsrInputEnabled(false);
        }
    }

    private void SetAsrInputEnabled(bool enabled)
    {
        _asrInputEnabled = enabled;
        if (_runtime.State == VoiceHubRuntimeState.Running)
        {
            _runtime.SetAsrInputEnabled(enabled);
        }
        UpdateAsrActivationUi();
    }

    private void UpdateAsrActivationUi()
    {
        var mode = SelectedAsrActivationMode();
        var keyName = AsrActivationKeyDisplayName(_asrActivationKey);
        _asrActivationKeyText.Text = keyName;
        _asrActivationKeyText.BackColor = _capturingAsrHotkey
            ? Color.FromArgb(232, 237, 233)
            : UiColors.Surface;
        _asrActivationKeyText.AccessibleName = $"识别热键 {keyName}";

        var (status, color) = mode switch
        {
            AsrActivationModes.Always => ("一直生效", UiColors.Accent),
            _ when !_asrHotkeyAvailable => ("全局热键不可用", UiColors.Error),
            _ when _asrInputEnabled => ($"识别中 · {keyName}", UiColors.Accent),
            _ => ($"等待热键 · {keyName}", UiColors.Muted),
        };
        _asrActivationStatusLabel.Text = status;
        _asrActivationStatusLabel.ForeColor = color;
    }

    private void UpdateOutputControlState()
    {
        foreach (var control in new Control[]
        {
            _biliEnqueueUrlText, _biliRoomNumber, _biliStatusUrlText, _biliPriorityCombo,
            _biliConnectTimeoutNumber, _biliReconnectNumber, _testBiliButton,
        }) control.Enabled = _biliEnabledCheck.Checked;

        foreach (var control in new Control[]
        {
            _echoUrlText, _echoUsernameText, _echoWaitForTtsCheck, _echoTimeoutNumber, _testEchoButton,
        }) control.Enabled = _echoEnabledCheck.Checked;
        UpdateOverviewConfigurationFromFields();
    }

    private void SynchronizeBiliRoomId()
    {
        var updated = BiliVoiceRoomRouting.SynchronizeStatusChannel(
            _biliStatusUrlText.Text.Trim(),
            CurrentBiliRoomId());
        if (updated is not null) _biliStatusUrlText.Text = updated;
        UpdateBiliRoomValidation();
    }

    private void UpdateBiliRoomValidation()
    {
        var roomId = CurrentBiliRoomId();
        if (roomId <= 0)
        {
            _biliTestResultLabel.Text = "需要直播间号";
            _biliTestResultLabel.ForeColor = UiColors.Warning;
            return;
        }

        if (!BiliVoiceRoomRouting.MatchesStatusChannel(_biliStatusUrlText.Text, roomId))
        {
            _biliTestResultLabel.Text = "room_id 不一致";
            _biliTestResultLabel.ForeColor = UiColors.Error;
            return;
        }

        _biliTestResultLabel.Text = "未测试";
        _biliTestResultLabel.ForeColor = UiColors.Muted;
    }

    private int CurrentBiliRoomId()
    {
        return int.TryParse(_biliRoomNumber.Text, out var typed)
            ? Math.Max(0, typed)
            : Decimal.ToInt32(_biliRoomNumber.Value);
    }

    private void UpdateOverviewConfiguration(VoiceHubOptions options)
    {
        _overviewMicrophoneValue.Text = MicrophoneDisplayName(options.Asr.MicrophoneDeviceId);
        _overviewAsrValue.Text = options.Asr.Engine;
        var outputs = new List<string>();
        if (options.Outputs.BiliVoice.Enabled) outputs.Add("BiliVoice");
        if (options.Outputs.EchoLive.Enabled) outputs.Add("Echo-Live");
        _overviewOutputsValue.Text = outputs.Count == 0 ? "无" : string.Join(" + ", outputs);
    }

    private void UpdateOverviewConfigurationFromFields()
    {
        if (_loadingFields) return;
        _overviewMicrophoneValue.Text = _microphoneCombo.Text;
        _overviewAsrValue.Text = (_asrEngineCombo.SelectedItem as Choice)?.Text ?? "-";
        var outputs = new List<string>();
        if (_biliEnabledCheck.Checked) outputs.Add("BiliVoice");
        if (_echoEnabledCheck.Checked) outputs.Add("Echo-Live");
        _overviewOutputsValue.Text = outputs.Count == 0 ? "无" : string.Join(" + ", outputs);
    }

    private string MicrophoneDisplayName(string id)
    {
        return AudioDeviceResolver.GetDevices()
            .FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase))?.Name
            ?? $"设备 {id}";
    }

    private void BrowseForFolder(TextBox target, string description = "选择模型目录")
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = description,
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
            InitialDirectory = Directory.Exists(target.Text) ? target.Text : AppContext.BaseDirectory,
        };
        if (dialog.ShowDialog(this) == DialogResult.OK) target.Text = dialog.SelectedPath;
    }

    private static void SelectChoice(ComboBox comboBox, string value)
    {
        for (var index = 0; index < comboBox.Items.Count; index++)
        {
            if (comboBox.Items[index] is Choice choice &&
                string.Equals(choice.Value, value, StringComparison.OrdinalIgnoreCase))
            {
                comboBox.SelectedIndex = index;
                return;
            }
        }
        comboBox.SelectedIndex = comboBox.Items.Count > 0 ? 0 : -1;
    }

    private static decimal Clamp(int value, NumericUpDown control) =>
        Math.Clamp((decimal)value, control.Minimum, control.Maximum);

    private static bool CellBool(DataGridViewRow row, string name, bool fallback) =>
        row.Cells[name].Value is bool value ? value : fallback;

    private static string CellText(DataGridViewRow row, string name, string fallback = "") =>
        Convert.ToString(row.Cells[name].Value)?.Trim() is { Length: > 0 } value ? value : fallback;

    private static int CellInt(DataGridViewRow row, string name)
    {
        return int.TryParse(Convert.ToString(row.Cells[name].Value), out var value) ? value : 0;
    }

    private static void ValidateUri(string value, string label, params string[] schemes)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            !schemes.Contains(uri.Scheme, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"{label}格式不正确。");
        }
    }

}
