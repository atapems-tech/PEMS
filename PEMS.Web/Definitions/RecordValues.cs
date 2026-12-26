using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

/// <summary>Value conversion and checks shared by the record providers and handlers.</summary>
public static class RecordValues
{
    /// <summary>The value of <paramref name="text"/> for a field; false when it does not fit (type, size or range).</summary>
    public static bool TryConvert(RecordField field, string? text, string? userName, out object? value)
    {
        value = Convert(field, text, userName);
        if (value is not EntityJson.NotConvertible) return true;
        value = null;
        return false;
    }

    /// <summary>A posted value or a default converted for a field: null for empty, <see cref="EntityJson.NotConvertible"/> when it does not fit or breaks the field's limits.</summary>
    public static object? Convert(RecordField field, string? text, string? userName)
    {
        if (text is "$user") return field.IsText ? userName : new EntityJson.NotConvertible();
        if (field.Type == "date" && text is "$now" or "$utcnow") return DateTime.Today;
        if (field.Normalize is { } steps) text = FieldNormalize.Apply(steps, text);   // SCRUM-1250 (wave 2, P16): before the size check, so a cut text fits
        var value = EntityJson.Convert(field.ClrType, text);
        if (value is EntityJson.NotConvertible) return value;
        value = FieldNormalize.Clamp(field, value);   // SCRUM-1250 (wave 2, P13)
        if (value is string s)
        {
            if (field.Type == ModelReferences.Type) return ModelReferences.Fit(field, s) ?? (object)new EntityJson.NotConvertible();   // SCRUM-1302 (A8): target/id of a listed target
            var max = field.Type switch { "text" => field.MaxLength ?? (field.Multiline ? int.MaxValue : 200), "user" => 256, "file" => 400, _ => 100 };
            if (s.Length > max) return new EntityJson.NotConvertible();
            // SCRUM-1260 (design §3.1: the model owns its list of choices, the reference data inside the model): a model's choice field takes the value of one of its choices only
            if (field.Type == "choice" && field.Choices is { Count: > 0 } choices && !choices.Any(c => string.Equals(c.Value, s, StringComparison.Ordinal))) return new EntityJson.NotConvertible();
        }
        if (value is int or decimal)
        {
            var n = System.Convert.ToDecimal(value, CultureInfo.InvariantCulture);
            if (field.Min is { } min && n < min || field.Max is { } mx && n > mx) return new EntityJson.NotConvertible();
        }
        return value;
    }

    /// <summary>
    /// SCRUM-1270: a value a row already holds (kept on an edit, or copied from another row): a choice that is not, or no longer, one of the field's choices stays valid (a choice removed from the
    /// model later, a value a customer added to a value list before the module was converted); every other check is <see cref="Convert"/>'s.
    /// </summary>
    public static object? ConvertHeld(RecordField field, string? text, string? userName)
        => Convert(field.Type == "choice" && field.Choices is not null ? field with { Choices = null } : field, text, userName);

    /// <summary>SCRUM-1385: a posted value that did not convert, or the default of a field with <c>defaultInsteadOfRefuse</c> in its place.</summary>
    public static object? OrDefault(RecordField field, object? value, string? userName)
        => value is EntityJson.NotConvertible && field.DefaultForInvalid ? Default(field, field.Default, userName) : value;

    public static object? Default(RecordField field, JsonNode? node, string? userName)
        => node is null or JsonObject ? null :   // SCRUM-1250 (wave 2, P13): an object default ({ next }) is worked out by the write
            EntityJson.Str(node) == GuidDefault ? field.IsText ? Guid.NewGuid().ToString("D", CultureInfo.InvariantCulture) : new EntityJson.NotConvertible() :
            Convert(field, EntityJson.Str(node) ?? node.ToJsonString(), userName);

    /// <summary>SCRUM-1089: the default that is a new unique identifier for each row, on a text field (a column that joins the versions of one record). A posted value is never read as it.</summary>
    public const string GuidDefault = "$guid";

    /// <summary>SCRUM-1250 (E5): the default that is the employee id of the signed-in user, on a number or lookup field (the old services stored the raiser's employee); none leaves the field empty.</summary>
    public const string EmployeeDefault = "$employee";

    /// <summary>SCRUM-1250 (E5): <see cref="Default(RecordField, JsonNode?, string?)"/>, where <see cref="EmployeeDefault"/> is <paramref name="employee"/> (read once by the caller) on a number or lookup field.</summary>
    public static object? Default(RecordField field, JsonNode? node, string? userName, int? employee)
        => EntityJson.Str(node) == EmployeeDefault
            ? field.Type is "number" or "lookup" ? employee : new EntityJson.NotConvertible()
            : Default(field, node, userName);

