using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 2, batch B; P20): record.bulk runs one chosen action for each selected row and counts the answers.
//   { "kind": "handler", "handler": "record.bulk", "parameters": {
//       "ids": "ids",                                  the posted value with the selected ids ("3,7,12")
//       "max": 200,                                    the most ids of one run (1 to 500; default 200)
//       "choose": "action",                            the posted value that names the choice
//       "actions": { "assign": "tm-assign", ... },     choice to the key of an action definition
//       "pass": { "value": "value" },                  value of the inner action to the posted value it takes (the id is always passed as id)
//       "label": { "recordType": "example.item", "field": "item-key" },   what a failed row is called in the answer (default: its id)
//       "result": { "fa": "...", "en": "{done} done, {failed} failed: {failedLabels}" }, "unknown": { "fa": "...", "en": "..." } } }
//       SCRUM-1080: "results": { "assign": { fa, en } } is the answer of one choice (else result), "none" the refusal when no row was changed, and {reasons} in a text is "label: reason" of the first
//       five rows that were refused.
// Each row is one run of the chosen action through the action executor: its own permission, gate, checks and transaction, so one failing row does not stop the others.
// The answer returns done, failed and failedLabels (comma separated); an unknown choice answers "unknown"; no id, or more than max, is refused.
// SCRUM-1350: or the rows come from a grid data source and one action runs for each: "source", "args", "maxRows", "action", "partial" (RecordBulkSource).

