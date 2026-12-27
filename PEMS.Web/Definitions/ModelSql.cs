using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The SQL of the model tables (SQL Server). Every name is a valid slug in brackets; anything else is refused.</summary>
public static class ModelSql
{
    /// <summary>The system columns of every model table, by slug, with their declaration (the names a model may not use for a field,
    /// <see cref="Slug.SystemColumns"/>).</summary>
    public static IReadOnlyList<(string Slug, string Type)> SystemColumns { get; } =
    [
        ("id", "int"), ("record-key", "nvarchar(100)"), ("is-active", "bit"), ("created-at", "datetime2"), ("created-by", "nvarchar(256)"),
            ("updated-at", "datetime2"), ("updated-by", "nvarchar(256)"), ("row-version", "timestamp"),
    ];

    /// <summary>A slug as a bracketed SQL name.</summary>
    public static string Name(string slug) => Slug.IsValid(slug) ? "[" + slug + "]" : throw new ArgumentException($"'{slug}' is not a slug.", nameof(slug));

    /// <summary>The name of the column a field gets in a table the model adopts: <c>x-</c> and its slug, so it is never one of the old columns (names there
    /// differ by more than case).</summary>
    public static string OwnColumn(string slug) => "x-" + Slugged(slug);

    /// <summary>The table of a model: <c>[module].[model]</c>.</summary>
    public static string Table(string module, string model) => Name(module) + "." + Name(model);

    /// <summary>What an administrator does when the login of the application may not create schemas (docs/deployment/CODE_FIRST_DATABASE.md, "Rights of the
    /// database login").</summary>
    public const string NoSchemaRight = "the database login may not create schemas; make it db_owner of this database (ALTER ROLE db_owner ADD MEMBER "
        + "[login-user]) or GRANT CREATE SCHEMA TO [login-user]. The module's tables wait until then; nothing else is affected.";

    public static string EnsureSchema(string module) => $"IF SCHEMA_ID(N'{Slugged(module)}') IS NULL EXEC(N'CREATE SCHEMA {Name(module)}');";

    private static string Slugged(string slug) => Slug.IsValid(slug) ? slug : throw new ArgumentException($"'{slug}' is not a slug.", nameof(slug));

    public static string CreateTable(ModelTable t)
    {
        var x = Slugged(t.Slug);
        var sb = new StringBuilder();
        sb.Append("CREATE TABLE ").Append(Table(t.Module, t.Slug)).Append(" (")
          .Append("[id] int IDENTITY(1,1) NOT NULL CONSTRAINT [pk-").Append(x).Append("] PRIMARY KEY, ")
          .Append("[is-active] bit NOT NULL CONSTRAINT [df-").Append(x).Append("-is-active] DEFAULT (1), ")
          .Append("[created-at] datetime2 NOT NULL CONSTRAINT [df-").Append(x)
              .Append("-created-at] DEFAULT (SYSUTCDATETIME()), [created-by] nvarchar(256) NULL, ")
          .Append("[updated-at] datetime2 NULL, [updated-by] nvarchar(256) NULL, [row-version] rowversion NOT NULL, [record-key] nvarchar(100) NULL");
        foreach (var f in t.Fields) sb.Append(", ").Append(Name(f.Slug)).Append(' ').Append(f.SqlType).Append(" NULL");
        sb.Append(");");
        foreach (var f in t.Fields.Where(f => t.Changed.ContainsKey(f.Slug))) sb.Append(' ').Append(MarkType(t.Table, t.ColumnOf(f.Slug), f.Type));
        return sb.ToString();
    }

    /// <summary>The system column <c>record-key</c> on a table made before it (a moved record table has it from RecordKey).</summary>
    public static string AddRecordKey(ModelTable t) => $"ALTER TABLE {Table(t.Module, t.Slug)} ADD [record-key] nvarchar(100) NULL;";

    /// <summary>A shipped row is found again by its stable key, unique where it is set (as a record type's <c>UX_..._RecordKey</c>).</summary>
    public const string RecordKeyIndex = "ux-record-key";

    public static string CreateRecordKeyIndex(ModelTable t)
        => $"CREATE UNIQUE INDEX [{RecordKeyIndex}] ON {Table(t.Module, t.Slug)} ([record-key]) WHERE [record-key] IS NOT NULL;";

    public static string AddColumn(ModelTable t, ModelField f)
        => $"ALTER TABLE {t.Table} ADD [{t.ColumnOf(Slugged(f.Slug))}] {f.SqlType} NULL;"
            + (t.Changed.ContainsKey(f.Slug) ? " " + MarkType(t.Table, t.ColumnOf(f.Slug), f.Type) : "");

    public static string WidenColumn(ModelTable t, ModelField f) => $"ALTER TABLE {t.Table} ALTER COLUMN [{t.ColumnOf(Slugged(f.Slug))}] {f.SqlType} NULL;";

    /// <summary>
    /// the extended property that says which field type a column holds, set on the columns of changed fields only. Two types may share one SQL type (a text of
    /// 100 and a choice), and by it a change that was done is not done again, on any database, whatever the definition of the day says it came from.
    /// </summary>
    public const string TypeMark = "pems-type";

