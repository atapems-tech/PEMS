using System.Collections;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Persistence.Context;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// SCRUM-1250 (ERP round 1): the rows of a shipped seed list of a module (a reference-data list with <c>recordType</c> a model and <c>addMissing</c>) written into an EF context of a test.
/// At start-up the record engine adds these rows with SQL; a test on the in-memory provider needs the same rows as entities: the model's adopted table names the entity, its columns the
/// properties, and a row is added when no stored row has the same values of the <c>addMissing</c> fields (so a second call adds nothing).
/// </summary>
public static class ShippedSeedRows
{
    // the in-memory provider knows only the table names a mapping writes; a table named after its set is known to SQL Server's conventions
    private static readonly Lazy<IModel> Tables = new(() => new PEMSDbContext(new DbContextOptionsBuilder<PEMSDbContext>().UseSqlServer("Server=none").Options).Model);

    public static async Task ApplyAsync(PEMSDbContext db, params string[] lists)
    {
        foreach (var name in lists)
        {
            var list = ShippedDefinitions.Payload("reference-data", name);
            var adopt = (JsonObject)ShippedDefinitions.Payload("model", list["recordType"]!.GetValue<string>())["adopt"]!;
            var table = adopt["table"]!["name"]!.GetValue<string>();
            var type = Tables.Value.GetEntityTypes().Single(t => t.GetTableName() == table).ClrType;
            var columns = ((JsonObject)adopt["columns"]!).Where(c => c.Value is JsonValue).ToDictionary(c => c.Key, c => c.Value!.GetValue<string>(), StringComparer.Ordinal);
            var identity = list["addMissing"]!.AsArray().Select(f => columns[f!.GetValue<string>()]).ToList();
            string Key(object row) => string.Join('\u001f', identity.Select(p => Convert.ToString(type.GetProperty(p)!.GetValue(row), CultureInfo.InvariantCulture)));
            var stored = (IEnumerable)typeof(DbContext).GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!.MakeGenericMethod(type).Invoke(db, null)!;
            var known = stored.Cast<object>().Select(Key).ToHashSet(StringComparer.Ordinal);
            foreach (var shipped in list["rows"]!.AsArray())
            {
                var values = ((JsonObject)shipped!["values"]!).ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);
                foreach (var d in list["defaults"] as JsonObject ?? []) values.TryAdd(d.Key, d.Value);
                var row = Activator.CreateInstance(type)!;
                foreach (var (slug, value) in values)
                {
                    var property = type.GetProperty(columns[slug])!;
                    property.SetValue(row, value is null ? null : Convert.ChangeType(value.ToString(), Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType, CultureInfo.InvariantCulture));
                }
                if (known.Add(Key(row))) db.Add(row);
            }
        }
        await db.SaveChangesAsync();
    }
}
