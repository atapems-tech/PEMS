namespace PEMS.Web.Definitions;

/// <summary>A value to convert: the SQL that reads it, the SQL type it is stored as (<see cref="RecordSql.Declared"/>) and the field type it was stored for
/// (null: not known).</summary>
public sealed record StoredValue(string Sql, string Declared, string? Type);

/// <summary>
/// the SQL that turns a stored value into the value of a field of another type, or into NULL when it does not fit. A value goes through one text form first
/// (<see cref="Text"/>), so every type has one way in and one way out. Only what comes back whole fits: 12.7 is no whole number, a text longer than the field
/// is not cut, and a date is a day of the Gregorian calendar written year first (a Persian year would be read as another day). Pure.
/// </summary>
public static class FieldConversion
{
    // the digits and the decimal point of the Persian and then the Arabic keyboard, each in the place of its twin
    private const string Digits = "01234567890123456789.";
    private const string DigitsFa = "۰۱۲۳۴۵۶۷۸۹٠١٢٣٤٥٦٧٨٩٫";
    private const string YesFa = "بله", NoFa = "خیر";

    private static string Name(string declared) => declared.Split('(')[0].ToLowerInvariant();

    /// <summary>The text form of a value: a date and time as ISO, a yes or no as true and false, a number with a point.</summary>
    public static string Text(StoredValue value) => Name(value.Declared) switch
    {
        "bit" => $"CASE {value.Sql} WHEN 1 THEN N'true' WHEN 0 THEN N'false' END",
        "float" or "real" => $"FORMAT(TRY_CONVERT(decimal(28,10), {value.Sql}), N'0.##########', N'en-US')",
        "date" or "datetime" or "datetime2" or "smalldatetime" or "datetimeoffset" or "money" or "smallmoney" => $"CONVERT(nvarchar(max), {value.Sql}, 126)",
        _ => $"CONVERT(nvarchar(max), {value.Sql})",
    };

    // with the digits 0 to 9; an empty text is no value
    private static string Trimmed(string text)
        => $"NULLIF(LTRIM(RTRIM(TRANSLATE(CONVERT(nvarchar(4000), {text}) COLLATE Latin1_General_100_BIN2, N'{DigitsFa}', N'{Digits}'))), N'')";

    /// <summary>
    /// The value of <paramref name="field"/> out of the text form <paramref name="text"/> (a column name: it is read more than once), which was stored for a
    /// field of type <paramref name="held"/> (null: not known).
    /// <paramref name="target"/> is the table and key of a lookup's target (null: not there, so no id fits).
    /// </summary>
    public static string To(ModelField field, string text, string? held, (string Table, string Key)? target)
    {
        var t = Trimmed(text);
        if (held == field.Type && field.Type is ("user" or "file" or "status" or "reference" or "choice")) return Fitting(text, field.SqlType);   // as it is
        return field.Type switch
        {
            "text" => Fitting(text, field.SqlType),
            "number" => Whole(t),
            "lookup" when held == "lookup" => Whole(t),
            "lookup" when target is { } to => $"(SELECT MAX(x.{to.Key}) FROM {to.Table} x WHERE x.{to.Key} = {Whole(t)})",
            "decimal" => Exact(t, field),
            "bool" => $"CAST(CASE WHEN LOWER({t}) IN (N'true', N'yes', N'1', N'{YesFa}') THEN 1 WHEN LOWER({t}) IN (N'false', N'no', N'0', N'{NoFa}') THEN 0 "
                + "END AS bit)",
            "date" => $"CONVERT(date, {Moment(t)})",
            "datetime" => Moment(t),
            "choice" when field.Titles.Count > 0 => Choice(text, field),
            _ => $"CAST(NULL AS {field.SqlType})",   // a person, a file, a status or a reference is no other type's value
        };
    }

    private static string Fitting(string text, string sqlType)
        => sqlType.EndsWith("(max)", StringComparison.OrdinalIgnoreCase) ? text
            : $"CASE WHEN DATALENGTH({text}) <= 2 * {sqlType[(sqlType.IndexOf('(') + 1)..^1]} THEN {text} END";

    private static string Whole(string t)
    {
        var number = $"TRY_CONVERT(decimal(38,10), {t})";
        return $"CASE WHEN {number} = FLOOR({number}) THEN TRY_CONVERT(int, {number}) END";
    }

    private static string Exact(string t, ModelField field)
    {
        var number = $"TRY_CONVERT({field.SqlType}, {t})";
        return $"CASE WHEN {number} = TRY_CONVERT(decimal(38,{Math.Max(10, field.Scale)}), {t}) THEN {number} END";
    }

    // a day alone, a time without seconds, and a space for the T are read too
    private static string Moment(string t)
        => $"CASE WHEN {t} LIKE N'[12][0-9][0-9][0-9]-[01][0-9]-[0-3][0-9]%' AND LEFT({t}, 2) IN (N'18', N'19', N'20', N'21') THEN TRY_CONVERT(datetime2, "
           + $"REPLACE({t}, N' ', N'T') + CASE LEN({t}) WHEN 10 THEN N'T00:00:00' WHEN 16 THEN N':00' ELSE N'' END, 126) END";

    // by its slug, else by its title in either language
    private static string Choice(string text, ModelField field)
    {
        var rows = field.Titles.Select((c, i) => $"({ModelAdoptions.Literal(c.Slug)}, {ModelAdoptions.Literal(c.En)}, {ModelAdoptions.Literal(c.Fa)}, {i})");
        return $"(SELECT TOP (1) c.[slug] FROM (VALUES {string.Join(", ", rows)}) c ([slug], [en], [fa], [place]) WHERE LTRIM(RTRIM({text})) IN (c.[slug], "
            + "c.[en], c.[fa]) "
               + $"ORDER BY CASE WHEN c.[slug] = LTRIM(RTRIM({text})) THEN 0 ELSE 1 END, c.[place])";
    }
}
