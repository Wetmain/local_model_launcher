using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Net.Http;
using System.Text;
using Timer = System.Windows.Forms.Timer;

namespace LocalModelLauncher;

public sealed class MainForm : Form
{
    private const string AppTitle = "本地模型启动器";

    private readonly ConfigStore _store;
    private readonly AppConfig _config;
    private readonly HttpClient _http;
    private readonly ToolTip _toolTip = new();
    private readonly Timer _statusTimer = new() { Interval = 1000 };
    private readonly Timer _saveTimer = new() { Interval = 450 };
    private readonly string? _loadWarning;
    private readonly Dictionary<string, string> _lastFailureLog = new(StringComparer.Ordinal);

    private RoundedPanel _sidebar = null!;
    private RoundedPanel _editorCard = null!;
    private RoundedPanel _emptyCard = null!;
    private NoticeBar _noticeBar = null!;
    private Panel _rightHost = null!;
    private Panel _contentScroll = null!;
    private Panel _emptyContent = null!;
    private TableLayoutPanel _fields = null!;
    private ProfileListBox _profileList = null!;

    private ModernButton _btnNew = null!;
    private ModernButton _btnNewFirst = null!;
    private ModernButton _btnBrowseServer = null!;
    private ModernButton _btnBrowseDir = null!;
    private ModernButton _btnBrowseModel = null!;
    private ModernButton _btnBrowseMmproj = null!;
    private ModernButton _btnStart = null!;
    private ModernButton _btnStop = null!;
    private ModernButton _btnOpenWeb = null!;
    private ModernButton _btnDelete = null!;

    private RoundedTextBox _serverPathBox = null!;
    private RoundedTextBox _remarkBox = null!;
    private RoundedTextBox _nameBox = null!;
    private RoundedTextBox _dirBox = null!;
    private RoundedTextBox _modelFileBox = null!;
    private RoundedTextBox _mmprojBox = null!;
    private RoundedTextBox _aliasBox = null!;
    private RoundedTextBox _hostBox = null!;
    private RoundedTextBox _portBox = null!;
    private RoundedTextBox _gpuLayersBox = null!;
    private RoundedTextBox _contextSizeBox = null!;
    private RoundedTextBox _parallelSlotsBox = null!;
    private RoundedTextBox _extraArgsBox = null!;
    private RoundedTextBox _previewBox = null!;
    private CheckBox _openWebCheck = null!;
    private CheckBox _jinjaCheck = null!;

    private Label _modelCountLabel = null!;
    private Label _savedLabel = null!;
    private Label _serverStatusLabel = null!;
    private Label _webUrlLabel = null!;
    private LinkLabel _logLink = null!;
    private StatusPill _statusPill = null!;

    private ModelProfile? _current;
    private bool _loadingUi;
    private bool _suppressListEvents;
    private bool _isStarting;
    private string? _startingProfileId;
    private DateTime _launchStartedAtUtc;
    private CancellationTokenSource? _launchCts;
    private Task? _launchTask;
    private bool _allowClose;
    private bool _closePromptBusy;
    private string? _lastSaveError;

    public MainForm()
    {
        _store = new ConfigStore();
        _config = _store.Load(out _loadWarning);
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };

        InitializeUi();

