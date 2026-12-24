using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1086 (batch B3): a rule table: known texts of a record to a row of a coded list, in tiers from certain to likely. A certain match fills fields of the record, a likely one only makes a
// suggestion a person decides on. Two parts read one definition:
//   the action record.apply-rules (with "start": true also run once at every start, for the rows that came in since):
//   { "kind": "handler", "handler": "record.apply-rules", "permission": "X.Edit", "parameters": {
//       "recordType": "shop.item", "start": true, "where": { "is-active": true, "kind": null }, "result": { "recordType": "shop.kind", "code": "code" },
//       "tiers": [ { "name": "EXACT", "do": "fill", "label": "EXACT", "match": { "type-text": "equals" }, "rules": [ { "when": ["pump"], "result": "PUMP", "reason": "..." } ] },
//                  { "name": "MEDIUM", "do": "suggest", "match": { "type-text": "equals", "title": "starts" }, "rules": [ ... ] } ],
//       "fill": { "kind": "result", "kind-from": "tier", "kind-source": "literal:RULE" },
//       "suggest": { "recordType": "shop.kind-suggestion", "once": ["item", "kind"], "set": { "item": "record", "kind": "result", "reason": "reason", "status": "literal:PENDING" } } } }
//   the grid source record-rule-match, which says which rule fits one record today: { "provider": "record-rule-match", "parameters": { "action": "item-kind-rules", "record": "id", "labels": { "title": { "fa": "...", "en": "Title" } } } }
//     one row: id, tier (its label), input (what was compared), reason, result (the code); a record no rule fits has the row with empty cells.
// where names the rows still to be decided (a decided row is never overwritten). when holds one text for each field of match, in its order; texts are compared trimmed and without case. The
// tiers are tried in order; a rule whose code is not in the list is passed over. once: no second suggestion with the same values, whatever became of the first (a rejected one stays rejected).

/// <summary>One rule of a tier: the texts it wants, the code it gives and why.</summary>
public sealed record RuleTableRule(IReadOnlyList<string> When, string Result, string? Reason);

/// <summary>One tier of a rule table.</summary>
public sealed record RuleTableTier(string Name, string Label, bool Fill, IReadOnlyList<(string Field, bool Starts)> Match, IReadOnlyList<RuleTableRule> Rules);

/// <summary>A rule table read from the parameters of its action (see the head of the file).</summary>
public sealed record RuleTable(string RecordType, JsonObject Where, string ResultType, string ResultCode, IReadOnlyList<RuleTableTier> Tiers, JsonObject Fill, JsonObject? Suggest)
{
    public static readonly IReadOnlyCollection<string> Values = ["record", "result", "tier", "reason", "code"];

    /// <summary>The fields the rules read.</summary>
    public IReadOnlyList<string> Inputs => Tiers.SelectMany(t => t.Match).Select(m => m.Field).Distinct(StringComparer.Ordinal).ToList();

    public static RuleTable? Of(JsonObject? p)
    {
        if (EntityJson.Str(p?["recordType"]) is not { } type || p!["where"] is not JsonObject where || p["result"] is not JsonObject result || p["tiers"] is not JsonArray tiers || p["fill"] is not JsonObject fill) return null;
        return new(type, where, EntityJson.Str(result["recordType"]) ?? "", EntityJson.Str(result["code"]) ?? "", tiers.OfType<JsonObject>().Select(Tier).ToList(), fill, p["suggest"] as JsonObject);
    }

    private static RuleTableTier Tier(JsonObject t)
    {
        var name = EntityJson.Str(t["name"]) ?? "";
        return new(name, EntityJson.Str(t["label"]) ?? name, EntityJson.Str(t["do"]) != "suggest",
            (t["match"] as JsonObject ?? []).Select(m => (m.Key, EntityJson.Str(m.Value) == "starts")).ToList(),
            (t["rules"] as JsonArray ?? []).OfType<JsonObject>().Select(r => new RuleTableRule((r["when"] as JsonArray ?? []).Select(w => EntityJson.Str(w) ?? "").ToList(), EntityJson.Str(r["result"]) ?? "", EntityJson.Str(r["reason"]))).ToList());
    }

