namespace NeonDiskStudio.Core.Formatting;

public static class Csv
{
    /// <summary>
    /// Quotes a CSV text field (RFC 4180). Values starting with a character a
    /// spreadsheet would treat as a formula (<c>= + - @</c>, tab, CR) get a
    /// leading apostrophe, so a crafted volume label cannot run as a formula.
    /// </summary>
    public static string Field(string? value)
    {
        var s = value ?? string.Empty;
        if (s.Length > 0 && s[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
            s = "'" + s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }
}
