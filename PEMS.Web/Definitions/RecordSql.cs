using System.Text;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The SQL of the record engine (SQL Server). Every identifier comes from a validated record type and is bracket-quoted; every value is a parameter.</summary>
public static class RecordSql
{
    public const string Schema = "mod";
    public static readonly Regex TypeKey = new("^[a-z][a-z0-9]*(-[a-z0-9]+)*$", RegexOptions.Compiled);
    public static readonly Regex FieldName = new("^[a-z][A-Za-z0-9]{0,63}$", RegexOptions.Compiled);
    public static readonly Regex Permission = new("^[A-Za-z][A-Za-z0-9]*(\\.[A-Za-z][A-Za-z0-9]*)+$", RegexOptions.Compiled);

    /// <summary>The system columns of every record table, by the camel-case name a definition uses.</summary>
    public static readonly IReadOnlyDictionary<string, string> SystemColumns = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["id"] = "Id", ["recordKey"] = "RecordKey", ["isActive"] = "IsActive", ["createdAtUtc"] = "CreatedAtUtc", ["createdBy"] = "CreatedBy", ["updatedAtUtc"] = "UpdatedAtUtc", ["updatedBy"] = "UpdatedBy",
    };

    /// <summary>The name of a property of an entity: a letter, then letters and digits.</summary>
    public static bool IsProperty(string? name) => name is { Length: > 0 and <= 64 } && char.IsAsciiLetter(name[0]) && name.All(char.IsAsciiLetterOrDigit);

    public static bool IsReserved(string name) => SystemColumns.Keys.Any(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase)) || string.Equals(name, "rowVersion", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// SCRUM-1258 (design §3.4d): the system columns of a model table, by the slug a definition uses (the column has the same name); <c>row-version</c> is never read. SCRUM-1303 (G-RD):
    /// <c>record-key</c> is a model's <c>recordKey</c>, the stable key of a shipped row.
    /// </summary>
    public static readonly IReadOnlyList<string> ModelSystemColumns = ["id", "record-key", "is-active", "created-at", "created-by", "updated-at", "updated-by"];

    /// <summary>SCRUM-1258: the engine's own name of a system column (the camel-case name of a record type) to the slug of the same column in a model table.</summary>
    private static readonly IReadOnlyDictionary<string, string> ModelSystemNames = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["id"] = "id", ["recordKey"] = "record-key", ["isActive"] = "is-active", ["createdAtUtc"] = "created-at", ["createdBy"] = "created-by", ["updatedAtUtc"] = "updated-at", ["updatedBy"] = "updated-by",
    };

    public static string TableName(string key)
    {
        if (!TypeKey.IsMatch(key) || key.Length > 100) throw new ArgumentException($"'{key}' is not a record type key.", nameof(key));
        return key.Replace('-', '_');
    }

    /// <summary>The table of a record type key: <c>[mod].[key_with_underscores]</c>; SCRUM-1258: of a model address <c>m.x</c>, its table <c>[m].[x]</c> (<see cref="ModelSql.Table"/>).</summary>
    public static string Quoted(string key) => IsModelKey(key, out var module, out var model)
        ? ModelAdoptions.TableOf(key)?.Table ?? ModelSql.Table(module, model)   // SCRUM-1302 (A7): an adopted model reads the entity's dbo table
        : $"[{Schema}].[{TableName(key)}]";

    /// <summary>SCRUM-1258: true when <paramref name="key"/> is the slug address of a model, <c>m.x</c> (two valid slugs); a record type key never has a dot.</summary>
    public static bool IsModelKey(string? key, out string module, out string model)
    {
        module = model = "";
        if (key is null || !key.Contains('.') || !Slug.TryParseKey(SlugKinds.Model, key, out var m, out _, out var x)) return false;
        module = m; model = x;
        return true;
    }

    /// <summary>SCRUM-1258: whether <paramref name="key"/> is the slug address of a model.</summary>
    public static bool IsModel(string? key) => IsModelKey(key, out _, out _);

    /// <summary>SCRUM-1258: a key a data source or action may name as its <c>recordType</c>: a record type key or the slug address of a model.</summary>
    public static bool IsTypeKey(string? key) => key is not null && (TypeKey.IsMatch(key) || IsModel(key));

    /// <summary>SCRUM-1258: a name a definition may use for a field: a record field name (camel case) or a slug (a field of a model).</summary>
    public static bool IsName(string? name) => name is not null && (FieldName.IsMatch(name) || Slug.IsValid(name));

    /// <summary>The column of a name a definition uses: a field keeps its name, a system column its Pascal-case name; anything else is refused. SCRUM-1258: in a model every name is a slug and so is its column.</summary>
    public static string Column(RecordType type, string name)
    {
        // SCRUM-1302 (A7): the column of the entity's property, as resolved from the EF metadata at start; unresolved or unmapped is refused (fail closed)
        if (type.Adopt is not null)
            return ModelAdoptions.TableOf(type.Key)?.Columns.GetValueOrDefault(name) ?? throw new ArgumentException($"'{name}' is not a mapped column of the adopted model {type.Key}.", nameof(name));
        if (type.IsModel)
        {
            if (ModelSystemColumns.Contains(name, StringComparer.Ordinal) || (type.Field(name) is not null && Slug.IsValid(name))) return $"[{name}]";
            throw new ArgumentException($"'{name}' is not a field of {type.Key}.", nameof(name));
        }
        if (SystemColumns.TryGetValue(name, out var system)) return $"[{system}]";
        if (type.Field(name) is not null && FieldName.IsMatch(name)) return $"[{name}]";
        throw new ArgumentException($"'{name}' is not a field of {type.Key}.", nameof(name));
    }

    /// <summary>
    /// SCRUM-1258: the name a definition uses for a system column the engine names in camel case (<c>id</c>, <c>isActive</c>, <c>createdAtUtc</c>, <c>createdBy</c>, <c>updatedAtUtc</c>, <c>updatedBy</c>):
    /// the same name for a record type, the slug (<c>is-active</c> ...) for a model. A model has no <c>recordKey</c>.
    /// </summary>
    public static string SystemName(RecordType type, string name)
        => !type.IsModel ? name : ModelSystemNames.TryGetValue(name, out var slug) ? slug : throw new ArgumentException($"A model has no system column '{name}'.", nameof(name));

    /// <summary>SCRUM-1258: the bracketed column of a system column the engine names in camel case (<see cref="SystemName"/>): <c>[IsActive]</c> in a record type, <c>[is-active]</c> in a model.</summary>
    public static string Sys(RecordType type, string name) => Column(type, SystemName(type, name));

    public static string EnsureSchema => $"IF SCHEMA_ID(N'{Schema}') IS NULL EXEC(N'CREATE SCHEMA [{Schema}]');";

    /// <summary>
    /// The SQL Server column type of a field type; every field column allows null (a column added later has no value in the old rows; required is the engine's rule). One mapping for the record
    /// types (schema mod) and the models of the modules (SCRUM-1252, <see cref="ModelSql"/>).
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
        "reference" => "nvarchar(160)",   // SCRUM-1302 (A8): target/id
        "file" => "nvarchar(400)",
        _ => "nvarchar(100)",   // choice, status
    };

    public static string CreateTable(RecordType type)
    {
        var sb = new StringBuilder();
        sb.Append("CREATE TABLE ").Append(Quoted(type.Key)).Append(" (")
          .Append("[Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_").Append(TableName(type.Key)).Append("] PRIMARY KEY, ")
          .Append("[RecordKey] nvarchar(100) NULL, [IsActive] bit NOT NULL CONSTRAINT [DF_").Append(TableName(type.Key)).Append("_IsActive] DEFAULT (1), ")
          .Append("[CreatedAtUtc] datetime2 NOT NULL CONSTRAINT [DF_").Append(TableName(type.Key)).Append("_CreatedAtUtc] DEFAULT (SYSUTCDATETIME()), [CreatedBy] nvarchar(256) NULL, ")
          .Append("[UpdatedAtUtc] datetime2 NULL, [UpdatedBy] nvarchar(256) NULL, [RowVersion] rowversion NOT NULL");
        foreach (var f in type.Fields) sb.Append(", [").Append(f.Name).Append("] ").Append(f.SqlType).Append(" NULL");
        sb.Append(");");
        return sb.ToString();
    }

    /// <summary>A shipped row is found again by its stable key: unique where it is set.</summary>
    public static string CreateRecordKeyIndex(RecordType type)
        => $"CREATE UNIQUE INDEX [UX_{TableName(type.Key)}_RecordKey] ON {Quoted(type.Key)} ([RecordKey]) WHERE [RecordKey] IS NOT NULL;";

    public static string AddColumn(RecordType type, RecordField field) => $"ALTER TABLE {Quoted(type.Key)} ADD [{field.Name}] {field.SqlType} NULL;";

    public const string TableExists = "SELECT CASE WHEN OBJECT_ID(@table, N'U') IS NULL THEN 0 ELSE 1 END;";

    /// <summary>The columns of a table with their declared type as the record engine writes it (nvarchar(200), decimal(18,2), int ...).</summary>
    public const string Columns = """
        SELECT c.name, t.name, c.max_length, c.precision, c.scale FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id WHERE c.object_id = OBJECT_ID(@table, N'U');
        """;

    /// <summary>The declared type of an existing column in the same words as <see cref="RecordField.SqlType"/>.</summary>
    public static string Declared(string type, int maxLength, int precision, int scale) => type switch
    {
        "nvarchar" => maxLength == -1 ? "nvarchar(max)" : $"nvarchar({maxLength / 2})",
        "decimal" or "numeric" => $"decimal({precision},{scale})",
        _ => type,
    };

    /// <summary>
    /// SCRUM-1250 (P1): the items of a SET list (<c>[A] = @p0, [B] = CASE WHEN [B] = 1 THEN 0 ELSE 1 END</c>), split at the commas outside parentheses and text literals; each item trimmed. Pure.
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
