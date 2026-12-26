using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1398: the choices of a lookup field of another model, on record-options:
//   { "recordType": "shop.supplier", "label": "name", "model": "shop.order", "field": "supplier" }
// When that field reads its label with the model's right ("labelWith": "model"), a reader of the model reads the choices too: the id, the label the field itself shows (its targetLabel) and which rows are
// active, nothing else. A part that reads more, or another table, falls back to the rights of the rows themselves.

/// <summary>The gate of the choices of another model's lookup field (<c>model</c> and <c>field</c> of record-options).</summary>
public static class RecordChoicesOf
{
    public const string Model = "model", Field = "field";

    /// <summary>The definition check: the two come together, a model address and a field name.</summary>
    public static void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?[Model] is null && parameters?[Field] is null) return;
        if (!RecordSql.IsModelKey(EntityJson.Str(parameters![Model]), out _, out _) || !RecordSql.IsName(EntityJson.Str(parameters[Field])))
            errors.WrongType("/" + Model, "model (module.model) and field (its lookup field with labelWith model) come together.");
    }

    public static async Task<(RecordType? Type, bool May)> GateAsync(IServiceProvider services, IReadOnlyDictionary<string, string?> parameters, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var own = parameters.Where(p => p.Key != Model && p.Key != Field).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        if (parameters.GetValueOrDefault(Model) is { Length: > 0 } modelKey && parameters.GetValueOrDefault(Field) is { Length: > 0 } fieldName)
        {
            var registry = services.GetRequiredService<RecordTypeRegistry>();
            if (await registry.GetAsync(modelKey, ct) is { IsModel: true } model && await registry.GetAsync(parameters.GetValueOrDefault("recordType"), ct) is { Fixed: false } type
                && Covers(services, model.Field(fieldName), type, own) && await RecordAccess.CanReadAsync(services, model, roles, ct)) return (RecordAccess.EveryRow(type), true);
        }
        return await RecordFieldGrants.GateAsync(services, own, roles, ct);
    }

    /// <summary>Whether the field points to the table of <paramref name="type"/>, reads its label with its model, and the choices read no more than that label.</summary>
    private static bool Covers(IServiceProvider services, RecordField? field, RecordType type, IReadOnlyDictionary<string, string?> parameters)
    {
        if (field is not { Type: "lookup", LabelByModel: true, TargetLabel: { } label } || RecordFieldGrants.SourceNames(type, parameters) is not { } names)
            return false;
        var read = names.Where(n => n is not ("id" or "is-active")).ToList();
        if (field.Target == type.Key) return read.All(RecordLookups.Names(label).Contains);
        if (RecordEntityLookups.EntityName(field.Target) is not { } entityName || ModelAdoptions.TableOf(type.Key) is not { } table
            || RecordRowAccess.EntityTable(services.GetRequiredService<PEMSDbContext>().Model, entityName) is not { } target || target.Table != table.Table) return false;
        var shown = RecordLookups.Names(label).Select(n => target.Columns.GetValueOrDefault(n)).ToHashSet(StringComparer.Ordinal);
        return read.All(n => table.Columns.GetValueOrDefault(n) is { } column && shown.Contains(column));
    }
}
