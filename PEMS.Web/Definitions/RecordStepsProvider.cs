using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): the steps of a fixed list for a stepper, read against one record:
//   { "kind": "grid", "provider": "record-steps", "parameters": { "recordType": "shop.order", "field": "stage",
//       "steps": [ "Draft", "Packed", { "value": "Sent", "label": { "fa": "...", "en": "..." } } ], "allDone": { "field": "status", "value": "Closed" } } }
// asked as /d/{key}?f.id={id}. One row per step in the order of the list: { value, label, state }. state is "done" for the steps before the value the record's field holds, "current" for
// that value and "upcoming" for the ones after it; a value that is not in the list leaves every step upcoming. With `allDone` every step is done while that other field holds that value
// (a closed record). The label is the step's own text in the language of the reader, or the value. The list, the field and the labels are data of the definition; the engine names no
// module. Gate: the read right of the record type, then the record (it exists and the reader may see it).

/// <summary>One step of a <c>record-steps</c> source: the value the field holds at that step and its optional label.</summary>
public sealed record RecordStep(string Value, JsonObject? Label);

public sealed class RecordStepsProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    public const int MaxSteps = 30;
    public const string Done = "done", Current = "current", Upcoming = "upcoming";
    public string Key => "record-steps";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        if (!RecordSql.IsName(EntityJson.Str(parameters?["field"]))) errors.Add(new("/field", "required", "Def_Err_Required", "field is the field of the record whose value names the current step."));
        if (parameters?["steps"] is not JsonArray steps || steps.Count is 0 or > MaxSteps) errors.Add(new("/steps", "required", "Def_Err_Required", $"steps is a list of 1 to {MaxSteps} steps: a value, or {{ value, label }}."));
        else
        {
            for (var i = 0; i < steps.Count; i++)
            {
                if (steps[i] is JsonObject step)
                {
                    if (EntityJson.Str(step["value"]) is not { Length: > 0 }) errors.Add(new($"/steps/{i}/value", "required", "Def_Err_Required", "A step names the value the field holds at that step."));
                    if (step["label"] is { } label) DataSourceDefinitionKind.CheckLabel(label, $"/steps/{i}/label", errors);
                }
                else if (EntityJson.Str(steps[i]) is not { Length: > 0 }) errors.Add(new($"/steps/{i}", "wrong-type", "Def_Err_Type", "A step is a value, or { value, label }."));
            }
            if (Steps(steps).Select(s => s.Value).Distinct(StringComparer.Ordinal).Count() != steps.Count) errors.Add(new("/steps", "duplicate", "Def_Err_Type", "Each step has a value of its own."));
        }
        if (parameters?["allDone"] is { } allDone && !(allDone is JsonObject all && RecordSql.IsName(EntityJson.Str(all["field"])) && EntityJson.Str(all["value"]) is { Length: > 0 }))
            errors.Add(new("/allDone", "wrong-type", "Def_Err_Type", "allDone is { field, value }: every step is done while that field of the record holds that value."));
        return errors;
    }

    /// <summary>The steps of a <c>steps</c> list (entries that are no step are left out).</summary>
    public static IReadOnlyList<RecordStep> Steps(JsonNode? node)
        => (node as JsonArray ?? []).Select(s => s is JsonObject o ? (Value: EntityJson.Str(o["value"]), Label: o["label"] as JsonObject) : (Value: EntityJson.Str(s), Label: (JsonObject?)null))
            .Where(s => s.Value is { Length: > 0 }).Select(s => new RecordStep(s.Value!, s.Label)).ToList();

    /// <summary>The state of each step for the value the record holds: before it done, it current, after it upcoming; <paramref name="allDone"/> makes every step done.</summary>
    public static IReadOnlyList<string> States(IReadOnlyList<RecordStep> steps, string? held, bool allDone)
    {
        var current = -1;
        for (var i = 0; i < steps.Count; i++) if (string.Equals(steps[i].Value, held, StringComparison.Ordinal)) { current = i; break; }
        return steps.Select((_, i) => allDone || i < current ? Done : i == current ? Current : Upcoming).ToList();
    }

    /// <summary>The label of a step in <paramref name="language"/> (then English, then the value).</summary>
    public static string Label(RecordStep step, string language)
        => EntityJson.Str(step.Label?[language]) is { Length: > 0 } own ? own : EntityJson.Str(step.Label?["en"]) is { Length: > 0 } en ? en : step.Value;

    private static JsonNode? Parsed(string? json)
    {
        try { return json is null ? null : JsonNode.Parse(json); }
        catch (JsonException) { return null; }
    }

    public Task<bool> MayAsync(GridDataRequest request, CancellationToken ct) => RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct);

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var asked = request.Grid.Filters.FirstOrDefault(f => string.Equals(f.Field, "id", StringComparison.OrdinalIgnoreCase))?.Value?.Trim();
        if (!int.TryParse(asked, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return ([], 0);
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var (gated, may) = await RecordAccess.ReadGateAsync(services, request.Parameters, request.Roles, ct);
        var type = gated ?? throw new GridQueryException("unknown record type");
        if (!may) throw new UnauthorizedAccessException();
        var field = request.Parameters.GetValueOrDefault("field");
        if (RecordFields.Of(type, field) is null) throw new GridQueryException("unknown field");
        var db = services.GetRequiredService<PEMSDbContext>();
        if (await RecordFields.RowAsync(db, type, id, ct) is not { } row || !await RecordRowAccess.CanSeeAsync(db, type, id, request.Roles, request.UserName, ct)) return ([], 0);
        string? Held(string? name) => name is null || type.HiddenFrom(request.Roles).Contains(name) ? null : EntityJson.Show(RecordValues.Shown(row.GetValueOrDefault(name)));
        var allDone = Parsed(request.Parameters.GetValueOrDefault("allDone")) is JsonObject all && EntityJson.Str(all["field"]) is { } doneField && RecordFields.Of(type, doneField) is not null
            && string.Equals(Held(doneField), EntityJson.Str(all["value"]), StringComparison.Ordinal);
        var steps = Steps(Parsed(request.Parameters.GetValueOrDefault("steps")));
        var states = States(steps, Held(field), allDone);
        var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        var rows = steps.Select((s, i) => (object)new Dictionary<string, object?>(StringComparer.Ordinal) { ["value"] = s.Value, ["label"] = Label(s, language), ["state"] = states[i] }).ToList();
        return (rows, rows.Count);
    }
}
