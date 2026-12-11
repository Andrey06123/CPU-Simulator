using CpuSimulator.Core;

namespace CpuSimulator.UI;

/// <summary>
/// Main window. Builds the whole UI in code (no designer files) and connects it to the
/// simulation core: the <see cref="Cpu"/> raises events that feed the event log, and after
/// every step the panels are refreshed from <see cref="Cpu.State"/> and <see cref="Cpu.History"/>.
/// </summary>
/// <remarks>
/// Layout (all resizable via SplitContainers): toolbar on top; editor on the left; datapath over
/// the pipeline diagram in the center; Registers / Memory / Cache / ALU / Stats tabs on the right;
/// event log at the bottom; status bar below.
/// </remarks>
public sealed class MainForm : Form
{
    private static readonly int[] SpeedIntervals = { 900, 650, 450, 320, 220, 140, 90, 50, 25, 15 };
    private static readonly int[] SpeedCycles = { 1, 1, 1, 1, 1, 1, 1, 1, 2, 8 };

    private readonly CodeEditor _editor = new() { Dock = DockStyle.Fill };
    private readonly DatapathView _datapath = new() { Dock = DockStyle.Fill };
    private readonly PipelineDiagramView _diagram = new() { Dock = DockStyle.Fill };
    private readonly DarkTabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly RegisterPanel _registers = new() { Dock = DockStyle.Fill };
    private readonly MemoryPanel _memory = new() { Dock = DockStyle.Fill };
    private readonly CachePanel _cachePanel = new() { Dock = DockStyle.Fill };
    private readonly AluView _alu = new() { Dock = DockStyle.Fill };
    private readonly StatsView _stats = new() { Dock = DockStyle.Fill };
    private readonly EventLogView _log = new() { Dock = DockStyle.Fill };

