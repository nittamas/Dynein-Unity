#nullable enable

using System;
using System.Globalization;

namespace Dynein
{
    /// <summary>
    /// <para>
    /// Parsing and formatting rules used by GraphTypeSystem conversions. Failed numeric parsing yields
    /// zero; only "true" (case-insensitive) converts to true.
    /// </para>
    /// <para>
    /// 文字列⇔値のパース規則。変換の登録本体は GraphTypeSystem 側にあり、ここはその実装部品。 - 数値化に失敗したら 0 - bool は "true"(大文字小文字不問)のみ true
    /// </para>
    /// </summary>
    public static class GraphValue
    {
        public static int ParseInt(string s)
        {
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return i;
            if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) return (int)f;
            return 0;
        }

        public static float ParseFloat(string s)
            => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : 0f;

        public static bool ParseBool(string s)
            => s.Equals("true", StringComparison.OrdinalIgnoreCase);

        /// <summary>Default number of decimal places for float-to-string conversion.</summary>
        public const int defaultFloatDecimals = 2;

        /// <summary>
        /// <para>
        /// Formats a float with invariant culture and fixed decimal places (0–15), retaining trailing zeros.
        /// Rounded negative zero has no minus sign. alwaysSign adds a plus sign for positive values; grouping
        /// inserts thousands separators. Non-finite values use NaN and signed Infinity.
        /// </para>
        /// <para>
        /// float を固定小数で文字列化する(InvariantCulture。末尾の 0 は残す)。 - decimals は 0〜15 に丸める - 丸めて 0 になった負数は "-0.00" ではなく
        /// "0.00" - alwaysSign は正の値に "+" を付ける(0 には付けない) - grouping は整数部を3桁ごとに "," で区切る - NaN / 無限大は "NaN" /
        /// "Infinity" / "-Infinity"(alwaysSign なら "+Infinity")
        /// </para>
        /// </summary>
        public static string FormatFloat(float value, int decimals = defaultFloatDecimals, bool alwaysSign = false, bool grouping = false)
        {
            if (float.IsNaN(value)) return "NaN";
            if (float.IsInfinity(value)) return value < 0 ? "-Infinity" : alwaysSign ? "+Infinity" : "Infinity";
            decimals = Math.Clamp(decimals, 0, 15);
            var body = Math.Abs(value).ToString((grouping ? "N" : "F") + decimals, CultureInfo.InvariantCulture);
            return Sign(value < 0, IsZero(body), alwaysSign) + body;
        }

        /// <summary>
        /// <para>
        /// Formats an integer using invariant culture. minDigits is clamped to 1–20 and padded with zeros;
        /// optional signs and grouping apply to the padded integer.
        /// </para>
        /// <para>
        /// 整数を文字列化する(InvariantCulture)。 - minDigits は整数部の最小桁数(不足分を 0 で埋める。1〜20 に丸める) - alwaysSign は正の値に "+"
        /// を付ける(0 には付けない) - grouping は3桁ごとに "," で区切る(ゼロ埋めした桁も区切る)
        /// </para>
        /// </summary>
        public static string FormatInt(long value, int minDigits = 1, bool alwaysSign = false, bool grouping = false)
        {
            minDigits = Math.Clamp(minDigits, 1, 20);
            ulong magnitude = value < 0 ? (ulong)(-(value + 1)) + 1 : (ulong)value;
            var digits = magnitude.ToString("D" + minDigits, CultureInfo.InvariantCulture);
            if (grouping && digits.Length > 3)
            {
                var builder = new System.Text.StringBuilder(digits.Length + digits.Length / 3);
                for (int i = 0; i < digits.Length; i++)
                {
                    if (i > 0 && (digits.Length - i) % 3 == 0) builder.Append(',');
                    builder.Append(digits[i]);
                }
                digits = builder.ToString();
            }
            return Sign(value < 0, magnitude == 0, alwaysSign) + digits;
        }

        static string Sign(bool negative, bool zero, bool alwaysSign)
            => zero ? "" : negative ? "-" : alwaysSign ? "+" : "";

        static bool IsZero(string digits)
        {
            foreach (var c in digits)
                if (c >= '1' && c <= '9') return false;
            return true;
        }
    }
}
