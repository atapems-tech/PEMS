using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// A rule table: known texts of a record to a row of a coded list, in tiers from certain to likely. Two parts read one definition: the action record.apply-rules
// (with "start": true also run once at every start, for the rows that came in since).

/// <summary>One rule of a tier: the texts it wants, the code it gives and why, with the Persian text when it has one of its own.</summary>
public sealed record RuleTableRule(IReadOnlyList<string> When, string Result, string? Reason, string? ReasonFa = null)
{
    public string? ReasonIn(bool persian) => persian && !string.IsNullOrEmpty(ReasonFa) ? ReasonFa : Reason;
}

/// <summary>One tier of a rule table.</summary>
public sealed record RuleTableTier(string Name, string Label, bool Fill, IReadOnlyList<(string Field, bool Starts)> Match, IReadOnlyList<RuleTableRule> Rules)
{
    /// <summary>The model whose rows are the rules (<c>"rules": { model, where, when, result, reason, sort }</c>); null when they stand in the
    /// definition.</summary>
    public JsonObject? From { get; init; }
}

/// <summary>A rule table read from the parameters of its action (see the head of the file).</summary>
public sealed record RuleTable(string RecordType, JsonObject Where, string ResultType, string ResultCode, IReadOnlyList<RuleTableTier> Tiers, JsonObject Fill,
    JsonObject? Suggest)
{
    public const int MaxRules = 2000;
    private const string ReasonFa = "reason.fa";
    public static readonly IReadOnlyCollection<string> Values = ["record", "result", "tier", "reason", ReasonFa, "code"];

    public IReadOnlyList<string> Inputs => Tiers.SelectMany(t => t.Match).Select(m => m.Field).Distinct(StringComparer.Ordinal).ToList();

    public static RuleTable? Of(JsonObject? p)
    {
        if (Str(p?["recordType"]) is not { } type || p!["where"] is not JsonObject where || p["result"] is not JsonObject result
            || p["tiers"] is not JsonArray tiers || p["fill"] is not JsonObject fill)
            return null;
        return new(type, where, Str(result["recordType"]) ?? "", Str(result["code"])
            ?? "", tiers.OfType<JsonObject>().Select(Tier).ToList(), fill, p["suggest"] as JsonObject);
    }

    /// <summary>The table with the rules people keep as rows of a model: the active ones, in their order, read as the engine reads them.</summary>
    public static async Task<RuleTable?> ReadAsync(IRecordRows rows, JsonObject? p, CancellationToken ct)
    {
        if (Of(p) is not { } table) return null;
        var tiers = new List<RuleTableTier>();
        foreach (var tier in table.Tiers) tiers.Add(tier.From is { } from ? tier with { Rules = await RulesAsync(rows, from, ct) } : tier);
        return table with { Tiers = tiers };
    }

    // a rule without one of its texts would fit every record, so it does not count
    private static async Task<IReadOnlyList<RuleTableRule>> RulesAsync(IRecordRows rows, JsonObject from, CancellationToken ct)
    {
        var (when, result) = (EntityJson.Names(from["when"]), Str(from["result"])!);
        var (reason, reasonFa) = (Str(from["reason"]) ?? Str(from["reason"]?["en"]), from["reason"] is JsonObject both ? Str(both["fa"]) : null);
        var where = from["where"]?.DeepClone() as JsonObject ?? [];
        where["is-active"] = true;
        var read = await rows.RowsAsync(Str(from["model"])!, when.Append(result).Append(reason).Append(reasonFa).OfType<string>().Distinct().ToList(), where,
            Str(from["sort"]), MaxRules, null, ct);
        string Held(Dictionary<string, object?> row, string name) => (row.GetValueOrDefault(name)?.ToString() ?? "").Trim();
        string? Said(Dictionary<string, object?> row, string? name) => name is null ? null : Held(row, name);
        return read.Select(r => new RuleTableRule(when.Select(w => Held(r, w)).ToList(), Held(r, result), Said(r, reason), Said(r, reasonFa)))
            .Where(r => r.Result.Length > 0 && r.When.All(w => w.Length > 0)).ToList();
    }

    private static RuleTableTier Tier(JsonObject t)
    {
        var name = Str(t["name"]) ?? "";
        return new(name, Str(t["label"]) ?? name, Str(t["do"]) != "suggest",
            (t["match"] as JsonObject ?? []).Select(m => (m.Key, Str(m.Value) == "starts")).ToList(),
            (t["rules"] as JsonArray ?? []).OfType<JsonObject>()
                .Select(r => new RuleTableRule((r["when"] as JsonArray ?? []).Select(w => Str(w) ?? "").ToList(), Str(r["result"]) ?? "", Str(r["reason"])))
                .ToList()) { From = t["rules"] as JsonObject };
    }

    /// <summary>The first rule that fits the texts of a row, in the order of the tiers; with <paramref name="known"/> only rules whose code is one of them.
    /// Pure.</summary>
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
            if (starts ? !text.StartsWith(rule.When[i], StringComparison.OrdinalIgnoreCase) : !text.Equals(rule.When[i], StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    /// <summary>What was compared, in words: each field by its title, with its text (or the start the rule asks for). Pure.</summary>
    public static string Input(RuleTableTier tier, RuleTableRule rule, IReadOnlyDictionary<string, object?> row, Func<string, string> title, bool persian)
    {
        return string.Join(Say(persian, "list.comma"), tier.Match.Select((m, i) => m.Starts
            ? Say(persian, "record.startsWith", title(m.Field), rule.When[i]) : $"{title(m.Field)} = \"{Text(row, m.Field)}\""));
    }

    /// <summary>The values a match writes: each field of <paramref name="set"/> to record, result, tier, reason, reason.fa, code or literal:text. Pure.</summary>
    public static Dictionary<string, object?> Written(JsonObject set, int record, int result, RuleTableTier tier, RuleTableRule rule)
        => set.ToDictionary(s => s.Key, s => Str(s.Value) switch
        {
            "record" => record, "result" => result, "tier" => tier.Name, "reason" => rule.Reason, ReasonFa => rule.ReasonFa, "code" => rule.Result,
            { } text when text.StartsWith("literal:", StringComparison.Ordinal) => text[8..],
            _ => (object?)null,
        }, StringComparer.Ordinal);
}

/// <summary>The run of a rule table over the rows still to be decided.</summary>
public static class RuleTableRun
{
    public const int PageRows = 1000;

    public static async Task<(int Filled, int Suggested, IReadOnlyList<string> Problems)> RunAsync(IServiceProvider services, RuleTable table, string userName,
        CancellationToken ct)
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
                    refused = await rows.UpdateAsync(table.RecordType, id, RuleTable.Written(table.Fill, id, codes[match.Rule.Result], match.Tier, match.Rule),
                        userName, ct);
                    if (refused is null) filled++;
                }
                else
                {
                    if (table.Suggest is not { } suggest || Str(suggest["recordType"]) is not { } to || suggest["set"] is not JsonObject set) continue;
                    var values = RuleTable.Written(set, id, codes[match.Rule.Result], match.Tier, match.Rule);
                    var same = new JsonObject();
                    foreach (var name in (suggest["once"] as JsonArray ?? []).Select(Str).OfType<string>())
                        same[name] = JsonValue.Create(values.GetValueOrDefault(name));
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

    /// <summary>The rule tables with <c>start: true</c>, run once at the start of the application.</summary>
    public static async Task<int> StartAsync(IServiceProvider services, ILogger logger, CancellationToken ct = default)
    {
        var changed = 0;
        foreach (var action in await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync("action", ct: ct))
        {
            if (JsonNode.Parse(action.PayloadJson) is not JsonObject root || Str(root["handler"]) != ApplyRulesAction.HandlerKey
                || root["parameters"] is not JsonObject p) continue;
            if (!On(p["start"])) continue;
            try
            {
                if (await RuleTable.ReadAsync(services.GetRequiredService<IRecordRows>(), p, ct) is not { } table) continue;
                var (filled, suggested, problems) = await RunAsync(services, table, "system:rules", ct);
                changed += filled + suggested;
                if (filled + suggested > 0)
                    logger.LogInformation("Rules {Action}: {Filled} records filled, {Suggested} suggestions made.", action.Key, filled, suggested);
                foreach (var problem in problems) logger.LogWarning("Rules {Action}: {Problem}", action.Key, problem);
            }
            catch (Exception e) when (e is not OperationCanceledException) { logger.LogWarning(e, "Rules {Action} did not run.", action.Key); }
        }
        return changed;
    }
}

/// <summary>The action record.apply-rules (see the head of the file).</summary>
public sealed class ApplyRulesAction(IServiceScopeFactory scopes) : DefinitionHandler(HandlerKey), IActionHandler, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "record.apply-rules";

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        RecordFields.CheckKey(parameters, errors);
        if (parameters is null) return;
        void Set(JsonNode? node, string at)
        {
            if (node is not JsonObject { Count: > 0 } set)
                { errors.WrongType(at, "An object is expected: a field to record, result, tier, reason, reason.fa, code or literal:text."); return; }
            foreach (var (name, value) in set)
                if (!RecordSql.IsName(name) || Str(value) is not { } text
                    || !(RuleTable.Values.Contains(text) || text.StartsWith("literal:", StringComparison.Ordinal)))
                    errors.WrongType($"{at}/{name}", "The value is record, result, tier, reason, reason.fa, code or literal:text.");
        }

        if (parameters["where"] is not JsonObject { Count: > 0 } where || !RecordFilter.IsWhere(where))
            errors.Required("/where", "where names the rows still to be decided. " + RecordFilter.WhereShape);
        if (parameters["result"] is not JsonObject result || !RecordSql.IsTypeKey(Str(result["recordType"])) || !RecordSql.IsName(Str(result["code"])))
            errors.Required("/result", "result is { recordType, code }: the coded list the rules give a row of.");
        Set(parameters["fill"], "/fill");
        if (parameters["suggest"] is { } s)
        {
            if (s is not JsonObject suggest || !RecordSql.IsTypeKey(Str(suggest["recordType"])))
                errors.WrongType("/suggest", "suggest is { recordType, once, set }.");
            else
            {
                Set(suggest["set"], "/suggest/set");
                if (suggest["once"] is { } once
                    && (once is not JsonArray names || names.Any(n => Str(n) is not { } name || (suggest["set"] as JsonObject)?.ContainsKey(name) != true)))
                    errors.WrongType("/suggest/once", "once is a list of fields of set.");
            }
        }
        if (parameters["tiers"] is not JsonArray { Count: > 0 and <= 20 } tiers) { errors.Required("/tiers", "tiers is a list of 1 to 20 tiers."); return; }
        for (var i = 0; i < tiers.Count; i++)
            if (tiers[i] is JsonObject tier) CheckTier(tier, $"/tiers/{i}", parameters["suggest"] is not null, errors);
            else errors.WrongType($"/tiers/{i}", "A tier is { name, label, do, match, rules }.");
    }

    private static void CheckTier(JsonObject tier, string at, bool suggests, List<DefinitionFieldError> errors)
    {
        if (string.IsNullOrWhiteSpace(Str(tier["name"]))) errors.Required(at + "/name", "A tier has a name.");
        if (Str(tier["do"]) is not ("fill" or "suggest") and var act) errors.WrongType(at + "/do", $"do is fill or suggest, not '{act}'.");
        else if (Str(tier["do"]) == "suggest" && !suggests) errors.Required("/suggest", "A tier that suggests needs suggest.");
        var fields = tier["match"] as JsonObject;
        if (fields is not { Count: > 0 and <= 5 } || fields.Any(m => !RecordSql.IsName(m.Key) || Str(m.Value) is not ("equals" or "starts")))
            { errors.WrongType(at + "/match", "match is an object of 1 to 5 fields to equals or starts."); return; }
        if (tier["rules"] is JsonObject from) { CheckRows(from, fields.Count, at + "/rules", errors); return; }
        if (tier["rules"] is not JsonArray { Count: > 0 and <= RuleTable.MaxRules } rules)
            { errors.Required(at + "/rules", $"rules is a list of 1 to {RuleTable.MaxRules} rules, or the model that holds them."); return; }
        for (var r = 0; r < rules.Count; r++)
            if (rules[r] is not JsonObject rule || rule["when"] is not JsonArray when || when.Count != fields.Count
                || when.Any(w => string.IsNullOrWhiteSpace(Str(w))) || string.IsNullOrWhiteSpace(Str(rule["result"])))
                errors.WrongType($"{at}/rules/{r}", "A rule is { when, result, reason }: when has one text for each field of match.");
    }

    private static void CheckRows(JsonObject from, int texts, string at, List<DefinitionFieldError> errors)
    {
        errors.ExpectOnly(from, CatalogInputs.Of("action:record.apply-rules.rows"), at, "an input here");
        errors.ExpectWhere(from["where"], at + "/where");
        if (!RecordSql.IsTypeKey(Str(from["model"])) || !RecordSql.IsName(Str(from["result"])) || EntityJson.Names(from["when"]) is not { } when
            || when.Count != texts || when.Any(w => !RecordSql.IsName(w)))
            errors.WrongType(at, "The rows of a model are { model, where, when, result, reason, sort }: when has one field for each field of match.");
        errors.Expect(from["sort"], v => RecordSql.IsName(Str(v)?.TrimStart('-')), at + "/sort", "sort is a field of the model.");
        errors.Expect(from["reason"], v => RecordSql.IsName(Str(v)) || v is JsonObject { Count: 2 } both && RecordSql.IsName(Str(both["en"]))
            && RecordSql.IsName(Str(both["fa"])), at + "/reason", "reason is a field of the model, or { en, fa }: a field for each language.");
    }

    /// <summary>Whether the caller may change the records the rules fill.</summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        return RuleTable.Of(invocation.Parameters) is not { } table
            || await services.GetRequiredService<RecordTypeRegistry>().GetAsync(table.RecordType, ct) is not { } type
            || await RecordAccess.CanWriteAsync(services, type, type.EditPermission, invocation.Roles, ct);
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        if (!await MayAsync(invocation, ct)) return ActionOutcome.NotPermitted;
        if (await RuleTable.ReadAsync(services.GetRequiredService<IRecordRows>(), invocation.Parameters, ct) is not { } table
            || await services.GetRequiredService<RecordTypeRegistry>().GetAsync(table.RecordType, ct) is null)
            return ActionOutcome.NotSetUp;
        var (filled, suggested, problems) = await RuleTableRun.RunAsync(services, table, invocation.UserName ?? "system:rules", ct);
        if (problems.Count > 0)
            return ActionOutcome.Refused(EngineText("record.recordsWereFilledSuggestionsMade", filled, suggested, problems[0]));
        return ActionOutcome.Done(EngineText("record.recordsWereFilledSuggestionsMade2", filled, suggested));
    }
}