    /// <summary>SCRUM-1250 (wave 2): the default that is the user id of the signed-in user, on a number or lookup field (an action's <c>defaults</c>).</summary>
    public const string UserIdDefault = "$userId";

    public static object? Default(RecordField field, JsonNode? node, string? userName, int? employee, int? userId)
        => EntityJson.Str(node) == UserIdDefault
            ? field.Type is "number" or "lookup" ? userId : new EntityJson.NotConvertible()
            : Default(field, node, userName, employee);

    public static object? Shown(object? v) => v switch { DBNull or null => null, DateTime d => d.ToString("s", CultureInfo.InvariantCulture), byte[] => null, _ => v };
}

/// <summary>
/// SCRUM-35: computed fields of a record type: expressions (ADR-0015) over <c>values</c>, the record's fields as the deny rules see them (dates as ISO text, numbers), and (SCRUM-1027)
/// <c>settings</c>, the newest active row of the settings record type the field names (<c>"settings": "x-settings"</c>); while that row is missing the field is left empty. SCRUM-1425:
/// <c>choices</c>, the title of the choice each field with choices holds (<c>choices.kind.fa</c>), so a stored text of it changes with the choices of the model.
/// </summary>
public static class RecordComputed
{
    public static readonly IReadOnlyCollection<string> Roots = ["values", "settings", "choices"];

    /// <summary>Works out the computed fields of <paramref name="type"/> in declaration order (a later one sees the earlier results) into <paramref name="row"/>; the name of the first field whose result does not fit, else null.
    /// <paramref name="settings"/> holds the settings rows by record type key (<see cref="RecordRules.SettingsAsync"/>).</summary>
    public static string? Apply(RecordType type, Dictionary<string, object?> row, string? userName, DateTime now, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>? settings = null)
    {
        foreach (var field in type.Fields.Where(f => f.Compute is not null))
        {
            object? result;
            IReadOnlyDictionary<string, object?>? settingsRow = null;
            if (field.ComputeSettings is { } read && (settings is null || !settings.TryGetValue(read.Key, out settingsRow))) { row[field.Name] = null; continue; }
            try
            {
                var values = row.ToDictionary(r => r.Key, r => r.Value is DateTime d ? (object?)d.ToString("s", CultureInfo.InvariantCulture) : r.Value, StringComparer.Ordinal);
                result = ExpressionCompiler.Compile(field.Compute!, Roots).Evaluate(new ExpressionContext(new Dictionary<string, object?>
                    { ["values"] = values, ["settings"] = settingsRow is null ? new Dictionary<string, object?>() : RecordRules.Shown(settingsRow), ["choices"] = Chosen(type, row) }, now));
            }
            catch (ExpressionException) { return field.Name; }
            var text = result switch
            {
                null => null,
                double n => n.ToString("R", CultureInfo.InvariantCulture),
                bool b => b ? "true" : "false",
                string s => s,
                _ => null,
            };
            var value = RecordValues.Convert(field, text, userName);
            if (value is EntityJson.NotConvertible) return field.Name;
            row[field.Name] = value;
        }
        return null;
    }

    /// <summary>SCRUM-1425: by field, the titles (<c>en</c>, <c>fa</c>) of the choice the row holds; empty for a word that is none of the choices.</summary>
    private static Dictionary<string, object?> Chosen(RecordType type, IReadOnlyDictionary<string, object?> row)
        => type.Fields.Where(f => f.Choices is { Count: > 0 }).ToDictionary(f => f.Name, f =>
        {
            var value = row.GetValueOrDefault(f.Name);
            var held = f.Choices!.FirstOrDefault(c => c.Value == EntityJson.Show(value) || value is decimal d && decimal.TryParse(c.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) && n == d);   // 0.80 is 0.8
            return (object?)new Dictionary<string, object?> { ["en"] = held?.En, ["fa"] = held?.Fa };
        }, StringComparer.Ordinal);
}

/// <summary>
/// SCRUM-35: number patterns of text fields. A pattern is fixed text (letters, digits, <c>- / . _</c>) with the date parts <c>{yyyy}</c> <c>{mm}</c> (Gregorian) and <c>{jyyyy}</c> <c>{jmm}</c> (Jalali), ending with
/// <c>{seq:N}</c>: the next number among the rows that share the same prefix (so <c>{jyyyy}</c> restarts every Jalali year), at least N digits. The record engine works the number out inside the insert,
/// under an update lock, so two users never get the same number.
/// </summary>
public static class RecordNumbering
{
    public static readonly Regex Pattern = new(@"^([A-Za-z0-9/._-]|\{(yyyy|mm|jyyyy|jmm)\})*\{seq:[1-9]\}$", RegexOptions.Compiled);

