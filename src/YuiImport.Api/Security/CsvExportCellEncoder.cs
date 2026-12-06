namespace YuiImport.Api.Security;

public static class CsvExportCellEncoder
{
    public static string Encode(string? value)
    {
        if (value is null) return string.Empty;

        // Neutralize spreadsheet formulas even when whitespace/control characters precede them.
        var firstSignificant = value.TrimStart().TrimStart('\uFEFF');
        if (firstSignificant.Length > 0 && firstSignificant[0] is '=' or '+' or '-' or '@')
            value = "'" + value;

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
