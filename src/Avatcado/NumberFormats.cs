using System.Text.RegularExpressions;

namespace Avatcado;

/// <summary>Local syntax result, independent of registration at a tax authority.</summary>
public enum FormatStatus
{
    /// <summary>The input does not match the applicable formatting rules.</summary>
    Malformed,
    /// <summary>The prefix is outside the formats supported by this client.</summary>
    Unsupported,
    /// <summary>The syntax is recognized. Registration status is still unknown.</summary>
    Recognized
}

/// <summary>Offline syntax and applicable checksum checks. No account or HTTP transport is needed.</summary>
public static class NumberFormats
{
    private static readonly HashSet<string> EoriCountries = new(
        ("AT BE BG CY CZ DE DK EE ES FI FR GB GR HR HU IE IT LT " +
         "LU LV MT NL PL PT RO SE SI SK XI").Split(' '), StringComparer.Ordinal);

    /// <summary>Check a VAT or GST identifier, including Swiss, Norwegian and Australian checksums.</summary>
    public static FormatStatus CheckVat(string? value) => CheckVat(value, out _);

    /// <summary>Check syntax and return the normalized VAT or GST identifier for comparing responses.</summary>
    /// <param name="value">Input including its country or register prefix.</param>
    /// <param name="normalized">Canonical form. Use only when the status is Recognized.</param>
    public static FormatStatus CheckVat(string? value, out string normalized)
    {
        var number = Strip(value);
        foreach (var suffix in new[] { "MWST", "TVA", "IVA", "MVA" })
        {
            if (!number.EndsWith(suffix, StringComparison.Ordinal)) continue;
            number = number[..^suffix.Length];
            break;
        }
        number = number switch
        {
            ['C', 'H', 'E', >= '0' and <= '9', ..] => "CH" + number[3..],
            ['L', 'I', >= '0' and <= '9', ..] => "CH" + number[2..],
            ['A', 'B', 'N', >= '0' and <= '9', ..] => "AU" + number[3..],
            _ => number
        };
        normalized = number;
        if (!HasPrefix(number)) return FormatStatus.Malformed;
        var prefix = number[..2];
        var id = number[2..];
        var pattern = prefix switch
        {
            "AT" => "U[0-9]{8}",
            "BE" => "[01][0-9]{9}",
            "BG" => "[0-9]{9,10}",
            "CY" => "[0-9]{8}[A-Z]",
            "CZ" => "[0-9]{8,10}",
            "DK" or "FI" or "HU" or "LU" or "MT" or "SI" => "[0-9]{8}",
            "CH" or "DE" or "EE" or "EL" or "NO" or "PT" => "[0-9]{9}",
            "ES" => "[A-Z0-9][0-9]{7}[A-Z0-9]",
            "FR" => "[A-Z0-9]{2}[0-9]{9}",
            "GB" or "LT" or "XI" => "[0-9]{9}(?:[0-9]{3})?",
            "AU" or "HR" or "IT" or "LV" => "[0-9]{11}",
            "IE" => "(?:[0-9]{7}[A-Z]{1,2}|[0-9][A-Z][0-9]{5}[A-Z])",
            "NL" => "[0-9]{9}B[0-9]{2}",
            "PL" or "SK" => "[0-9]{10}",
            "RO" => "[0-9]{2,10}",
            "SE" => "[0-9]{12}",
            _ => null
        };
        if (pattern is null) return FormatStatus.Unsupported;
        if (!Regex.IsMatch(id, @"\A" + pattern + @"\z", RegexOptions.CultureInvariant))
            return FormatStatus.Malformed;
        var checksum = prefix switch
        {
            "CH" => Weighted(id, [5, 4, 3, 2, 7, 6, 5, 4, 1]) % 11 == 0,
            "NO" => Weighted(id, [3, 2, 7, 6, 5, 4, 3, 2, 1]) % 11 == 0,
            "AU" => (Weighted(id, [10, 1, 3, 5, 7, 9, 11, 13, 15, 17, 19]) - 10) % 89 == 0,
            _ => true
        };
        return checksum ? FormatStatus.Recognized : FormatStatus.Malformed;
    }

    /// <summary>Check a customs identifier without inferring registration or VAT status.</summary>
    public static FormatStatus CheckEori(string? value) => CheckEori(value, out _);

    /// <summary>Check syntax and return the normalized EORI identifier for comparing responses.</summary>
    /// <param name="value">Input including its country prefix.</param>
    /// <param name="normalized">Canonical form. Use only when the status is Recognized.</param>
    public static FormatStatus CheckEori(string? value, out string normalized)
    {
        var number = Strip(value);
        if (number is ['E', 'L', >= '0' and <= '9', ..]) number = "GR" + number[2..];
        normalized = number;
        if (!HasPrefix(number) || number.Length > 17) return FormatStatus.Malformed;
        if (!EoriCountries.Contains(number[..2])) return FormatStatus.Unsupported;
        if (number.StartsWith("GB", StringComparison.Ordinal) && (number.Length < 14 || !number[2..].All(char.IsAsciiDigit)))
            return FormatStatus.Malformed;
        return FormatStatus.Recognized;
    }

    private static string Strip(string? value) =>
        new((value ?? "").Where(c => !char.IsWhiteSpace(c) && c is not ('.' or '-' or '\uFEFF'))
            .Select(char.ToUpperInvariant).ToArray());

    private static bool HasPrefix(string value) =>
        value.Length >= 3 && char.IsAsciiLetter(value[0]) && char.IsAsciiLetter(value[1]) &&
        value.All(char.IsAsciiLetterOrDigit);

    private static int Weighted(string digits, ReadOnlySpan<int> weights)
    {
        var total = 0;
        for (int i = 0; i < weights.Length; i++)
            total += (digits[i] - '0') * weights[i];
        return total;
    }
}
