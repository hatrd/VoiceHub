using System.Drawing;
using VoiceHub.Configuration;

namespace VoiceHub.UI;

public sealed partial class MainForm
{
    private Control BuildShell()
    {
        var shell = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = UiColors.Window,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
        };
        shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 88));
        shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        shell.Controls.Add(BuildHeader(), 0, 0);
        shell.Controls.Add(BuildTabs(), 0, 1);
        shell.Controls.Add(BuildFooter(), 0, 2);
        return shell;
    }

    private Control BuildHeader()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = UiColors.Surface,
            ColumnCount = 3,
            RowCount = 1,
            Padding = new Padding(22, 10, 22, 8),
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 54));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var mark = new Label
        {
            Text = "VH",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            BackColor = UiColors.Accent,
            ForeColor = Color.White,
            Font = new Font("Segoe UI Semibold", 12F, FontStyle.Bold),
            Margin = new Padding(0, 0, 12, 0),
        };
        header.Controls.Add(mark, 0, 0);

        var identity = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
        };
        identity.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        identity.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        identity.Controls.Add(new Label
        {
            Text = "VoiceHub",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI Semibold", 16F, FontStyle.Bold),
            ForeColor = UiColors.Text,
            Margin = Padding.Empty,
        }, 0, 0);
        _runtimeStateLabel.Text = "正在读取配置";
        _runtimeStateLabel.Dock = DockStyle.Fill;
        _runtimeStateLabel.TextAlign = ContentAlignment.MiddleLeft;
        _runtimeStateLabel.ForeColor = UiColors.Muted;
        _runtimeStateLabel.Margin = Padding.Empty;
        identity.Controls.Add(_runtimeStateLabel, 0, 1);
        header.Controls.Add(identity, 1, 0);

        var commands = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 7, 0, 0),
        };
        _saveButton.Text = "保存";
        StyleSecondaryButton(_saveButton, 84);
        _applyButton.Text = "应用并重启";
        StylePrimaryButton(_applyButton, 116);
        _runtimeButton.Text = "停止";
        StyleSecondaryButton(_runtimeButton, 84);
        commands.Controls.AddRange(new Control[] { _saveButton, _applyButton, _runtimeButton });
        header.Controls.Add(commands, 2, 0);
        return header;
    }

    private Control BuildTabs()
    {
        var tabs = new TabControl
        {
            Dock = DockStyle.Fill,
            Padding = new Point(18, 7),
            Font = new Font("Segoe UI Semibold", 10F, FontStyle.Bold),
        };
        tabs.TabPages.Add(CreateTab("运行状态", BuildOverviewPage()));
        tabs.TabPages.Add(CreateTab("语音识别", BuildAsrPage()));
        tabs.TabPages.Add(CreateTab("输出后端", BuildOutputsPage()));
        tabs.TabPages.Add(CreateTab("程序管理", BuildProgramsPage()));
        tabs.TabPages.Add(CreateTab("运行日志", BuildLogsPage()));
        return tabs;
    }

    private Control BuildFooter()
    {
        var footer = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(235, 239, 236),
            Padding = new Padding(18, 5, 18, 0),
        };
        _configPathLabel.Text = _store.FilePath;
        _configPathLabel.Dock = DockStyle.Fill;
        _configPathLabel.AutoEllipsis = true;
        _configPathLabel.ForeColor = UiColors.Muted;
        _configPathLabel.Font = new Font("Segoe UI", 8.5F);
        footer.Controls.Add(_configPathLabel);
        return footer;
    }

    private Control BuildOverviewPage()
    {
        ConfigureGrid(_jobsGrid);
        _jobsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Time", HeaderText = "时间", Width = 92, ReadOnly = true });
        _jobsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Text", HeaderText = "识别文本", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 280, ReadOnly = true });
        _jobsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Asr", HeaderText = "ASR", Width = 110, ReadOnly = true });
        _jobsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "BiliVoice", HeaderText = "BiliVoice", Width = 110, ReadOnly = true });
        _jobsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "EchoLive", HeaderText = "Echo-Live", Width = 110, ReadOnly = true });

        var page = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(16),
            BackColor = UiColors.Window,
        };
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 104));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var metrics = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            BackColor = UiColors.Surface,
            Padding = new Padding(4),
            Margin = new Padding(0, 0, 0, 14),
            CellBorderStyle = TableLayoutPanelCellBorderStyle.Single,
        };
        for (var index = 0; index < 4; index++) metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        metrics.Controls.Add(CreateMetric("运行状态", _overviewStateValue), 0, 0);
        metrics.Controls.Add(CreateMetric("麦克风输入", _overviewMicrophoneValue), 1, 0);
        metrics.Controls.Add(CreateMetric("语音识别", _overviewAsrValue), 2, 0);
        metrics.Controls.Add(CreateMetric("启用的输出", _overviewOutputsValue), 3, 0);
        page.Controls.Add(metrics, 0, 0);

        var jobsPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = UiColors.Window,
            Margin = Padding.Empty,
        };
        jobsPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        jobsPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        jobsPanel.Controls.Add(CreateSectionTitle("最近任务"), 0, 0);
        jobsPanel.Controls.Add(_jobsGrid, 0, 1);
        page.Controls.Add(jobsPanel, 0, 1);
        return page;
    }

    private Control BuildAsrPage()
    {
        PrepareCombo(_asrEngineCombo, "Windows Speech", "Vosk", "Sherpa-ONNX");
        _asrEngineCombo.DisplayMember = "Text";
        _asrEngineCombo.ValueMember = "Value";
        _asrEngineCombo.Items.Clear();
        _asrEngineCombo.Items.Add(new Choice("Windows Speech", "windows"));
        _asrEngineCombo.Items.Add(new Choice("Vosk", "vosk"));
        _asrEngineCombo.Items.Add(new Choice("Sherpa-ONNX", "sherpa-onnx"));

        PrepareCombo(_asrActivationModeCombo);
        _asrActivationModeCombo.DisplayMember = "Text";
        _asrActivationModeCombo.ValueMember = "Value";
        _asrActivationModeCombo.Items.Add(new Choice("长按生效", AsrActivationModes.Hold));
        _asrActivationModeCombo.Items.Add(new Choice("按键切换", AsrActivationModes.Toggle));
        _asrActivationModeCombo.Items.Add(new Choice("一直生效", AsrActivationModes.Always));
        PrepareTextBox(_asrActivationKeyText);
        _asrActivationKeyText.ReadOnly = true;
        _asrActivationKeyText.ShortcutsEnabled = false;
        _asrActivationKeyText.TextAlign = HorizontalAlignment.Center;
        _asrActivationKeyText.Cursor = Cursors.Hand;
        PrepareResultLabel(_asrActivationStatusLabel);

        PrepareCombo(_microphoneCombo);
        StyleSecondaryButton(_refreshMicrophonesButton, 84);
        _refreshMicrophonesButton.Text = "刷新";
        StyleSecondaryButton(_testMicrophoneButton, 104);
        _testMicrophoneButton.Text = "开始测试";
        _microphoneLevel.Minimum = 0;
        _microphoneLevel.Maximum = 100;
        _microphoneLevel.Dock = DockStyle.Fill;
        _microphoneLevel.Height = 23;

        PrepareTextBox(_voskModelPathText);
        PrepareTextBox(_sherpaModelPathText);
        PrepareCombo(_sherpaProviderCombo, "CPU", "CUDA", "DirectML");
        PrepareCombo(_sherpaDecodingCombo, "Greedy search", "Modified beam search");
        PrepareNumber(_sherpaThreadsNumber, 1, 16);
        PrepareNumber(_bufferMillisecondsNumber, 40, 500, 10);

        var basics = CreateFieldTable();
        AddField(basics, "识别引擎", _asrEngineCombo);
        AddField(basics, "麦克风输入", CreateInline(_microphoneCombo, _refreshMicrophonesButton));
        AddField(basics, "输入电平", CreateInline(_microphoneLevel, _testMicrophoneButton));
        AddField(basics, "识别触发", _asrActivationModeCombo);
        AddField(basics, "识别热键", _asrActivationKeyText);
        AddField(basics, "识别状态", _asrActivationStatusLabel);

        var models = CreateFieldTable();
        AddField(models, "Vosk 模型目录", CreatePathField(_voskModelPathText, () => BrowseForFolder(_voskModelPathText)));
        AddField(models, "Sherpa 模型目录", CreatePathField(_sherpaModelPathText, () => BrowseForFolder(_sherpaModelPathText)));
        AddField(models, "Sherpa 推理设备", _sherpaProviderCombo);
        AddField(models, "Sherpa 线程数", _sherpaThreadsNumber);
        AddField(models, "Sherpa 解码方式", _sherpaDecodingCombo);
        PrepareTextBox(_sherpaHotwordsText);
        _sherpaHotwordsText.Multiline = true;
        _sherpaHotwordsText.ScrollBars = ScrollBars.Vertical;
        _sherpaHotwordsText.PlaceholderText = "每行一个中文词。有效热词自动启用 Modified beam search。";
        AddField(models, "中文热词（Transducer）", _sherpaHotwordsText);
        models.RowStyles[models.RowCount - 1].Height = 92;
        _hotwordScoreNumber.DecimalPlaces = 1;
        _hotwordScoreNumber.Minimum = 0.1m;
        _hotwordScoreNumber.Maximum = 10m;
        _hotwordScoreNumber.Increment = 0.1m;
        AddField(models, "热词权重", _hotwordScoreNumber);
        AddField(models, "音频缓冲 (ms)", _bufferMillisecondsNumber);

        var samples = CreateFieldTable();
        _saveSamplesCheck.Text = "保存识别期间的麦克风原声和逐段文本";
        _saveSamplesCheck.AutoSize = true;
        AddField(samples, "Sherpa 直播复盘", _saveSamplesCheck);
        PrepareTextBox(_sampleDirectoryText);
        AddField(samples, "每场录音的保存目录", CreatePathField(_sampleDirectoryText, () => BrowseForFolder(_sampleDirectoryText, "选择复盘目录")));
        var newSession = new Button { Text = "开始下一场" };
        var sessionStatus = new Label();
        PrepareResultLabel(sessionStatus);
        StyleSecondaryButton(newSession, 110);
        newSession.Click += (_, _) =>
        {
            sessionStatus.Text = _runtime.StartNewSampleSession()
                ? "已新建复盘场次。正在识别的这一轮归入上一场。"
                : "请先启用 Sherpa 直播复盘并应用设置。目录创建失败时可查看运行日志。";
        };
        AddField(samples, "连续开播", CreateInline(sessionStatus, newSession));
        return CreateScrollPage(
            CreateSection("输入与识别", basics),
            CreateSection("本地模型", models),
            CreateSection("直播复盘", samples));
    }

    private Control BuildOutputsPage()
    {
        _biliEnabledCheck.Text = "启用 BiliVoice TTS";
        _biliEnabledCheck.AutoSize = true;
        PrepareTextBox(_biliEnqueueUrlText);
        PrepareNumber(_biliRoomNumber, 0, int.MaxValue);
        PrepareTextBox(_biliStatusUrlText);
        PrepareCombo(_biliPriorityCombo, "HIGH", "NORMAL");
        PrepareNumber(_biliConnectTimeoutNumber, 1, 30);
        PrepareNumber(_biliReconnectNumber, 1, 60);
        StyleSecondaryButton(_testBiliButton, 116);
        _testBiliButton.Text = "测试连接";
        PrepareResultLabel(_biliTestResultLabel);

        var roomNotice = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(780, 0),
            ForeColor = UiColors.Warning,
            Text = "这里填写真实的 B 站直播间号。该号码既用于接收直播弹幕，也作为 BiliVoice 回传这批 TTS 状态的频道。",
            Margin = new Padding(0, 2, 0, 8),
        };
        var bili = CreateFieldTable();
        AddWideField(bili, _biliEnabledCheck);
        AddWideField(bili, roomNotice);
        AddField(bili, "TTS 入队地址", _biliEnqueueUrlText);
        AddField(bili, "B 站直播间号", _biliRoomNumber);
        AddField(bili, "状态 WebSocket", _biliStatusUrlText);
        AddField(bili, "任务优先级", _biliPriorityCombo);
        AddField(bili, "连接超时 (秒)", _biliConnectTimeoutNumber);
        AddField(bili, "重连间隔 (秒)", _biliReconnectNumber);
        AddField(bili, "服务状态", CreateInline(_biliTestResultLabel, _testBiliButton));

        _echoEnabledCheck.Text = "启用 Echo-Live 字幕";
        _echoEnabledCheck.AutoSize = true;
        PrepareTextBox(_echoUrlText);
        PrepareTextBox(_echoUsernameText);
        _echoWaitForTtsCheck.Text = "等待 BiliVoice 开始播放后再发送字幕";
        _echoWaitForTtsCheck.AutoSize = true;
        PrepareNumber(_echoTimeoutNumber, 1, 30);
        StyleSecondaryButton(_testEchoButton, 116);
        _testEchoButton.Text = "测试连接";
        PrepareResultLabel(_echoTestResultLabel);
        var echo = CreateFieldTable();
        AddWideField(echo, _echoEnabledCheck);
        AddField(echo, "WebSocket 地址", _echoUrlText);
        AddField(echo, "显示名称", _echoUsernameText);
        AddField(echo, "发送时机", _echoWaitForTtsCheck);
        AddField(echo, "连接超时 (秒)", _echoTimeoutNumber);
        AddField(echo, "服务状态", CreateInline(_echoTestResultLabel, _testEchoButton));

        PrepareNumber(_ttsStatusTimeoutNumber, 5, 3600);
        PrepareNumber(_concurrentDispatchesNumber, 1, 8);
        var scheduler = CreateFieldTable();
        AddField(scheduler, "TTS 状态超时 (秒)", _ttsStatusTimeoutNumber);
        AddField(scheduler, "最大并发任务", _concurrentDispatchesNumber);

        return CreateScrollPage(
            CreateSection("BiliVoice TTS 后端", bili),
            CreateSection("Echo-Live 字幕", echo),
            CreateSection("任务调度", scheduler));
    }

    private Control BuildProgramsPage()
    {
        ConfigureGrid(_programsGrid);
        _programsGrid.EditMode = DataGridViewEditMode.EditOnEnter;
        _programsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Id", HeaderText = "程序 ID", Width = 130 });
        _programsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "状态", Width = 72, ReadOnly = true });
        _programsGrid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Enabled", HeaderText = "启用", Width = 58 });
        _programsGrid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "AutoStart", HeaderText = "自动启动", Width = 78 });
        _programsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "FileName", HeaderText = "程序或页面", Width = 190 });
        _programsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "WorkingDirectory", HeaderText = "工作目录", Width = 210 });
        _programsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Arguments", HeaderText = "参数", Width = 130 });
        _programsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ProcessName", HeaderText = "进程名", Width = 120 });
        _programsGrid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "UseShell", HeaderText = "Shell", Width = 60 });
        _programsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Delay", HeaderText = "延迟(s)", Width = 66 });
        _programsGrid.Columns.Add(new DataGridViewComboBoxColumn
        {
            Name = "WindowStyle",
            HeaderText = "窗口",
            Width = 90,
            DataSource = new[] { "normal", "minimized", "maximized", "hidden" },
        });
        _programsGrid.DataError += (_, _) => { };

        var addButton = CreateCommandButton("添加", AddProgramRow);
        var removeButton = CreateCommandButton("删除", RemoveSelectedProgram);
        var browseButton = CreateCommandButton("选择程序", BrowseSelectedProgram);
        var startButton = CreateCommandButton("启动所选", StartSelectedProgram);
        StylePrimaryButton(startButton, 102);
        var commands = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 8, 0, 0),
        };
        commands.Controls.AddRange(new Control[] { addButton, removeButton, browseButton, startButton });

        var page = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(16),
            BackColor = UiColors.Window,
        };
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        page.Controls.Add(CreateSectionTitle("托管程序"), 0, 0);
        page.Controls.Add(_programsGrid, 0, 1);
        page.Controls.Add(commands, 0, 2);
        return page;
    }

    private Control BuildLogsPage()
    {
        _logBox.Dock = DockStyle.Fill;
        _logBox.ReadOnly = true;
        _logBox.BorderStyle = BorderStyle.None;
        _logBox.BackColor = UiColors.LogBackground;
        _logBox.ForeColor = UiColors.LogText;
        _logBox.Font = new Font("Cascadia Mono", 9.5F, FontStyle.Regular);
        _logBox.WordWrap = false;
        _logBox.DetectUrls = false;

        var clearButton = CreateCommandButton("清空", () => _logBox.Clear());
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.Controls.Add(CreateSectionTitle("运行日志"), 0, 0);
        header.Controls.Add(clearButton, 1, 0);

        var page = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(16),
            BackColor = UiColors.Window,
        };
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.Controls.Add(header, 0, 0);
        page.Controls.Add(_logBox, 0, 1);
        return page;
    }

    private static TabPage CreateTab(string title, Control content)
    {
        var page = new TabPage(title)
        {
            BackColor = UiColors.Window,
            Padding = Padding.Empty,
        };
        page.Controls.Add(content);
        return page;
    }

    private static Control CreateMetric(string title, Label valueLabel)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 2,
            ColumnCount = 1,
            Padding = new Padding(14, 12, 12, 10),
            BackColor = UiColors.Surface,
            Margin = Padding.Empty,
        };
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.Controls.Add(new Label
        {
            Text = title,
            Dock = DockStyle.Fill,
            ForeColor = UiColors.Muted,
            Font = new Font("Segoe UI", 9F),
        }, 0, 0);
        valueLabel.Text = "-";
        valueLabel.Dock = DockStyle.Fill;
        valueLabel.AutoEllipsis = true;
        valueLabel.ForeColor = UiColors.Text;
        valueLabel.Font = new Font("Segoe UI Semibold", 11.5F, FontStyle.Bold);
        panel.Controls.Add(valueLabel, 0, 1);
        return panel;
    }

    private static Label CreateSectionTitle(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        Font = new Font("Segoe UI Semibold", 11.5F, FontStyle.Bold),
        ForeColor = UiColors.Text,
    };

    private static Control CreateScrollPage(params Control[] sections)
    {
        var page = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = UiColors.Window };
        var content = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 1,
            RowCount = sections.Length,
            Padding = new Padding(16, 14, 16, 18),
            Margin = Padding.Empty,
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var index = 0; index < sections.Length; index++)
        {
            sections[index].Margin = new Padding(0, 0, 0, 14);
            sections[index].Dock = DockStyle.Top;
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.Controls.Add(sections[index], 0, index);
        }
        page.Controls.Add(content);
        void ResizeContent() => content.Width = Math.Max(720, page.ClientSize.Width - 24);
        page.ClientSizeChanged += (_, _) => ResizeContent();
        ResizeContent();
        return page;
    }

    private static Control CreateSection(string title, Control content)
    {
        var group = new GroupBox
        {
            Text = title,
            AutoSize = true,
            Dock = DockStyle.Top,
            BackColor = UiColors.Surface,
            ForeColor = UiColors.Text,
            Font = new Font("Segoe UI Semibold", 10F, FontStyle.Bold),
            Padding = new Padding(14, 12, 14, 14),
        };
        content.Dock = DockStyle.Top;
        group.Controls.Add(content);
        return group;
    }

    private static TableLayoutPanel CreateFieldTable()
    {
        var table = new TableLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Top,
            ColumnCount = 2,
            RowCount = 0,
            Margin = Padding.Empty,
            Padding = new Padding(4),
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 178));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return table;
    }

    private static void AddField(TableLayoutPanel table, string label, Control editor)
    {
        var row = table.RowCount++;
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        table.Controls.Add(new Label
        {
            Text = label,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = UiColors.Muted,
            Font = new Font("Segoe UI", 9.5F),
            Margin = new Padding(0, 0, 12, 0),
        }, 0, row);
        editor.Margin = new Padding(0, 6, 0, 5);
        editor.Dock = DockStyle.Fill;
        table.Controls.Add(editor, 1, row);
    }

    private static void AddWideField(TableLayoutPanel table, Control control)
    {
        var row = table.RowCount++;
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        control.Margin = new Padding(0, 5, 0, 7);
        table.Controls.Add(control, 0, row);
        table.SetColumnSpan(control, 2);
    }

    private static Control CreateInline(Control fill, Control trailing)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fill.Dock = DockStyle.Fill;
        fill.Margin = new Padding(0, 0, 8, 0);
        trailing.Dock = DockStyle.Right;
        trailing.Margin = Padding.Empty;
        panel.Controls.Add(fill, 0, 0);
        panel.Controls.Add(trailing, 1, 0);
        return panel;
    }

    private static Control CreatePathField(TextBox textBox, Action browseAction)
    {
        var button = new Button { Text = "浏览" };
        StyleSecondaryButton(button, 84);
        button.Click += (_, _) => browseAction();
        return CreateInline(textBox, button);
    }

    private static void ConfigureGrid(DataGridView grid)
    {
        grid.Dock = DockStyle.Fill;
        grid.BackgroundColor = UiColors.Surface;
        grid.BorderStyle = BorderStyle.FixedSingle;
        grid.GridColor = UiColors.Border;
        grid.RowHeadersVisible = false;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.MultiSelect = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;
        grid.RowTemplate.Height = 32;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersHeight = 36;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(232, 237, 233);
        grid.ColumnHeadersDefaultCellStyle.ForeColor = UiColors.Text;
        grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold);
        grid.DefaultCellStyle.BackColor = UiColors.Surface;
        grid.DefaultCellStyle.ForeColor = UiColors.Text;
        grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(214, 232, 222);
        grid.DefaultCellStyle.SelectionForeColor = UiColors.Text;
    }

    private static void PrepareTextBox(TextBox textBox)
    {
        textBox.BorderStyle = BorderStyle.FixedSingle;
        textBox.Font = new Font("Segoe UI", 10F);
    }

    private static void PrepareCombo(ComboBox comboBox, params string[] items)
    {
        comboBox.DropDownStyle = ComboBoxStyle.DropDownList;
        comboBox.FlatStyle = FlatStyle.Standard;
        comboBox.Font = new Font("Segoe UI", 10F);
        if (items.Length > 0) comboBox.Items.AddRange(items);
    }

    private static void PrepareNumber(NumericUpDown number, decimal minimum, decimal maximum, decimal increment = 1)
    {
        number.Minimum = minimum;
        number.Maximum = maximum;
        number.Increment = increment;
        number.BorderStyle = BorderStyle.FixedSingle;
        number.Font = new Font("Segoe UI", 10F);
    }

    private static void PrepareResultLabel(Label label)
    {
        label.Text = "未测试";
        label.ForeColor = UiColors.Muted;
        label.TextAlign = ContentAlignment.MiddleLeft;
        label.AutoEllipsis = true;
    }

    private static Button CreateCommandButton(string text, Action action)
    {
        var button = new Button { Text = text };
        StyleSecondaryButton(button, 92);
        button.Click += (_, _) => action();
        return button;
    }

    private static void StylePrimaryButton(Button button, int width)
    {
        button.AutoSize = false;
        button.Size = new Size(width, 34);
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.BackColor = UiColors.Accent;
        button.ForeColor = Color.White;
        button.Cursor = Cursors.Hand;
        button.Margin = new Padding(6, 0, 0, 0);
    }

    private static void StyleSecondaryButton(Button button, int width)
    {
        button.AutoSize = false;
        button.Size = new Size(width, 34);
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderColor = UiColors.Border;
        button.FlatAppearance.BorderSize = 1;
        button.BackColor = UiColors.Surface;
        button.ForeColor = UiColors.Text;
        button.Cursor = Cursors.Hand;
        button.Margin = new Padding(6, 0, 0, 0);
    }

    private sealed record Choice(string Text, string Value)
    {
        public override string ToString() => Text;
    }
}