    /// <summary>
    /// SCRUM-1302 (E1-A6 part b, A9): a model's pattern may also hold lookup tokens <c>{field:space.key}</c> (the field <c>key</c> of the row the lookup <c>space</c> points to); since the
    /// counter counts by prefix, a token gives a sequence of its own per value (per space) with no table of its own.
    /// </summary>
    public static readonly Regex ModelPattern = new(@"^([A-Za-z0-9/._-]|\{(yyyy|mm|jyyyy|jmm)\}|\{field:[a-z][a-z0-9]*(-[a-z0-9]+)*\.[a-z][a-z0-9]*(-[a-z0-9]+)*\})*\{seq:[1-9]\}$", RegexOptions.Compiled);

    private static readonly Regex Token = new(@"\{field:([a-z0-9.-]+)\}", RegexOptions.Compiled);

    /// <summary>
    /// SCRUM-1250 (E10 of the MOC pilot): the token <c>{field:x.id}</c> is the id of the row the lookup <c>x</c> points to, that is the lookup's own value, so it works for a lookup to a model
    /// and to a platform entity alike (<c>MOC-{field:project.id}-{seq:4}</c>: a sequence per project).
    /// </summary>
    public const string IdToken = "id";

    /// <summary>SCRUM-1302 (A9): the token paths of a pattern (<c>space.key</c>), in order.</summary>
    public static IReadOnlyList<string> Tokens(string? pattern) => pattern is null ? [] : Token.Matches(pattern).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>SCRUM-1302 (A9): the prefix with the token values of <paramref name="tokens"/> filled in (by path).</summary>
    public static string Prefix(string pattern, DateTime now, IReadOnlyDictionary<string, string> tokens)
        => Prefix(Token.Replace(pattern, m => tokens.GetValueOrDefault(m.Groups[1].Value) ?? ""), now);
    private static readonly System.Globalization.PersianCalendar Jalali = new();

    /// <summary>The prefix of a pattern on <paramref name="now"/> (everything before {seq:N}).</summary>
    public static string Prefix(string pattern, DateTime now)
        => pattern[..pattern.LastIndexOf("{seq:", StringComparison.Ordinal)]
            .Replace("{yyyy}", now.Year.ToString("0000", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{mm}", now.Month.ToString("00", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{jyyyy}", Jalali.GetYear(now).ToString("0000", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{jmm}", Jalali.GetMonth(now).ToString("00", CultureInfo.InvariantCulture), StringComparison.Ordinal);

    /// <summary>
    /// SCRUM-1250 (review finding 11): the extra condition of the sequence for a field with <c>numberingScope</c>: each scope field equals the value <paramref name="row"/> holds (<c>IS NULL</c> for an empty one); the values are
    /// added to <paramref name="parameters"/> as the next parameters. Empty for a field without a scope.
    /// </summary>
    public static string ScopeWhere(RecordType type, RecordField field, IReadOnlyDictionary<string, object?> row, List<object?> parameters)
    {
        return string.Concat((field.NumberingScope ?? []).Select(s => " AND " + RecordSql.Column(type, s) + (row.GetValueOrDefault(s) is null or "" ? " IS NULL" : " = " + RecordDb.Param(parameters, row[s]))));
    }

    /// <summary>The least number of digits of the sequence.</summary>
    public static int Width(string pattern) => pattern[^2] - '0';

    /// <summary>The SQL expression of the next number (prefix in parameter <paramref name="prefixParam"/>), read under an update lock; used inside the INSERT of record.create.</summary>
    public static string NextSql(RecordType type, RecordField field, string prefixParam, int prefixLength, string scopeWhere = "")
    {
        var column = RecordSql.Column(type, field.Name);
        var seq = $"CAST((SELECT ISNULL(MAX(TRY_CONVERT(bigint, SUBSTRING({column}, {prefixLength + 1}, 18))), 0) + 1 FROM {RecordSql.Quoted(type.Key)} WITH (UPDLOCK, HOLDLOCK) WHERE LEFT({column}, {prefixLength}) = {prefixParam} AND LEN({column}) > {prefixLength}{scopeWhere}) AS nvarchar(20))";
        var width = Width(field.Numbering!);
        return $"{prefixParam} + RIGHT(REPLICATE(N'0', {width}) + {seq}, CASE WHEN LEN({seq}) > {width} THEN LEN({seq}) ELSE {width} END)";
    }
}