    /// <summary>The first rule that fits the texts of a row, in the order of the tiers; with <paramref name="known"/> only rules whose code is one of them. Pure.</summary>
    public (RuleTableTier Tier, RuleTableRule Rule)? Find(IReadOnlyDictionary<string, object?> row, IReadOnlySet<string>? known = null)
    {
        foreach (var tier in Tiers)
            foreach (var rule in tier.Rules)
                if (Fits(tier, rule, row) && (known is null || known.Contains(rule.Result))) return (tier, rule);
        return null;
    }

    private static string Text(IReadOnlyDictionary<string, object?> row, string field) => (row.GetValueOrDefault(field)?.ToString() ?? "").Trim();

    private static bool Fits(RuleTableTier tier, RuleTableRule rule, IReadOnlyDictionary<string, object?> row)
    {
        for (var i = 0; i < tier.Match.Count; i++)
        {
            var (field, starts) = tier.Match[i];
            var text = Text(row, field);
            if (starts ? !text.StartsWith(rule.When[i], StringComparison.OrdinalIgnoreCase) : !text.Equals(rule.When[i], StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    /// <summary>What was compared, in words: each field by its title, with its text (or the start the rule asks for). Pure.</summary>
    public static string Input(RuleTableTier tier, RuleTableRule rule, IReadOnlyDictionary<string, object?> row, Func<string, string> title, bool persian)
        => string.Join(persian ? "، " : ", ", tier.Match.Select((m, i) => m.Starts ? $"{title(m.Field)} {(persian ? "با این متن شروع می‌شود:" : "starts with")} \"{rule.When[i]}\"" : $"{title(m.Field)} = \"{Text(row, m.Field)}\""));

    /// <summary>The values a match writes: each field of <paramref name="set"/> to record, result, tier, reason, code or literal:text. Pure.</summary>
    public static Dictionary<string, object?> Written(JsonObject set, int record, int result, RuleTableTier tier, RuleTableRule rule)
        => set.ToDictionary(s => s.Key, s => EntityJson.Str(s.Value) switch
        {
            "record" => record, "result" => result, "tier" => tier.Name, "reason" => rule.Reason, "code" => rule.Result,
            { } text when text.StartsWith("literal:", StringComparison.Ordinal) => text[8..],
            _ => (object?)null,
        }, StringComparer.Ordinal);
}

/// <summary>The run of a rule table over the rows still to be decided.</summary>
public static class RuleTableRun
{
    public const int PageRows = 1000;

    public static async Task<(int Filled, int Suggested, IReadOnlyList<string> Problems)> RunAsync(IServiceProvider services, RuleTable table, string userName, CancellationToken ct)
    {
        var rows = services.GetRequiredService<IRecordRows>();
        var codes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in await rows.RowsAsync(table.ResultType, [table.ResultCode], null, null, 5000, null, ct))
            if (r.GetValueOrDefault(table.ResultCode)?.ToString() is { Length: > 0 } code && RecordLookups.Id(r["id"]) is { } id) codes.TryAdd(code, id);
        var known = codes.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var problems = new List<string>();
        int filled = 0, suggested = 0, last = 0;
        while (known.Count > 0)
        {
            var where = (JsonObject)table.Where.DeepClone();
            where["id"] = new JsonObject { ["gt"] = last };   // page by id: a row no rule fits stays undecided and must not come back
            var page = await rows.RowsAsync(table.RecordType, table.Inputs, where, "id", PageRows, null, ct);
            foreach (var row in page)
            {
                if (RecordLookups.Id(row["id"]) is not { } id) continue;
                last = Math.Max(last, id);
                if (table.Find(row, known) is not { } match) continue;
                string? refused;
                if (match.Tier.Fill)
                {
                    refused = await rows.UpdateAsync(table.RecordType, id, RuleTable.Written(table.Fill, id, codes[match.Rule.Result], match.Tier, match.Rule), userName, ct);
                    if (refused is null) filled++;
                }
                else
                {
                    if (table.Suggest is not { } suggest || EntityJson.Str(suggest["recordType"]) is not { } to || suggest["set"] is not JsonObject set) continue;
                    var values = RuleTable.Written(set, id, codes[match.Rule.Result], match.Tier, match.Rule);
                    var same = new JsonObject();
                    foreach (var name in (suggest["once"] as JsonArray ?? []).Select(EntityJson.Str).OfType<string>()) same[name] = JsonValue.Create(values.GetValueOrDefault(name));
                    if (same.Count > 0 && await rows.CountAsync(to, same, ct) > 0) continue;
                    refused = (await services.GetRequiredService<IRecordCreator>().CreateAsync(to, values, userName, null, ct)).Refusal;
                    if (refused is null) suggested++;
                }
                if (refused is not null && problems.Count < 10) problems.Add($"{table.RecordType} {id.ToString(CultureInfo.InvariantCulture)}: {refused}");
            }
            if (page.Count < PageRows) break;
        }
        return (filled, suggested, problems);
    }

    /// <summary>The rule tables with <c>start: true</c>, run once at the start of the application. A failure of one is logged and stops neither the others nor the start.</summary>
    public static async Task<int> StartAsync(IServiceProvider services, ILogger logger, CancellationToken ct = default)
    {
        var changed = 0;
        foreach (var action in await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync("action", ct: ct))
        {
            if (JsonNode.Parse(action.PayloadJson) is not JsonObject root || EntityJson.Str(root["handler"]) != ApplyRulesAction.HandlerKey || root["parameters"] is not JsonObject p) continue;
            if (p["start"] is not JsonValue start || !start.TryGetValue<bool>(out var on) || !on || RuleTable.Of(p) is not { } table) continue;
            try
            {
                var (filled, suggested, problems) = await RunAsync(services, table, "system:rules", ct);
                changed += filled + suggested;
                if (filled + suggested > 0) logger.LogInformation("Rules {Action}: {Filled} records filled, {Suggested} suggestions made.", action.Key, filled, suggested);
                foreach (var problem in problems) logger.LogWarning("Rules {Action}: {Problem}", action.Key, problem);
            }
            catch (Exception e) when (e is not OperationCanceledException) { logger.LogWarning(e, "Rules {Action} did not run.", action.Key); }
        }
        return changed;
    }
}

/// <summary>The action record.apply-rules (see the head of the file).</summary>
public sealed class ApplyRulesAction(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "record.apply-rules";
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:record.apply-rules"), Tier = CatalogInputs.Of("action:record.apply-rules.tier"), Rule = CatalogInputs.Of("action:record.apply-rules.rule"),
        Result = CatalogInputs.Of("action:record.apply-rules.result"), Suggest = CatalogInputs.Of("action:record.apply-rules.suggest");
    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        if (parameters is null) return errors;
        void Wrong(string at, string message) => errors.Add(new(at, "wrong-type", "Def_Err_Type", message));
        void Known(JsonObject node, CatalogInputs inputs, string at) { foreach (var name in inputs.Unknown(node)) errors.Add(new($"{at}/{name}", "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not an input here.")); }
        void Set(JsonNode? node, string at)
        {
            if (node is not JsonObject { Count: > 0 } set) { Wrong(at, "An object is expected: a field to record, result, tier, reason, code or literal:text."); return; }
            foreach (var (name, value) in set)
                if (!RecordSql.IsName(name) || EntityJson.Str(value) is not { } text || !(RuleTable.Values.Contains(text) || text.StartsWith("literal:", StringComparison.Ordinal))) Wrong($"{at}/{name}", "The value is record, result, tier, reason, code or literal:text.");
        }

        Known(parameters, Properties, "");
        if (parameters["start"] is { } start && !(start is JsonValue sv && sv.TryGetValue<bool>(out _))) Wrong("/start", "start is true or false.");
        if (parameters["where"] is not JsonObject { Count: > 0 } where || !RecordFilter.IsWhere(where)) errors.Add(new("/where", "required", "Def_Err_Required", "where names the rows still to be decided. " + RecordFilter.WhereShape));
        if (parameters["result"] is not JsonObject result || !RecordSql.IsTypeKey(EntityJson.Str(result["recordType"])) || !RecordSql.IsName(EntityJson.Str(result["code"]))) errors.Add(new("/result", "required", "Def_Err_Required", "result is { recordType, code }: the coded list the rules give a row of."));
        else Known(result, Result, "/result");
        Set(parameters["fill"], "/fill");
        if (parameters["suggest"] is { } s)
        {
            if (s is not JsonObject suggest || !RecordSql.IsTypeKey(EntityJson.Str(suggest["recordType"]))) Wrong("/suggest", "suggest is { recordType, once, set }.");
            else
            {
                Known(suggest, Suggest, "/suggest");
                Set(suggest["set"], "/suggest/set");
                if (suggest["once"] is { } once && (once is not JsonArray names || names.Any(n => EntityJson.Str(n) is not { } name || (suggest["set"] as JsonObject)?.ContainsKey(name) != true))) Wrong("/suggest/once", "once is a list of fields of set.");
            }
        }
        if (parameters["tiers"] is not JsonArray { Count: > 0 and <= 20 } tiers) { errors.Add(new("/tiers", "required", "Def_Err_Required", "tiers is a list of 1 to 20 tiers.")); return errors; }
        for (var i = 0; i < tiers.Count; i++)
        {
            var at = $"/tiers/{i}";
            if (tiers[i] is not JsonObject tier) { Wrong(at, "A tier is { name, label, do, match, rules }."); continue; }
            Known(tier, Tier, at);
            if (string.IsNullOrWhiteSpace(EntityJson.Str(tier["name"]))) errors.Add(new(at + "/name", "required", "Def_Err_Required", "A tier has a name."));
            if (EntityJson.Str(tier["do"]) is not ("fill" or "suggest") and var act) Wrong(at + "/do", $"do is fill or suggest, not '{act}'.");
            else if (EntityJson.Str(tier["do"]) == "suggest" && parameters["suggest"] is null) errors.Add(new("/suggest", "required", "Def_Err_Required", "A tier that suggests needs suggest."));
            var fields = tier["match"] as JsonObject;
            if (fields is not { Count: > 0 and <= 5 } || fields.Any(m => !RecordSql.IsName(m.Key) || EntityJson.Str(m.Value) is not ("equals" or "starts"))) { Wrong(at + "/match", "match is an object of 1 to 5 fields to equals or starts."); continue; }
            if (tier["rules"] is not JsonArray { Count: > 0 and <= 2000 } rules) { errors.Add(new(at + "/rules", "required", "Def_Err_Required", "rules is a list of 1 to 2000 rules.")); continue; }
            for (var r = 0; r < rules.Count; r++)
            {
                if (rules[r] is not JsonObject rule || rule["when"] is not JsonArray when || when.Count != fields.Count || when.Any(w => string.IsNullOrWhiteSpace(EntityJson.Str(w))) || string.IsNullOrWhiteSpace(EntityJson.Str(rule["result"])))
                { Wrong($"{at}/rules/{r}", "A rule is { when, result, reason }: when has one text for each field of match."); continue; }
                Known(rule, Rule, $"{at}/rules/{r}");
            }
        }
        return errors;
    }

    /// <summary>Whether the caller may change the records the rules fill.</summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        return RuleTable.Of(invocation.Parameters) is not { } table || await services.GetRequiredService<RecordTypeRegistry>().GetAsync(table.RecordType, ct) is not { } type
            || await RecordAccess.CanWriteAsync(services, type, type.EditPermission, invocation.Roles, ct);
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        if (RuleTable.Of(invocation.Parameters) is not { } table || await services.GetRequiredService<RecordTypeRegistry>().GetAsync(table.RecordType, ct) is null) return ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
        if (!await MayAsync(invocation, ct)) return ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."));
        var (filled, suggested, problems) = await RuleTableRun.RunAsync(services, table, invocation.UserName ?? "system:rules", ct);
        if (problems.Count > 0) return ActionOutcome.Refused(Msg($"{filled} records were filled and {suggested} suggestions made; some were refused: {problems[0]}", $"{filled} رکورد پر شد و {suggested} پیشنهاد ساخته شد؛ برخی پذیرفته نشدند: {problems[0]}"));
        return ActionOutcome.Done(Msg($"{filled} records were filled and {suggested} suggestions made.", $"{filled} رکورد پر شد و {suggested} پیشنهاد ساخته شد."));
    }
}

/// <summary>The grid source record-rule-match (see the head of the file).</summary>
public sealed class RuleMatchProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:record-rule-match");
    public string Key => "record-rule-match";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (!Slug.IsValid(EntityJson.Str(parameters?["action"]))) errors.Add(new("/action", "required", "Def_Err_Required", "action is the key of the record.apply-rules action that holds the rules."));
        if (!RecordSql.IsName(EntityJson.Str(parameters?["record"]))) errors.Add(new("/record", "required", "Def_Err_Required", "record names the request parameter with the id of the record."));
        if (parameters?["labels"] is { } labels && (labels is not JsonObject texts || texts.Any(t => !RecordSql.IsName(t.Key) || EntityJson.Str(t.Value?["en"]) is null || EntityJson.Str(t.Value?["fa"]) is null)))
            errors.Add(new("/labels", "wrong-type", "Def_Err_Type", "labels is an object: a compared field to its name in fa and en."));
        foreach (var name in Properties.Unknown(parameters ?? [])) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of record-rule-match."));
        return errors;
    }

    private static async Task<(RuleTable? Table, RecordType? Type)> TableAsync(IServiceProvider services, IReadOnlyDictionary<string, string?> parameters, CancellationToken ct)
    {
        var action = await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync("action", parameters.GetValueOrDefault("action") ?? "", "core", ct);
        var table = action is null ? null : RuleTable.Of((JsonNode.Parse(action.PayloadJson) as JsonObject)?["parameters"] as JsonObject);
        return (table, table is null ? null : await services.GetRequiredService<RecordTypeRegistry>().GetAsync(table.RecordType, ct));
    }

    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var (_, type) = await TableAsync(scope.ServiceProvider, request.Parameters, ct);
        return type is null || await RecordAccess.CanReadAsync(scope.ServiceProvider, type, request.Roles, ct);
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var (table, type) = await TableAsync(services, request.Parameters, ct);
        if (table is null || type is null) throw new GridQueryException("unknown rule table");
        if (!await RecordAccess.CanReadAsync(services, type, request.Roles, ct)) throw new UnauthorizedAccessException();
        var name = request.Parameters.GetValueOrDefault("record") ?? "";
        var given = request.Grid.Filters.FirstOrDefault(f => f.Op is "eq" or "" && string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase))?.Value ?? request.Query?.GetValueOrDefault(name);
        if (!int.TryParse(given, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) return ([], 0);

        type = await RecordRowAccess.BindAsync(services, type, request.Roles, ct);
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        RecordRowAccess.Apply(filter, type, request.Roles, request.UserName);
        filter.Add($"{RecordSql.Sys(type, "id")} = {filter.Param(id)}");
        var hidden = type.HiddenFrom(request.Roles);
        var inputs = table.Inputs.Where(i => RecordFields.Of(type, i) is not null && !hidden.Contains(i)).ToList();
        if (inputs.Count != table.Inputs.Count) return ([], 0);   // a reader who may not see what is compared is not told the outcome
        var rows = await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(), $"SELECT {string.Join(", ", inputs.Select(i => RecordSql.Column(type, i)))} FROM {RecordSql.Quoted(type.Key)}{filter.Sql};", parameters, inputs, ct);
        if (rows.Count == 0) return ([], 0);
        var match = table.Find(rows[0]);
        var labels = request.Parameters.GetValueOrDefault("labels") is { } text ? JsonNode.Parse(text) as JsonObject : null;
        var persian = request.Culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase);
        var row = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = id, ["tier"] = match?.Tier.Label, ["reason"] = match?.Rule.Reason, ["result"] = match?.Rule.Result,
            ["input"] = match is { } m ? RuleTable.Input(m.Tier, m.Rule, rows[0], f => EntityJson.Str(labels?[f]?[persian ? "fa" : "en"]) ?? f, persian) : null,
        };
        return ([row], 1);
    }
}