/// <summary>The grid source record-rule-match (see the head of the file).</summary>
public sealed class RuleMatchProvider(IServiceScopeFactory scopes) : DefinitionHandler("record-rule-match"), IGridDataProvider, IAccessGate<GridDataRequest>
{

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (!Slug.IsValid(Str(parameters?["action"]))) errors.Required("/action", "action is the key of the record.apply-rules action that holds the rules.");
        if (!RecordSql.IsName(Str(parameters?["record"]))) errors.Required("/record", "record names the request parameter with the id of the record.");
        if (parameters?["labels"] is { } labels
            && (labels is not JsonObject texts || texts.Any(t => !RecordSql.IsName(t.Key) || Str(t.Value?["en"]) is null || Str(t.Value?["fa"]) is null)))
            errors.WrongType("/labels", "labels is an object: a compared field to its name in fa and en.");
    }

    private static async Task<(RuleTable? Table, RecordType? Type)> TableAsync(IServiceProvider services, IReadOnlyDictionary<string, string?> parameters,
        CancellationToken ct)
    {
        var action = await services.GetRequiredService<IDefinitionStore>()
            .GetPublishedAsync("action", parameters.GetValueOrDefault("action") ?? "", "core", ct);
        var table = action is null ? null : await RuleTable.ReadAsync(services.GetRequiredService<IRecordRows>(),
            (JsonNode.Parse(action.PayloadJson) as JsonObject)?["parameters"] as JsonObject, ct);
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
        var given = request.Asked(name);
        if (RecordLookups.Id(given) is not { } id) return ([], 0);

        type = await RecordRowAccess.BindAsync(services, type, request.Roles, ct);
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        RecordRowAccess.Apply(filter, type, request.Roles, request.UserName);
        filter.Add($"{RecordSql.Column(type, "id")} = {filter.Param(id)}");
        var hidden = type.HiddenFrom(request.Roles);
        var inputs = table.Inputs.Where(i => RecordFields.Of(type, i) is not null && !hidden.Contains(i)).ToList();
        if (inputs.Count != table.Inputs.Count) return ([], 0);   // a reader who may not see what is compared is not told the outcome
        var rows = await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(),
            $"SELECT {string.Join(", ", inputs.Select(i => RecordSql.Column(type, i)))} FROM {RecordSql.Quoted(type.Key)}{filter.Sql};", parameters, inputs,
            ct);
        if (rows.Count == 0) return ([], 0);
        var match = table.Find(rows[0]);
        var labels = request.Parameters.Json("labels") as JsonObject;
        var persian = request.Culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase);
        var row = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = id, ["tier"] = match?.Tier.Label, ["reason"] = match?.Rule.ReasonIn(persian), ["result"] = match?.Rule.Result,
            ["input"] = match is { } m ? RuleTable.Input(m.Tier, m.Rule, rows[0], f => Str(labels?[f]?[persian ? "fa" : "en"]) ?? f, persian) : null,
        };
        return ([row], 1);
    }
}
