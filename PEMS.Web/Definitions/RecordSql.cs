using System.Text.RegularExpressions;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The SQL of the record engine (SQL Server). Every identifier comes from a validated record type and is bracket-quoted; every value is a
/// parameter.</summary>
public static class RecordSql
{
    public static readonly Regex TypeKey = new("^[a-z][a-z0-9]*(-[a-z0-9]+)*$", RegexOptions.Compiled);
    public static readonly Regex FieldName = new("^[a-z][A-Za-z0-9]{0,63}$", RegexOptions.Compiled);
    public static readonly Regex Permission = new("^[A-Za-z][A-Za-z0-9]*(\\.[A-Za-z][A-Za-z0-9]*)+$", RegexOptions.Compiled);

    /// <summary>The name of a property of an entity: a letter, then letters and digits.</summary>
    public static bool IsProperty(string? name) => name is { Length: > 0 and <= 64 } && char.IsAsciiLetter(name[0]) && name.All(char.IsAsciiLetterOrDigit);

    /// <summary>The system columns a definition of a model may name; <c>row-version</c> is never read.</summary>
    public static readonly IReadOnlyList<string> ModelSystemColumns = Slug.SystemColumns.Where(c => c != "row-version").ToList();

    /// <summary>The table of a model address <c>m.x</c>: <c>[m].[x]</c>, or the table or view an adopted model reads.</summary>
    public static string Quoted(string key) => ModelAdoptions.TableOf(key)?.Table ?? (IsModelKey(key, out var module, out var model)
        ? ModelSql.Table(module, model) : throw new ArgumentException($"'{key}' is not a model.", nameof(key)));

    /// <summary>True when <paramref name="key"/> is the slug address of a model, <c>m.x</c> (two valid slugs); a record type key never has a dot.</summary>
    public static bool IsModelKey(string? key, out string module, out string model)
    {
        module = model = "";
        if (key is null || !key.Contains('.') || !Slug.TryParseKey(SlugKinds.Model, key, out var m, out _, out var x)) return false;
        module = m; model = x;
        return true;
    }

    /// <summary>Whether <paramref name="key"/> is the slug address of a model.</summary>
    public static bool IsModel(string? key) => IsModelKey(key, out _, out _);

    /// <summary>A key a data source or action may name as its <c>recordType</c>: a record type key or the slug address of a model.</summary>
    public static bool IsTypeKey(string? key) => key is not null && (TypeKey.IsMatch(key) || IsModel(key));

    /// <summary>A name a definition may use for a field: a record field name (camel case) or a slug (a field of a model).</summary>
    public static bool IsName(string? name) => name is not null && (FieldName.IsMatch(name) || Slug.IsValid(name));

    /// <summary>The column of a field or a system column; anything else is refused.</summary>
    public static string Column(RecordType type, string name)
    {
        // resolved from the EF metadata at start; unresolved or unmapped is refused (fail closed)
        if (type.Adopt is not null)
            return ModelAdoptions.TableOf(type.Key)?.Columns.GetValueOrDefault(name)
                ?? throw new ArgumentException($"'{name}' is not a mapped column of the adopted model {type.Key}.", nameof(name));
        return ModelSystemColumns.Contains(name, StringComparer.Ordinal) || (type.Field(name) is not null && Slug.IsValid(name)) ? $"[{name}]"
            : throw new ArgumentException($"'{name}' is not a field of {type.Key}.", nameof(name));
    }

    /// <summary>
    /// The SQL Server column type of a field type; every field column allows null (a column added later has no value in the old rows; required is the engine's
    /// rule).
    /// </summary>
    public static string SqlTypeOf(string type, int? maxLength, bool multiline, int precision, int scale) => type switch
    {
        "text" => maxLength is { } n ? $"nvarchar({n})" : multiline ? "nvarchar(max)" : "nvarchar(200)",
        "number" or "lookup" => "int",
        "decimal" => $"decimal({precision},{scale})",
        "date" => "date",
        "datetime" => "datetime2",
        "bool" => "bit",
        "user" => "nvarchar(256)",
        "reference" => "nvarchar(160)",   // target/id
        "file" => "nvarchar(400)",
        _ => "nvarchar(100)",   // choice, status
    };

    public const string TableExists = "SELECT CASE WHEN OBJECT_ID(@table, N'U') IS NULL THEN 0 ELSE 1 END;";

    /// <summary>The columns of a table with their declared type as the record engine writes it (nvarchar(200), decimal(18,2), int ...).</summary>
    public const string Columns = """
        SELECT c.name, t.name, c.max_length, c.precision, c.scale FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
        WHERE c.object_id = OBJECT_ID(@table, N'U');
        """;

    /// <summary>The declared type of an existing column in the same words as <see cref="RecordField.SqlType"/>.</summary>
    public static string Declared(string type, int maxLength, int precision, int scale) => type switch
    {
        "nvarchar" => maxLength == -1 ? "nvarchar(max)" : $"nvarchar({maxLength / 2})",
        "decimal" or "numeric" => $"decimal({precision},{scale})",
        _ => type,
    };

    /// <summary>
    /// the items of a SET list (<c>[A] = @p0, [B] = CASE WHEN [B] = 1 THEN 0 ELSE 1 END</c>), split at the commas outside parentheses and text literals; each
    /// item trimmed. Pure.
    /// </summary>
    public static IReadOnlyList<string> SplitSet(string set)
    {
        var items = new List<string>();
        var depth = 0;
        var inText = false;
        var start = 0;
        for (var i = 0; i < set.Length; i++)
        {
            var c = set[i];
            if (inText) { if (c == '\'') { if (i + 1 < set.Length && set[i + 1] == '\'') i++; else inText = false; } continue; }
            if (c == '\'') inText = true;
            else if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (c == ',' && depth == 0) { items.Add(set[start..i].Trim()); start = i + 1; }
        }
        if (set[start..].Trim() is { Length: > 0 } last) items.Add(last);
        return items.Where(i => i.Length > 0).ToList();
    }

    /// <summary>The ESCAPE form of a LIKE pattern: the user's text is a literal, never a wildcard.</summary>
    public static string Like(string text, bool start, bool end)
        => (start ? "%" : "") + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[") + (end ? "%" : "");
}
