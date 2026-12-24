using XplorerCheatEditorWinForms.UI;

namespace XplorerCheatEditorWinForms;

partial class MainForm
{
    private System.ComponentModel.IContainer components = null;

    // Toolbar
    private DividerPanel pnlToolbar;
    private FlowLayoutPanel flowToolbar;
    private Label lblAppTitle;
    private Button btnOpen;
    private Button btnSaveAs;
    private Button btnExportJson;
    private Button btnExportTxt;
    private Button btnTheme;

    // ROM info bar
    private DividerPanel pnlInfo;
    private FlowLayoutPanel flowBlock;
    private Label lblFormat;
    private Label lblRomPath;
    private Label lblCheatBlock;
    private TextBox txtCheatBlockStart;
    private TextBox txtCheatBlockEnd;
    private FieldPanel fldBlockStart;
    private FieldPanel fldBlockEnd;

    // Hardware (NOPS) side panel
    private DividerPanel pnlHardware;
    private TableLayoutPanel tblHardware;
    private TableLayoutPanel tblCom;
    private Label lblConn;
    private Label lblCart;
    private Label lblMc;
    private FlatComboBox cmbComPort;
    private Button btnComRefresh;
    private Button btnDetectSize;
    private FlatComboBox cmbRomSize;
    private Button btnManualDump;
    private Button btnFlashCartridge;
    private Button btnDumpMemoryCard1;
    private Button btnDumpMemoryCard2;
    private Button btnUploadMemoryCard;
    private Label lblCdx;
    private Button btnCdxRead;
    private Button btnCdxWrite;

    // Game list
    private SplitContainer splitMain;
    private Label lblSearch;
    private FieldPanel fldSearch;
    private TextBox txtSearch;
    private Panel spacerSearch;
    private TreeView tvGames;

    // Editor
    private TableLayoutPanel tblEditor;
    private Label lblGame;
    private FieldPanel fldGame;
    private TextBox txtGameTitle;
    private FlowLayoutPanel flowGameButtons;
    private Button btnAddGame;
    private Button btnRemoveGame;
    private Label lblCheat;
    private FieldPanel fldCheat;
    private TextBox txtCheatName;
    private FlowLayoutPanel flowCheatButtons;
    private Button btnAddCheat;
    private Button btnRemoveCheat;
    private Button btnPasteCodes;
    private ThemedCheckBox chkNoCode;
    private Label lblCodes;
    private DataGridView dgvCodes;
    private DataGridViewTextBoxColumn dataGridViewTextBoxColumn1;
    private DataGridViewTextBoxColumn dataGridViewTextBoxColumn2;

    private StatusStrip statusStrip;
    private ToolStripStatusLabel statusLabel;

    protected override void Dispose(bool disposing)
    {
        if (disposing && (components != null))
        {
            components.Dispose();
        }
        base.Dispose(disposing);
    }

    private static Button MakeButton(string name, string text, int width, string? role = null)
    {
        return new Button
        {
            Name = name,
            Text = text,
            Size = new Size(width, 34),
            Margin = new Padding(0, 0, 8, 0),
            Tag = role,
        };
    }

