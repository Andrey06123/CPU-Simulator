using System.Globalization;
using System.Text;

namespace CpuSimulator.Core;

/// <summary>Ways a 32-bit value can be interpreted and displayed.</summary>
public enum NumberFormat
{
    Hex,
    Unsigned,
    Signed,
    Binary,
    Float,
}

/// <summary>Formats raw 32-bit values in the different number systems the UI offers.</summary>
public static class NumberFormatter
{
    /// <summary>Display names, indexed like <see cref="NumberFormat"/>.</summary>
    public static readonly string[] Names =
    {
        "Hexadecimal",
        "Unsigned decimal",
        "Signed (two's complement)",
        "Binary",
        "IEEE-754 float",
    };

    /// <summary>Formats <paramref name="value"/> according to <paramref name="format"/>.</summary>
    public static string Format(int value, NumberFormat format) => format switch
    {
        NumberFormat.Hex => "0x" + ((uint)value).ToString("X8", CultureInfo.InvariantCulture),
        NumberFormat.Unsigned => ((uint)value).ToString(CultureInfo.InvariantCulture),
        NumberFormat.Signed => value.ToString(CultureInfo.InvariantCulture),
        NumberFormat.Binary => ToBinary(value, grouped: true),
        NumberFormat.Float => FormatFloat(BitConverter.Int32BitsToSingle(value)),
        _ => value.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>32-character binary string, optionally grouped in nibbles.</summary>
    public static string ToBinary(int value, bool grouped)
    {
        var sb = new StringBuilder(40);
        for (int i = 31; i >= 0; i--)
        {
            sb.Append(((value >> i) & 1) == 1 ? '1' : '0');
            if (grouped && i % 4 == 0 && i != 0) sb.Append('_');
        }

        return sb.ToString();
    }

    /// <summary>Binary string of the low <paramref name="bits"/> bits of <paramref name="value"/>.</summary>
    public static string ToBinary(uint value, int bits)
    {
        if (bits <= 0) return string.Empty;
        var chars = new char[bits];
        for (int i = 0; i < bits; i++)
            chars[bits - 1 - i] = ((value >> i) & 1) == 1 ? '1' : '0';
        return new string(chars);
    }

    /// <summary>All interpretations on separate lines (tooltips).</summary>
    public static string Describe(int value)
    {
        float f = BitConverter.Int32BitsToSingle(value);
        uint u = (uint)value;
        return string.Join(Environment.NewLine,
            $"Hex:      0x{u:X8}",
            $"Unsigned: {u}",
            $"Signed:   {value}",
            $"Binary:   {ToBinary(value, true)}",
            $"Float:    {FormatFloat(f)}  (sign {u >> 31}, exp {(u >> 23) & 0xFF}, mantissa 0x{u & 0x7FFFFF:X6})");
    }

    private static string FormatFloat(float f)
    {
        if (float.IsNaN(f)) return "NaN";
        if (float.IsPositiveInfinity(f)) return "+Inf";
        if (float.IsNegativeInfinity(f)) return "−Inf";
        return f.ToString("G7", CultureInfo.InvariantCulture);
    }
}
