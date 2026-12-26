using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// The row a computed field reads as <c>settings.x</c>. <c>"settings": "shop.limits"</c> is the newest active row of that model (SCRUM-1027). SCRUM-1417: a table of steps is
/// <c>"settings": { "recordType": "shop.price-step", "upTo": "limit", "of": "amount" }</c>: the active row with the smallest <c>limit</c> that is not under the record's <c>amount</c>; a row without a
/// limit is the last step. So the limits stand in a table an administrator edits, never in the expression.
/// </summary>
public sealed record ComputedSettings(string RecordType, string? UpTo, string? Of)
{
    private static readonly CatalogInputs Properties = CatalogInputs.Of("field.settings");

    /// <summary>The key of the read row in the settings a compute gets.</summary>
    public string Key => UpTo is null ? RecordType : $"{RecordType} {UpTo} {Of}";

    /// <summary>The settings a field names; null when it names none that can be read.</summary>
    public static ComputedSettings? Parse(JsonNode? node) => node switch
    {
        JsonObject o when EntityJson.Str(o["recordType"]) is { } type && EntityJson.Str(o["upTo"]) is { } limit && EntityJson.Str(o["of"]) is { } value => new(type, limit, value),
        _ when EntityJson.Str(node) is { } key => new(key, null, null),
        _ => null,
    };

    /// <summary>Whether an expression reads the root <c>settings</c>, in either way of writing it.</summary>
    public static bool Asked(string? expression) => ExpressionCompiler.TryCompile(expression ?? "", out var compiled, out _) && compiled!.Roots.Contains("settings");

    /// <summary>The definition check of the settings of a computed field; <paramref name="fields"/> are the names of the record's fields.</summary>
    public static void Check(JsonNode? node, string at, IEnumerable<string?> fields, List<DefinitionFieldError> errors)
    {
        if (node is JsonObject o)
            foreach (var name in Properties.Unknown(o)) errors.Add(new($"{at}/{name}", "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a property of the settings of a computed field."));
        if (Parse(node) is not { } settings || !RecordSql.IsTypeKey(settings.RecordType))
            errors.Add(new(at, "wrong-type", "Def_Err_Type", "settings is the key of a record type or the address of a model (module.model), or { recordType, upTo, of } for the row of a table of steps."));
        else if (settings.Of is { } value && !fields.Contains(value))
            errors.Add(new(at + "/of", "unknown-field", "Def_Err_UnknownField", "of names the field of this record that is compared with the limits."));
    }

    /// <summary>The rows the computed fields of <paramref name="type"/> read for this <paramref name="row"/>, by <see cref="Key"/>; a missing row has no entry.</summary>
    public static async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>?> ReadAsync(IServiceProvider services, PEMSDbContext db, RecordType type,
        IReadOnlyDictionary<string, object?> row, CancellationToken ct)
    {
        var asked = type.Fields.Where(f => f.Compute is not null).Select(f => f.ComputeSettings).OfType<ComputedSettings>().Distinct().ToList();
        if (asked.Count == 0) return null;
        var found = await RecordRules.SettingsAsync(services, db, asked.Where(s => s.UpTo is null).Select(s => s.RecordType), ct);
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        foreach (var step in asked.Where(s => s.UpTo is not null))
            if (row.GetValueOrDefault(step.Of!) is { } value and not DBNull && await registry.GetAsync(step.RecordType, ct) is { } steps && RecordFields.Of(steps, step.UpTo!) is not null)
            {
                var names = RecordFields.All(steps);
                var rows = await RecordDb.RowsAsync(db, StepSql(steps, step.UpTo!), [value], names, ct);
                if (rows.Count == 1) found[step.Key] = rows[0];
            }
        return found;
    }

    /// <summary>The read of the step a value (<c>@p0</c>) falls in.</summary>
    public static string StepSql(RecordType steps, string upTo)
    {
        var limit = RecordSql.Column(steps, upTo);
        return $"SELECT TOP (1) {string.Join(", ", RecordFields.All(steps).Select(n => RecordSql.Column(steps, n)))} FROM {RecordSql.Quoted(steps.Key)} "
            + $"WHERE {RecordSql.Sys(steps, "isActive")} = 1 AND ({limit} IS NULL OR {limit} >= @p0) ORDER BY CASE WHEN {limit} IS NULL THEN 1 ELSE 0 END, {limit}, {RecordSql.Sys(steps, "id")};";
    }
}