    private static Button MakeSideButton(string name, string text, string? role = null)
    {
        return new Button
        {
            Name = name,
            Text = text,
            Height = 34,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 0, 0, 6),
            Tag = role,
        };
    }

    private static Label MakeHeader(string name, string text, int topMargin)
    {
        return new Label
        {
            Name = name,
            Text = text,
            AutoSize = true,
            Margin = new Padding(0, topMargin, 0, 6),
            Tag = "header",
        };
    }

    private void InitializeComponent()
    {
        SuspendLayout();
        Font = new Font("Segoe UI", 9.75F);

        // ---------- Toolbar ----------
        btnOpen = MakeButton("btnOpen", "Open ROM…", 120, "primary");
        btnOpen.Click += btnOpen_Click;
        btnSaveAs = MakeButton("btnSaveAs", "Save ROM As…", 130);
        btnSaveAs.Click += btnSaveAs_Click;
        btnSaveAs.Margin = new Padding(0, 0, 24, 0);
        btnExportJson = MakeButton("btnExportJson", "Export JSON…", 120);
        btnExportJson.Click += btnExportJson_Click;
        btnExportTxt = MakeButton("btnExportTxt", "Export TXT…", 120);
        btnExportTxt.Click += btnExportTxt_Click;

        lblAppTitle = new Label
        {
            Name = "lblAppTitle",
            Text = "PS1 Cheat ROM Editor",
            AutoSize = true,
            Margin = new Padding(0, 6, 28, 0),
            Tag = "title",
        };

        flowToolbar = new FlowLayoutPanel
        {
            Name = "flowToolbar",
            Dock = DockStyle.Fill,
            WrapContents = false,
        };
        flowToolbar.Controls.AddRange(new Control[] { lblAppTitle, btnOpen, btnSaveAs, btnExportJson, btnExportTxt });

        btnTheme = new Button
        {
            Name = "btnTheme",
            Text = "Light mode",
            Dock = DockStyle.Right,
            Width = 120,
        };
        btnTheme.Click += btnTheme_Click;

        pnlToolbar = new DividerPanel
        {
            Name = "pnlToolbar",
            Dock = DockStyle.Top,
            Height = 56,
            Padding = new Padding(16, 11, 16, 11),
            Tag = "surface",
        };
        pnlToolbar.Controls.Add(flowToolbar);
        pnlToolbar.Controls.Add(btnTheme);

        // ---------- ROM info bar ----------
        lblRomPath = new Label
        {
            Name = "lblRomPath",
            Text = "ROM:",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true,
        };
        lblFormat = new Label { Name = "lblFormat", Text = "Format:", Visible = false };

        lblCheatBlock = new Label
        {
            Name = "lblCheatBlock",
            Text = "Cheat block:",
            AutoSize = true,
            Margin = new Padding(0, 7, 10, 0),
            Tag = "muted",
        };
        txtCheatBlockStart = new TextBox { Name = "txtCheatBlockStart", Dock = DockStyle.Fill };
        txtCheatBlockStart.TextChanged += txtCheatBlockStart_TextChanged;
        txtCheatBlockStart.KeyDown += txtCheatBlockStart_KeyDown;
        txtCheatBlockEnd = new TextBox { Name = "txtCheatBlockEnd", Dock = DockStyle.Fill, ReadOnly = true, TabStop = false };
        fldBlockStart = new FieldPanel { Name = "fldBlockStart", Size = new Size(90, 30), Margin = new Padding(0, 0, 6, 0), Padding = new Padding(8, 5, 8, 4) };
        fldBlockStart.Controls.Add(txtCheatBlockStart);
        fldBlockEnd = new FieldPanel { Name = "fldBlockEnd", Size = new Size(90, 30), Margin = new Padding(0), Padding = new Padding(8, 5, 8, 4) };
        fldBlockEnd.Controls.Add(txtCheatBlockEnd);

        flowBlock = new FlowLayoutPanel
        {
            Name = "flowBlock",
            Dock = DockStyle.Right,
            // Hidden: the cheat block range is technical detail (it stays available in code).
            Visible = false,
            AutoSize = true,
            WrapContents = false,
        };
        flowBlock.Controls.AddRange(new Control[] { lblCheatBlock, fldBlockStart, fldBlockEnd });

        pnlInfo = new DividerPanel
        {
            Name = "pnlInfo",
            Dock = DockStyle.Top,
            Height = 44,
            Padding = new Padding(16, 6, 16, 7),
            Tag = "window",
        };
        pnlInfo.Controls.Add(lblRomPath);
        pnlInfo.Controls.Add(flowBlock);
        pnlInfo.Controls.Add(lblFormat);

        // ---------- Hardware side panel ----------
        lblConn = MakeHeader("lblConn", "CONNECTION", 0);
        cmbComPort = new FlatComboBox
        {
            Name = "cmbComPort",
            DropDownStyle = ComboBoxStyle.DropDownList,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 4, 6, 0),
        };
        btnComRefresh = MakeSideButton("btnComRefresh", "Refresh");
        btnComRefresh.Margin = new Padding(0);
        btnComRefresh.Click += btnComRefresh_Click;

        tblCom = new TableLayoutPanel
        {
            Name = "tblCom",
            ColumnCount = 2,
            RowCount = 1,
            AutoSize = true,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 0, 0, 6),
        };
        tblCom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58F));
        tblCom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));
        tblCom.Controls.Add(cmbComPort, 0, 0);
        tblCom.Controls.Add(btnComRefresh, 1, 0);

        lblCart = MakeHeader("lblCart", "CARTRIDGE", 14);
        btnDetectSize = MakeSideButton("btnDetectSize", "Detect Cartridge", "primary");
        btnDetectSize.Click += btnDetectSize_Click;
        cmbRomSize = new FlatComboBox
        {
            Name = "cmbRomSize",
            DropDownStyle = ComboBoxStyle.DropDownList,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 0, 0, 6),
        };
        btnManualDump = MakeSideButton("btnManualDump", "Manual Dump");
        btnManualDump.Click += btnManualDump_Click;
        btnFlashCartridge = MakeSideButton("btnFlashCartridge", "Flash Cartridge");
        btnFlashCartridge.Click += btnFlashCartridge_Click;

        lblMc = MakeHeader("lblMc", "MEMORY CARD", 14);
        btnDumpMemoryCard1 = MakeSideButton("btnDumpMemoryCard1", "Dump MC Slot 1");
        btnDumpMemoryCard1.Click += btnDumpMemoryCard1_Click;
        btnDumpMemoryCard2 = MakeSideButton("btnDumpMemoryCard2", "Dump MC Slot 2");
        btnDumpMemoryCard2.Click += btnDumpMemoryCard2_Click;
        btnUploadMemoryCard = MakeSideButton("btnUploadMemoryCard", "Upload Memory Card");
        btnUploadMemoryCard.Click += btnUploadMemoryCard_Click;

        lblCdx = MakeHeader("lblCdx", "GAMESHARK CDX CARD", 14);
        btnCdxRead = MakeSideButton("btnCdxRead", "Read CDX Card");
        btnCdxRead.Click += btnCdxRead_Click;
        btnCdxWrite = MakeSideButton("btnCdxWrite", "Write to CDX Card");
        btnCdxWrite.Click += btnCdxWrite_Click;

        tblHardware = new TableLayoutPanel
        {
            Name = "tblHardware",
            Dock = DockStyle.Fill,
            ColumnCount = 1,
        };
        tblHardware.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        Control[] side =
        {
            lblConn, tblCom, lblCart, btnDetectSize, cmbRomSize, btnManualDump, btnFlashCartridge,
            lblMc, btnDumpMemoryCard1, btnDumpMemoryCard2, btnUploadMemoryCard,
            lblCdx, btnCdxRead, btnCdxWrite,
        };
        tblHardware.RowCount = side.Length + 1;
        for (int i = 0; i < side.Length; i++)
        {
            tblHardware.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblHardware.Controls.Add(side[i], 0, i);
        }
        tblHardware.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        pnlHardware = new DividerPanel
        {
            Name = "pnlHardware",
            Dock = DockStyle.Right,
            Width = 250,
            Padding = new Padding(18, 16, 16, 12),
            LineAtLeft = true,
            Tag = "surface",
        };
        pnlHardware.Controls.Add(tblHardware);

        // ---------- Game list (left) ----------
        tvGames = new TreeView
        {
            Name = "tvGames",
            Dock = DockStyle.Fill,
            HideSelection = false,
            FullRowSelect = true,
            ShowLines = false,
            ItemHeight = 24,
        };
        tvGames.AfterSelect += tvGames_AfterSelect;

        txtSearch = new TextBox
        {
            Name = "txtSearch",
            Dock = DockStyle.Fill,
            PlaceholderText = "Search games and cheats…",
        };
        txtSearch.TextChanged += txtSearch_TextChanged;
        fldSearch = new FieldPanel { Name = "fldSearch", Dock = DockStyle.Top, Height = 34 };
        fldSearch.Controls.Add(txtSearch);

        spacerSearch = new Panel { Name = "spacerSearch", Dock = DockStyle.Top, Height = 6 };

        lblSearch = new Label
        {
            Name = "lblSearch",
            Text = "GAMES",
            Dock = DockStyle.Top,
            Height = 24,
            Tag = "header",
        };
        lblSearch.Click += lblSearch_Click;

        // ---------- Editor (right) ----------
        lblGame = MakeHeader("lblGame", "GAME", 0);
        txtGameTitle = new TextBox { Name = "txtGameTitle", Dock = DockStyle.Fill };
        txtGameTitle.TextChanged += txtGameTitle_TextChanged;
        fldGame = new FieldPanel
        {
            Name = "fldGame",
            Height = 34,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 0, 0, 8),
        };
        fldGame.Controls.Add(txtGameTitle);

        btnAddGame = MakeButton("btnAddGame", "Add Game", 120);
        btnAddGame.Click += btnAddGame_Click;
        btnRemoveGame = MakeButton("btnRemoveGame", "Remove Game", 130, "danger");
        btnRemoveGame.Click += btnRemoveGame_Click;
        flowGameButtons = new FlowLayoutPanel
        {
            Name = "flowGameButtons",
            AutoSize = true,
            WrapContents = false,
            Margin = new Padding(0),
        };
        flowGameButtons.Controls.AddRange(new Control[] { btnAddGame, btnRemoveGame });

        lblCheat = MakeHeader("lblCheat", "CHEAT", 20);
        txtCheatName = new TextBox { Name = "txtCheatName", Dock = DockStyle.Fill };
        txtCheatName.TextChanged += txtCheatName_TextChanged;
        fldCheat = new FieldPanel
        {
            Name = "fldCheat",
            Height = 34,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 0, 0, 8),
        };
        fldCheat.Controls.Add(txtCheatName);

        btnAddCheat = MakeButton("btnAddCheat", "Add Cheat", 120);
        btnAddCheat.Click += btnAddCheat_Click;
        btnRemoveCheat = MakeButton("btnRemoveCheat", "Remove Cheat", 130, "danger");
        btnRemoveCheat.Click += btnRemoveCheat_Click;
        btnPasteCodes = MakeButton("btnPasteCodes", "Paste Codes…", 130);
        btnPasteCodes.Click += btnPasteCodes_Click;
        chkNoCode = new ThemedCheckBox
        {
            Name = "chkNoCode",
            Text = "Note only (no codes)",
            AutoSize = true,
            Margin = new Padding(8, 7, 0, 0),
        };
        chkNoCode.CheckedChanged += chkNoCode_CheckedChanged;
        flowCheatButtons = new FlowLayoutPanel
        {
            Name = "flowCheatButtons",
            AutoSize = true,
            WrapContents = false,
            Margin = new Padding(0),
        };
        flowCheatButtons.Controls.AddRange(new Control[] { btnAddCheat, btnRemoveCheat, btnPasteCodes, chkNoCode });

        lblCodes = MakeHeader("lblCodes", "CODES", 20);

        dataGridViewTextBoxColumn1 = new DataGridViewTextBoxColumn
        {
            Name = "dataGridViewTextBoxColumn1",
            HeaderText = "ADDRESS",
            MaxInputLength = 8,
        };
        dataGridViewTextBoxColumn2 = new DataGridViewTextBoxColumn
        {
            Name = "dataGridViewTextBoxColumn2",
            HeaderText = "VALUE",
            MaxInputLength = 4,
        };
        dgvCodes = new DataGridView
        {
            Name = "dgvCodes",
            Dock = DockStyle.Fill,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersVisible = false,
            Margin = new Padding(0),
        };
        ((System.ComponentModel.ISupportInitialize)dgvCodes).BeginInit();
        dgvCodes.Columns.AddRange(new DataGridViewColumn[] { dataGridViewTextBoxColumn1, dataGridViewTextBoxColumn2 });
        dgvCodes.CellEndEdit += dgvCodes_CellEndEdit;
        dgvCodes.RowsRemoved += dgvCodes_RowsRemoved;
        ((System.ComponentModel.ISupportInitialize)dgvCodes).EndInit();

        tblEditor = new TableLayoutPanel
        {
            Name = "tblEditor",
            Dock = DockStyle.Fill,
            ColumnCount = 1,
        };
        tblEditor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        Control[] editor = { lblGame, fldGame, flowGameButtons, lblCheat, fldCheat, flowCheatButtons, lblCodes, dgvCodes };
        tblEditor.RowCount = editor.Length;
        for (int i = 0; i < editor.Length; i++)
        {
            tblEditor.RowStyles.Add(i == editor.Length - 1 ? new RowStyle(SizeType.Percent, 100F) : new RowStyle(SizeType.AutoSize));
            tblEditor.Controls.Add(editor[i], 0, i);
        }

        // ---------- Split container ----------
        splitMain = new SplitContainer
        {
            Name = "splitMain",
            Dock = DockStyle.Fill,
            FixedPanel = FixedPanel.Panel1,
            SplitterWidth = 1,
        };
        ((System.ComponentModel.ISupportInitialize)splitMain).BeginInit();
        splitMain.Panel1.Tag = "surface";
        splitMain.Panel1.Padding = new Padding(14, 14, 6, 8);
        // Docking runs from the last added control to the first: header, search, spacer, then the tree fills.
        splitMain.Panel1.Controls.Add(tvGames);
        splitMain.Panel1.Controls.Add(spacerSearch);
        splitMain.Panel1.Controls.Add(fldSearch);
        splitMain.Panel1.Controls.Add(lblSearch);
        splitMain.Panel2.Tag = "window";
        splitMain.Panel2.Padding = new Padding(22, 16, 22, 14);
        splitMain.Panel2.Controls.Add(tblEditor);
        ((System.ComponentModel.ISupportInitialize)splitMain).EndInit();

        // ---------- Status bar ----------
        statusLabel = new ToolStripStatusLabel { Name = "statusLabel", Text = "Ready." };
        statusStrip = new StatusStrip
        {
            Name = "statusStrip",
            SizingGrip = false,
            Padding = new Padding(12, 3, 12, 3),
        };
        statusStrip.Items.Add(statusLabel);

        // ---------- Form ----------
        ClientSize = new Size(1200, 780);
        Controls.Add(splitMain);
        Controls.Add(pnlHardware);
        Controls.Add(pnlInfo);
        Controls.Add(pnlToolbar);
        Controls.Add(statusStrip);
        Name = "MainForm";
        StartPosition = FormStartPosition.CenterScreen;
        Text = "PS1 Cheat ROM Editor (Experimental)";
        Load += MainForm_Load;
        splitMain.SplitterDistance = 330;
        ResumeLayout(false);
        PerformLayout();
    }
}
