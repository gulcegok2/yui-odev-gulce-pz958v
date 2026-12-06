using YuiImport.Api.Security;

namespace YuiImport.IntegrationTests;

public sealed class SecurityHardeningTests
{
    [Theory]
    [InlineData("=HYPERLINK(\"https://attacker.invalid\")", "\"'=HYPERLINK(\"\"https://attacker.invalid\"\")\"")]
    [InlineData("  +1+1", "\"'  +1+1\"")]
    [InlineData("@SUM(A1:A2)", "\"'@SUM(A1:A2)\"")]
    [InlineData("\t=SUM(A1)", "\"'\t=SUM(A1)\"")]
    [InlineData("-2+3", "\"'-2+3\"")]
    [InlineData("plain, text", "\"plain, text\"")]
    [InlineData("a\"b", "\"a\"\"b\"")]
    public void CsvExportCellsAreQuotedAndFormulaSafe(string input, string expected) =>
        Assert.Equal(expected, CsvExportCellEncoder.Encode(input));
}
