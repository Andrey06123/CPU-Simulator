using System.Text;

namespace CpuSimulator.UI;

/// <summary>Categories of log lines; each has its own color and can be filtered.</summary>
public enum LogKind
{
    Info,
    Hazard,
    Forward,
    Control,
    Structural,
    CacheHit,
    CacheMiss,
    Success,
    Error,
}

/// <summary>
/// Color-coded event log (read-only RichTextBox), e.g.
/// "Cycle 7 │ RAW hazard on R3 between I2 and I4, forwarded EX/MEM → EX".
/// </summary>
public sealed class EventLogView : UserControl, IThemeable
{
    private const int MaxLines = 4000;

    private readonly RichTextBox _box = new();
    private readonly List<(string Text, LogKind Kind)> _pending = new();
    private Palette _p = ThemeManager.Current;
    private int _batchDepth;
    private int _lineCount;

    public EventLogView()
    {
        _box.Dock = DockStyle.Fill;
        _box.ReadOnly = true;
        _box.BorderStyle = BorderStyle.None;
        _box.WordWrap = false;
        _box.DetectUrls = false;
        _box.Font = AppFonts.CodeSmall;
        _box.ScrollBars = RichTextBoxScrollBars.Both;
        _box.HandleCreated += (_, _) => NativeMethods.SetScrollbarTheme(_box, _p.IsDark);
        Controls.Add(_box);
    }

    public bool ShowHazards { get; set; } = true;
    public bool ShowForwarding { get; set; } = true;
    public bool ShowCache { get; set; } = true;

    public void ApplyTheme(Palette palette)
    {
        _p = palette;
        BackColor = palette.EditorBackground;
        _box.BackColor = palette.EditorBackground;
        _box.ForeColor = palette.Text;
        NativeMethods.SetScrollbarTheme(_box, palette.IsDark);
    }

    /// <summary>Defers painting until the matching <see cref="EndBatch"/> (used while running fast).</summary>
    public void BeginBatch() => _batchDepth++;

    public void EndBatch()
    {
        if (_batchDepth > 0) _batchDepth--;
        if (_batchDepth == 0) Flush();
    }

    /// <summary>Appends one line, prefixed with the cycle number when <paramref name="cycle"/> ≥ 0.</summary>
    public void Log(long cycle, LogKind kind, string message)
    {
        if (!IsShown(kind)) return;
        string prefix = cycle >= 0 ? $"Cycle {cycle,5} │ " : "            │ ";
        _pending.Add((prefix + message, kind));
        if (_batchDepth == 0) Flush();
    }

    public void Clear()
    {
        _pending.Clear();
        _box.Clear();
        _lineCount = 0;
    }

    private bool IsShown(LogKind kind) => kind switch
    {
        LogKind.Hazard or LogKind.Control or LogKind.Structural => ShowHazards,
        LogKind.Forward => ShowForwarding,
        LogKind.CacheHit or LogKind.CacheMiss => ShowCache,
        _ => true,
    };

    private Color ColorOf(LogKind kind) => kind switch
    {
        LogKind.Hazard => _p.Hazard,
        LogKind.Forward => _p.Secondary,
        LogKind.Control => _p.Warning,
        LogKind.Structural => _p.StageIf,
        LogKind.CacheHit => _p.Success,
        LogKind.CacheMiss => GraphicsExtensions.Blend(_p.Hazard, _p.Warning, 0.5f),
        LogKind.Success => _p.Success,
        LogKind.Error => _p.Hazard,
        _ => _p.TextMuted,
    };

    private void Flush()
    {
        if (_pending.Count == 0) return;
        NativeMethods.SuspendDrawing(_box);
        try
        {
            if (_lineCount + _pending.Count > MaxLines)
            {
                int remove = Math.Min(_box.Lines.Length, _lineCount + _pending.Count - MaxLines + MaxLines / 4);
                int end = remove >= _box.Lines.Length ? _box.TextLength : _box.GetFirstCharIndexFromLine(remove);
                _box.ReadOnly = false;
                _box.Select(0, end);
                _box.SelectedText = string.Empty;
                _box.ReadOnly = true;
                _lineCount -= remove;
            }

            foreach (var group in Group(_pending))
            {
                _box.SelectionStart = _box.TextLength;
                _box.SelectionLength = 0;
                _box.SelectionColor = ColorOf(group.Kind);
                _box.AppendText(group.Text);
            }

            _lineCount += _pending.Count;
            _pending.Clear();
            _box.SelectionStart = _box.TextLength;
            _box.ScrollToCaret();
        }
        finally
        {
            NativeMethods.ResumeDrawing(_box);
        }
    }

    private static IEnumerable<(string Text, LogKind Kind)> Group(List<(string Text, LogKind Kind)> lines)
    {
        var sb = new StringBuilder();
        LogKind? current = null;
        foreach (var (text, kind) in lines)
        {
            if (current != null && current != kind)
            {
                yield return (sb.ToString(), current.Value);
                sb.Clear();
            }

            current = kind;
            sb.Append(text).Append('\n');
        }

        if (current != null) yield return (sb.ToString(), current.Value);
    }
}
