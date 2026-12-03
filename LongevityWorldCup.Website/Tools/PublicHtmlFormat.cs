using System.Globalization;
using System.Numerics;

namespace LongevityWorldCup.Website.Tools;

public static class PublicHtmlFormat
{
    private static readonly ulong[] PowersOfFive = Enumerable.Range(0, 21)
        .Select(exponent => (ulong)BigInteger.Pow(5, exponent)).ToArray();

    // Match JavaScript toFixed for the exact binary value, including halfway
    // cases. .NET's default midpoint rounding can change a displayed score.
    public static string Fixed(double? value, int decimals = 1)
    {
        if (value is not double number || !double.IsFinite(number)) return "";
        ArgumentOutOfRangeException.ThrowIfNegative(decimals);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(decimals, 20);
        var bits = BitConverter.DoubleToUInt64Bits(Math.Abs(number));
        var exponent = (int)((bits >> 52) & 0x7ff);
        var mantissa = bits & 0x000fffffffffffff;
        var binaryPower = exponent == 0 ? -1074 : exponent - 1075;
        if (exponent != 0) mantissa |= 1UL << 52;
        var digits = RoundedDigits(mantissa, binaryPower, decimals).PadLeft(decimals + 1, '0');
        if (decimals > 0) digits = digits.Insert(digits.Length - decimals, ".");
        return (number < 0 ? "-" : "") + digits;
    }

    private static string RoundedDigits(ulong mantissa, int binaryPower, int decimals)
    {
        // Scaling by 10^d contributes 5^d and d binary places. A 53-bit
        // mantissa times 5^20 fits in 100 bits, including for subnormal inputs.
        var scaled = (UInt128)mantissa * PowersOfFive[decimals];
        var shift = -(binaryPower + decimals);
        if (shift <= 0) return ((BigInteger)scaled << -shift).ToString(CultureInfo.InvariantCulture);
        if (shift >= 128) return "0";
        var half = UInt128.One << (shift - 1);
        return ((scaled + half) >> shift).ToString(CultureInfo.InvariantCulture);
    }

    public static string Signed(double? value, int decimals = 1)
    {
        var digits = Fixed(value, decimals);
        return value > 0 && digits.Length != 0 ? "+" + digits : digits;
    }
}
