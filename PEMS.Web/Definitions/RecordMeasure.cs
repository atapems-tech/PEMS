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
        }
        return errors;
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
            var count = await RecordDb.ScalarAsync(db, $"SELECT COUNT(*) FROM {RecordSql.Quoted(type.Key)}{filter.Sql};", parameters, ct);
            returned[name] = Convert.ToInt32(count, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
        }
        return ActionOutcome.Done(null, null, returned);
    }
}
