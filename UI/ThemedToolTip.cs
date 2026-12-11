using System.Drawing.Drawing2D;

namespace CpuSimulator.UI;

/// <summary>
/// Owner-drawn tooltip that follows the current <see cref="Palette"/> (the system tooltip is
/// always light). The first line is drawn as a bold title.
/// </summary>
public sealed class ThemedToolTip : ToolTip
{
    private const int Pad = 9;
    private const int MaxWidth = 560;

    public ThemedToolTip()
    {
        OwnerDraw = true;
        InitialDelay = 400;
        ReshowDelay = 100;
        AutoPopDelay = 30000;
        UseAnimation = false;
        UseFading = false;
        Popup += OnPopup;
        Draw += OnDraw;
    }

    private static Font TitleFont => AppFonts.UiBold;
    private static Font BodyFont => AppFonts.CodeSmall;

    private static (string Title, string Body) Split(string text)
    {
        int nl = text.IndexOf('\n');
        return nl < 0 ? (text, string.Empty) : (text[..nl].TrimEnd('\r'), text[(nl + 1)..]);
    }

    private void OnPopup(object? sender, PopupEventArgs e)
    {
        if (e.AssociatedControl is null) return;
        string text = GetToolTip(e.AssociatedControl) ?? string.Empty;
        if (string.IsNullOrEmpty(text)) text = _lastText;
        var (title, body) = Split(text);
        var flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
        var t = TextRenderer.MeasureText(title, TitleFont, new Size(MaxWidth, int.MaxValue), flags);
        var b = body.Length == 0 ? Size.Empty : TextRenderer.MeasureText(body, BodyFont, new Size(MaxWidth, int.MaxValue), flags);
        e.ToolTipSize = new Size(Math.Max(t.Width, b.Width) + 2 * Pad + 4, t.Height + (b.Height > 0 ? b.Height + 6 : 0) + 2 * Pad);
    }

    private string _lastText = string.Empty;

    /// <summary>Shows <paramref name="text"/> next to the cursor inside <paramref name="window"/>.</summary>
    public void ShowAt(string text, IWin32Window window, int x, int y)
    {
        _lastText = text;
        Show(text, window, x, y, AutoPopDelay);
    }

    private void OnDraw(object? sender, DrawToolTipEventArgs e)
    {
        var p = ThemeManager.Current;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = e.Bounds;
        using (var bg = new SolidBrush(p.IsDark ? GraphicsExtensions.Blend(p.Panel, Color.Black, 0.15f) : p.Panel)) g.FillRectangle(bg, r);
        using (var border = new Pen(p.Accent.WithAlpha(160))) g.DrawRectangle(border, 0, 0, r.Width - 1, r.Height - 1);
        using (var bar = new SolidBrush(p.Accent)) g.FillRectangle(bar, 0, 0, 3, r.Height);

        var (title, body) = Split(e.ToolTipText ?? string.Empty);
        var flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
        var t = TextRenderer.MeasureText(title, TitleFont, new Size(MaxWidth, int.MaxValue), flags);
        TextRenderer.DrawText(g, title, TitleFont, new Rectangle(Pad + 2, Pad, r.Width - 2 * Pad, t.Height), p.Text, flags);
        if (body.Length > 0)
            TextRenderer.DrawText(g, body, BodyFont, new Rectangle(Pad + 2, Pad + t.Height + 6, r.Width - 2 * Pad, r.Height - t.Height - Pad), p.TextMuted, flags);
    }
}
