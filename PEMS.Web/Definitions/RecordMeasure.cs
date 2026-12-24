using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 2e): record.measure (a step): counts rows of record types and returns each count under its name, so a later step reads step:{as}.{name} (a value for a compute expression, a
// text of a redirect). It reads nothing else and writes nothing.
//   { "handler": "record.measure", "as": "m", "values": { "ownerId": "field:id" },
//     "parameters": { "measures": [
//       { "name": "items", "recordType": "shop.order", "where": { "owner": "param:ownerId", "is-active": true } },
//       { "name": "closed", "recordType": "shop.order", "where": { "owner": "param:ownerId", "is-active": true, "status": "closed" } } ] } }
// The where is the record where (P8: operators, $now, $today, exists / notExists, paths); "param:name" is a value the step was given (values) or the post. A required parameter that is missing
// counts no row (0), never every row. The count is of the rows the where keeps, whoever the reader is: the rights are those of the write step the action also runs (an action with a measure
// and no write step of its own is the definition's decision).

public sealed class RecordMeasureAction(IServiceScopeFactory scopes) : IActionHandler, IStepResultKeys
{
    public const string HandlerKey = "record.measure";
    public const int MaxMeasures = 12;

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => Measures(parameters).Select(m => EntityJson.Str(m["name"]) ?? "").Where(n => n.Length > 0).ToList();

    private static List<JsonObject> Measures(JsonObject? parameters) => (parameters?["measures"] as JsonArray ?? []).OfType<JsonObject>().ToList();

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters?["measures"] is not JsonArray { Count: > 0 } list || list.Count > MaxMeasures || list.Any(m => m is not JsonObject))
        {
            errors.Add(new("/measures", "required", "Def_Err_Required", $"measures is a list of 1 to {MaxMeasures} objects with name, recordType and where."));
            return errors;
        }
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < list.Count; i++)
        {
            var m = (JsonObject)list[i]!;
            if (EntityJson.Str(m["name"]) is not { } name || !RecordSql.IsName(name) || !names.Add(name)) errors.Add(new($"/measures/{i}/name", "invalid-name", "Def_Err_Key", "A measure has a name of letters and digits, each once."));
            if (EntityJson.Str(m["recordType"]) is not { Length: > 0 }) errors.Add(new($"/measures/{i}/recordType", "required", "Def_Err_Required", "A measure names the record type it counts."));
            if (m["where"] is { } where && (where is not JsonObject || !RecordFilter.IsWhere(where))) errors.Add(new($"/measures/{i}/where", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape));
            // SCRUM-1250 (ERP round 1): "measure": "sum" with "expr", an expression over row that has a database form (the $expr subset): the sum over the rows the where keeps (0 when none)
            if (m["measure"] is { } kind && EntityJson.Str(kind) is not ("count" or Sum)) errors.Add(new($"/measures/{i}/measure", "wrong-type", "Def_Err_Type", "measure is count (the default) or sum."));
            if ((EntityJson.Str(m["measure"]) == Sum) != (m["expr"] is not null) || (m["expr"] is { } expr && SumNames(EntityJson.Str(expr)) is null))
                errors.Add(new($"/measures/{i}/expr", "wrong-type", "Def_Err_Type", "A sum has expr, a number expression over row that the database can work out (row.quantity * row['unit-price']); a count has none."));
            foreach (var extra in m.Select(x => x.Key).Where(k => k is not ("name" or "recordType" or "where" or "measure" or "expr")))
                errors.Add(new($"/measures/{i}/{extra}", "unknown-property", "Def_Err_UnknownProperty", $"'{extra}' is not a property of a measure."));
        }
        return errors;
    }

    public const string Sum = "sum";

    /// <summary>The fields a sum expression reads, or null when it does not compile over row, has no database form or is a condition. Pure.</summary>
    public static IReadOnlyList<string>? SumNames(string? source)
    {
        if (source is null || source.Length is 0 or > 600 || !PEMS.Application.Expressions.ExpressionCompiler.TryCompile(source, out var compiled, out _, ["row"])) return null;
        var names = new List<string>();
        try { var (_, condition) = compiled!.ToSql(n => { names.Add(n); return ("[x]", false); }, DateTime.Now); return condition ? null : names; }
        catch (PEMS.Application.Expressions.ExpressionException) { return null; }
    }

    /// <summary>The SELECT list of a measure: COUNT(*), or the sum of its expression over the columns of <paramref name="type"/>; null when a name is not a field of it. Pure.</summary>
    public static string? Select(RecordType type, JsonObject measure)
    {
        if (EntityJson.Str(measure["measure"]) != Sum) return "COUNT(*)";
        return SumSql(type, EntityJson.Str(measure["expr"])) is { } sql ? $"COALESCE(SUM({sql}), 0)" : null;
    }

    /// <summary>The database form of a sum expression over the columns of <paramref name="type"/>, as a decimal; null when it has none or names a field the type does not have. Pure.</summary>
    public static string? SumSql(RecordType type, string? expr)
    {
        if (SumNames(expr) is not { } names || names.Any(n => RecordFields.Of(type, n) is null)) return null;
        var (sql, _) = PEMS.Application.Expressions.ExpressionCompiler.Compile(expr!, ["row"]).ToSql(n => (RecordSql.Column(type, n), RecordFields.Of(type, n)!.Type == "bool"), DateTime.Now);
        return $"CAST({sql} AS decimal(38, 6))";
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<PEMSDbContext>();
        var returned = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var measure in Measures(invocation.Parameters))
        {
            var type = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(measure["recordType"]), ct);
            if (type is null || EntityJson.Str(measure["name"]) is not { } name) return ActionOutcome.Refused(TranslatableText.Of(("en", "The action is not set up."), ("fa", "کنش درست تنظیم نشده است.")));
            var parameters = new List<object?>();
            var filter = new RecordFilter(type, parameters);
            filter.Fixed(await RecordWhere.PrepareAsync(services, filter, type, measure["where"] as JsonObject, key => invocation.Values.GetValueOrDefault(key), ct), invocation.UserName);
            if (Select(type, measure) is not { } select) return ActionOutcome.Refused(TranslatableText.Of(("en", "The action is not set up."), ("fa", "کنش درست تنظیم نشده است.")));
            var count = await RecordDb.ScalarAsync(db, $"SELECT {select} FROM {RecordSql.Quoted(type.Key)}{filter.Sql};", parameters, ct);
            returned[name] = EntityJson.Str(measure["measure"]) == Sum
                ? Convert.ToDecimal(count, CultureInfo.InvariantCulture).ToString("0.######", CultureInfo.InvariantCulture)
                : Convert.ToInt32(count, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
        }
        return ActionOutcome.Done(null, null, returned);
    }
}
