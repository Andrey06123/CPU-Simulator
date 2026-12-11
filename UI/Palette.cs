using CpuSimulator.Core;

namespace CpuSimulator.UI;

/// <summary>A complete set of UI colors. Two instances exist: <see cref="Dark"/> and <see cref="Light"/>.</summary>
public sealed class Palette
{
    public required string Name { get; init; }
    public required bool IsDark { get; init; }

    public required Color Background { get; init; }
    public required Color Panel { get; init; }
    public required Color PanelAlt { get; init; }
    public required Color Border { get; init; }
    public required Color Text { get; init; }
    public required Color TextMuted { get; init; }

    public required Color Accent { get; init; }
    public required Color Secondary { get; init; }
    public required Color Hazard { get; init; }
    public required Color Success { get; init; }
    public required Color Warning { get; init; }

    public required Color Selection { get; init; }
    public required Color Hover { get; init; }
    public required Color Pressed { get; init; }
    public required Color Input { get; init; }

    public required Color EditorBackground { get; init; }
    public required Color Gutter { get; init; }
    public required Color LineHighlight { get; init; }

    public required Color SyntaxMnemonic { get; init; }
    public required Color SyntaxRegister { get; init; }
    public required Color SyntaxNumber { get; init; }
    public required Color SyntaxLabel { get; init; }
    public required Color SyntaxComment { get; init; }
    public required Color SyntaxDirective { get; init; }

    public required Color StageIf { get; init; }
    public required Color StageId { get; init; }
    public required Color StageEx { get; init; }
    public required Color StageMem { get; init; }
    public required Color StageWb { get; init; }

    /// <summary>Text color to use on top of <see cref="Accent"/>.</summary>
    public required Color OnAccent { get; init; }

    /// <summary>Color associated with a pipeline stage.</summary>
    public Color StageColor(PipelineStage stage) => stage switch
    {
        PipelineStage.IF => StageIf,
        PipelineStage.ID => StageId,
        PipelineStage.EX => StageEx,
        PipelineStage.MEM => StageMem,
        _ => StageWb,
    };

    public static Palette Dark { get; } = new()
    {
        Name = "Dark",
        IsDark = true,
        Background = Hex("#1E1E2E"),
        Panel = Hex("#252536"),
        PanelAlt = Hex("#2C2C40"),
        Border = Hex("#3A3A4F"),
        Text = Hex("#E0E0F0"),
        TextMuted = Hex("#8C8CA8"),
        Accent = Hex("#22D3EE"),
        Secondary = Hex("#A78BFA"),
        Hazard = Hex("#F87171"),
        Success = Hex("#4ADE80"),
        Warning = Hex("#FBBF24"),
        Selection = Hex("#1F4A5A"),
        Hover = Hex("#34344B"),
        Pressed = Hex("#41415C"),
        Input = Hex("#1A1A28"),
        EditorBackground = Hex("#1A1A28"),
        Gutter = Hex("#1E1E2E"),
        LineHighlight = Hex("#123A47"),
        SyntaxMnemonic = Hex("#22D3EE"),
        SyntaxRegister = Hex("#C4B5FD"),
        SyntaxNumber = Hex("#FBBF24"),
        SyntaxLabel = Hex("#4ADE80"),
        SyntaxComment = Hex("#6C6C88"),
        SyntaxDirective = Hex("#F472B6"),
        StageIf = Hex("#60A5FA"),
        StageId = Hex("#A78BFA"),
        StageEx = Hex("#22D3EE"),
        StageMem = Hex("#FBBF24"),
        StageWb = Hex("#4ADE80"),
        OnAccent = Hex("#0B1B22"),
    };

    public static Palette Light { get; } = new()
    {
        Name = "Light",
        IsDark = false,
        Background = Hex("#F3F4F9"),
        Panel = Hex("#FFFFFF"),
        PanelAlt = Hex("#ECEEF5"),
        Border = Hex("#D5D8E4"),
        Text = Hex("#1F2233"),
        TextMuted = Hex("#6A6F86"),
        Accent = Hex("#0891B2"),
        Secondary = Hex("#7C3AED"),
        Hazard = Hex("#DC2626"),
        Success = Hex("#16A34A"),
        Warning = Hex("#D97706"),
        Selection = Hex("#CDEFF7"),
        Hover = Hex("#E4E7F1"),
        Pressed = Hex("#D5DAE8"),
        Input = Hex("#FFFFFF"),
        EditorBackground = Hex("#FFFFFF"),
        Gutter = Hex("#F5F6FA"),
        LineHighlight = Hex("#D9F3FA"),
        SyntaxMnemonic = Hex("#0E7490"),
        SyntaxRegister = Hex("#7C3AED"),
        SyntaxNumber = Hex("#B45309"),
        SyntaxLabel = Hex("#15803D"),
        SyntaxComment = Hex("#8A8FA6"),
        SyntaxDirective = Hex("#DB2777"),
        StageIf = Hex("#2563EB"),
        StageId = Hex("#7C3AED"),
        StageEx = Hex("#0891B2"),
        StageMem = Hex("#D97706"),
        StageWb = Hex("#16A34A"),
        OnAccent = Hex("#FFFFFF"),
    };

    /// <summary>Parses "#RRGGBB".</summary>
    public static Color Hex(string hex) => ColorTranslator.FromHtml(hex);
}
