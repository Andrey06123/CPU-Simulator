using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Text.RegularExpressions;
using CpuSimulator.Core;

namespace CpuSimulator.UI;

/// <summary>
/// Assembly editor built on a <see cref="RichTextBox"/> (no third-party editor component):
/// syntax highlighting, a painted gutter with line numbers, clickable breakpoints and pipeline
/// stage markers, highlighting of the instruction being fetched, an assembler problem list
/// and instruction tooltips.
/// </summary>
/// <remarks>
/// Formatting changes in a RichTextBox would pollute its built-in undo stack, so the editor keeps
/// its own text-snapshot undo/redo history for Ctrl+Z / Ctrl+Y.
/// </remarks>
public sealed class CodeEditor : UserControl, IThemeable
{
    private static readonly Regex CommentRx = new(@"(#|;|//).*$", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex LabelRx = new(@"^[ \t]*[A-Za-z_]\w*[ \t]*:", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex DirectiveRx = new(@"\.\w+", RegexOptions.Compiled);
    private static readonly Regex RegisterRx = new(@"\b[Rr]\d{1,2}\b|\$\d{1,2}\b|\bzero\b", RegexOptions.Compiled);
    private static readonly Regex NumberRx = new(@"(?<![\w$])-?(0[xX][0-9A-Fa-f_]+|0[bB][01_]+|\d+)\b", RegexOptions.Compiled);
    private static readonly Regex MnemonicRx = new(@"\b(" + string.Join("|", Assembler.Mnemonics) + @")\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly CodeTextBox _text = new();
    private readonly Gutter _gutter;
    private readonly ListBox _problems = new();
    private readonly Label _problemsHeader = new();
    private readonly Panel _problemsPanel = new();
    private readonly System.Windows.Forms.Timer _debounce = new() { Interval = 350 };
    private readonly ToolTip _toolTip = new() { InitialDelay = 500, AutoPopDelay = 20000, ReshowDelay = 200 };
    private readonly HashSet<int> _breakpoints = new();
    private readonly HashSet<int> _errorLines = new();
    private readonly Stack<(string Text, int Caret)> _undo = new();
    private readonly Stack<(string Text, int Caret)> _redo = new();
    private IReadOnlyDictionary<int, IReadOnlyList<PipelineStage>> _stageMarkers = new Dictionary<int, IReadOnlyList<PipelineStage>>();
    private Palette _p = ThemeManager.Current;
    private int _currentLine = -1;
    private bool _suppress;
    private string _lastText = string.Empty;
    private DateTime _lastUndoPush = DateTime.MinValue;
    private int _tipLine = -1;

    public CodeEditor()
    {
        _gutter = new Gutter(this) { Dock = DockStyle.Left };

        _text.Dock = DockStyle.Fill;
        _text.Font = AppFonts.Code;
        _text.WordWrap = false;
        _text.AcceptsTab = true;
        _text.DetectUrls = false;
        _text.BorderStyle = BorderStyle.None;
        _text.ScrollBars = RichTextBoxScrollBars.Both;
        _text.HideSelection = false;
        _text.ShortcutsEnabled = true;
        _text.TextChanged += OnTextChanged;
        _text.Scrolled += (_, _) => _gutter.Invalidate();
        _text.SelectionChanged += (_, _) => _gutter.Invalidate();
        _text.Resize += (_, _) => _gutter.Invalidate();
        _text.KeyDown += OnTextKeyDown;
        _text.MouseMove += OnTextMouseMove;
        _text.MouseLeave += (_, _) =>
        {
            _tipLine = -1;
            _toolTip.Hide(_text);
        };

        _problemsHeader.Dock = DockStyle.Top;
        _problemsHeader.Height = 24;
        _problemsHeader.Font = AppFonts.Header;
        _problemsHeader.TextAlign = ContentAlignment.MiddleLeft;
        _problemsHeader.Padding = new Padding(10, 0, 0, 0);

        _problems.Dock = DockStyle.Fill;
        _problems.DrawMode = DrawMode.OwnerDrawFixed;
        _problems.ItemHeight = 20;
        _problems.IntegralHeight = false;
        _problems.Font = AppFonts.UiSmall;
        _problems.DrawItem += DrawProblem;
        _problems.DoubleClick += (_, _) =>
        {
            if (_problems.SelectedItem is AssemblerError err) GoToLine(err.Line, select: true);
        };

        _problemsPanel.Dock = DockStyle.Bottom;
        _problemsPanel.Height = 110;
        _problemsPanel.Controls.Add(_problems);
        _problemsPanel.Controls.Add(_problemsHeader);

        Controls.Add(_text);
        Controls.Add(_gutter);
        Controls.Add(_problemsPanel);
        _text.BringToFront();

        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            Highlight();
            CodeChanged?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>Raised (debounced) after the user edits the code.</summary>
    public event EventHandler? CodeChanged;

    /// <summary>Raised when a breakpoint is toggled in the gutter.</summary>
    public event EventHandler? BreakpointsChanged;

    /// <summary>Returns the tooltip text for a zero-based line, or null.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<int, string?>? TooltipProvider { get; set; }

    /// <summary>Zero-based lines with a breakpoint.</summary>
    [Browsable(false)]
    public IReadOnlyCollection<int> Breakpoints => _breakpoints;

    /// <summary>The editor text (setting it resets undo history).</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Code
    {
        get => _text.Text;
        set
        {
            _suppress = true;
            _text.Text = value.Replace("\r\n", "\n");
            _suppress = false;
            _lastText = _text.Text;
            _undo.Clear();
            _redo.Clear();
            _breakpoints.Clear();
            _currentLine = -1;
            Highlight();
            _text.Select(0, 0);
            _text.ScrollToCaret();
            BreakpointsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void ApplyTheme(Palette palette)
    {
        _p = palette;
        BackColor = palette.EditorBackground;
        _problemsPanel.BackColor = palette.Panel;
        _problemsHeader.BackColor = palette.Panel;
        _problemsHeader.ForeColor = palette.TextMuted;
        _problems.BackColor = palette.Panel;
        _gutter.Invalidate();
        if (IsHandleCreated) BeginInvoke(Highlight);
    }

    /// <summary>Shows assembler errors (or the success message) in the problems list.</summary>
    public void SetProblems(IReadOnlyList<AssemblerError> errors, string successMessage)
    {
        _errorLines.Clear();
        foreach (var e in errors) _errorLines.Add(e.Line);
        _problems.BeginUpdate();
        _problems.Items.Clear();
        foreach (var e in errors) _problems.Items.Add(e);
        _problems.EndUpdate();
        _problemsHeader.Text = errors.Count == 0 ? "вњ“  " + successMessage : $"PROBLEMS ({errors.Count})";
        _problemsHeader.ForeColor = errors.Count == 0 ? _p.Success : _p.Hazard;
        _gutter.Invalidate();
    }

    /// <summary>Updates the gutter stage badges and the highlighted line (zero-based, -1 for none).</summary>
    public void SetExecutionMarkers(IReadOnlyDictionary<int, IReadOnlyList<PipelineStage>> stagesByLine, int currentLine, bool scrollIntoView)
    {
        _stageMarkers = stagesByLine;
        if (currentLine != _currentLine)
        {
            int previous = _currentLine;
            _currentLine = currentLine;
            PaintLineBackground(previous, currentLine);
            if (scrollIntoView && currentLine >= 0) EnsureLineVisible(currentLine);
        }

        _gutter.Invalidate();
    }

    /// <summary>Moves the caret to a zero-based line.</summary>
    public void GoToLine(int line, bool select)
    {
        if (line < 0 || line >= _text.Lines.Length) return;
        int start = _text.GetFirstCharIndexFromLine(line);
        _text.Select(start, select ? _text.Lines[line].Length : 0);
        _text.ScrollToCaret();
        _text.Focus();
    }

    /// <summary>Removes every breakpoint.</summary>
    public void ClearBreakpoints()
    {
        _breakpoints.Clear();
        _gutter.Invalidate();
        BreakpointsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ToggleBreakpoint(int line)
    {
        if (!_breakpoints.Remove(line)) _breakpoints.Add(line);
        _gutter.Invalidate();
        BreakpointsChanged?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ Editing

    private void OnTextChanged(object? sender, EventArgs e)
    {
        if (_suppress) return;
        string now = _text.Text;
        if (now == _lastText) return;

        // Coalesce fast typing into one undo step.
        if ((DateTime.Now - _lastUndoPush).TotalMilliseconds > 900 || _undo.Count == 0)
        {
            _undo.Push((_lastText, Math.Min(_text.SelectionStart, _lastText.Length)));
            if (_undo.Count > 300) TrimUndo();
            _lastUndoPush = DateTime.Now;
        }

        _redo.Clear();
        _lastText = now;
        _gutter.Invalidate();
        _debounce.Stop();
        _debounce.Start();
    }

    private void TrimUndo()
    {
        var items = _undo.Take(200).Reverse().ToList();
        _undo.Clear();
        foreach (var it in items) _undo.Push(it);
    }

    private void OnTextKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Control && e.KeyCode == Keys.Z && !e.Shift)
        {
            Restore(_undo, _redo);
            e.SuppressKeyPress = true;
        }
        else if (e.Control && (e.KeyCode == Keys.Y || (e.KeyCode == Keys.Z && e.Shift)))
        {
            Restore(_redo, _undo);
            e.SuppressKeyPress = true;
        }
        else if ((e.Control && e.KeyCode == Keys.V) || (e.Shift && e.KeyCode == Keys.Insert))
        {
            // Paste as plain text so foreign formatting never enters the editor.
            if (Clipboard.ContainsText()) _text.SelectedText = Clipboard.GetText().Replace("\r\n", "\n");
            e.SuppressKeyPress = true;
        }
    }

    private void Restore(Stack<(string Text, int Caret)> from, Stack<(string Text, int Caret)> to)
    {
        if (from.Count == 0) return;
        var (text, caret) = from.Pop();
        to.Push((_text.Text, _text.SelectionStart));
        _suppress = true;
        _text.Text = text;
        _suppress = false;
        _lastText = text;
        _text.Select(Math.Min(caret, text.Length), 0);
        _text.ScrollToCaret();
        Highlight();
        _lastUndoPush = DateTime.MinValue;
        CodeChanged?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ Highlighting

    /// <summary>Re-applies syntax colors without moving the caret or the scroll position.</summary>
    public void Highlight()
    {
        if (!_text.IsHandleCreated) return;
        _suppress = true;
        NativeMethods.SuspendDrawing(_text);
        var scroll = GetScroll();
        int selStart = _text.SelectionStart, selLength = _text.SelectionLength;
        try
        {
            string text = _text.Text;
            _text.SelectAll();
            _text.SelectionColor = _p.Text;
            _text.SelectionBackColor = _p.EditorBackground;
            _text.SelectionFont = AppFonts.Code;

            Colorize(MnemonicRx, text, _p.SyntaxMnemonic);
            Colorize(RegisterRx, text, _p.SyntaxRegister);
            Colorize(NumberRx, text, _p.SyntaxNumber);
            Colorize(DirectiveRx, text, _p.SyntaxDirective);
            Colorize(LabelRx, text, _p.SyntaxLabel);
            Colorize(CommentRx, text, _p.SyntaxComment);
            SetLineBackground(_currentLine, _p.LineHighlight);
        }
        finally
        {
            _text.Select(selStart, selLength);
            SetScroll(scroll);
            NativeMethods.ResumeDrawing(_text);
            _suppress = false;
        }

        _gutter.Invalidate();
    }

    private void Colorize(Regex rx, string text, Color color)
    {
        foreach (Match m in rx.Matches(text))
        {
            _text.Select(m.Index, m.Length);
            _text.SelectionColor = color;
        }
    }

    private void PaintLineBackground(int previous, int current)
    {
        if (!_text.IsHandleCreated) return;
        _suppress = true;
        NativeMethods.SuspendDrawing(_text);
        var scroll = GetScroll();
        int selStart = _text.SelectionStart, selLength = _text.SelectionLength;
        try
        {
            SetLineBackground(previous, _p.EditorBackground);
            SetLineBackground(current, _p.LineHighlight);
        }
        finally
        {
            _text.Select(selStart, selLength);
            SetScroll(scroll);
            NativeMethods.ResumeDrawing(_text);
            _suppress = false;
        }
    }

    private void SetLineBackground(int line, Color color)
    {
        if (line < 0 || line >= _text.Lines.Length) return;
        int start = _text.GetFirstCharIndexFromLine(line);
        if (start < 0) return;
        _text.Select(start, _text.Lines[line].Length);
        _text.SelectionBackColor = color;
    }

    private void EnsureLineVisible(int line)
    {
        int first = FirstVisibleLine();
        int visible = Math.Max(1, _text.ClientSize.Height / Math.Max(1, _text.Font.Height));
        if (line >= first && line < first + visible - 1) return;
        _suppress = true;
        int selStart = _text.SelectionStart, selLength = _text.SelectionLength;
        int target = Math.Max(0, line - visible / 3);
        int idx = _text.GetFirstCharIndexFromLine(Math.Min(target + visible - 1, _text.Lines.Length - 1));
        _text.Select(_text.GetFirstCharIndexFromLine(target), 0);
        _text.ScrollToCaret();
        if (idx >= 0)
        {
            _text.Select(idx, 0);
            _text.ScrollToCaret();
        }

        _text.Select(selStart, selLength);
        _suppress = false;
        _gutter.Invalidate();
    }

    private NativeMethods.NativePoint GetScroll()
    {
        var pt = default(NativeMethods.NativePoint);
        if (_text.IsHandleCreated) NativeMethods.SendMessage(_text.Handle, NativeMethods.EM_GETSCROLLPOS, IntPtr.Zero, ref pt);
        return pt;
    }

    private void SetScroll(NativeMethods.NativePoint pt)
    {
        if (_text.IsHandleCreated) NativeMethods.SendMessage(_text.Handle, NativeMethods.EM_SETSCROLLPOS, IntPtr.Zero, ref pt);
    }

    private int FirstVisibleLine() => _text.GetLineFromCharIndex(_text.GetCharIndexFromPosition(new Point(2, 2)));

    // ------------------------------------------------------------------ Tooltips & problems

    private void OnTextMouseMove(object? sender, MouseEventArgs e)
    {
        if (TooltipProvider is null || _text.TextLength == 0) return;
        int index = _text.GetCharIndexFromPosition(e.Location);
        int line = _text.GetLineFromCharIndex(index);
        var linePos = _text.GetPositionFromCharIndex(_text.GetFirstCharIndexFromLine(Math.Max(0, line)));
        if (e.Y < linePos.Y || e.Y > linePos.Y + _text.Font.Height + 2) line = -1;
        if (line == _tipLine) return;
        _tipLine = line;
        string? tip = line >= 0 ? TooltipProvider(line) : null;
        if (tip is null) _toolTip.Hide(_text);
        else _toolTip.Show(tip, _text, e.X + 18, e.Y + 20, 20000);
    }

    private void DrawProblem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        var g = e.Graphics;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using (var bg = new SolidBrush(selected ? _p.Selection : _p.Panel)) g.FillRectangle(bg, e.Bounds);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var dot = new SolidBrush(_p.Hazard)) g.FillEllipse(dot, e.Bounds.X + 10, e.Bounds.Y + e.Bounds.Height / 2 - 4, 8, 8);
        var err = (AssemblerError)_problems.Items[e.Index];
        TextRenderer.DrawText(g, $"Ln {err.Line + 1}", AppFonts.CodeTiny, new Rectangle(e.Bounds.X + 24, e.Bounds.Y, 50, e.Bounds.Height), _p.TextMuted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        TextRenderer.DrawText(g, err.Message, AppFonts.UiSmall, new Rectangle(e.Bounds.X + 72, e.Bounds.Y, e.Bounds.Width - 76, e.Bounds.Height), _p.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _debounce.Dispose();
            _toolTip.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>RichTextBox that reports scrolling (needed to keep the gutter in sync).</summary>
    private sealed class CodeTextBox : RichTextBox
    {
        private const int WM_VSCROLL = 0x0115;
        private const int WM_MOUSEWHEEL = 0x020A;
        private const int WM_KEYDOWN = 0x0100;

        public event EventHandler? Scrolled;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeMethods.SetScrollbarTheme(this, ThemeManager.Current.IsDark);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg is WM_VSCROLL or WM_MOUSEWHEEL or WM_KEYDOWN) Scrolled?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnVScroll(EventArgs e)
        {
            base.OnVScroll(e);
            Scrolled?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Painted gutter: breakpoints, line numbers, error markers and pipeline stage badges.</summary>
    private sealed class Gutter : Control
    {
        private readonly CodeEditor _owner;

        public Gutter(CodeEditor owner)
        {
            _owner = owner;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            Width = 84;
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var p = _owner._p;
            var g = e.Graphics;
            var text = _owner._text;
            g.Clear(p.Gutter);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var border = new Pen(p.Border)) g.DrawLine(border, Width - 1, 0, Width - 1, Height);
            if (!text.IsHandleCreated) return;

            int lineCount = Math.Max(1, text.Lines.Length);
            int first = _owner.FirstVisibleLine();
            int lineHeight = text.Font.Height;
            int caretLine = text.GetLineFromCharIndex(text.SelectionStart);

            for (int line = first; line < lineCount; line++)
            {
                int charIndex = text.GetFirstCharIndexFromLine(line);
                if (charIndex < 0) break;
                int y = text.GetPositionFromCharIndex(charIndex).Y;
                if (y > Height) break;

                var rowRect = new Rectangle(0, y, Width - 1, lineHeight);
                if (line == _owner._currentLine)
                {
                    using var hl = new SolidBrush(p.LineHighlight);
                    g.FillRectangle(hl, rowRect);
                    using var accent = new SolidBrush(p.Accent);
                    g.FillRectangle(accent, Width - 3, y, 2, lineHeight);
                }

                if (_owner._breakpoints.Contains(line))
                {
                    using var bp = new SolidBrush(p.Hazard);
                    g.FillEllipse(bp, 5, y + lineHeight / 2 - 5, 10, 10);
                }

                Color numberColor = _owner._errorLines.Contains(line) ? p.Hazard : line == caretLine ? p.Text : p.TextMuted;
                TextRenderer.DrawText(g, (line + 1).ToString(), AppFonts.CodeSmall, new Rectangle(16, y, 30, lineHeight), numberColor,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                if (_owner._errorLines.Contains(line))
                {
                    using var err = new Pen(p.Hazard, 1.5f);
                    g.DrawLine(err, 20, y + lineHeight - 2, 46, y + lineHeight - 2);
                }

                if (_owner._stageMarkers.TryGetValue(line, out var stages) && stages.Count > 0)
                {
                    var stage = stages[0];
                    var badge = new RectangleF(50, y + 2, 30, lineHeight - 4);
                    Color c = p.StageColor(stage);
                    using (var b = new SolidBrush(c.WithAlpha(60))) g.FillRounded(b, badge, 3);
                    using (var pen = new Pen(c)) g.DrawRounded(pen, badge, 3);
                    TextRenderer.DrawText(g, stage.ToString(), AppFonts.CodeTiny, Rectangle.Round(badge), c,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    if (stages.Count > 1)
                    {
                        using var more = new SolidBrush(p.StageColor(stages[1]));
                        g.FillEllipse(more, 78, y + 2, 4, 4);
                    }
                }
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var text = _owner._text;
            int index = text.GetCharIndexFromPosition(new Point(1, e.Y));
            int line = text.GetLineFromCharIndex(index);
            int y = text.GetPositionFromCharIndex(text.GetFirstCharIndexFromLine(line)).Y;
            if (e.Y >= y && e.Y <= y + text.Font.Height) _owner.ToggleBreakpoint(line);
        }
    }
}