    /// <summary>Writes <see cref="TypeMark"/> on a column that has none; <paramref name="table"/> is <c>[schema].[table]</c>.</summary>
    public static string MarkType(string table, string column, string type)
    {
        var names = table[1..^1].Split("].[");
        string Literal(int part) => ModelAdoptions.Literal(names[part].Replace("]]", "]", StringComparison.Ordinal));
        return $"EXEC sys.sp_addextendedproperty N'{TypeMark}', {ModelAdoptions.Literal(type)}, N'SCHEMA', {Literal(0)}, N'TABLE', {Literal(1)}, N'COLUMN', "
            + $"{ModelAdoptions.Literal(column)};";
    }

    /// <summary>The marks of the columns of the table @p0.</summary>
    public const string TypeMarks = "SELECT c.name, CONVERT(nvarchar(40), p.value) FROM sys.extended_properties p INNER JOIN sys.columns c ON c.object_id = "
        + "p.major_id AND c.column_id = p.minor_id "
        + "WHERE p.class = 1 AND p.name = N'" + TypeMark + "' AND p.major_id = OBJECT_ID(@p0, N'U');";

    /// <summary>The name of an index: <c>ux-</c> (unique) or <c>ix-</c> and its field slugs; a name longer than 128 is cut and ends in a short hash of the
    /// whole.</summary>
    public static string IndexName(ModelIndex index)
    {
        var name = (index.Unique ? "ux-" : "ix-") + string.Join("-", index.Fields.Select(Slugged));
        if (name.Length <= 128) return name;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..8].ToLowerInvariant();
        return name[..119].TrimEnd('-') + "-" + hash;
    }

    public static string CreateIndex(ModelTable t, ModelIndex index)
        => $"CREATE {(index.Unique ? "UNIQUE " : "")}INDEX [{IndexName(index)}] ON {Table(t.Module, t.Slug)} ({string.Join(", ", index.Fields.Select(Name))});";

    public const string Columns = RecordSql.Columns;

    public const string IndexNames = "SELECT i.name FROM sys.indexes i WHERE i.object_id = OBJECT_ID(@p0, N'U') AND i.name IS NOT NULL;";

    /// <summary>The SQL type of the one column of the query @p0, without running it.</summary>
    public const string ReadType = "SELECT TOP (1) system_type_name FROM sys.dm_exec_describe_first_result_set(@p0, NULL, 0) WHERE error_number IS NULL;";

    /// <summary>A row when the column @p1 of the table @p0 takes no NULL and has no default: its type, and 1 when it is part of a foreign key or a unique
    /// index.</summary>
    public const string RequiredColumn = """
        SELECT TYPE_NAME(c.system_type_id), CASE WHEN EXISTS (SELECT 1 FROM sys.foreign_key_columns f
        WHERE f.parent_object_id = c.object_id AND f.parent_column_id = c.column_id)
            OR EXISTS (SELECT 1 FROM sys.index_columns k INNER JOIN sys.indexes i ON i.object_id = k.object_id AND i.index_id = k.index_id
                WHERE k.object_id = c.object_id AND k.column_id = c.column_id AND k.is_included_column = 0 AND i.is_unique = 1) THEN 1 ELSE 0 END
        FROM sys.columns c
        WHERE c.object_id = OBJECT_ID(@p0, N'U') AND c.name = @p1 AND c.is_nullable = 0 AND c.default_object_id = 0 AND c.is_identity = 0 AND c.is_computed = 0;
        """;

    /// <summary>The login may not alter an adopted table: what it means and what an administrator does.</summary>
    public static string NoAlterRight(string table)
        => $"the database login may not alter {table}, so a new field has no column yet: the model works on without it, it reads empty and takes no value. "
            + $"GRANT ALTER ON {table} TO [login-user]; the next start adds it."
            + $" | کاربر پایگاه داده اجازه تغییر {table} را ندارد، پس فیلد تازه هنوز ستونی ندارد: مدل بدون آن کار می‌کند، فیلد خالی خوانده می‌شود و مقداری "
            + $"نمی‌گیرد. دستور GRANT ALTER ON {table} TO [login-user] را اجرا کنید؛ شروع بعدی آن را می‌افزاید.";

    /// <summary>The indexes of the table @p0 and the columns each covers.</summary>
    public const string IndexColumns = "SELECT i.name, c.name FROM sys.indexes i INNER JOIN sys.index_columns k ON k.object_id = i.object_id AND k.index_id = "
        + "i.index_id "
        + "INNER JOIN sys.columns c ON c.object_id = k.object_id AND c.column_id = k.column_id "
        + "WHERE i.object_id = OBJECT_ID(@p0, N'U') AND i.name IS NOT NULL;";

    /// <summary>One row of <c>[admin].[schema-ledger]</c>, written only when the ledger table exists (it is itself made by this applier from the admin module);
    /// @p9 is the change set or null.</summary>
    public const string Ledger = """
        IF OBJECT_ID(N'[admin].[schema-ledger]', N'U') IS NOT NULL
        INSERT INTO [admin].[schema-ledger] ([module], [model], [version], [change], [target], [sql], [result], [error], [created-by], [change-set])
        VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9);
        """;
}