    private readonly MenuStrip _menu = new();
    private readonly ToolStrip _toolbar = new();
    private readonly StatusStrip _status = new();
    private readonly ToolStripButton _runButton = new("▶  Run") { ToolTipText = "Run / pause (F5)" };
    private readonly ToolStripButton _stepButton = new("⇥  Step") { ToolTipText = "Execute one clock cycle (F10)" };
    private readonly ToolStripButton _backButton = new("⇤  Back") { ToolTipText = "Step back one cycle (Shift+F10)" };
    private readonly ToolStripButton _resetButton = new("↺  Reset") { ToolTipText = "Reset the CPU and reload the program (Ctrl+R)" };
    private readonly TrackBar _speed = new() { Minimum = 1, Maximum = 10, Value = 5, TickStyle = TickStyle.None, AutoSize = false, Width = 110, Height = 26 };
    private readonly ToolStripLabel _cycleLabel = new("Cycle 0") { Tag = "accent", Font = AppFonts.CodeBold };
    private readonly ToolStripLabel _cpiLabel = new("CPI —") { Tag = "secondary", Font = AppFonts.CodeBold };
    private readonly ToolStripComboBox _forwardCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 130 };
    private readonly ToolStripComboBox _branchCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 150 };
    private readonly ToolStripButton _portButton = new("1-port mem") { CheckOnClick = true, ToolTipText = "Single shared memory port: a LW/SW in MEM blocks instruction fetch (structural hazard)" };
    private readonly ToolStripComboBox _exampleCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 190, ToolTipText = "Load a built-in example program" };
    private readonly ToolStripButton _themeButton = new("☀  Light") { Alignment = ToolStripItemAlignment.Right, ToolTipText = "Toggle dark / light theme" };
    private readonly ToolStripStatusLabel _statusState = new("Ready");
    private readonly ToolStripStatusLabel _statusPc = new("PC 0x0000");
    private readonly ToolStripStatusLabel _statusCycle = new("Cycle 0");
    private readonly ToolStripStatusLabel _statusMode = new(string.Empty);
    private readonly ToolStripStatusLabel _statusCache = new("Cache —");
    private readonly ToolStripMenuItem _reportWhenDone = new("Show report when the program finishes") { Checked = true, CheckOnClick = true };

    private readonly SectionHeader _editorHeader = new("Editor");
    private readonly SectionHeader _datapathHeader = new("Datapath");
    private readonly SectionHeader _diagramHeader = new("Pipeline diagram") { Detail = "S = stall · ✕ = flushed · violet arrows = forwarding · hover cells for details" };
    private readonly SectionHeader _logHeader = new("Event log");

    private readonly SplitContainer _rootSplit = new() { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, FixedPanel = FixedPanel.Panel2, SplitterWidth = 4 };
    private readonly SplitContainer _workSplit = new() { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, FixedPanel = FixedPanel.Panel1, SplitterWidth = 4 };
    private readonly SplitContainer _centerRightSplit = new() { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, FixedPanel = FixedPanel.Panel2, SplitterWidth = 4 };
    private readonly SplitContainer _centerSplit = new() { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 4 };

    private readonly System.Windows.Forms.Timer _runTimer = new();
    private Cpu _cpu;
    private CpuOptions _options = new();
    private AssembledProgram? _program;
    private bool _programDirty = true;
    private bool _running;
    private bool _skipBreakpointOnce;
    private bool _textModified;
    private string _documentName = "Untitled";
    private string? _currentFile;

    public MainForm()
    {
        Text = "CPU//SIM";
        Size = new Size(1680, 1000);
        MinimumSize = new Size(1200, 760);
        StartPosition = FormStartPosition.CenterScreen;
        WindowState = FormWindowState.Maximized;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        Font = AppFonts.Ui;
        DoubleBuffered = true;

        _cpu = new Cpu(_options);
        HookCpu(_cpu);

        BuildMenu();
        BuildToolbar();
        BuildStatusBar();
        BuildLayout();
        WireEvents();

        foreach (var ex in ExamplePrograms.All) _exampleCombo.Items.Add(ex);
        LoadExample(ExamplePrograms.All[0]);
    }

    // =================================================================== Layout

    private void BuildMenu()
    {
        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.Add(MenuItem("&New", Keys.Control | Keys.N, (_, _) => NewDocument()));
        file.DropDownItems.Add(MenuItem("&Open…", Keys.Control | Keys.O, (_, _) => OpenFile()));
        file.DropDownItems.Add(MenuItem("&Save", Keys.Control | Keys.S, (_, _) => SaveFile(false)));
        file.DropDownItems.Add(MenuItem("Save &As…", Keys.Control | Keys.Shift | Keys.S, (_, _) => SaveFile(true)));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(MenuItem("E&xit", Keys.Alt | Keys.F4, (_, _) => Close()));

        var sim = new ToolStripMenuItem("&Simulation");
        sim.DropDownItems.Add(MenuItem("&Run / Pause", Keys.None, (_, _) => ToggleRun(), "F5"));
        sim.DropDownItems.Add(MenuItem("&Step", Keys.None, (_, _) => StepForward(), "F10"));
        sim.DropDownItems.Add(MenuItem("Step &Back", Keys.None, (_, _) => StepBack(), "Shift+F10"));
        sim.DropDownItems.Add(MenuItem("R&eset", Keys.None, (_, _) => ResetCpu(), "Ctrl+R"));
        sim.DropDownItems.Add(MenuItem("Run to &End", Keys.Control | Keys.F5, (_, _) => RunToEnd()));
        sim.DropDownItems.Add(new ToolStripSeparator());
        sim.DropDownItems.Add(MenuItem("&Clear Breakpoints", Keys.None, (_, _) => _editor.ClearBreakpoints()));
        sim.DropDownItems.Add(_reportWhenDone);
        sim.DropDownItems.Add(MenuItem("Statistics &Report…", Keys.Control | Keys.T, (_, _) => ShowReport()));

        var examples = new ToolStripMenuItem("E&xamples");
        foreach (var ex in ExamplePrograms.All)
        {
            var item = new ToolStripMenuItem(ex.Name) { ToolTipText = ex.Description };
            item.Click += (_, _) => TryLoadExample(ex);
            examples.DropDownItems.Add(item);
        }

        var view = new ToolStripMenuItem("&View");
        view.DropDownItems.Add(MenuItem("Toggle &Theme", Keys.Control | Keys.Shift | Keys.T, (_, _) => ToggleTheme()));
        view.DropDownItems.Add(MenuItem("Clear &Log", Keys.None, (_, _) => _log.Clear()));

        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add(MenuItem("Instruction Set &Reference", Keys.F1, (_, _) =>
        {
            using var dlg = new InfoDialog("Instruction set reference", InfoDialog.InstructionSetReference(), new Size(860, 680));
            dlg.ShowDialog(this);
        }));
        help.DropDownItems.Add(MenuItem("&About CPU//SIM", Keys.None, (_, _) =>
        {
            using var dlg = new InfoDialog("About CPU//SIM",
                "CPU//SIM — an interactive 5-stage pipelined RISC CPU simulator.\n\n" +
                "• 32-bit MIPS-like ISA, 16 registers, Z/N/C/V flags\n" +
                "• IF → ID → EX → MEM → WB pipeline with hazard detection and forwarding\n" +
                "• Branch policies: stall, predict not-taken, predict taken\n" +
                "• Configurable L1 data cache (size, block, associativity, LRU/FIFO/Random, write policies)\n" +
                "• Step forward and backward, breakpoints, statistics and configuration comparison\n\n" +
                "Built with C# / Windows Forms on .NET 8. Editor: RichTextBox with custom highlighting.",
                new Size(620, 400));
            dlg.ShowDialog(this);
        }));

        _menu.Items.AddRange(new ToolStripItem[] { file, sim, examples, view, help });
        _menu.Padding = new Padding(6, 3, 0, 3);
        MainMenuStrip = _menu;
    }

    private static ToolStripMenuItem MenuItem(string text, Keys keys, EventHandler onClick, string? display = null)
    {
        var item = new ToolStripMenuItem(text);
        if (keys != Keys.None) item.ShortcutKeys = keys;
        if (display != null) item.ShortcutKeyDisplayString = display;
        item.Click += onClick;
        return item;
    }

    private void BuildToolbar()
    {
        _toolbar.GripStyle = ToolStripGripStyle.Hidden;
        _toolbar.Padding = new Padding(8, 5, 8, 5);
        _toolbar.ImageScalingSize = new Size(16, 16);
        _toolbar.CanOverflow = true;

        var title = new ToolStripLabel("CPU//SIM") { Font = AppFonts.Title, Tag = "accent", Margin = new Padding(2, 1, 14, 2) };
        _forwardCombo.Items.AddRange(new object[] { "Forwarding ON", "Forwarding OFF" });
        _forwardCombo.SelectedIndex = 0;
        _forwardCombo.ToolTipText = "Forwarding (bypassing) unit";
        _branchCombo.Items.AddRange(new object[] { "Branch: stall", "Predict not-taken", "Predict taken" });
        _branchCombo.SelectedIndex = (int)_options.BranchPolicy;
        _branchCombo.ToolTipText = "How conditional branches are handled (they resolve in EX)";
        _speed.BackColor = ThemeManager.Current.Background;
        var speedHost = new ToolStripControlHost(_speed) { AutoSize = false, Width = 112, Margin = new Padding(0, 2, 6, 0), ToolTipText = "Run speed" };

        _toolbar.Items.AddRange(new ToolStripItem[]
        {
            title,
            _runButton, _stepButton, _backButton, _resetButton,
            new ToolStripSeparator(),
            new ToolStripLabel("Speed") { Tag = "muted" }, speedHost,
            new ToolStripSeparator(),
            _cycleLabel, _cpiLabel,
            new ToolStripSeparator(),
            _forwardCombo, _branchCombo, _portButton,
            new ToolStripSeparator(),
            _exampleCombo,
            _themeButton,
        });
        _cycleLabel.Margin = new Padding(6, 1, 10, 2);
        _cpiLabel.Margin = new Padding(0, 1, 8, 2);
        foreach (var b in new[] { _runButton, _stepButton, _backButton, _resetButton, _portButton, _themeButton })
        {
            b.Padding = new Padding(6, 2, 6, 2);
            b.Font = AppFonts.UiBold;
        }
    }

    private void BuildStatusBar()
    {
        _status.SizingGrip = false;
        _status.Padding = new Padding(8, 2, 8, 2);
        foreach (var l in new[] { _statusState, _statusPc, _statusCycle, _statusMode, _statusCache })
        {
            l.Font = AppFonts.UiSmall;
            l.Margin = new Padding(0, 3, 18, 2);
        }

        _statusState.Tag = "accent";
        _statusPc.Font = AppFonts.CodeSmall;
        _statusCycle.Font = AppFonts.CodeSmall;
        _statusCache.Font = AppFonts.CodeSmall;
        _statusMode.Tag = "muted";
        _statusMode.Spring = true;
        _statusMode.TextAlign = ContentAlignment.MiddleRight;
        _status.Items.AddRange(new ToolStripItem[] { _statusState, _statusPc, _statusCycle, _statusCache, _statusMode });
    }

    private void BuildLayout()
    {
        // Left: editor.
        var editorPanel = new Panel { Dock = DockStyle.Fill };
        editorPanel.Controls.Add(_editor);
        editorPanel.Controls.Add(_editorHeader);

        // Center: datapath above pipeline diagram.
        var datapathPanel = new Panel { Dock = DockStyle.Fill };
        datapathPanel.Controls.Add(_datapath);
        datapathPanel.Controls.Add(_datapathHeader);
        var diagramPanel = new Panel { Dock = DockStyle.Fill };
        diagramPanel.Controls.Add(_diagram);
        diagramPanel.Controls.Add(_diagramHeader);
        _centerSplit.Panel1.Controls.Add(datapathPanel);
        _centerSplit.Panel2.Controls.Add(diagramPanel);

        // Right: tabs.
        AddTab("Registers", _registers);
        AddTab("Memory", _memory);
        AddTab("Cache", _cachePanel);
        AddTab("ALU", _alu);
        var statsPage = AddTab("Stats", _stats);
        var reportBar = new Panel { Dock = DockStyle.Bottom, Height = 50, Padding = new Padding(10, 8, 10, 10) };
        var reportButton = new ModernButton { Text = "Full report…", Accent = true, Dock = DockStyle.Fill };
        reportButton.Click += (_, _) => ShowReport();
        reportBar.Controls.Add(reportButton);
        statsPage.Controls.Add(reportBar);

        _centerRightSplit.Panel1.Controls.Add(_centerSplit);
        _centerRightSplit.Panel2.Controls.Add(_tabs);
        _workSplit.Panel1.Controls.Add(editorPanel);
        _workSplit.Panel2.Controls.Add(_centerRightSplit);

        // Bottom: event log with filters.
        var logPanel = new Panel { Dock = DockStyle.Fill };
        logPanel.Controls.Add(_log);
        logPanel.Controls.Add(_logHeader);
        foreach (var (text, setter) in new (string, Action<bool>)[]
                 {
                     ("Hazards", v => _log.ShowHazards = v),
                     ("Forwarding", v => _log.ShowForwarding = v),
                     ("Cache", v => _log.ShowCache = v),
                 })
        {
            var cb = new CheckBox { Text = text, Checked = true, AutoSize = true, Font = AppFonts.UiSmall, Margin = Padding.Empty };
            cb.CheckedChanged += (_, _) => setter(cb.Checked);
            _logHeader.AddTool(cb);
        }

        var clear = new ModernButton { Text = "Clear", Width = 64, Height = 22, Font = AppFonts.UiSmall, Radius = 5 };
        clear.Click += (_, _) => _log.Clear();
        _logHeader.AddTool(clear);

        _rootSplit.Panel1.Controls.Add(_workSplit);
        _rootSplit.Panel2.Controls.Add(logPanel);

        Controls.Add(_rootSplit);
        Controls.Add(_toolbar);
        Controls.Add(_menu);
        Controls.Add(_status);
    }

    private TabPage AddTab(string title, Control content)
    {
        var page = new TabPage(title) { Padding = new Padding(0) };
        page.Controls.Add(content);
        _tabs.TabPages.Add(page);
        return page;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ThemeManager.Apply(this);
        UpdateThemeButton();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        float s = DeviceDpi / 96f;
        int width = ClientSize.Width;
        SafeSplit(_rootSplit, _rootSplit.Height - (int)(165 * s), 260, 80);
        SafeSplit(_workSplit, Math.Max((int)(300 * s), (int)(width * 0.22)), 240, 500);
        SafeSplit(_centerRightSplit, _centerRightSplit.Width - Math.Max((int)(390 * s), (int)(width * 0.25)), 420, 320);
        SafeSplit(_centerSplit, (int)(_centerSplit.Height * 0.55), 180, 140);
        _editor.Highlight();
        RefreshUi(null, animate: false, flash: false);
        _editor.Focus();
    }

    private static void SafeSplit(SplitContainer split, int distance, int min1, int min2)
    {
        try
        {
            int size = split.Orientation == Orientation.Vertical ? split.Width : split.Height;
            split.SplitterDistance = Math.Clamp(distance, 30, Math.Max(30, size - 30 - split.SplitterWidth));
            split.Panel1MinSize = Math.Min(min1, split.SplitterDistance);
            split.Panel2MinSize = Math.Min(min2, Math.Max(25, size - split.SplitterDistance - split.SplitterWidth));
        }
        catch (InvalidOperationException)
        {
            // The window is too small for the preferred layout; keep the defaults.
        }
    }

    // =================================================================== Wiring

    private void WireEvents()
    {
        _runButton.Click += (_, _) => ToggleRun();
        _stepButton.Click += (_, _) => StepForward();
        _backButton.Click += (_, _) => StepBack();
        _resetButton.Click += (_, _) => ResetCpu();
        _themeButton.Click += (_, _) => ToggleTheme();
        _speed.ValueChanged += (_, _) => ApplySpeed();
        _forwardCombo.SelectedIndexChanged += (_, _) => ChangeOptions(_options.With(forwarding: _forwardCombo.SelectedIndex == 0));
        _branchCombo.SelectedIndexChanged += (_, _) => ChangeOptions(_options.With(policy: (BranchPolicy)_branchCombo.SelectedIndex));
        _portButton.CheckedChanged += (_, _) => ChangeOptions(_options.With(singlePort: _portButton.Checked));
        _exampleCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_exampleCombo.SelectedItem is ExampleProgram ex && ex.Name != _documentName) TryLoadExample(ex);
        };
        _cachePanel.ConfigApplied += (_, config) => ChangeOptions(_options.With(cache: config));

        _editor.CodeChanged += (_, _) =>
        {
            _textModified = true;
            Assemble();
            UpdateTitle();
        };
        _editor.TooltipProvider = EditorTooltip;
        _diagram.InstructionClicked += (_, instr) =>
        {
            if (instr.SourceLine >= 0) _editor.GoToLine(instr.SourceLine, select: true);
        };

        _runTimer.Tick += (_, _) => RunTick();
        ApplySpeed();
        ThemeManager.ThemeChanged += (_, _) =>
        {
            UpdateThemeButton();
            RefreshUi(_cpu.History.LastOrDefault(), animate: false, flash: false);
        };
    }

    private void HookCpu(Cpu cpu)
    {
        cpu.HazardDetected += (_, e) =>
        {
            var h = e.Hazard;
            var kind = h.Resolution == HazardResolution.Forward ? LogKind.Forward
                : h.Kind == HazardKind.Control ? LogKind.Control
                : h.Kind == HazardKind.Structural ? LogKind.Structural
                : LogKind.Hazard;
            _log.Log(h.Cycle, kind, h.Message);
        };
        cpu.CacheAccessed += (_, e) => _log.Log(e.Access.Cycle, e.Access.Hit ? LogKind.CacheHit : LogKind.CacheMiss, e.Access.Description);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.F5:
                ToggleRun();
                return true;
            case Keys.F10:
                StepForward();
                return true;
            case Keys.Shift | Keys.F10:
                StepBack();
                return true;
            case Keys.Control | Keys.R:
                ResetCpu();
                return true;
            case Keys.Control | Keys.E:
            case Keys.Control | Keys.J:
            case Keys.Control | Keys.L:
                return true; // RichTextBox paragraph-alignment shortcuts would garble the editor.
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _runTimer.Stop();
        if (!ConfirmDiscard()) e.Cancel = true;
        base.OnFormClosing(e);
    }

    // =================================================================== Program management

    private void Assemble()
    {
        _program = Assembler.Assemble(_editor.Code);
        _programDirty = true;
        string ok = $"Assembled: {_program.Instructions.Count} instructions, {_program.DataSize} bytes of data";
        _editor.SetProblems(_program.Errors, ok);
        _statusState.Text = _program.Success ? "Modified — next step reloads" : $"{_program.Errors.Count} assembly error(s)";
    }

    /// <summary>Makes sure the CPU runs the current editor contents. Returns false on assembly errors.</summary>
    private bool EnsureLoaded()
    {
        if (!_programDirty && _cpu.Program != null) return true;
        _program = Assembler.Assemble(_editor.Code);
        _editor.SetProblems(_program.Errors, $"Assembled: {_program.Instructions.Count} instructions, {_program.DataSize} bytes of data");
        if (!_program.Success)
        {
            _log.Log(-1, LogKind.Error, $"Cannot run: {_program.Errors.Count} assembly error(s). First: {_program.Errors[0]}");
            _statusState.Text = "Assembly errors";
            Pause();
            return false;
        }

        _cpu.Load(_program);
        _programDirty = false;
        _log.Log(-1, LogKind.Info, $"Program loaded: {_program.Instructions.Count} instructions, {_program.DataSize} bytes of data · {_options.Describe()} · cache {_options.Cache.Describe()}");
        RefreshUi(null, animate: false, flash: false);
        return true;
    }

    private void LoadExample(ExampleProgram ex)
    {
        Pause();
        _editor.Code = ex.Source.Replace("\r\n", "\n");
        _documentName = ex.Name;
        _currentFile = null;
        _textModified = false;
        _exampleCombo.SelectedItem = ex;
        Assemble();
        _log.Log(-1, LogKind.Info, $"Example \"{ex.Name}\": {ex.Description}");
        EnsureLoaded();
        UpdateTitle();
    }

    private void TryLoadExample(ExampleProgram ex)
    {
        if (!ConfirmDiscard())
        {
            _exampleCombo.SelectedItem = ExamplePrograms.All.FirstOrDefault(e => e.Name == _documentName);
            return;
        }

        LoadExample(ex);
    }

    private bool ConfirmDiscard()
    {
        if (!_textModified) return true;
        var answer = MessageBox.Show(this, $"Discard the changes to \"{_documentName}\"?", "Unsaved changes",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        return answer == DialogResult.Yes;
    }

    private void NewDocument()
    {
        if (!ConfirmDiscard()) return;
        Pause();
        _editor.Code = "# New program\n.data\nvalue:  .word 0\n\n.text\n        ADDI R1, R0, 42\n        SW   R1, value(R0)\n        HALT\n";
        _documentName = "Untitled";
        _currentFile = null;
        _textModified = false;
        _exampleCombo.SelectedIndex = -1;
        Assemble();
        EnsureLoaded();
        UpdateTitle();
    }

    private void OpenFile()
    {
        if (!ConfirmDiscard()) return;
        using var dlg = new OpenFileDialog { Filter = "Assembly files (*.asm;*.s)|*.asm;*.s|All files (*.*)|*.*", Title = "Open assembly program" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            Pause();
            _editor.Code = File.ReadAllText(dlg.FileName);
            _currentFile = dlg.FileName;
            _documentName = Path.GetFileName(dlg.FileName);
            _textModified = false;
            _exampleCombo.SelectedIndex = -1;
            Assemble();
            EnsureLoaded();
            _log.Log(-1, LogKind.Info, $"Opened {dlg.FileName}");
            UpdateTitle();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "Cannot open file", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SaveFile(bool saveAs)
    {
        string? path = _currentFile;
        if (saveAs || path is null)
        {
            using var dlg = new SaveFileDialog
            {
                Filter = "Assembly files (*.asm)|*.asm|All files (*.*)|*.*",
                Title = "Save assembly program",
                FileName = Path.ChangeExtension(_documentName.Replace(' ', '_').ToLowerInvariant(), ".asm"),
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            path = dlg.FileName;
        }

        try
        {
            File.WriteAllText(path, _editor.Code.Replace("\n", Environment.NewLine));
            _currentFile = path;
            _documentName = Path.GetFileName(path);
            _textModified = false;
            _log.Log(-1, LogKind.Success, $"Saved {path}");
            UpdateTitle();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "Cannot save file", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void UpdateTitle() => Text = $"CPU//SIM — {_documentName}{(_textModified ? " •" : string.Empty)}";

    // =================================================================== Simulation control

    private void ChangeOptions(CpuOptions options)
    {
        Pause();
        _options = options;
        _cpu.Configure(options);
        _cachePanel.SetConfig(options.Cache);
        _log.Log(-1, LogKind.Info, $"Configuration: {options.Describe()} · cache {options.Cache.Describe()} — CPU reset");
        RefreshUi(null, animate: false, flash: false);
    }

    private void ToggleRun()
    {
        if (_running)
        {
            Pause();
            return;
        }

        if (!EnsureLoaded()) return;
        if (_cpu.IsHalted)
        {
            _cpu.Reset();
            _log.Log(-1, LogKind.Info, "Restarting from cycle 0");
        }

        _running = true;
        _skipBreakpointOnce = true;
        _runTimer.Start();
        UpdateRunState();
    }

    private void Pause()
    {
        if (!_running) return;
        _running = false;
        _runTimer.Stop();
        UpdateRunState();
    }

    private void ApplySpeed()
    {
        int i = _speed.Value - 1;
        _runTimer.Interval = SpeedIntervals[i];
        _datapath.AnimationMilliseconds = Math.Min(600, (int)(SpeedIntervals[i] * 0.85));
    }

    private void StepForward()
    {
        Pause();
        if (!EnsureLoaded()) return;
        var record = StepOnce();
        if (record != null) RefreshUi(record, animate: true, flash: true);
    }

    private void StepBack()
    {
        Pause();
        if (_programDirty)
        {
            _log.Log(-1, LogKind.Info, "The program was edited; reset to load it before stepping.");
            return;
        }

        if (!_cpu.StepBack())
        {
            _log.Log(-1, LogKind.Info, "Nothing to step back to.");
            return;
        }

        _log.Log(_cpu.State.Cycle, LogKind.Info, $"⟲ Stepped back to cycle {_cpu.State.Cycle}");
        RefreshUi(_cpu.History.LastOrDefault(), animate: false, flash: false);
    }

    private void ResetCpu()
    {
        Pause();
        if (_programDirty)
        {
            EnsureLoaded();
            return;
        }

        _cpu.Reset();
        _log.Log(-1, LogKind.Info, "Reset to cycle 0");
        RefreshUi(null, animate: false, flash: false);
    }

    private void RunToEnd()
    {
        Pause();
        if (!EnsureLoaded()) return;
        _log.BeginBatch();
        CycleRecord? last = null;
        try
        {
            while (!_cpu.IsHalted)
            {
                var r = StepOnce(suppressReport: true);
                if (r is null) break;
                last = r;
            }
        }
        finally
        {
            _log.EndBatch();
        }

        RefreshUi(last, animate: false, flash: true);
        if (_cpu.IsHalted && _reportWhenDone.Checked) ShowReport();
    }

    private void RunTick()
    {
        int cycles = SpeedCycles[_speed.Value - 1];
        CycleRecord? last = null;
        _log.BeginBatch();
        try
        {
            for (int i = 0; i < cycles && _running; i++)
            {
                var record = StepOnce();
                if (record is null) break;
                last = record;
                if (!_skipBreakpointOnce && HitsBreakpoint(record, out int line))
                {
                    Pause();
                    _log.Log(record.Cycle, LogKind.Info, $"● Breakpoint: line {line + 1} fetched");
                    _editor.GoToLine(line, select: false);
                    break;
                }

                _skipBreakpointOnce = false;
            }
        }
        finally
        {
            _log.EndBatch();
        }

        if (last != null) RefreshUi(last, animate: cycles == 1, flash: true);
        if (_running && _cpu.IsHalted) Pause();
    }

    private bool HitsBreakpoint(CycleRecord record, out int line)
    {
        line = -1;
        var fetch = record[PipelineStage.IF];
        if (fetch.Instruction is null || fetch.Stalled || fetch.Flushed) return false;
        line = fetch.Instruction.SourceLine;
        return _editor.Breakpoints.Contains(line);
    }

    /// <summary>Executes one cycle and handles the end of the program.</summary>
    private CycleRecord? StepOnce(bool suppressReport = false)
    {
        if (_cpu.IsHalted)
        {
            _log.Log(_cpu.State.Cycle, LogKind.Info, "The program has finished. Press Reset (Ctrl+R) or Run (F5) to start again.");
            Pause();
            return null;
        }

        var record = _cpu.Step();
        if (_cpu.IsHalted) OnProgramFinished(suppressReport);
        return record;
    }

    private void OnProgramFinished(bool suppressReport)
    {
        bool wasRunning = _running;
        Pause();
        var s = _cpu.State;
        if (s.Error != null)
        {
            _log.Log(s.Cycle, LogKind.Error, "✖ " + s.Error);
            _statusState.Text = "Stopped with an error";
            RefreshUi(_cpu.History.LastOrDefault(), animate: false, flash: true);
            return;
        }

        int dirty = s.Cache.Config.WritePolicy == WritePolicy.WriteBack
            ? Enumerable.Range(0, s.Cache.Config.SetCount).Sum(i => s.Cache.GetSet(i).Count(l => l.Valid && l.Dirty))
            : 0;
        _log.Log(s.Cycle, LogKind.Success,
            $"✔ {s.HaltReason}: {s.Stats.InstructionsRetired} instructions in {s.Stats.Cycles} cycles, CPI {s.Stats.Cpi:F2}, " +
            $"{s.Stats.TotalStallCycles} stall cycles, cache hit rate {(s.Cache.Accesses == 0 ? "—" : s.Cache.HitRate.ToString("P1"))}" +
            (dirty > 0 ? $" · {dirty} dirty cache line(s) not yet written back to memory" : string.Empty));
        if (wasRunning && !suppressReport && _reportWhenDone.Checked)
        {
            RefreshUi(_cpu.History.LastOrDefault(), animate: false, flash: true);
            BeginInvoke(ShowReport);
        }
    }

    private void ShowReport()
    {
        Pause();
        if (_cpu.Program is null)
        {
            if (!EnsureLoaded()) return;
        }

        using var dlg = new StatsReportDialog(_documentName, _cpu.Program!, _cpu.State, _options);
        dlg.ShowDialog(this);
    }

    private void ToggleTheme()
    {
        ThemeManager.Toggle();
        _editor.Highlight();
    }

    private void UpdateThemeButton() => _themeButton.Text = ThemeManager.Current.IsDark ? "☀  Light" : "☾  Dark";

    private void UpdateRunState()
    {
        _runButton.Text = _running ? "❚❚  Pause" : "▶  Run";
        _runButton.Checked = _running;
        _statusState.Text = _running ? "Running" : _cpu.IsHalted ? "Finished" : "Paused";
    }

    // =================================================================== Refresh

    /// <summary>Pushes the CPU state into every panel.</summary>
    private void RefreshUi(CycleRecord? record, bool animate, bool flash)
    {
        var state = _cpu.State;
        record ??= _cpu.History.LastOrDefault();
        bool currentCycle = record != null && record.Cycle == state.Cycle;

        _datapath.ShowState(state, currentCycle ? record : null, _options, animate);
        _diagram.UpdateData(_cpu.History, _cpu.DynamicInstructions);
        _registers.ShowState(state, flash);
        _memory.ShowState(state, _cpu.Program, flash);
        _cachePanel.ShowState(state, currentCycle ? record : null, flash);
        _alu.ShowOperation(state.LastAlu, state.LastAluInstruction, currentCycle && record!.Alu != null);
        _stats.ShowState(state, _options);
        if (flash && currentCycle && record!.CacheAccesses.Count > 0) _memory.RevealAddress(record.CacheAccesses[^1].Address);

        // Editor markers: which source line is in which stage.
        var markers = new Dictionary<int, IReadOnlyList<PipelineStage>>();
        int currentLine = -1;
        if (currentCycle && !_programDirty)
        {
            var temp = new Dictionary<int, List<PipelineStage>>();
            foreach (var slot in record!.Stages)
            {
                if (slot.Instruction is null || slot.Flushed || slot.Instruction.SourceLine < 0) continue;
                if (!temp.TryGetValue(slot.Instruction.SourceLine, out var list)) temp[slot.Instruction.SourceLine] = list = new List<PipelineStage>();
                list.Add(slot.Stage);
            }

            foreach (var kv in temp) markers[kv.Key] = kv.Value;
            currentLine = record.Stages.FirstOrDefault(s => s.Instruction != null && !s.Flushed)?.Instruction?.SourceLine ?? -1;
        }

        _editor.SetExecutionMarkers(markers, currentLine, scrollIntoView: !_editor.ContainsFocus || _running);

        // Toolbar / headers / status bar.
        var st = state.Stats;
        _cycleLabel.Text = $"Cycle {state.Cycle}";
        _cpiLabel.Text = st.InstructionsRetired == 0 ? "CPI —" : $"CPI {st.Cpi:F2}";
        _backButton.Enabled = _cpu.CanStepBack;
        _datapathHeader.Detail = _options.Describe() + (record?.Hazards.Count > 0 && currentCycle
            ? " · " + string.Join(" · ", record.Hazards.Select(h => h.Kind == HazardKind.DataRaw && h.Resolution == HazardResolution.Forward ? $"fwd R{h.Register}" : h.Kind.ToString()).Distinct())
            : string.Empty);
        _editorHeader.Detail = _documentName;
        _statusPc.Text = $"PC 0x{state.Pc:X4}";
        _statusCycle.Text = $"Cycle {state.Cycle} · retired {st.InstructionsRetired}";
        _statusCache.Text = state.Cache.Accesses == 0 ? "Cache —" : $"Cache {state.Cache.HitRate:P1} hit ({state.Cache.Hits}/{state.Cache.Accesses})";
        _statusMode.Text = $"{_options.Describe()} · L1 {_options.Cache.Describe()}";
        if (!_running) _statusState.Text = state.Error != null ? "Error" : state.Halted ? "Finished" : _programDirty ? _statusState.Text : state.Cycle == 0 ? "Ready" : "Paused";
    }

    private string? EditorTooltip(int line)
    {
        var program = _programDirty ? _program : _cpu.Program;
        var instr = program?.InstructionForLine(line);
        if (instr is null) return null;
        string text = instr.Explain();
        var last = _cpu.History.LastOrDefault();
        if (!_programDirty && last != null)
        {
            var here = last.Stages.Where(s => s.Instruction == instr).ToList();
            foreach (var slot in here) text += $"\n\nNow in {slot.Stage}: {slot.Note}";
        }

        if (_editor.Breakpoints.Contains(line)) text += "\n\n● Breakpoint: Run pauses when this instruction is fetched.";
        return text;
    }
}
