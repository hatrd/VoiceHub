using System.Drawing;
using NAudio.Wave;
using VoiceHub.Configuration;
using VoiceHub.Core;

namespace VoiceHub.UI;

public sealed partial class MainForm : Form
{
    private readonly VoiceHubConfigurationStore _store;
    private readonly VoiceHubRuntime _runtime;
    private readonly System.Windows.Forms.Timer _statusTimer = new() { Interval = 1000 };
    private readonly GlobalKeyboardHook _keyboardHook = new();
    private readonly Dictionary<string, DataGridViewRow> _jobRows = new(StringComparer.OrdinalIgnoreCase);
    private VoiceHubOptions _options = new();
    private WaveInEvent? _microphoneTest;
    private bool _initialized;
    private bool _loadingFields;
    private bool _asrInputEnabled = true;
    private bool _asrHotkeyPressed;
    private bool _capturingAsrHotkey;
    private bool _asrHotkeyAvailable;
    private Keys _asrActivationKey = Keys.Oemplus;
    private bool _closing;

    private readonly Label _runtimeStateLabel = new();
    private readonly Label _overviewStateValue = new();
    private readonly Label _overviewMicrophoneValue = new();
    private readonly Label _overviewAsrValue = new();
    private readonly Label _overviewOutputsValue = new();
    private readonly Button _runtimeButton = new();
    private readonly Button _saveButton = new();
    private readonly Button _applyButton = new();
    private readonly Label _configPathLabel = new();

    private readonly ComboBox _asrEngineCombo = new();
    private readonly ComboBox _microphoneCombo = new();
    private readonly ComboBox _asrActivationModeCombo = new();
    private readonly TextBox _asrActivationKeyText = new();
    private readonly Label _asrActivationStatusLabel = new();
    private readonly Button _refreshMicrophonesButton = new();
    private readonly Button _testMicrophoneButton = new();
    private readonly ProgressBar _microphoneLevel = new();
    private readonly TextBox _voskModelPathText = new();
    private readonly TextBox _sherpaModelPathText = new();
    private readonly ComboBox _sherpaProviderCombo = new();
    private readonly NumericUpDown _sherpaThreadsNumber = new();
    private readonly ComboBox _sherpaDecodingCombo = new();
    private readonly TextBox _sherpaHotwordsText = new();
    private readonly NumericUpDown _hotwordScoreNumber = new();
    private readonly CheckBox _saveSamplesCheck = new();
    private readonly TextBox _sampleDirectoryText = new();
    private readonly NumericUpDown _bufferMillisecondsNumber = new();

    private readonly CheckBox _biliEnabledCheck = new();
    private readonly TextBox _biliEnqueueUrlText = new();
    private readonly NumericUpDown _biliRoomNumber = new();
    private readonly TextBox _biliStatusUrlText = new();
    private readonly ComboBox _biliPriorityCombo = new();
    private readonly NumericUpDown _biliConnectTimeoutNumber = new();
    private readonly NumericUpDown _biliReconnectNumber = new();
    private readonly Button _testBiliButton = new();
    private readonly Label _biliTestResultLabel = new();
    private readonly CheckBox _echoEnabledCheck = new();
    private readonly TextBox _echoUrlText = new();
    private readonly TextBox _echoUsernameText = new();
    private readonly CheckBox _echoWaitForTtsCheck = new();
    private readonly NumericUpDown _echoTimeoutNumber = new();
    private readonly Button _testEchoButton = new();
    private readonly Label _echoTestResultLabel = new();
    private readonly NumericUpDown _ttsStatusTimeoutNumber = new();
    private readonly NumericUpDown _concurrentDispatchesNumber = new();

    private readonly DataGridView _jobsGrid = new();
    private readonly DataGridView _programsGrid = new();
    private readonly RichTextBox _logBox = new();

    public MainForm(VoiceHubConfigurationStore store, VoiceHubRuntime runtime)
    {
        _store = store;
        _runtime = runtime;

        Text = "VoiceHub";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1180, 780);
        MinimumSize = new Size(980, 680);
        BackColor = UiColors.Window;
        ForeColor = UiColors.Text;
        Font = new Font("Segoe UI", 10F, FontStyle.Regular, GraphicsUnit.Point);
        AutoScaleMode = AutoScaleMode.Dpi;

        Controls.Add(BuildShell());
        ConfigureActions();

        _runtime.StateChanged += RuntimeStateChanged;
        _runtime.JobChanged += RuntimeJobChanged;
        _keyboardHook.KeyStateChanged += GlobalKeyboardKeyStateChanged;
        RuntimeLog.EntryWritten += RuntimeLogEntryWritten;
        _statusTimer.Tick += StatusTimerTick;

        Shown += MainFormShown;
        FormClosing += MainFormClosing;
    }

    private async void MainFormShown(object? sender, EventArgs e)
    {
        if (_initialized) return;
        _initialized = true;
        await LoadConfigurationAsync();
        StartAsrHotkeyHook();
        await StartRuntimeAsync();
        _statusTimer.Start();
    }

    private async void MainFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_closing) return;
        e.Cancel = true;
        _closing = true;
        Enabled = false;
        _statusTimer.Stop();
        StopMicrophoneTest();
        _keyboardHook.KeyStateChanged -= GlobalKeyboardKeyStateChanged;
        _keyboardHook.Dispose();
        RuntimeLog.EntryWritten -= RuntimeLogEntryWritten;
        _runtime.StateChanged -= RuntimeStateChanged;
        _runtime.JobChanged -= RuntimeJobChanged;
        await _runtime.StopAsync();
        BeginInvoke(Close);
    }
}

internal static class UiColors
{
    public static readonly Color Window = Color.FromArgb(244, 246, 244);
    public static readonly Color Surface = Color.White;
    public static readonly Color Text = Color.FromArgb(31, 38, 35);
    public static readonly Color Muted = Color.FromArgb(101, 111, 106);
    public static readonly Color Border = Color.FromArgb(216, 222, 218);
    public static readonly Color Accent = Color.FromArgb(25, 111, 82);
    public static readonly Color AccentHover = Color.FromArgb(19, 91, 66);
    public static readonly Color Secondary = Color.FromArgb(74, 91, 128);
    public static readonly Color Warning = Color.FromArgb(166, 91, 24);
    public static readonly Color Error = Color.FromArgb(174, 52, 56);
    public static readonly Color LogBackground = Color.FromArgb(30, 35, 33);
    public static readonly Color LogText = Color.FromArgb(224, 231, 227);
}
