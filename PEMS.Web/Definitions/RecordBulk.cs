using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// record.bulk runs one chosen action for each selected row and counts the answers. Each row is one run of the chosen action through the action executor: its
// own permission, gate, checks and transaction, so one failing row does not stop the others.

public sealed class RecordBulkAction(IServiceScopeFactory scopes, Func<string, ActionInvocation, CancellationToken, Task<bool>>? run = null,
    Func<ActionInvocation, CancellationToken, Task<(IReadOnlyList<Dictionary<string, object?>> Rows, ActionOutcome? Refused)>>? read = null)
        : DefinitionHandler(RecordBulkAction.HandlerKey), IActionHandler
{
    public const string HandlerKey = "record.bulk";
    public const int DefaultMax = 200, MaxMax = 500, MaxActions = 16, MaxReasons = 5;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:record.bulk");
    private static bool IsValueName(string? name) => name is { Length: > 0 and <= 64 } && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters is null) { errors.Required("", "record.bulk needs ids, choose and actions."); return; }
        errors.ExpectOnly(parameters, Properties, "", "a parameter of record.bulk");
        RecordBulkSource.Check(parameters, errors);
        var fromSource = RecordBulkSource.Is(parameters);
        if (!fromSource) foreach (var name in new[] { "ids", "choose" })
            if (!IsValueName(Str(parameters[name]))) errors.Required("/" + name, $"{name} is the name of a posted value.");
        if (parameters["max"] is { } max && WholeNumber(max) is not (>= 1 and <= MaxMax))
            errors.Add(new("/max", "out-of-range", "Def_Err_Range", $"max is a whole number from 1 to {MaxMax}."));
        if (!fromSource && (parameters["actions"] is not JsonObject actions || actions.Count is 0 or > MaxActions
            || actions.Any(a => !IsValueName(a.Key) || Str(a.Value) is not { Length: > 0 and <= 200 })))
            errors.Required("/actions", $"actions is an object of 1 to {MaxActions} entries: a choice to the key of an action definition.");
        if (parameters["pass"] is { } pass
            && (pass is not JsonObject passed || passed.Any(x => !IsValueName(x.Key) || x.Key == "id" || !IsValueName(Str(x.Value)))))
            errors.WrongType("/pass", "pass is an object: a value of the inner action to the posted value it takes (the id is always passed).");
        if (!fromSource && parameters["label"] is { } label
            && (label is not JsonObject l || l.Count != 2 || !RecordSql.IsTypeKey(Str(l["recordType"])) || !RecordSql.IsName(Str(l["field"]))))
            errors.WrongType("/label", "label is { recordType, field }: what a failed row is called in the answer.");
        if (parameters["results"] is { } results)
        {
            if (results is not JsonObject perChoice || perChoice.Any(r => (parameters["actions"] as JsonObject)?.ContainsKey(r.Key) != true))
                errors.WrongType("/results", "results is an object: a choice of actions to its answer in fa and en.");
            else foreach (var (choice, text) in perChoice) if (text is not null) DataSourceDefinitionKind.CheckLabel(text, "/results/" + choice, errors);
        }
        foreach (var name in new[] { "result", "unknown", "none" })
            if (parameters[name] is { } text) DataSourceDefinitionKind.CheckLabel(text, "/" + name, errors);
    }

    private static bool IsMixed(string id) => id.Length <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
        && id.Any(char.IsAsciiDigit) && id.Any(char.IsAsciiLetter);

    /// <summary>The selected ids of a posted text ("3, 7,12-mr"), each once, in their order: whole numbers above 0, or words of a number and letters for rows
    /// of several tables; null when a part is no id.</summary>
    public static IReadOnlyList<string>? Ids(string? text)
    {
        var ids = new List<string>();
        foreach (var part in (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var id = RecordLookups.Id(part) is { } number and > 0 ? number.ToString(CultureInfo.InvariantCulture) : IsMixed(part) ? part : null;
            if (id is null) return null;
            if (!ids.Contains(id)) ids.Add(id);
        }
        return ids;
    }

    /// <summary>The answer text: the definition's <c>result</c> (else the engine's) with {done}, {failed} and {failedLabels} filled in, in both
    /// languages.</summary>
    public static TranslatableText Result(JsonObject? parameters, int done, IReadOnlyList<string> failedLabels, string? choice = null,
        IReadOnlyList<TranslatableText?>? reasons = null)
    {
        string Reasons(string culture)
            => string.Join(" | ", failedLabels.Zip(reasons
            ?? [], (label, reason) => reason?.Resolve(CultureInfo.GetCultureInfo(culture)) is { Length: > 0 } why ? $"{label}: {why}" : label)
            .Take(MaxReasons)) + (failedLabels.Count > MaxReasons ? " ..." : "");
        var text = ((choice is null ? null : (parameters?["results"] as JsonObject)?[choice])
            ?? parameters?["result"])?.Deserialize<TranslatableText>(PemsJson.Options)
            ?? EngineText("record.doneDoneFailedFailedFailedlabels");
        string Fill(string t) => t.Replace("{done}", done.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{failed}", failedLabels.Count.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{failedLabels}", string.Join(", ", failedLabels), StringComparison.Ordinal);
        return TranslatableText.From(text.Texts.Select(t => KeyValuePair.Create(t.Key,
            (string?)Fill(t.Value).Replace("{reasons}", Reasons(t.Key), StringComparison.Ordinal))));
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (p is not null && RecordBulkSource.Is(p)) return await ExecuteSourceAsync(p, invocation, ct);
        if (p is null || p["actions"] is not JsonObject actions) return ActionOutcome.NotSetUp;
        var max = WholeNumber(p["max"]) is { } m and >= 1 and <= MaxMax ? m : DefaultMax;
        var ids = Ids(invocation.Values.GetValueOrDefault(Str(p["ids"]) ?? ""));
        if (ids is null || ids.Count == 0) return ActionOutcome.Refused(EngineText("record.selectAtLeastOneRow"));
        if (ids.Count > max) return ActionOutcome.Refused(EngineText("record.atMostRowsCanChanged", max));
        var choice = invocation.Values.GetValueOrDefault(Str(p["choose"]) ?? "") ?? "";
        if (Str(actions[choice]) is not { } actionKey)
            return ActionOutcome.Refused(p["unknown"]?.Deserialize<TranslatableText>(PemsJson.Options)
                ?? EngineText("record.actionNotKnown"));

        var passed = Passed(p, invocation);
        var failed = new List<string>();
        var reasons = new List<TranslatableText?>();
        var done = 0;
        foreach (var id in ids)
        {
            var (ok, reason) = await RunOneAsync(actionKey, Inner(invocation, passed, id), ct);
            if (ok) { done++; continue; }
            failed.Add(id);
            reasons.Add(reason);
        }
        if (done == 0 && p["none"]?.Deserialize<TranslatableText>(PemsJson.Options) is { } none)
            return ActionOutcome.Refused(none);
        var labels = await LabelsAsync(p["label"] as JsonObject, failed, invocation, ct);
        return Answer(p, done, labels, choice, reasons);
    }

    private async Task<ActionOutcome> ExecuteSourceAsync(JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        if (Str(p["action"]) is not { Length: > 0 } actionKey) return ActionOutcome.NotSetUp;
        var passed = Passed(p, invocation);
        var failed = new List<string>();
        var reasons = new List<TranslatableText?>();
        var done = 0;
        await foreach (var (rows, refused) in ReadAsync(invocation, ct))
        {
            if (refused is not null) return refused;
            foreach (var (id, name) in RecordBulkSource.Rows(p, rows))
            {
                var (ok, reason) = await RunOneAsync(actionKey, Inner(invocation, passed, id.ToString(CultureInfo.InvariantCulture)), ct);
                if (ok) { done++; continue; }
                failed.Add(name);
                reasons.Add(reason);
            }
        }
        return Answer(RecordBulkSource.Answer(p, failed.Count), done, failed, null, reasons);
    }

    private async IAsyncEnumerable<(IReadOnlyList<Dictionary<string, object?>> Rows, ActionOutcome? Refused)> ReadAsync(ActionInvocation invocation,
        [EnumeratorCancellation] CancellationToken ct)
    {
        if (read is not null) { yield return await read(invocation, ct); yield break; }
        using var scope = ActionScope.Open(scopes);
        await foreach (var batch in RowsInBatches.ReadAsync(scope.ServiceProvider, invocation, RecordBulkSource.DefaultRows, ct)) yield return batch;
    }

    private static Dictionary<string, string?> Passed(JsonObject p, ActionInvocation invocation)
    {
        var passed = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (target, source) in p["pass"] as JsonObject ?? []) passed[target] = invocation.Values.GetValueOrDefault(Str(source) ?? "");
        return passed;
    }

    private static ActionInvocation Inner(ActionInvocation invocation, Dictionary<string, string?> passed, string id)
        => invocation with { Parameters = null,
            Values = new Dictionary<string, string?>(passed, StringComparer.Ordinal) { ["id"] = id } };

    private static ActionOutcome Answer(JsonObject p, int done, IReadOnlyList<string> labels, string? choice, IReadOnlyList<TranslatableText?> reasons)
        => ActionOutcome.Done(Result(p, done, labels, choice, reasons), null, new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["done"] = done.ToString(CultureInfo.InvariantCulture), ["failed"] = labels.Count.ToString(CultureInfo.InvariantCulture),
                ["failedLabels"] = string.Join(",", labels),
        });

    private async Task<(bool Ok, TranslatableText? Reason)> RunOneAsync(string actionKey, ActionInvocation inner, CancellationToken ct)
    {
        if (run is not null) return (await run(actionKey, inner, ct), null);
        try
        {
            using var scope = scopes.CreateScope();
            var answer = await scope.ServiceProvider.GetRequiredService<ActionExecutor>().RunAsync(actionKey, inner, "core", ct);
            return (answer.Status == ActionStatus.Ok, answer.Outcome?.Reason);
        }
        catch (Exception e) when (e is not OperationCanceledException) { return (false, null); }
    }

    /// <summary>What the failed rows are called: the label field of each (read under the reader's rights and row access), else its id.</summary>
    private async Task<IReadOnlyList<string>> LabelsAsync(JsonObject? label, IReadOnlyList<string> failed, ActionInvocation invocation, CancellationToken ct)
    {
        var names = failed.ToDictionary(id => id);
        var ids = failed.Where(id => id.All(char.IsAsciiDigit)).ToList();
        if (label is not null && ids.Count > 0 && run is null)
        {
            using var scope = scopes.CreateScope();
            var services = scope.ServiceProvider;
            if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(Str(label["recordType"]), ct) is { } type
                && type.Field(Str(label["field"])) is { } field
                && field.CanRead(invocation.Roles) && await RecordAccess.CanReadAsync(services, type, invocation.Roles, ct))
            {
                type = await RecordRowAccess.BindAsync(services, type, invocation.Roles, ct);
                var parameters = new List<object?>();
                var filter = new RecordFilter(type, parameters);
                RecordRowAccess.Apply(filter, type, invocation.Roles, invocation.UserName);
                filter.Add($"{RecordSql.Column(type, "id")} IN ({string.Join(", ", ids)})");
                foreach (var row in await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(),
                    $"SELECT {RecordSql.Column(type, "id")}, {RecordSql.Column(type, field.Name)} FROM {RecordSql.Quoted(type.Key)}{filter.Sql};", parameters,
                    ["id", "label"], ct))
                    if (RecordLookups.Id(row["id"]) is { } id && EntityJson.Show(RecordValues.Shown(row["label"])) is { Length: > 0 } text) names[id.ToString(CultureInfo.InvariantCulture)] = text;
            }
        }
        return failed.Select(id => names[id]).ToList();
    }
}