        _statusTimer.Tick += (_, _) => OnStatusTick();
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveNow();
        };
        _statusTimer.Start();

        EnsureServerPath();
        PruneDeadRecords();

        var initialIndex = _config.Models.Count == 0
            ? -1
            : Math.Clamp(_config.SelectedModelIndex, 0, _config.Models.Count - 1);
        RefreshModelList(initialIndex);

        Shown += (_, _) =>
        {
            _profileList.ItemHeight = LogicalToDeviceUnits(_profileList, 64);
            if (!string.IsNullOrWhiteSpace(_loadWarning))
            {
                MessageBox.Show(this, _loadWarning, "配置读取提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
    }

    // ---------------------------------------------------------------------------------------------
    //  UI construction
    // ---------------------------------------------------------------------------------------------

    private void InitializeUi()
    {
        SuspendLayout();
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        Font = Theme.Font(9.5f);
        BackColor = Theme.WindowBg;
        ForeColor = Theme.TextPrimary;
        Text = AppTitle;
        ClientSize = new Size(1180, 830);
        MinimumSize = new Size(1040, 720);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        DoubleBuffered = true;

        try
        {
            var ico = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath);
            if (ico is not null) Icon = ico;
        }
        catch
        {
            // The window still works if the exe icon cannot be extracted (e.g. during dotnet run).
        }

        KeyDown += MainForm_KeyDown;
        DpiChanged += (_, _) =>
        {
            if (_profileList is null) return;
            _profileList.ItemHeight = LogicalToDeviceUnits(_profileList, 64);
            _profileList.Invalidate();
        };

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.WindowBg,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 94));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        root.Controls.Add(BuildHeader(), 0, 0);
        root.Controls.Add(BuildBody(), 0, 1);

        ResumeLayout(true);
    }

    private Control BuildHeader()
    {
        var header = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            Padding = new Padding(26, 14, 26, 16),
            Margin = new Padding(0),
        };
        header.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 500));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        header.Controls.Add(layout);

        var brand = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = new Padding(0) };
        layout.Controls.Add(brand, 0, 0);
        brand.Controls.Add(new BrandMark { Location = new Point(0, 7), Size = new Size(50, 50) });
        brand.Controls.Add(new Label
        {
            Text = AppTitle,
            AutoSize = true,
            Font = Theme.Font(19f, FontStyle.Bold),
            ForeColor = Theme.TextPrimary,
            BackColor = Color.White,
            Location = new Point(64, 1),
            UseMnemonic = false,
        });
        brand.Controls.Add(new Label
        {
            Text = "多模型配置 · 一键启动本地模型",
            AutoSize = true,
            Font = Theme.Font(9.5f),
            ForeColor = Theme.TextMuted,
            BackColor = Color.White,
            Location = new Point(66, 40),
            UseMnemonic = false,
        });

        var serverPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = new Padding(0) };
        layout.Controls.Add(serverPanel, 1, 0);
        serverPanel.Controls.Add(new Label
        {
            Text = "llama-server 可执行文件",
            AutoSize = true,
            Font = Theme.Font(9f, FontStyle.Bold),
            ForeColor = Theme.TextSecondary,
            BackColor = Color.White,
            Location = new Point(0, 1),
            UseMnemonic = false,
        });
        _serverStatusLabel = new Label
        {
            AutoSize = false,
            Size = new Size(120, 20),
            TextAlign = ContentAlignment.MiddleRight,
            Font = Theme.Font(8.75f),
            ForeColor = Theme.SuccessDark,
            BackColor = Color.White,
            Location = new Point(380, 1),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Text = "● 检测中",
            UseMnemonic = false,
        };
        serverPanel.Controls.Add(_serverStatusLabel);

        _serverPathBox = new RoundedTextBox
        {
            Location = new Point(0, 24),
            Size = new Size(408, 40),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            PlaceholderText = "选择或输入 llama-server.exe 的完整路径",
        };
        _serverPathBox.InnerTextBox.MaxLength = 2048;
        _serverPathBox.TextChanged += ServerPathBox_TextChanged;
        serverPanel.Controls.Add(_serverPathBox);

        _btnBrowseServer = new ModernButton
        {
            Text = "浏览…",
            Kind = ButtonKind.Secondary,
            Size = new Size(84, 40),
            Location = new Point(416, 24),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
        _btnBrowseServer.Click += (_, _) => BrowseServer();
        serverPanel.Controls.Add(_btnBrowseServer);

        _toolTip.SetToolTip(_serverPathBox, "llama-server.exe 的完整路径。启动时会自动在程序目录和 PATH 中查找。");
        _toolTip.SetToolTip(_btnBrowseServer, "选择 llama-server.exe");
        return header;
    }

    private Control BuildBody()
    {
        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.WindowBg,
            Padding = new Padding(22, 20, 22, 20),
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 262));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        body.Controls.Add(BuildSidebar(), 0, 0);
        _rightHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.WindowBg,
            Margin = new Padding(16, 0, 0, 0),
        };
        body.Controls.Add(_rightHost, 1, 0);

        BuildEditorCard();
        BuildEmptyCard();
        _rightHost.Controls.Add(_editorCard);
        _rightHost.Controls.Add(_emptyCard);

        return body;
    }

    private Control BuildSidebar()
    {
        _sidebar = new RoundedPanel
        {
            Dock = DockStyle.Fill,
            FillColor = Color.White,
            BorderColor = Theme.Border,
            CornerRadius = 18,
            Padding = new Padding(14, 16, 14, 12),
            Margin = new Padding(0),
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            ColumnCount = 1,
            RowCount = 4,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _sidebar.Controls.Add(layout);

        var head = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(4, 0, 4, 10),
            Padding = new Padding(0),
        };
        head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        head.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        head.Controls.Add(new Label
        {
            Text = "模型列表",
            AutoSize = true,
            Font = Theme.Font(11.5f, FontStyle.Bold),
            ForeColor = Theme.TextPrimary,
            BackColor = Color.White,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0),
            UseMnemonic = false,
        }, 0, 0);
        _modelCountLabel = new Label
        {
            AutoSize = true,
            Text = "0 个",
            Font = Theme.Font(8.75f),
            ForeColor = Theme.TextMuted,
            BackColor = Color.White,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0),
            UseMnemonic = false,
        };
        head.Controls.Add(_modelCountLabel, 1, 0);
        layout.Controls.Add(head, 0, 0);

        _profileList = new ProfileListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 64,
            IntegralHeight = false,
            BackColor = Color.White,
            Font = Theme.Font(9.75f),
            HorizontalScrollbar = false,
            ScrollAlwaysVisible = false,
            Margin = new Padding(0, 0, 0, 4),
            TabStop = true,
        };
        _profileList.DrawItem += ProfileList_DrawItem;
        _profileList.SelectedIndexChanged += ProfileList_SelectedIndexChanged;
        layout.Controls.Add(_profileList, 0, 1);

        _btnNew = new ModernButton
        {
            Text = "＋  新建模型",
            Kind = ButtonKind.Soft,
            Dock = DockStyle.Fill,
            Height = 42,
            Margin = new Padding(0, 4, 0, 0),
            Font = Theme.Font(9.75f, FontStyle.Bold),
        };
        _btnNew.Click += (_, _) => AddNewModel();
        layout.Controls.Add(_btnNew, 0, 2);
        _toolTip.SetToolTip(_btnNew, "添加一个模型配置（Ctrl+N）");

        layout.Controls.Add(new Label
        {
            Text = "配置会自动保存在本机",
            AutoSize = false,
            Dock = DockStyle.Fill,
            Height = 24,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = Theme.Font(8.25f),
            ForeColor = Theme.TextFaint,
            BackColor = Color.White,
            Margin = new Padding(0, 8, 0, 0),
            UseMnemonic = false,
        }, 0, 3);

        return _sidebar;
    }

    private void BuildEditorCard()
    {
        _editorCard = new RoundedPanel
        {
            Dock = DockStyle.Fill,
            FillColor = Color.White,
            BorderColor = Theme.Border,
            CornerRadius = 18,
            Padding = new Padding(24, 18, 24, 14),
            Margin = new Padding(0),
            Visible = false,
        };

        var cardGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        cardGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        cardGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        cardGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        cardGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        _editorCard.Controls.Add(cardGrid);

        _contentScroll = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            AutoScroll = true,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        cardGrid.Controls.Add(_contentScroll, 0, 0);

        _fields = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            ColumnCount = 2,
            RowCount = 0,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        _fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _contentScroll.Controls.Add(_fields);

        // Header: title + log link + status pill
        var headerRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 14),
            Padding = new Padding(0),
        };
        headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        headerRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        headerRow.Controls.Add(new Label
        {
            Text = "模型设置",
            AutoSize = true,
            Font = Theme.Font(14f, FontStyle.Bold),
            ForeColor = Theme.TextPrimary,
            BackColor = Color.White,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0),
            UseMnemonic = false,
        }, 0, 0);

        _logLink = new LinkLabel
        {
            Text = "查看日志",
            AutoSize = true,
            Font = Theme.Font(8.75f),
            LinkColor = Theme.Accent,
            ActiveLinkColor = Theme.AccentPressed,
            VisitedLinkColor = Theme.Accent,
            LinkBehavior = LinkBehavior.HoverUnderline,
            BackColor = Color.White,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 0, 12, 0),
            Visible = false,
            TabStop = true,
        };
        _logLink.LinkClicked += (_, _) => OpenCurrentLog();
        headerRow.Controls.Add(_logLink, 1, 0);

        _statusPill = new StatusPill { Margin = new Padding(0), Anchor = AnchorStyles.Right };
        headerRow.Controls.Add(_statusPill, 2, 0);

        _fields.RowCount = 1;
        _fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _fields.Controls.Add(headerRow, 0, 0);
        _fields.SetColumnSpan(headerRow, 2);
        var row = 1;

        // Remark (the sidebar displays this as the model title)
        _remarkBox = CreateInput("显示在左侧列表中，例如：日常问答 / 图片理解（留空时显示模型名称）");
        _remarkBox.InnerTextBox.MaxLength = 80;
        AddFieldRow("备注", _remarkBox, ref row);

        // Model name
        _nameBox = CreateInput("例如：Qwen3-VL-8B");
        _nameBox.InnerTextBox.MaxLength = 80;
        AddFieldRow("模型名称", _nameBox, ref row);

        // Model directory
        _dirBox = CreateInput(@"例如：F:\Models\Qwen3-VL-8B-Instruct-GGUF");
        _btnBrowseDir = CreateBrowseButton("浏览…", "选择模型所在目录");
        _btnBrowseDir.Click += (_, _) => BrowseDirectory();
        AddFieldRow("模型目录", CreateBrowseRow(_dirBox, _btnBrowseDir), ref row);

        // Model file
        _modelFileBox = CreateInput("例如：Qwen3VL-8B-Instruct-Q4_K_M.gguf");
        _btnBrowseModel = CreateBrowseButton("浏览…", "选择 GGUF 模型文件");
        _btnBrowseModel.Click += (_, _) => BrowseModelFile();
        AddFieldRow("模型文件", CreateBrowseRow(_modelFileBox, _btnBrowseModel), ref row);

        // mmproj
        _mmprojBox = CreateInput("可选，例如：mmproj-Qwen3VL-8B-Instruct-Q8_0.gguf");
        _btnBrowseMmproj = CreateBrowseButton("浏览…", "选择视觉投影 mmproj 文件");
        _btnBrowseMmproj.Click += (_, _) => BrowseMmprojFile();
        AddFieldRow("视觉投影（可选）", CreateBrowseRow(_mmprojBox, _btnBrowseMmproj), ref row);

        // Alias
        _aliasBox = CreateInput("可选，例如：qwen3-vl-8b");
        AddFieldRow("别名（--alias）", _aliasBox, ref row);

        // Host + port
        var hostPort = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 12),
            Padding = new Padding(0),
        };
        hostPort.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        hostPort.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        hostPort.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
        hostPort.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _hostBox = CreateInput("127.0.0.1");
        _hostBox.Margin = new Padding(0, 0, 14, 0);
        _hostBox.Height = 40;
        hostPort.Controls.Add(_hostBox, 0, 0);
        hostPort.Controls.Add(new Label
        {
            Text = "端口",
            AutoSize = true,
            Font = Theme.Font(9.25f),
            ForeColor = Theme.TextSecondary,
            BackColor = Color.White,
            Margin = new Padding(0, 0, 8, 0),
            Anchor = AnchorStyles.Left,
            UseMnemonic = false,
        }, 1, 0);
        _portBox = CreateInput("8080");
        _portBox.Margin = new Padding(0);
        _portBox.Height = 40;
        _portBox.InnerTextBox.MaxLength = 5;
        _portBox.InnerTextBox.KeyPress += PortBox_KeyPress;
        hostPort.Controls.Add(_portBox, 2, 0);
        AddFieldRow("主机 / 端口", hostPort, ref row);

        // Common extra options, each split into a clearly labeled field.
        AddSectionRow("额外启动参数", "常用参数已拆开，按需填写；留空则不向 llama-server 传该项。", ref row);

        _gpuLayersBox = CreateOptionInput("例如 24、auto 或 all");
        _gpuLayersBox.InnerTextBox.MaxLength = 16;
        _contextSizeBox = CreateOptionInput("例如 8192");
        _contextSizeBox.InnerTextBox.MaxLength = 16;
        _parallelSlotsBox = CreateOptionInput("例如 1");
        _parallelSlotsBox.InnerTextBox.MaxLength = 16;
        _jinjaCheck = new CheckBox
        {
            Text = "启用",
            AutoSize = true,
            Font = Theme.Font(9.5f),
            ForeColor = Theme.TextPrimary,
            BackColor = Color.White,
            FlatStyle = FlatStyle.Standard,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
            Margin = new Padding(0),
        };
        _jinjaCheck.CheckedChanged += AnyFieldChanged;

        var optionsGrid = BuildExtraOptionsGrid();
        _fields.RowCount = row + 1;
        _fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _fields.Controls.Add(optionsGrid, 0, row);
        _fields.SetColumnSpan(optionsGrid, 2);
        row++;

        // Free-form remainder for flags that are not one of the common options above.
        var extraPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0, 0, 0, 12),
            Padding = new Padding(0),
        };
        extraPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        extraPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        extraPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _extraArgsBox = CreateOptionInput("可选，例如：--chat-template \"chatml\" --flash-attn");
        _extraArgsBox.InnerTextBox.MaxLength = 4096;
        extraPanel.Controls.Add(_extraArgsBox, 0, 0);
        extraPanel.Controls.Add(new Label
        {
            Text = "没有单独列出的参数放在这里，会追加在最后；包含空格的参数请用双引号包起来。",
            AutoSize = true,
            Font = Theme.Font(8.25f),
            ForeColor = Theme.TextMuted,
            BackColor = Color.White,
            Margin = new Padding(1, 5, 0, 0),
            UseMnemonic = false,
        }, 0, 1);
        AddFieldRow("其他启动参数", extraPanel, ref row);

        // Open web
        var webRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            BackColor = Color.White,
            Margin = new Padding(0, 0, 0, 12),
            Padding = new Padding(0),
        };
        _openWebCheck = new CheckBox
        {
            Text = "服务就绪后自动打开网页",
            AutoSize = true,
            Font = Theme.Font(9.5f),
            ForeColor = Theme.TextPrimary,
            BackColor = Color.White,
            FlatStyle = FlatStyle.Standard,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 2, 0, 0),
            Checked = true,
        };
        _openWebCheck.CheckedChanged += AnyFieldChanged;
        _webUrlLabel = new Label
        {
            AutoSize = true,
            Font = Theme.Font(8.75f),
            ForeColor = Theme.TextMuted,
            BackColor = Color.White,
            Margin = new Padding(10, 5, 0, 0),
            UseMnemonic = false,
        };
        webRow.Controls.Add(_openWebCheck);
        webRow.Controls.Add(_webUrlLabel);
        AddFieldRow("启动网页", webRow, ref row);

        // Command preview
        var previewPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            ColumnCount = 1,
            RowCount = 1,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        previewPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        previewPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _previewBox = new RoundedTextBox
        {
            Dock = DockStyle.Fill,
            Height = 64,
            Margin = new Padding(0),
            Multiline = true,
            ReadOnly = true,
            FillColor = Theme.PreviewBg,
            Padding = new Padding(12, 8, 8, 8),
        };
        _previewBox.InnerTextBox.Font = Theme.Mono(9f);
        _previewBox.InnerTextBox.TabStop = false;
        _previewBox.InnerTextBox.ScrollBars = ScrollBars.None;
        previewPanel.Controls.Add(_previewBox, 0, 0);
        AddFieldRow("命令预览", previewPanel, ref row);

        _noticeBar = new NoticeBar { Dock = DockStyle.Fill };
        cardGrid.Controls.Add(_noticeBar, 0, 1);

        cardGrid.Controls.Add(BuildActionBar(), 0, 2);
    }

    private Control BuildActionBar()
    {
        var bar = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = new Padding(0) };
        bar.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.BorderSoft);
            e.Graphics.DrawLine(pen, 0, 0, bar.Width, 0);
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0),
            Padding = new Padding(0, 2, 0, 0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        bar.Controls.Add(layout);

        _btnDelete = new ModernButton
        {
            Text = "删除模型",
            Kind = ButtonKind.Danger,
            Size = new Size(96, 40),
            Margin = new Padding(0, 6, 0, 6),
            Anchor = AnchorStyles.Left,
            Font = Theme.Font(9.25f, FontStyle.Bold),
        };
        _btnDelete.Click += (_, _) => DeleteCurrentModel();
        layout.Controls.Add(_btnDelete, 0, 0);

        _savedLabel = new Label
        {
            Text = "更改会自动保存",
            AutoSize = false,
            Dock = DockStyle.Fill,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = Theme.Font(8.5f),
            ForeColor = Theme.TextMuted,
            BackColor = Color.White,
            Margin = new Padding(12, 0, 8, 0),
            UseMnemonic = false,
        };
        layout.Controls.Add(_savedLabel, 1, 0);

        var flow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            BackColor = Color.White,
            Margin = new Padding(0),
            Padding = new Padding(0),
            Anchor = AnchorStyles.Right,
        };
        layout.Controls.Add(flow, 2, 0);

        _btnStop = new ModernButton
        {
            Text = "停止运行",
            Kind = ButtonKind.Danger,
            Size = new Size(104, 40),
            Margin = new Padding(8, 6, 0, 6),
            Visible = false,
        };
        _btnStop.Click += StopButton_Click;
        flow.Controls.Add(_btnStop);

        _btnOpenWeb = new ModernButton
        {
            Text = "打开网页",
            Kind = ButtonKind.Secondary,
            Size = new Size(100, 40),
            Margin = new Padding(8, 6, 0, 6),
            Visible = false,
        };
        _btnOpenWeb.Click += (_, _) => OpenWebForCurrent();
        flow.Controls.Add(_btnOpenWeb);

        _btnStart = new ModernButton
        {
            Text = "启动模型",
            Kind = ButtonKind.Primary,
            Size = new Size(120, 40),
            Margin = new Padding(8, 6, 0, 6),
            Font = Theme.Font(10f, FontStyle.Bold),
        };
        _btnStart.Click += async (_, _) => await BeginStartAsync();
        flow.Controls.Add(_btnStart);

        _toolTip.SetToolTip(_btnStart, "保存并启动当前模型，服务就绪后自动关闭本窗口");
        _toolTip.SetToolTip(_btnStop, "停止当前模型，或取消正在进行的启动");
        _toolTip.SetToolTip(_btnOpenWeb, "在默认浏览器中打开当前模型的服务页面");
        _toolTip.SetToolTip(_btnDelete, "只删除这个模型配置，不会删除模型文件");
        return bar;
    }

    private void BuildEmptyCard()
    {
        _emptyCard = new RoundedPanel
        {
            Dock = DockStyle.Fill,
            FillColor = Color.White,
            BorderColor = Theme.Border,
            CornerRadius = 18,
            Margin = new Padding(0),
            Visible = false,
        };

        _emptyContent = new Panel { BackColor = Color.White, Size = new Size(560, 300) };
        _emptyCard.Controls.Add(_emptyContent);

        var y = 0;
        var mark = new BrandMark { Size = new Size(76, 76) };
        mark.Location = new Point((_emptyContent.Width - mark.Width) / 2, y);
        _emptyContent.Controls.Add(mark);
        y = mark.Bottom + 18;

        var title = new Label
        {
            Text = "还没有模型配置",
            AutoSize = true,
            Font = Theme.Font(17f, FontStyle.Bold),
            ForeColor = Theme.TextPrimary,
            BackColor = Color.White,
            UseMnemonic = false,
        };
        _emptyContent.Controls.Add(title);
        title.Location = new Point((_emptyContent.Width - title.Width) / 2, y);
        y = title.Bottom + 10;

        var desc = new Label
        {
            Text = "点击“新建模型”，填写模型目录、GGUF 文件和启动参数，即可一键启动本地模型。支持保存多个模型配置。",
            AutoSize = true,
            MaximumSize = new Size(500, 0),
            TextAlign = ContentAlignment.MiddleCenter,
            Font = Theme.Font(9.5f),
            ForeColor = Theme.TextMuted,
            BackColor = Color.White,
            UseMnemonic = false,
        };
        _emptyContent.Controls.Add(desc);
        desc.Location = new Point(Math.Max(0, (_emptyContent.Width - desc.Width) / 2), y);
        y = desc.Bottom + 24;

        _btnNewFirst = new ModernButton
        {
            Text = "＋  新建第一个模型",
            Kind = ButtonKind.Primary,
            Size = new Size(196, 44),
            Font = Theme.Font(10f, FontStyle.Bold),
        };
        _btnNewFirst.Location = new Point((_emptyContent.Width - _btnNewFirst.Width) / 2, y);
        _btnNewFirst.Click += (_, _) => AddNewModel();
        _emptyContent.Controls.Add(_btnNewFirst);
        y = _btnNewFirst.Bottom;
        _emptyContent.Height = y;

        _emptyCard.Resize += (_, _) => CenterEmptyContent();
    }

    private void CenterEmptyContent()
    {
        if (_emptyContent is null) return;
        var x = Math.Max(8, (_emptyCard.ClientSize.Width - _emptyContent.Width) / 2);
        var y = Math.Max(8, (_emptyCard.ClientSize.Height - _emptyContent.Height) / 2);
        _emptyContent.Location = new Point(x, y);
    }

    private RoundedTextBox CreateInput(string placeholder)
    {
        var box = new RoundedTextBox
        {
            Dock = DockStyle.Fill,
            Height = 40,
            Margin = new Padding(0, 0, 0, 12),
            PlaceholderText = placeholder,
            FillColor = Theme.InputBg,
        };
        box.InnerTextBox.MaxLength = 2048;
        box.TextChanged += AnyFieldChanged;
        return box;
    }

    private RoundedTextBox CreateOptionInput(string placeholder)
    {
        var box = new RoundedTextBox
        {
            Dock = DockStyle.Fill,
            Height = 40,
            Margin = new Padding(0),
            PlaceholderText = placeholder,
            FillColor = Theme.InputBg,
        };
        box.InnerTextBox.MaxLength = 256;
        box.TextChanged += AnyFieldChanged;
        return box;
    }

    private ModernButton CreateBrowseButton(string text, string tooltip)
    {
        var button = new ModernButton
        {
            Text = text,
            Kind = ButtonKind.Secondary,
            Size = new Size(84, 40),
            Margin = new Padding(0),
            Font = Theme.Font(9.25f, FontStyle.Bold),
        };
        _toolTip.SetToolTip(button, tooltip);
        return button;
    }

    private static Control CreateBrowseRow(RoundedTextBox box, ModernButton button)
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 12),
            Padding = new Padding(0),
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));
        row.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        box.Margin = new Padding(0, 0, 8, 0);
        box.Dock = DockStyle.Fill;
        box.Height = 40;
        button.Margin = new Padding(0);
        button.Dock = DockStyle.Fill;
        row.Controls.Add(box, 0, 0);
        row.Controls.Add(button, 1, 0);
        return row;
    }

    private void AddFieldRow(string labelText, Control field, ref int row)
    {
        _fields.RowCount = row + 1;
        _fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var label = new Label
        {
            Text = labelText,
            AutoSize = true,
            Font = Theme.Font(9.25f),
            ForeColor = Theme.TextSecondary,
            BackColor = Color.White,
            Margin = new Padding(0, 10, 18, 0),
            Anchor = AnchorStyles.Left | AnchorStyles.Top,
            UseMnemonic = false,
        };
        _fields.Controls.Add(label, 0, row);
        _fields.Controls.Add(field, 1, row);
        row++;
    }

    private void AddSectionRow(string title, string subtitle, ref int row)
    {
        _fields.RowCount = row + 1;
        _fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var section = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0, 8, 0, 10),
            Padding = new Padding(0),
        };
        section.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        section.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        section.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        section.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            Font = Theme.Font(10.25f, FontStyle.Bold),
            ForeColor = Theme.TextPrimary,
            BackColor = Color.White,
            Margin = new Padding(0),
            UseMnemonic = false,
        }, 0, 0);
        section.Controls.Add(new Label
        {
            Text = subtitle,
            AutoSize = true,
            Font = Theme.Font(8.25f),
            ForeColor = Theme.TextMuted,
            BackColor = Color.White,
            Margin = new Padding(0, 4, 0, 0),
            UseMnemonic = false,
        }, 0, 1);
        _fields.Controls.Add(section, 0, row);
        _fields.SetColumnSpan(section, 2);
        row++;
    }

    private Control BuildExtraOptionsGrid()
    {
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            ColumnCount = 4,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 6),
            Padding = new Padding(0),
        };
        for (var i = 0; i < 4; i++)
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        grid.Controls.Add(CreateOptionCard(
            "GPU 层数（-ngl）",
            _gpuLayersBox,
            "卸载到 GPU 的模型层数；0 表示只用 CPU；可填 auto 或 all。",
            12), 0, 0);
        grid.Controls.Add(CreateOptionCard(
            "上下文长度（-c）",
            _contextSizeBox,
            "上下文最大 token 数，如 8192；越大越占内存/显存。",
            12), 1, 0);
        grid.Controls.Add(CreateOptionCard(
            "并行槽位（-np）",
            _parallelSlotsBox,
            "同时处理的请求数，如 1；-1 表示自动。",
            12), 2, 0);
        grid.Controls.Add(CreateOptionCard(
            "Jinja 模板（--jinja）",
            _jinjaCheck,
            "用模型自带的 Jinja 模板处理聊天和工具调用；新版服务端默认启用。",
            0), 3, 0);
        return grid;
    }

    private static Control CreateOptionCard(string labelText, Control input, string hintText, int rightGap)
    {
        var card = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(0, 0, rightGap, 12),
            Padding = new Padding(0),
        };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        card.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        card.Controls.Add(new Label
        {
            Text = labelText,
            AutoSize = true,
            Font = Theme.Font(9.25f),
            ForeColor = Theme.TextSecondary,
            BackColor = Color.White,
            Margin = new Padding(0, 0, 0, 5),
            Anchor = AnchorStyles.Left,
            UseMnemonic = false,
        }, 0, 0);

        if (input is CheckBox checkBox)
        {
            checkBox.Margin = new Padding(0);
            var holder = new Panel
            {
                Dock = DockStyle.Fill,
                Height = 40,
                BackColor = Color.White,
                Margin = new Padding(0),
            };
            checkBox.Location = new Point(0, 8);
            checkBox.Anchor = AnchorStyles.Left;
            holder.Controls.Add(checkBox);
            card.Controls.Add(holder, 0, 1);
        }
        else
        {
            input.Dock = DockStyle.Fill;
            input.Height = 40;
            input.Margin = new Padding(0);
            card.Controls.Add(input, 0, 1);
        }

        var hint = new Label
        {
            Text = hintText,
            AutoSize = true,
            MaximumSize = new Size(160, 0),
            Font = Theme.Font(8.25f),
            ForeColor = Theme.TextMuted,
            BackColor = Color.White,
            Margin = new Padding(1, 5, 0, 0),
            UseMnemonic = false,
        };
        card.Controls.Add(hint, 0, 2);
        card.SizeChanged += (_, _) =>
        {
            var maxWidth = Math.Max(60, card.ClientSize.Width);
            if (hint.MaximumSize.Width != maxWidth)
                hint.MaximumSize = new Size(maxWidth, 0);
        };
        return card;
    }

    private static int LogicalToDeviceUnits(Control control, int value)
        => Math.Max(1, (int)Math.Round(value * control.DeviceDpi / 96.0));

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitToWorkingArea();
    }

    /// <summary>
    /// The design size is comfortable at 100% scaling. On smaller logical desktops (for example
    /// a 1920x1080 screen at 200% scaling) clamp the window to the working area; the editor
    /// contains a scrollable content panel, so every field remains reachable.
    /// </summary>
    private void FitToWorkingArea()
    {
        var area = Screen.FromControl(this).WorkingArea;
        var scale = DeviceDpi / 96.0;
        var desiredWidth = (int)Math.Round(1180 * scale);
        var desiredHeight = (int)Math.Round(830 * scale);
        var margin = (int)Math.Round(16 * scale);
        var maxWidth = Math.Max((int)Math.Round(640 * scale), area.Width - margin * 2);
        var maxHeight = Math.Max((int)Math.Round(420 * scale), area.Height - margin * 2);

        MinimumSize = new Size(
            Math.Min((int)Math.Round(880 * scale), maxWidth),
            Math.Min((int)Math.Round(440 * scale), maxHeight));
        Width = Math.Min(desiredWidth, maxWidth);
        Height = Math.Min(desiredHeight, maxHeight);
        Location = new Point(
            area.Left + Math.Max(0, (area.Width - Width) / 2),
            area.Top + Math.Max(0, (area.Height - Height) / 2));
    }

    // ---------------------------------------------------------------------------------------------
    //  Model list
    // ---------------------------------------------------------------------------------------------

    private void ProfileList_DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _profileList.Items.Count)
            return;
        if (_profileList.Items[e.Index] is not ModelProfile profile)
            return;

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        // Clear only this item: Graphics.Clear would wipe every item already painted
        // in the same owner-draw pass, leaving just one visible row in the list.
        using (var itemBackground = new SolidBrush(Color.White))
            g.FillRectangle(itemBackground, e.Bounds);

        var scale = _profileList.DeviceDpi / 96f;
        var bounds = e.Bounds;
        var selected = (e.State & DrawItemState.Selected) != 0;
        var itemRect = new RectangleF(
            bounds.X + 2 * scale,
            bounds.Y + 3 * scale,
            Math.Max(0, bounds.Width - 4 * scale),
            Math.Max(0, bounds.Height - 6 * scale));

        using (var path = Theme.RoundedRect(itemRect, 10f * scale))
        {
            if (selected)
            {
                using var fill = new SolidBrush(Theme.AccentSoft);
                g.FillPath(fill, path);
                using var border = new Pen(Color.FromArgb(219, 234, 254), 1f);
                g.DrawPath(border, path);
            }
        }

        var avatarSize = 36f * scale;
        var avatarX = bounds.X + 12f * scale;
        var avatarY = bounds.Y + (bounds.Height - avatarSize) / 2f;
        using (var avatarPath = Theme.RoundedRect(new RectangleF(avatarX, avatarY, avatarSize, avatarSize), 10f * scale))
        using (var avatarBrush = new SolidBrush(selected ? Color.FromArgb(191, 219, 254) : Theme.AccentSoft))
            g.FillPath(avatarBrush, avatarPath);

        var initial = FirstVisibleCharacter(DisplayName(profile));
        using (var initialFont = Theme.Font(11f, FontStyle.Bold))
        {
            TextRenderer.DrawText(
                g,
                initial,
                initialFont,
                Rectangle.Round(new RectangleF(avatarX, avatarY, avatarSize, avatarSize)),
                selected ? Theme.Accent : Color.FromArgb(59, 130, 246),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }

        var record = _config.Running.FirstOrDefault(r => r.ModelId == profile.Id);
        var starting = _isStarting && _startingProfileId == profile.Id;
        var running = record is not null;
        var textLeft = avatarX + avatarSize + 10f * scale;
        var rightLimit = bounds.Right - 12f * scale;
        float badgeWidth = 0f;

        if (running || starting)
        {
            var badgeText = starting ? "启动中" : "运行中";
            var badgeBackground = starting ? Color.FromArgb(219, 234, 254) : Theme.SuccessSoft;
            var badgeForeground = starting ? Theme.InfoText : Theme.SuccessDark;
            using var badgeFont = Theme.Font(8f, FontStyle.Bold);
            var badgeTextSize = TextRenderer.MeasureText(badgeText, badgeFont, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            badgeWidth = badgeTextSize.Width + 14f * scale;
            var badgeRect = new RectangleF(
                rightLimit - badgeWidth,
                bounds.Y + 10f * scale,
                badgeWidth,
                badgeTextSize.Height + 6f * scale);
            using (var path = Theme.RoundedRect(badgeRect, badgeRect.Height / 2f))
            using (var brush = new SolidBrush(badgeBackground))
                g.FillPath(brush, path);
            TextRenderer.DrawText(g, badgeText, badgeFont, Rectangle.Round(badgeRect), badgeForeground,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }

        var nameWidth = (int)Math.Max(10f, rightLimit - textLeft - ((running || starting) ? badgeWidth + 6f * scale : 0f));
        var nameRect = new Rectangle((int)textLeft, (int)(bounds.Y + 10f * scale), nameWidth, (int)(22f * scale));
        using (var nameFont = Theme.Font(9.75f, FontStyle.Bold))
        {
            TextRenderer.DrawText(g, DisplayName(profile), nameFont, nameRect,
                selected ? Color.FromArgb(30, 64, 175) : Theme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }

        var subtitle = FormatListSubtitle(profile);
        var subtitleRect = new Rectangle((int)textLeft, (int)(bounds.Y + 33f * scale),
            (int)Math.Max(10f, rightLimit - textLeft), (int)(18f * scale));
        using (var subtitleFont = Theme.Font(8.25f))
        {
            TextRenderer.DrawText(g, subtitle, subtitleFont, subtitleRect,
                selected ? Theme.TextSecondary : Theme.TextMuted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
    }

    private static string FirstVisibleCharacter(string? text)
    {
        var value = (text ?? "").Trim();
        if (value.Length == 0) return "?";
        var first = value[0];
        if (char.IsHighSurrogate(first) && value.Length > 1 && char.IsLowSurrogate(value[1]))
            return value[..2];
        return first.ToString();
    }

    private static string FormatListSubtitle(ModelProfile profile)
    {
        var host = (profile.Host ?? "").Trim();
        var port = (profile.Port ?? "").Trim();
        if (host.Length == 0 && port.Length == 0) return "尚未配置监听地址";
        return $"{(host.Length > 0 ? host : "?")}:{(port.Length > 0 ? port : "?")}";
    }

    private void RefreshModelList(int? selectIndex = null)
    {
        var target = selectIndex ?? _config.SelectedModelIndex;
        if (_config.Models.Count == 0)
            target = -1;
        else
            target = Math.Clamp(target, 0, _config.Models.Count - 1);

        _suppressListEvents = true;
        try
        {
            _profileList.BeginUpdate();
            try
            {
                _profileList.Items.Clear();
                foreach (var model in _config.Models)
                    _profileList.Items.Add(model);
            }
            finally
            {
                _profileList.EndUpdate();
            }
            _modelCountLabel.Text = $"{_config.Models.Count} 个";
            if (target >= 0)
                _profileList.SelectedIndex = target;
            else
                _profileList.ClearSelected();
        }
        finally
        {
            _suppressListEvents = false;
        }

        SelectProfile(target);
    }

    private void SelectProfile(int index)
    {
        var profile = index >= 0 && index < _config.Models.Count ? _config.Models[index] : null;
        _current = profile;
        _loadingUi = true;
        try
        {
            if (profile is null)
            {
                _config.SelectedModelIndex = -1;
                _editorCard.Visible = false;
                _emptyCard.Visible = true;
                _previewBox.Text = "";
                _webUrlLabel.Text = "";
            }
            else
            {
                _config.SelectedModelIndex = index;
                _remarkBox.Text = profile.Remark ?? "";
                _nameBox.Text = profile.Name ?? "";
                _dirBox.Text = profile.Directory ?? "";
                _modelFileBox.Text = profile.ModelFile ?? "";
                _mmprojBox.Text = profile.Mmproj ?? "";
                _aliasBox.Text = profile.Alias ?? "";
                _hostBox.Text = profile.Host ?? "";
                _portBox.Text = profile.Port ?? "";
                _gpuLayersBox.Text = profile.GpuLayers ?? "";
                _contextSizeBox.Text = profile.ContextSize ?? "";
                _parallelSlotsBox.Text = profile.ParallelSlots ?? "";
                _jinjaCheck.Checked = profile.UseJinja;
                _extraArgsBox.Text = profile.ExtraArgs ?? "";
                _openWebCheck.Checked = profile.OpenWeb;
                _editorCard.Visible = true;
                _emptyCard.Visible = false;
                _noticeBar.HideNotice();
                _contentScroll.AutoScrollPosition = new Point(0, 0);
            }
        }
        finally
        {
            _loadingUi = false;
        }

        UpdatePreview();
        UpdateStateUi();
        _profileList.Invalidate();
    }

    private void ProfileList_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_suppressListEvents || _isStarting) return;
        var index = _profileList.SelectedIndex;
        if (index < 0 || index >= _config.Models.Count) return;
        SelectProfile(index);
        ScheduleSave();
    }

    private void AddNewModel()
    {
        if (_isStarting) return;
        var profile = new ModelProfile
        {
            Name = MakeUniqueName("新模型"),
            Host = CommandBuilder.DefaultHost,
            Port = FindSuggestedPort(),
            ExtraArgs = "",
            OpenWeb = true,
        };
        _config.Models.Add(profile);
        var index = _config.Models.Count - 1;
        _config.SelectedModelIndex = index;
        RefreshModelList(index);
        SaveNow();
        _remarkBox.FocusInput(selectAll: true);
    }

    private string MakeUniqueName(string baseName)
    {
        var existing = new HashSet<string>(
            _config.Models.Select(m => (m.Name ?? "").Trim()),
            StringComparer.OrdinalIgnoreCase);
        if (!existing.Contains(baseName)) return baseName;
        for (var i = 2; ; i++)
        {
            var candidate = $"{baseName} {i}";
            if (!existing.Contains(candidate)) return candidate;
        }
    }

    private string FindSuggestedPort()
    {
        var used = new HashSet<int>(_config.Running.Select(r => r.Port));
        foreach (var model in _config.Models)
        {
            if (int.TryParse((model.Port ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var p))
                used.Add(p);
        }
        for (var port = 8080; port <= 65535; port++)
        {
            if (used.Contains(port)) continue;
            if (ServerProcess.IsTcpPortListening(port)) continue;
            return port.ToString(CultureInfo.InvariantCulture);
        }
        return "8080";
    }

    private void DeleteCurrentModel()
    {
        if (_isStarting || _current is null) return;
        if (GetRecordForCurrent() is not null) return;

        var name = DisplayName(_current);
        var result = MessageBox.Show(
            this,
            $"确定删除模型“{name}”吗？\n\n只会删除启动器中的这条配置，不会删除模型文件。",
            "删除模型",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);
        if (result != DialogResult.Yes) return;

        var oldIndex = _config.Models.IndexOf(_current);
        _config.Models.Remove(_current);
        _lastFailureLog.Remove(_current.Id);
        _current = null;

        if (_config.Models.Count == 0)
        {
            _config.SelectedModelIndex = -1;
            RefreshModelList(-1);
        }
        else
        {
            var next = Math.Clamp(oldIndex, 0, _config.Models.Count - 1);
            _config.SelectedModelIndex = next;
            RefreshModelList(next);
        }
        SaveNow();
        UpdateStateUi();
        CenterEmptyContent();
    }

    // ---------------------------------------------------------------------------------------------
    //  Field editing and autosave
    // ---------------------------------------------------------------------------------------------

    private void AnyFieldChanged(object? sender, EventArgs e)
    {
        if (_loadingUi || _current is null) return;
        ApplyControlsToCurrent();
        if (!_isStarting) _noticeBar.HideNotice();
        UpdatePreview();
        _profileList.Invalidate();
        ScheduleSave();
    }

    private void ServerPathBox_TextChanged(object? sender, EventArgs e)
    {
        if (_loadingUi) return;
        _config.ServerPath = CommandBuilder.CleanPathValue(_serverPathBox.Text);
        UpdateServerStatus();
        UpdatePreview();
        ScheduleSave();
    }

    private void PortBox_KeyPress(object? sender, KeyPressEventArgs e)
    {
        if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar))
            e.Handled = true;
    }

    private void ApplyControlsToCurrent()
    {
        if (_current is null) return;
        _current.Remark = _remarkBox.Text.Trim();
        _current.Name = _nameBox.Text.Trim();
        _current.Directory = _dirBox.Text.Trim();
        _current.ModelFile = _modelFileBox.Text.Trim();
        _current.Mmproj = _mmprojBox.Text.Trim();
        _current.Alias = _aliasBox.Text.Trim();
        _current.Host = _hostBox.Text.Trim();
        _current.Port = _portBox.Text.Trim();
        _current.GpuLayers = _gpuLayersBox.Text.Trim();
        _current.ContextSize = _contextSizeBox.Text.Trim();
        _current.ParallelSlots = _parallelSlotsBox.Text.Trim();
        _current.UseJinja = _jinjaCheck.Checked;
        _current.ExtraArgs = _extraArgsBox.Text.Trim();
        _current.OpenWeb = _openWebCheck.Checked;
    }

    private void UpdatePreview()
    {
        if (_current is null)
        {
            _previewBox.Text = "";
            _webUrlLabel.Text = "";
            return;
        }

        try
        {
            _previewBox.Text = CommandBuilder.BuildDisplayCommand(_current, _config.ServerPath);
        }
        catch
        {
            _previewBox.Text = "";
        }

        var host = (_current.Host ?? "").Trim();
        var port = (_current.Port ?? "").Trim();
        _webUrlLabel.Text = host.Length > 0 && port.Length > 0
            ? CommandBuilder.BuildBrowserUrl(host, port)
            : "";
    }

    private void UpdateServerStatus()
    {
        var path = CommandBuilder.CleanPathValue(_config.ServerPath);
        if (path.Length > 0 && File.Exists(path))
        {
            _serverStatusLabel.Text = "● 已找到";
            _serverStatusLabel.ForeColor = Theme.SuccessDark;
            _toolTip.SetToolTip(_serverStatusLabel, path);
        }
        else
        {
            _serverStatusLabel.Text = path.Length > 0 ? "● 路径无效" : "● 未找到";
            _serverStatusLabel.ForeColor = Theme.DangerDark;
            _toolTip.SetToolTip(_serverStatusLabel, "请点击右侧“浏览…”选择 llama-server.exe");
        }
    }

    private void EnsureServerPath()
    {
        var cleaned = CommandBuilder.CleanPathValue(_config.ServerPath);
        var changed = cleaned != _config.ServerPath;
        _config.ServerPath = cleaned;
        if (cleaned.Length == 0 || !File.Exists(cleaned))
        {
            var found = ServerLocator.FindLlamaServer();
            if (!string.IsNullOrWhiteSpace(found))
            {
                _config.ServerPath = found;
                changed = true;
            }
        }

        _loadingUi = true;
        try
        {
            _serverPathBox.Text = _config.ServerPath;
        }
        finally
        {
            _loadingUi = false;
        }
        UpdateServerStatus();
        if (changed) SaveNow();
    }

    private void ScheduleSave()
    {
        if (_isStarting) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private bool SaveNow()
    {
        _saveTimer.Stop();
        if (_current is not null)
        {
            var index = _config.Models.IndexOf(_current);
            if (index >= 0) _config.SelectedModelIndex = index;
        }
        _config.ServerPath = CommandBuilder.CleanPathValue(_config.ServerPath);

        try
        {
            _store.Save(_config);
            _lastSaveError = null;
            RefreshSaveLabel();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _lastSaveError = ex.Message;
            RefreshSaveLabel();
            return false;
        }
    }

    private void RefreshSaveLabel()
    {
        if (_savedLabel is null) return;
        if (_isStarting)
        {
            _savedLabel.Text = "正在启动模型…";
            _savedLabel.ForeColor = Theme.TextSecondary;
        }
        else if (!string.IsNullOrEmpty(_lastSaveError))
        {
            _savedLabel.Text = "配置保存失败：" + _lastSaveError;
            _savedLabel.ForeColor = Theme.DangerDark;
        }
        else
        {
            _savedLabel.Text = "更改会自动保存";
            _savedLabel.ForeColor = Theme.TextMuted;
        }
    }

    // ---------------------------------------------------------------------------------------------
    //  File and folder pickers
    // ---------------------------------------------------------------------------------------------

    private void BrowseServer()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "选择 llama-server.exe",
            Filter = "llama-server (llama-server.exe)|llama-server.exe|可执行文件 (*.exe)|*.exe|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        var currentPath = CommandBuilder.CleanPathValue(_serverPathBox.Text);
        if (currentPath.Length > 0)
        {
            try
            {
                var dir = Path.GetDirectoryName(currentPath);
                if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                {
                    dialog.InitialDirectory = dir;
                    if (File.Exists(currentPath)) dialog.FileName = Path.GetFileName(currentPath);
                }
            }
            catch
            {
                // The default dialog location is fine.
            }
        }
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _serverPathBox.Text = dialog.FileName;
            SaveNow();
        }
    }

    private string GetCurrentDirectoryValue()
    {
        var dir = CommandBuilder.CleanPathValue(_dirBox.Text);
        return Directory.Exists(dir) ? dir : "";
    }

    private void BrowseDirectory()
    {
        if (_current is null) return;
        using var dialog = new FolderBrowserDialog
        {
            Description = "选择包含 GGUF 模型的目录",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
        };
        var currentDir = GetCurrentDirectoryValue();
        if (currentDir.Length > 0) dialog.SelectedPath = currentDir;
        else if (Directory.Exists(ConfigStore.SampleModelDirectory)) dialog.SelectedPath = ConfigStore.SampleModelDirectory;
        if (dialog.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            _dirBox.Text = dialog.SelectedPath;
        }
    }

    private void BrowseModelFile()
    {
        if (_current is null) return;
        using var dialog = new OpenFileDialog
        {
            Title = "选择 GGUF 模型文件",
            Filter = "GGUF 模型 (*.gguf)|*.gguf|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        var dir = GetCurrentDirectoryValue();
        if (dir.Length > 0)
        {
            dialog.InitialDirectory = dir;
            var currentFile = CommandBuilder.CleanPathValue(_modelFileBox.Text);
            if (currentFile.Length > 0)
            {
                try
                {
                    var full = Path.IsPathFullyQualified(currentFile) ? currentFile : Path.Combine(dir, currentFile);
                    if (File.Exists(full)) dialog.FileName = Path.GetFileName(full);
                }
                catch
                {
                    // Ignore a malformed current file name.
                }
            }
        }
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var chosen = dialog.FileName;
        if (string.IsNullOrWhiteSpace(CommandBuilder.CleanPathValue(_dirBox.Text)))
        {
            _dirBox.Text = Path.GetDirectoryName(chosen) ?? "";
        }
        var directory = CommandBuilder.CleanPathValue(_dirBox.Text);
        _modelFileBox.Text = MakeRelativeIfInside(directory, chosen);
    }

    private void BrowseMmprojFile()
    {
        if (_current is null) return;
        using var dialog = new OpenFileDialog
        {
            Title = "选择视觉投影 mmproj 文件（可选）",
            Filter = "GGUF 文件 (*.gguf)|*.gguf|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        var dir = GetCurrentDirectoryValue();
        if (dir.Length > 0)
        {
            dialog.InitialDirectory = dir;
            var currentFile = CommandBuilder.CleanPathValue(_mmprojBox.Text);
            if (currentFile.Length > 0)
            {
                try
                {
                    var full = Path.IsPathFullyQualified(currentFile) ? currentFile : Path.Combine(dir, currentFile);
                    if (File.Exists(full)) dialog.FileName = Path.GetFileName(full);
                }
                catch
                {
                    // Ignore a malformed current file name.
                }
            }
        }
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _mmprojBox.Text = MakeRelativeIfInside(CommandBuilder.CleanPathValue(_dirBox.Text), dialog.FileName);
        }
    }

    private static string MakeRelativeIfInside(string directory, string file)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return file;
        try
        {
            var relative = Path.GetRelativePath(Path.GetFullPath(directory), Path.GetFullPath(file));
            if (!Path.IsPathRooted(relative) &&
                relative != ".." &&
                !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                !relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal))
            {
                return relative;
            }
        }
        catch
        {
            // Fall back to the absolute path.
        }
        return file;
    }

    // ---------------------------------------------------------------------------------------------
    //  Launch / stop / health flow
    // ---------------------------------------------------------------------------------------------

    private async Task BeginStartAsync()
    {
        if (_launchTask is not null) return;
        var task = RunLaunchAsync();
        _launchTask = task;
        try
        {
            await task;
        }
        catch (Exception ex)
        {
            HandleUnexpectedLaunchError(ex);
        }
        finally
        {
            if (ReferenceEquals(_launchTask, task)) _launchTask = null;
        }
    }

    private async Task RunLaunchAsync()
    {
        if (_current is null || _isStarting) return;
        var profile = _current;
        _config.ServerPath = CommandBuilder.CleanPathValue(_serverPathBox.Text);

        var errors = CommandBuilder.Validate(profile, _config.ServerPath, _config.Models);
        if (errors.Count == 0 && CommandBuilder.TryParsePort(profile.Port, out var port))
        {
            var existingForProfile = _config.Running.FirstOrDefault(r => r.ModelId == profile.Id);
            if (existingForProfile is not null)
            {
                UpdateStateUi();
                return;
            }

            var conflict = _config.Running.FirstOrDefault(r => r.Port == port);
            if (conflict is not null)
            {
                errors.Add($"端口 {port} 已被运行中的模型“{DisplayName(conflict.ModelName)}”占用，请修改端口。");
            }
            else if (ServerProcess.IsTcpPortListening(port))
            {
                errors.Add($"端口 {port} 已被其他程序占用，请修改端口或先停止占用该端口的程序。");
            }
        }

        if (errors.Count > 0)
        {
            ShowValidationErrors("无法启动模型", errors);
            return;
        }

        LaunchPlan plan;
        try
        {
            plan = CommandBuilder.CreatePlan(profile, _config.ServerPath, _store.LogDir, _config.Models);
        }
        catch (LaunchValidationException ex)
        {
            ShowValidationErrors("无法启动模型", ex.Errors);
            return;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "无法生成启动命令：\n\n" + ex.Message, "无法启动模型",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _lastFailureLog.Remove(profile.Id);
        _isStarting = true;
        _startingProfileId = profile.Id;
        _launchStartedAtUtc = DateTime.UtcNow;
        _launchCts = new CancellationTokenSource();
        _noticeBar.ShowMessage($"正在启动“{DisplayName(profile)}”… 等待 llama-server 就绪（已等待 0 秒）", NoticeKind.Info);
        RefreshSaveLabel();
        UpdateStateUi();

        RunningServerRecord? record = null;
        try
        {
            try
            {
                record = ServerProcess.Start(profile, plan);
            }
            catch (Exception ex)
            {
                ReportLaunchFailure(profile, plan.LogPath, "无法启动 llama-server 进程：" + ex.Message, ex);
                return;
            }

            _config.Running.Add(record);
            SaveNow();
            UpdateStateUi();

            await ServerProcess.WaitUntilReadyAsync(
                plan,
                record,
                _http,
                TimeSpan.FromSeconds(ServerProcess.DefaultStartupTimeoutSeconds),
                _launchCts.Token);

            if (_launchCts.IsCancellationRequested)
                throw new OperationCanceledException(_launchCts.Token);

            // The server is ready. Mark the UI state before trying the browser.
            _isStarting = false;
            _startingProfileId = null;
            _lastFailureLog.Remove(profile.Id);
            _noticeBar.HideNotice();

            var browserOpened = true;
            if (profile.OpenWeb)
                browserOpened = TryOpenBrowser(plan.BrowserUrl);

            if (browserOpened)
            {
                SaveNow();
                _allowClose = true;
                Close();
            }
            else
            {
                _noticeBar.ShowMessage("服务已就绪，但未能自动打开网页。请点击“打开网页”重试。", NoticeKind.Error);
            }
        }
        catch (OperationCanceledException)
        {
            if (record is not null)
            {
                var stopError = CleanupRecord(record);
                _lastFailureLog[profile.Id] = record.LogPath;
                if (!_allowClose)
                {
                    _noticeBar.ShowMessage(
                        string.IsNullOrEmpty(stopError) ? "已取消启动。" : "已取消启动，但停止进程时出现问题：" + stopError,
                        NoticeKind.Info);
                }
            }
            else if (!_allowClose)
            {
                _noticeBar.ShowMessage("已取消启动。", NoticeKind.Info);
            }
        }
        catch (ModelStartupException ex)
        {
            if (record is not null)
            {
                var stopError = CleanupRecord(record);
                var reason = ex.Message + (string.IsNullOrEmpty(stopError) ? "" : "\n停止进程时出现问题：" + stopError);
                ReportLaunchFailure(profile, plan.LogPath, reason, null);
            }
            else
            {
                ReportLaunchFailure(profile, plan.LogPath, ex.Message, null);
            }
        }
        catch (Exception ex)
        {
            if (record is not null)
            {
                var stopError = CleanupRecord(record);
                var reason = "启动过程中出现错误：" + ex.Message +
                             (string.IsNullOrEmpty(stopError) ? "" : "\n停止进程时出现问题：" + stopError);
                ReportLaunchFailure(profile, plan.LogPath, reason, ex);
            }
            else
            {
                ReportLaunchFailure(profile, plan.LogPath, "启动过程中出现错误：" + ex.Message, ex);
            }
        }
        finally
        {
            _isStarting = false;
            _startingProfileId = null;
            _launchCts?.Dispose();
            _launchCts = null;
            if (!_allowClose && !IsDisposed)
            {
                UpdateStateUi();
                RefreshSaveLabel();
            }
        }
    }

    private string? CleanupRecord(RunningServerRecord record)
    {
        var ok = ServerProcess.TryStop(record, out var error);
        if (ok)
        {
            _config.Running.Remove(record);
            return null;
        }
        return error ?? "无法停止模型进程。";
    }

    private void ReportLaunchFailure(ModelProfile profile, string logPath, string reason, Exception? exception)
    {
        _lastFailureLog[profile.Id] = logPath;
        _noticeBar.ShowMessage("启动失败：" + FirstLine(reason), NoticeKind.Error);

        var message = new StringBuilder();
        message.AppendLine(reason.Trim());
        if (exception is not null &&
            !string.IsNullOrWhiteSpace(exception.Message) &&
            !reason.Contains(exception.Message, StringComparison.Ordinal))
        {
            message.AppendLine(exception.Message);
        }

        var tail = ServerProcess.ReadLogTail(logPath, 18, 2800);
        if (!string.IsNullOrWhiteSpace(tail))
        {
            message.AppendLine();
            message.AppendLine("最近日志：");
            message.AppendLine(tail);
        }
        message.AppendLine();
        message.Append("日志文件：" + logPath);

        if (!IsDisposed)
        {
            MessageBox.Show(this, message.ToString(), "启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string FirstLine(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "未知错误";
        var trimmed = text.Trim();
        var newline = trimmed.IndexOfAny(new[] { '\r', '\n' });
        return newline >= 0 ? trimmed[..newline] : trimmed;
    }

    private void ShowValidationErrors(string caption, IReadOnlyList<string> errors)
    {
        var text = string.Join(Environment.NewLine, errors.Select(e => "• " + e));
        _noticeBar.ShowMessage("配置有 " + errors.Count + " 项需要修正，请查看弹出的提示。", NoticeKind.Error);
        MessageBox.Show(this, "请先修正以下问题：" + Environment.NewLine + Environment.NewLine + text,
            caption, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void HandleUnexpectedLaunchError(Exception exception)
    {
        _isStarting = false;
        _startingProfileId = null;
        _launchCts?.Dispose();
        _launchCts = null;
        CrashLog.Write(exception, "启动流程异常");
        if (IsDisposed) return;
        _noticeBar.ShowMessage("启动过程中发生异常：" + exception.Message, NoticeKind.Error);
        MessageBox.Show(this, "启动过程中发生未预期的错误：\n\n" + exception.Message,
            "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        UpdateStateUi();
    }

    private void StopButton_Click(object? sender, EventArgs e)
    {
        if (_isStarting)
        {
            _launchCts?.Cancel();
            _btnStop.Enabled = false;
            _btnStop.Text = "正在取消…";
            _noticeBar.ShowMessage("正在取消启动，请稍候…", NoticeKind.Info);
            return;
        }

        if (_current is null) return;
        var record = GetRecordForCurrent();
        if (record is null)
        {
            UpdateStateUi();
            return;
        }

        _btnStop.Enabled = false;
        _btnStop.Text = "正在停止…";
        _btnStop.Refresh();

        var ok = ServerProcess.TryStop(record, out var error);
        if (ok)
        {
            _config.Running.Remove(record);
            _lastFailureLog.Remove(_current.Id);
            _noticeBar.ShowMessage($"已停止“{DisplayName(_current)}”。", NoticeKind.Info);
            SaveNow();
        }
        else
        {
            var reason = error ?? "未知错误";
            _noticeBar.ShowMessage("停止失败：" + reason, NoticeKind.Error);
            MessageBox.Show(this, "无法停止模型进程。\n\n" + reason, "停止失败",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        UpdateStateUi();
    }

    private void OpenWebForCurrent()
    {
        if (_current is null) return;
        var record = GetRecordForCurrent();
        if (record is null) return;
        var url = CommandBuilder.BuildBrowserUrl(record.Host, record.Port.ToString(CultureInfo.InvariantCulture));
        TryOpenBrowser(url);
    }

    private bool TryOpenBrowser(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"无法自动打开浏览器：{ex.Message}\n\n请手动访问：{url}",
                "打开网页失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    private void OpenCurrentLog()
    {
        if (_current is null) return;
        var record = GetRecordForCurrent();
        string? path = record?.LogPath;
        if (string.IsNullOrWhiteSpace(path) && _lastFailureLog.TryGetValue(_current.Id, out var failureLog))
            path = failureLog;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            MessageBox.Show(this, "日志文件不存在。", "查看日志", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch
        {
            try
            {
                Process.Start(new ProcessStartInfo("notepad.exe", "\"" + path + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"无法打开日志文件：{ex.Message}\n\n{path}", "查看日志",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    //  Runtime state
    // ---------------------------------------------------------------------------------------------

    private RunningServerRecord? GetRecordForCurrent()
    {
        if (_current is null) return null;
        return _config.Running.FirstOrDefault(r => r.ModelId == _current.Id);
    }

    private void OnStatusTick()
    {
        var removed = PruneDeadRecords();
        if (removed && _launchTask is null)
        {
            UpdateStateUi();
            SaveNow();
        }
        else if (removed)
        {
            UpdateStateUi();
        }

        if (_isStarting)
        {
            var seconds = Math.Max(0, (int)(DateTime.UtcNow - _launchStartedAtUtc).TotalSeconds);
            var name = _current is not null ? DisplayName(_current) : "模型";
            _noticeBar.ShowMessage($"正在启动“{name}”… 等待 llama-server 就绪（已等待 {seconds} 秒）", NoticeKind.Info);
        }
    }

    private bool PruneDeadRecords()
    {
        var removed = false;
        for (var i = _config.Running.Count - 1; i >= 0; i--)
        {
            if (!ServerProcess.IsRecordAlive(_config.Running[i]))
            {
                _config.Running.RemoveAt(i);
                removed = true;
            }
        }
        return removed;
    }

    private void UpdateStateUi()
    {
        var profile = _current;
        if (profile is null)
        {
            if (_editorCard is not null) _editorCard.Visible = false;
            if (_emptyCard is not null) _emptyCard.Visible = true;
            _logLink.Visible = false;
            _profileList.Enabled = !_isStarting;
            _btnNew.Enabled = !_isStarting;
            RefreshSaveLabel();
            return;
        }

        var record = GetRecordForCurrent();
        var startingThis = _isStarting && _startingProfileId == profile.Id;
        var running = record is not null;
        var editingEnabled = !_isStarting && !running;

        _editorCard.Visible = true;
        _emptyCard.Visible = false;
        // Disable editable fields individually (not the whole scroll surface) so that
        // the "查看日志" link and the command preview remain usable while a model is running.
        SetEditorFieldsEnabled(editingEnabled);
        _profileList.Enabled = !_isStarting;
        _btnNew.Enabled = !_isStarting;

        if (startingThis)
        {
            _btnDelete.Visible = false;
            _btnStart.Visible = false;
            _btnStop.Visible = true;
            _btnStop.Enabled = true;
            _btnStop.Text = "取消启动";
            _btnOpenWeb.Visible = false;
            _statusPill.SetStatus("启动中…", StatusTone.Starting);
        }
        else if (running)
        {
            _btnDelete.Visible = false;
            _btnStart.Visible = false;
            _btnStop.Visible = true;
            _btnStop.Enabled = true;
            _btnStop.Text = "停止运行";
            _btnOpenWeb.Visible = true;
            _btnOpenWeb.Enabled = true;
            _statusPill.SetStatus("运行中", StatusTone.Running);
        }
        else
        {
            _btnDelete.Visible = true;
            _btnDelete.Enabled = !_isStarting;
            _btnStart.Visible = true;
            _btnStart.Enabled = !_isStarting;
            _btnStart.Text = "启动模型";
            _btnStop.Visible = false;
            _btnStop.Enabled = true;
            _btnOpenWeb.Visible = false;
            _statusPill.SetStatus("未运行", StatusTone.Idle);
        }

        string? logPath = record?.LogPath;
        if (string.IsNullOrWhiteSpace(logPath) &&
            _lastFailureLog.TryGetValue(profile.Id, out var failureLog))
        {
            logPath = failureLog;
        }
        var showLog = !string.IsNullOrWhiteSpace(logPath) && File.Exists(logPath);
        _logLink.Visible = showLog;
        if (showLog) _toolTip.SetToolTip(_logLink, logPath);

        RefreshSaveLabel();
        _profileList.Invalidate();
    }

    private void SetEditorFieldsEnabled(bool enabled)
    {
        _remarkBox.Enabled = enabled;
        _nameBox.Enabled = enabled;
        _dirBox.Enabled = enabled;
        _modelFileBox.Enabled = enabled;
        _mmprojBox.Enabled = enabled;
        _aliasBox.Enabled = enabled;
        _hostBox.Enabled = enabled;
        _portBox.Enabled = enabled;
        _gpuLayersBox.Enabled = enabled;
        _contextSizeBox.Enabled = enabled;
        _parallelSlotsBox.Enabled = enabled;
        _jinjaCheck.Enabled = enabled;
        _extraArgsBox.Enabled = enabled;
        _openWebCheck.Enabled = enabled;
        _btnBrowseDir.Enabled = enabled;
        _btnBrowseModel.Enabled = enabled;
        _btnBrowseMmproj.Enabled = enabled;
    }

    // ---------------------------------------------------------------------------------------------
    //  Window lifecycle and keys
    // ---------------------------------------------------------------------------------------------

    private void MainForm_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Control && e.KeyCode == Keys.N)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            AddNewModel();
        }
        else if (e.Control && e.KeyCode == Keys.S)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            SaveNow();
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_isStarting && !_allowClose)
        {
            if (e.CloseReason == CloseReason.WindowsShutDown)
            {
                _launchCts?.Cancel();
                _allowClose = true;
            }
            else
            {
                e.Cancel = true;
                if (_closePromptBusy) return;
                _closePromptBusy = true;
                var result = MessageBox.Show(
                    this,
                    "模型正在启动，关闭窗口会取消本次启动。\n\n确定要关闭吗？",
                    "取消启动并关闭",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                _closePromptBusy = false;
                if (result == DialogResult.Yes)
                    _ = CancelLaunchAndCloseAsync();
                return;
            }
        }

        base.OnFormClosing(e);
        if (!e.Cancel)
            SaveNow();
    }

    private async Task CancelLaunchAndCloseAsync()
    {
        _launchCts?.Cancel();
        var task = _launchTask;
        if (task is not null)
        {
            try { await task; } catch { /* the launch flow reports its own errors */ }
        }
        _allowClose = true;
        Close();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _statusTimer.Stop();
        _saveTimer.Stop();
        _http.Dispose();
        _toolTip.Dispose();
        base.OnFormClosed(e);
    }

    private static string DisplayName(ModelProfile? profile)
    {
        if (profile is not null)
        {
            var remark = (profile.Remark ?? "").Trim();
            if (remark.Length > 0) return remark;
            var name = (profile.Name ?? "").Trim();
            if (name.Length > 0) return name;
        }
        return "未命名模型";
    }

    private static string DisplayName(string? modelName)
    {
        var name = (modelName ?? "").Trim();
        return name.Length > 0 ? name : "未命名模型";
    }
}

internal sealed class ProfileListBox : ListBox
{
    public ProfileListBox()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }
}
