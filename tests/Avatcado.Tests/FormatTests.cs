namespace Avatcado.Tests;

public sealed class FormatTests
{
    public static IEnumerable<object[]> VatExamples()
    {
        foreach (var value in new[]
        {
            "ATU12345678", "BE0123456789", "BG123456789", "HR12345678901", "CY12345678A", "CZ12345678",
            "DK12345678", "EE123456789", "FI12345678", "FRAB123456789", "DE123456789", "EL123456789",
            "HU12345678", "IE1234567A", "IE1A12345B", "IT12345678901", "LV12345678901", "LT123456789",
            "LU12345678", "MT12345678", "NL123456789B01", "PL1234567890", "PT123456789", "RO12",
            "SK1234567890", "SI12345678", "ESA12345678", "SE123456789012", "XI123456789", "GB123456789012",
            "CHE-123.456.788 MWST", "LI123456788", "NO 123 456 785 MVA", "AU51824753556", "ABN 51 824 753 556",
            "de 000.000.000", "CH222222225", "DE111\u00a0111111"
        })
            yield return [value, FormatStatus.Recognized];
        foreach (var value in new[] { "US123", "ZZ123", "GR123456789" })
            yield return [value, FormatStatus.Unsupported];
        foreach (var value in new[]
        {
            "", "DE", "DE123", "DE12*34", "123456789", "BE2123456789", "NL123456789",
            "CHE123456789IVA", "LI320000001", "NO400000000", "NO123456780MVA", "AU51824753557"
        })
            yield return [value, FormatStatus.Malformed];
    }

    [Theory]
    [InlineData("CHE-123.456.788 MWST", "CH123456788")]
    [InlineData("LI123456788", "CH123456788")]
    [InlineData("ABN 51 824 753 556", "AU51824753556")]
    [InlineData("de 111.111.111", "DE111111111")]
    public void VatCheckReturnsTheCanonicalIdentity(string value, string expected)
    {
        Assert.Equal(FormatStatus.Recognized, NumberFormats.CheckVat(value, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("EL-123", "GR123")]
    [InlineData("gb 111 111 111 111", "GB111111111111")]
    public void EoriCheckReturnsTheCanonicalIdentity(string value, string expected)
    {
        Assert.Equal(FormatStatus.Recognized, NumberFormats.CheckEori(value, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [MemberData(nameof(VatExamples))]
    public void VatSyntaxIsIndependentOfRemoteRegistration(string value, FormatStatus expected) =>
        Assert.Equal(expected, NumberFormats.CheckVat(value));

    [Theory]
    [InlineData("NL12abc", FormatStatus.Recognized)]
    [InlineData("GB111111111111", FormatStatus.Recognized)]
    [InlineData("XI123", FormatStatus.Recognized)]
    [InlineData("el 123", FormatStatus.Recognized)]
    [InlineData("GR123", FormatStatus.Recognized)]
    [InlineData("NO123", FormatStatus.Unsupported)]
    [InlineData("AU51824753556", FormatStatus.Unsupported)]
    [InlineData("CH123456788", FormatStatus.Unsupported)]
    [InlineData("", FormatStatus.Malformed)]
    [InlineData("12", FormatStatus.Malformed)]
    [InlineData("GB123", FormatStatus.Malformed)]
    [InlineData("GB11111111111B", FormatStatus.Malformed)]
    [InlineData("NL1234567890123456", FormatStatus.Malformed)]
    public void EoriHasIndependentRules(string value, FormatStatus expected) =>
        Assert.Equal(expected, NumberFormats.CheckEori(value));
}
