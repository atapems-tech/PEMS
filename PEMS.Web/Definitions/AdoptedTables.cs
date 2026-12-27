using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// which tables a model may adopt, by what a table is and never by its name: it stands in a schema of the tables of the product (<see cref="Outside"/>, asked
/// when a definition is checked and when its table is registered), and it is a user table of this database (<see cref="NoTableAsync"/>, asked at registration).
/// A system view (<c>sys.sql_logins</c>, <c>dbo.sysusers</c>), a view, a synonym or a table of an engine is none. Its own table, its base, its side rows and
/// its link lists alike.
/// </summary>
public static class AdoptedTables
{
    private const string UserTables =
        "SELECT s.name, t.name FROM sys.tables t INNER JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE t.is_ms_shipped = 0;";

    /// <summary>The definition check of the columns and the schemas an adoption names.</summary>
    public static void Check(JsonNode? adopt, EntityCatalog catalog, IModel? model, List<DefinitionFieldError> errors)
    {
        AdoptedSecrets.Check(adopt, catalog, model, errors);
        if (ModelAdoption.Parse(adopt) is not { } parsed || Outside(parsed, catalog, model) is not { Count: > 0 } found) return;
        var names = string.Join(", ", found);
        errors.Add(new("/adopt", "foreign-schema", "Def_Err_Type",
            $"A model adopts only a table of the product: {names}.", $"مدل فقط جدولِ خودِ محصول را می‌پذیرد: {names}."));
    }

    /// <summary>The adopted tables in a schema where the product has no table, as <c>schema.table</c>.</summary>
    public static IReadOnlyList<string> Outside(ModelAdoption adopt, EntityCatalog catalog, IModel? model)
    {
        var schemas = (model?.GetEntityTypes() ?? []).Where(t => t.GetTableName() is not null).Select(t => t.GetSchema() ?? "dbo").Append("dbo")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return AdoptedSecrets.Tables(adopt, catalog, model).Where(t => !schemas.Contains(t.Schema ?? "dbo")).Select(t => $"{t.Schema}.{t.Table}")
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Why the tables or columns of an adoption are refused; null when they are not. An old column a changed field left counts too, its values are
    /// read once.</summary>
    public static string? Refused(string key, ModelAdoption adopt, EntityCatalog catalog, IModel model)
        => adopt.Earlier is { } earlier ? Refused(key, earlier, catalog, model)
            : AdoptedSecrets.Of(adopt, catalog, model) is { Count: > 0 } secrets ? $"a secret column is never adopted: {string.Join(", ", secrets)}."
            : Outside(adopt, catalog, model) is { Count: > 0 } outside ? $"no table of the product: {string.Join(", ", outside)}."
            : FixedAccess.Foreign(key, adopt, catalog, model, FixedModels.Shipped) is { Count: > 0 } foreign
                ? $"a table of a model with fixed access: {string.Join(", ", foreign)}."
            : null;

    /// <summary>The adopted tables that are no user table of the database, by model key; none where the database is not SQL Server, which reads no model. One
    /// query, and only for a table the EF model does not know.</summary>
    public static async Task<ILookup<string, string>> NoTableAsync(PEMSDbContext db, IEnumerable<RecordType> models, EntityCatalog catalog,
        CancellationToken ct)
    {
        static string Name(string? schema, string table) => $"{schema ?? "dbo"}.{table}";
        var known = db.Model.GetEntityTypes().Where(t => t.GetTableName() is not null).Select(t => Name(t.GetSchema(), t.GetTableName()!))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var asked = models.Where(m => m.Adopt is not null)
            .SelectMany(m => AdoptedSecrets.Tables(m.Adopt!.Earlier ?? m.Adopt, catalog, db.Model).Select(t => (m.Key, Table: Name(t.Schema, t.Table))))
            .Where(t => !known.Contains(t.Table)).ToList();
        if (asked.Count == 0 || !db.Database.IsSqlServer()) return Enumerable.Empty<(string Key, string Table)>().ToLookup(t => t.Key, t => t.Table);
        foreach (var row in await RecordDb.RowsAsync(db, UserTables, [], ["schema", "table"], ct)) known.Add($"{row["schema"]}.{row["table"]}");
        return asked.Where(t => !known.Contains(t.Table)).ToLookup(t => t.Key, t => t.Table, StringComparer.Ordinal);
    }
}