public sealed class RecordBulkAction(IServiceScopeFactory scopes, Func<string, ActionInvocation, CancellationToken, Task<bool>>? run = null,
    Func<ActionInvocation, CancellationToken, Task<(IReadOnlyList<Dictionary<string, object?>> Rows, ActionOutcome? Refused)>>? read = null) : IActionHandler
{
    public const string HandlerKey = "record.bulk";
    public const int DefaultMax = 200, MaxMax = 500, MaxActions = 16, MaxReasons = 5;
    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:record.bulk");
    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));
    private static bool IsValueName(string? name) => name is { Length: > 0 and <= 64 } && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) return [new("", "required", "Def_Err_Required", "record.bulk needs ids, choose and actions.")];
        foreach (var p in parameters) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of record.bulk."));
        RecordBulkSource.Check(parameters, errors);   // SCRUM-1350
        var fromSource = RecordBulkSource.Is(parameters);
        if (!fromSource) foreach (var name in new[] { "ids", "choose" })
            if (!IsValueName(EntityJson.Str(parameters[name]))) errors.Add(new("/" + name, "required", "Def_Err_Required", $"{name} is the name of a posted value."));
        if (parameters["max"] is { } max && !(max is JsonValue mv && mv.TryGetValue<int>(out var m) && m is >= 1 and <= MaxMax)) errors.Add(new("/max", "out-of-range", "Def_Err_Range", $"max is a whole number from 1 to {MaxMax}."));
        if (!fromSource && (parameters["actions"] is not JsonObject actions || actions.Count is 0 or > MaxActions || actions.Any(a => !IsValueName(a.Key) || EntityJson.Str(a.Value) is not { Length: > 0 and <= 200 })))
            errors.Add(new("/actions", "required", "Def_Err_Required", $"actions is an object of 1 to {MaxActions} entries: a choice to the key of an action definition."));
        if (parameters["pass"] is { } pass && (pass is not JsonObject passed || passed.Any(x => !IsValueName(x.Key) || x.Key == "id" || !IsValueName(EntityJson.Str(x.Value)))))
            errors.Add(new("/pass", "wrong-type", "Def_Err_Type", "pass is an object: a value of the inner action to the posted value it takes (the id is always passed)."));
        if (!fromSource && parameters["label"] is { } label && (label is not JsonObject l || l.Count != 2 || !RecordSql.IsTypeKey(EntityJson.Str(l["recordType"])) || !RecordSql.IsName(EntityJson.Str(l["field"]))))
            errors.Add(new("/label", "wrong-type", "Def_Err_Type", "label is { recordType, field }: what a failed row is called in the answer."));
        if (parameters["results"] is { } results)   // SCRUM-1080
        {
            if (results is not JsonObject perChoice || perChoice.Any(r => (parameters["actions"] as JsonObject)?.ContainsKey(r.Key) != true)) errors.Add(new("/results", "wrong-type", "Def_Err_Type", "results is an object: a choice of actions to its answer in fa and en."));
            else foreach (var (choice, text) in perChoice) if (text is not null) DataSourceDefinitionKind.CheckLabel(text, "/results/" + choice, errors);
        }
        foreach (var name in new[] { "result", "unknown", "none" }) if (parameters[name] is { } text) DataSourceDefinitionKind.CheckLabel(text, "/" + name, errors);
        return errors;
    }

    /// <summary>The selected ids of a posted text ("3, 7,12"): whole numbers above 0, each once, in their order; null when a part is no id.</summary>
    public static IReadOnlyList<int>? Ids(string? text)
    {
        var ids = new List<int>();
        foreach (var part in (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return null;
            if (!ids.Contains(id)) ids.Add(id);
        }
        return ids;
    }

    /// <summary>The answer text: the definition's <c>result</c> (else the engine's) with {done}, {failed} and {failedLabels} filled in, in both languages.</summary>
    public static TranslatableText Result(JsonObject? parameters, int done, IReadOnlyList<string> failedLabels, string? choice = null, IReadOnlyList<TranslatableText?>? reasons = null)
    {
        string Reasons(string culture) => string.Join(" | ", failedLabels.Zip(reasons ?? [], (label, reason) => reason?.Resolve(CultureInfo.GetCultureInfo(culture)) is { Length: > 0 } why ? $"{label}: {why}" : label).Take(MaxReasons)) + (failedLabels.Count > MaxReasons ? " ..." : "");
        var text = ((choice is null ? null : (parameters?["results"] as JsonObject)?[choice]) ?? parameters?["result"])?.Deserialize<TranslatableText>(PemsJson.Options) ?? Msg("{done} done, {failed} failed: {failedLabels}", "{done} انجام شد، {failed} ناموفق: {failedLabels}");
        string Fill(string t) => t.Replace("{done}", done.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal).Replace("{failed}", failedLabels.Count.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{failedLabels}", string.Join(", ", failedLabels), StringComparison.Ordinal);
        return TranslatableText.From(text.Texts.Select(t => KeyValuePair.Create(t.Key, (string?)Fill(t.Value).Replace("{reasons}", Reasons(t.Key), StringComparison.Ordinal))));
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (p is not null && RecordBulkSource.Is(p)) return await ExecuteSourceAsync(p, invocation, ct);   // SCRUM-1350
        if (p is null || p["actions"] is not JsonObject actions) return ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
        var max = p["max"] is JsonValue mv && mv.TryGetValue<int>(out var m) && m is >= 1 and <= MaxMax ? m : DefaultMax;
        var ids = Ids(invocation.Values.GetValueOrDefault(EntityJson.Str(p["ids"]) ?? ""));
        if (ids is null || ids.Count == 0) return ActionOutcome.Refused(Msg("Select at least one row.", "دست‌کم یک ردیف را انتخاب کنید."));
        if (ids.Count > max) return ActionOutcome.Refused(Msg($"At most {max} rows can be changed at once.", $"حداکثر {max} ردیف را می‌توان یک‌جا تغییر داد."));
        var choice = invocation.Values.GetValueOrDefault(EntityJson.Str(p["choose"]) ?? "") ?? "";
        if (EntityJson.Str(actions[choice]) is not { } actionKey)
            return ActionOutcome.Refused(p["unknown"]?.Deserialize<TranslatableText>(PemsJson.Options) ?? Msg("This action is not known.", "این کنش شناخته‌شده نیست."));

        var passed = Passed(p, invocation);
        var failed = new List<int>();
        var reasons = new List<TranslatableText?>();
        var done = 0;
        foreach (var id in ids)
        {
            var (ok, reason) = await RunOneAsync(actionKey, Inner(invocation, passed, id), ct);
            if (ok) { done++; continue; }
            failed.Add(id);
            reasons.Add(reason);
        }
        if (done == 0 && p["none"]?.Deserialize<TranslatableText>(PemsJson.Options) is { } none)   // SCRUM-1080
            return ActionOutcome.Refused(none);
        var labels = await LabelsAsync(p["label"] as JsonObject, failed, invocation, ct);
        return Answer(p, done, labels, choice, reasons);
    }

    /// <summary>SCRUM-1350: the source shape: the rows are read, then the one action runs for each (<see cref="RecordBulkSource"/>).</summary>
    private async Task<ActionOutcome> ExecuteSourceAsync(JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        if (EntityJson.Str(p["action"]) is not { Length: > 0 } actionKey) return ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
        var passed = Passed(p, invocation);
        var failed = new List<string>();
        var reasons = new List<TranslatableText?>();
        var done = 0;
        await foreach (var (rows, refused) in ReadAsync(invocation, ct))
        {
            if (refused is not null) return refused;
            foreach (var (id, name) in RecordBulkSource.Rows(p, rows))
            {
                var (ok, reason) = await RunOneAsync(actionKey, Inner(invocation, passed, id), ct);
                if (ok) { done++; continue; }
                failed.Add(name);
                reasons.Add(reason);
            }
        }
        return Answer(RecordBulkSource.Answer(p, failed.Count), done, failed, null, reasons);
    }

    private async IAsyncEnumerable<(IReadOnlyList<Dictionary<string, object?>> Rows, ActionOutcome? Refused)> ReadAsync(ActionInvocation invocation, [EnumeratorCancellation] CancellationToken ct)
    {
        if (read is not null) { yield return await read(invocation, ct); yield break; }
        using var scope = ActionScope.Open(scopes);
        await foreach (var batch in RowsInBatches.ReadAsync(scope.ServiceProvider, invocation, RecordBulkSource.DefaultRows, ct)) yield return batch;
    }

    /// <summary>The values of <c>pass</c>, by the name the inner action takes them under.</summary>
    private static Dictionary<string, string?> Passed(JsonObject p, ActionInvocation invocation)
    {
        var passed = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (target, source) in p["pass"] as JsonObject ?? []) passed[target] = invocation.Values.GetValueOrDefault(EntityJson.Str(source) ?? "");
        return passed;
    }

    /// <summary>The post of one row: the passed values and its id.</summary>
    private static ActionInvocation Inner(ActionInvocation invocation, Dictionary<string, string?> passed, int id)
        => invocation with { Parameters = null, Values = new Dictionary<string, string?>(passed, StringComparer.Ordinal) { ["id"] = id.ToString(CultureInfo.InvariantCulture) } };

    private static ActionOutcome Answer(JsonObject p, int done, IReadOnlyList<string> labels, string? choice, IReadOnlyList<TranslatableText?> reasons)
        => ActionOutcome.Done(Result(p, done, labels, choice, reasons), null, new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["done"] = done.ToString(CultureInfo.InvariantCulture), ["failed"] = labels.Count.ToString(CultureInfo.InvariantCulture), ["failedLabels"] = string.Join(",", labels),
        });

    /// <summary>One row: the chosen action through the executor, in a scope of its own (its own gate, checks and transaction). A row that throws counts as failed.</summary>
    private async Task<(bool Ok, TranslatableText? Reason)> RunOneAsync(string actionKey, ActionInvocation inner, CancellationToken ct)
    {
        if (run is not null) return (await run(actionKey, inner, ct), null);
        try
        {
            using var scope = scopes.CreateScope();
            var answer = await scope.ServiceProvider.GetRequiredService<ActionExecutor>().RunAsync(actionKey, inner, "core", ct);
            return (answer.Status == ActionStatus.Ok, answer.Outcome?.FormError ?? answer.Outcome?.FieldErrors?.Values.FirstOrDefault());
        }
        catch (Exception e) when (e is not OperationCanceledException) { return (false, null); }
    }

    /// <summary>What the failed rows are called: the label field of each (read under the reader's rights and row access), else its id.</summary>
    private async Task<IReadOnlyList<string>> LabelsAsync(JsonObject? label, IReadOnlyList<int> failed, ActionInvocation invocation, CancellationToken ct)
    {
        var names = failed.ToDictionary(id => id, id => id.ToString(CultureInfo.InvariantCulture));
        if (label is not null && failed.Count > 0 && run is null)
        {
            using var scope = scopes.CreateScope();
            var services = scope.ServiceProvider;
            if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(label["recordType"]), ct) is { } type && type.Field(EntityJson.Str(label["field"])) is { } field
                && field.CanRead(invocation.Roles) && await RecordAccess.CanReadAsync(services, type, invocation.Roles, ct))
            {
                type = await RecordRowAccess.BindAsync(services, type, invocation.Roles, ct);
                var parameters = new List<object?>();
                var filter = new RecordFilter(type, parameters);
                RecordRowAccess.Apply(filter, type, invocation.Roles, invocation.UserName);
                filter.Add($"{RecordSql.Sys(type, "id")} IN ({string.Join(", ", failed.Select(i => i.ToString(CultureInfo.InvariantCulture)))})");
                foreach (var row in await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(), $"SELECT {RecordSql.Sys(type, "id")}, {RecordSql.Column(type, field.Name)} FROM {RecordSql.Quoted(type.Key)}{filter.Sql};", parameters, ["id", "label"], ct))
                    if (RecordLookups.Id(row["id"]) is { } id && EntityJson.Show(RecordValues.Shown(row["label"])) is { Length: > 0 } text) names[id] = text;
            }
        }
        return failed.Select(id => names[id]).ToList();
    }
}
