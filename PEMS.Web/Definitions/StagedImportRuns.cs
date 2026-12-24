using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Imports;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1350 (e13): a staged import whose rows run an action that is already defined. A page and a workbook that do the same thing share one set of steps: the import finds the rows a line
// talks about, says before the commit what the action would refuse, and the commit runs the action. Optional properties of the profile (the parameters of record.import.stage); all data, no
// module, model, table, status or field name is known here.
//   find:  { "<lookup field>": { source, args, by: [ { "<column of the file>": "<column of the source>" } ], value, messages: { blank, none, many } } }
//          the key of a row a line names by several texts, or by one of several ways: the first way of `by` whose cells are all filled decides; one row of the grid data source must hold the
//          texts (without case and runs of spaces), its `value` column (default id) goes into the field. The cells are read after the normalizers and values of the profile.
//   rules: a rule set of the model ("set" of a rule): each new row that has no error is asked the rules when it is staged, so the review shows what a save would refuse. The commit names it too.
//   check: [ { source, args, match: { "<column of the source>": "<field>" }, refuse: [ { when, message } ] } ]
//          what a data source says of a row: the source is read once for each set of `args` (param:<field>, param:<field>?, literal:text), the row that holds the `match` values is `row` (empty
//          when there is none), the staged values are `values`; the first `when` that holds makes the line an error row with its message, {column} filled
//          from the row of the source.
//   commit.action: { key, values: { "<posted name>": "<field>" }, id, done }
//          the commit posts the staged values to this action in place of writing the target table: once for each row, or once for each group in the mode group (a field whose rows differ is
//          posted as their values joined by commas). `id` names the returned value that is the record made (a group without it keeps the value it is grouped by), `done` the returned number of
//          rows that were written (default all). The action keeps its own permission, gates, checks and history; what it refuses is undone and the reason stays with the row or the group.
//          Without `existing` the stored rows are not compared: the action decides.
//   previewTitle, previewSubtitle: `{column:text}` shows the text of the file.
public static class StagedImportRuns
{
    public const string Find = "find", Check = "check", Action = "action";
    public const int MaxWays = 4, MaxChecks = 5, MaxRefusals = 10, MaxRows = 50000;
    public static readonly IReadOnlyCollection<string> CheckRoots = ["row", "values"];

    private static readonly CatalogInputs FindInputs = CatalogInputs.Of("import.profile.find"), CheckInputs = CatalogInputs.Of("import.profile.check"), ActionInputs = CatalogInputs.Of("import.profile.commit.action");
    private static readonly string[] FoundTexts = ["blank", "none", "many"];

    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    private static string Key(object? value) => value is null ? "" : Spaces.Replace(EntityJson.Show(RecordValues.Shown(value)).Trim(), " ").ToLowerInvariant();

    private static bool IsText(JsonNode? node) => node is JsonObject o && !string.IsNullOrWhiteSpace(EntityJson.Str(o["en"])) && !string.IsNullOrWhiteSpace(EntityJson.Str(o["fa"]));

    private static TranslatableText? TextOf(JsonNode? node) => IsText(node) ? node.Deserialize<TranslatableText>(PemsJson.Options) : null;

    // ---- the check of a definition

    /// <summary>Checks <c>find</c>, <c>rules</c>, <c>check</c> and <c>commit.action</c> of a profile, each problem at its pointer.</summary>
    public static void Validate(JsonObject p, List<DefinitionFieldError> errors)
    {
        void Bad(string at, string message) => errors.Add(new(at, "wrong-type", "Def_Err_Type", message));
        void Unknown(JsonObject part, CatalogInputs inputs, string at)
        {
            foreach (var x in part) if (!inputs.Contains(x.Key)) errors.Add(new(at + "/" + x.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{x.Key}' is not a property here."));
        }
        void Source(JsonObject part, string at)
        {
            var found = new List<DefinitionFieldError>();
            RowsReadStep.CheckSource(part, MaxRows, found);
            errors.AddRange(found.Select(e => e with { Pointer = at + e.Pointer }));
        }
        bool Names(JsonNode? node) => node is JsonObject { Count: > 0 } o && o.All(x => !string.IsNullOrWhiteSpace(EntityJson.Str(x.Value)));

        RecordRules.CheckSetParameter(p, errors);
        if (p[Find] is { } find)
        {
            if (find is not JsonObject fields) Bad("/find", "find maps a lookup field to { source, by }.");
            else
                foreach (var (field, node) in fields)
                {
                    var at = "/find/" + field;
                    RecordFields.CheckNames([field], at, errors);
                    if (node is not JsonObject spec) { Bad(at, "A field is found by { source, by }."); continue; }
                    Unknown(spec, FindInputs, at);
                    Source(spec, at);
                    if (p["lookups"] is JsonObject lookups && lookups.ContainsKey(field)) errors.Add(new(at, "overlap", "Def_Err_Overlap", "A field is found by find or by lookups, not by both."));
                    if (spec["by"] is not JsonArray { Count: > 0 and <= MaxWays } ways || ways.Any(w => !Names(w))) Bad(at + "/by", $"by lists 1 to {MaxWays} ways, each a map of a column of the file to a column of the source.");
                    if (spec["value"] is { } value && string.IsNullOrWhiteSpace(EntityJson.Str(value))) Bad(at + "/value", "value names a column of the source.");
                    if (spec["messages"] is { } messages && (messages is not JsonObject texts || texts.Any(t => !FoundTexts.Contains(t.Key) || !IsText(t.Value)))) Bad(at + "/messages", "messages is { blank, none, many }, each { fa, en }.");
                    else foreach (var text in spec["messages"] as JsonObject ?? []) RefusalTexts.Check(text.Value, at + "/messages/" + text.Key, ["values"], errors);
                }
        }
        if (p[Check] is { } check)
        {
            if (check is not JsonArray { Count: > 0 and <= MaxChecks } checks) Bad("/check", $"check lists 1 to {MaxChecks} data sources to ask.");
            else
                for (var i = 0; i < checks.Count; i++)
                {
                    var at = $"/check/{i}";
                    if (checks[i] is not JsonObject one) { Bad(at, "A check is { source, args, match, refuse }."); continue; }
                    Unknown(one, CheckInputs, at);
                    Source(one, at);
                    if (!Names(one["match"])) Bad(at + "/match", "match maps a column of the source to a field of the row.");
                    if (one["refuse"] is not JsonArray { Count: > 0 and <= MaxRefusals } refusals) { Bad(at + "/refuse", $"refuse lists 1 to {MaxRefusals} of {{ when, message }}."); continue; }
                    for (var r = 0; r < refusals.Count; r++)
                    {
                        var into = $"{at}/refuse/{r}";
                        if (EntityJson.Str(refusals[r]?["when"]) is not { Length: > 0 } when) errors.Add(new(into + "/when", "required", "Def_Err_Required", "when is an expression over row and values."));
                        else if (!ExpressionCompiler.TryCompile(when, out _, out var problem, CheckRoots)) errors.Add(new(into + "/when", problem!.Code, "Def_Err_Expression", problem.Message));
                        if (!IsText(refusals[r]?["message"])) errors.Add(new(into + "/message", "required", "Def_Err_Required", "message is { fa, en }."));
                    }
                }
        }
        if ((p["commit"] as JsonObject)?[Action] is { } action)
        {
            const string at = "/commit/action";
            if (action is not JsonObject run) { Bad(at, "commit.action is { key, values, id, done }."); return; }
            Unknown(run, ActionInputs, at);
            if (!Slug.IsValid(EntityJson.Str(run["key"]))) errors.Add(new(at + "/key", "required", "Def_Err_Required", "key is the key of an action."));
            if (!Names(run["values"])) errors.Add(new(at + "/values", "required", "Def_Err_Required", "values maps a posted name to a field of the row."));
            foreach (var name in new[] { "id", "done" }) if (run[name] is { } given && string.IsNullOrWhiteSpace(EntityJson.Str(given))) Bad(at + "/" + name, name + " names a value the action returns.");
            if (run["id"] is null && EntityJson.Str(p["commit"]!["mode"]) != StagedImportCommit.Group) errors.Add(new(at + "/id", "required", "Def_Err_Required", "id names the returned value that is the record a row made."));
            foreach (var other in new[] { "groups", "links", "post", "taken", "fill", "split", "existing" })
                if (p[other] is not null) errors.Add(new("/" + other, "overlap", "Def_Err_Overlap", $"'{other}' is work of the engine's own write; an import that runs an action leaves it to the action."));
        }
    }

    // ---- find

    /// <summary>
    /// The key a line names, or why there is none. The first way whose cells are all filled is taken (<paramref name="cell"/> gives the text of a column of the file); no such way: the message
    /// <c>blank</c>, or nothing when the profile has none (a required field says so itself). Pure.
    /// </summary>
    public static (string? Value, TranslatableText? Problem) Found(JsonObject spec, Func<string, string> cell, IReadOnlyList<Dictionary<string, object?>> rows)
    {
        var asks = (spec["by"] as JsonArray ?? []).OfType<JsonObject>().SelectMany(w => w.Select(c => c.Key)).Distinct(StringComparer.Ordinal);
        TranslatableText? Said(string which)   // SCRUM-1383: with the cells of the line
            => TextOf((spec["messages"] as JsonObject)?[which]) is { } text ? RefusalTexts.Fill(text, asks.ToDictionary(c => c, c => (object?)cell(c), StringComparer.Ordinal)) : null;
        foreach (var way in (spec["by"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var asked = way.Select(w => (Column: EntityJson.Str(w.Value) ?? "", Text: Key(cell(w.Key)))).ToList();
            if (asked.Count == 0 || asked.Any(a => a.Text.Length == 0)) continue;
            var hits = rows.Where(r => asked.All(a => Key(r.GetValueOrDefault(a.Column)) == a.Text)).Take(2).ToList();
            return hits.Count switch
            {
                1 => (EntityJson.Show(RecordValues.Shown(hits[0].GetValueOrDefault(EntityJson.Str(spec["value"]) ?? "id"))), null),
                0 => (null, Said("none") ?? Msg("No row has these values.", "ردیفی با این مقدارها پیدا نشد.")),
                _ => (null, Said("many") ?? Msg("More than one row has these values.", "بیش از یک ردیف این مقدارها را دارد.")),
            };
        }
        return (null, Said("blank"));
    }

    /// <summary>The found keys written into the source rows, and the problems (field and text) by the position of the row; a source the user may not read refuses the file.</summary>
    internal static async Task<(List<StagedImportClassifier.SourceRow> Rows, IReadOnlyDictionary<(string Sheet, int Row), List<(string Field, TranslatableText Text)>> Problems, TranslatableText? Refusal)> FindAsync(
        IServiceProvider services, JsonObject p, List<StagedImportClassifier.SourceRow> rows, ActionInvocation invocation, CancellationToken ct)
    {
        var problems = new Dictionary<(string, int), List<(string, TranslatableText)>>();
        foreach (var (field, node) in p[Find] as JsonObject ?? [])
        {
            if (node is not JsonObject spec) continue;
            var (read, refused) = await RowsReadStep.RowsAsync(services, invocation with { Parameters = spec }, MaxRows, ct);
            if (refused is not null) return (rows, problems, Reason(refused));
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var (value, problem) = Found(spec, name => StagedImportClassifier.CellText(p, name, row.Values.GetValueOrDefault(name)), read);
                rows[i] = row with { Values = new Dictionary<string, string?>(row.Values, StringComparer.Ordinal) { [field] = value } };
                if (problem is null) continue;
                if (!problems.TryGetValue((row.Sheet, row.RowNumber), out var said)) problems[(row.Sheet, row.RowNumber)] = said = [];
                said.Add((field, problem));
            }
        }
        return (rows, problems, null);
    }

    /// <summary>A classified row with what <see cref="FindAsync"/> said of it, in place of the general "required" of the same field.</summary>
    internal static StagedImportClassifier.ClassifiedRow WithFound(StagedImportClassifier.ClassifiedRow row, IReadOnlyDictionary<(string Sheet, int Row), List<(string Field, TranslatableText Text)>> problems, JsonObject p)
    {
        if (!problems.TryGetValue((row.Sheet, row.SourceRowNumber), out var said)) return row;
        var kept = row with { Messages = row.Messages.Where(m => m.Code != "required" || said.All(s => s.Field != m.Field)).ToList() };
        return StagedImportStageAction.WithErrors(kept, said.Select(s => Error(0, row.SourceRowNumber, s.Field, s.Text)), p);
    }

    private static ImportStepError Error(int position, int rowNumber, string? field, TranslatableText text)
        => new(position, rowNumber, field, text.Resolve(CultureInfo.GetCultureInfo("en")), text.Resolve(CultureInfo.GetCultureInfo("fa")));

    private static readonly Regex TextSlot = new(@"\{([a-z][a-z0-9-]*):text\}", RegexOptions.Compiled);

    /// <summary>The preview of a staged row: <c>{field}</c> is a value of the row, <c>{column:text}</c> the text of the file (a lookup is a key in the row, the reviewer knows its text). Pure.</summary>
    public static string Preview(string? template, JsonObject p, IReadOnlyDictionary<string, object?> values, IReadOnlyDictionary<string, string?>? texts)
        => StagedImportParser.FormatTemplate(template, values) is var shown && !shown.Contains(":text}", StringComparison.Ordinal) ? shown
            : TextSlot.Replace(shown, m => StagedImportClassifier.CellText(p, m.Groups[1].Value, texts?.GetValueOrDefault(m.Groups[1].Value))).Trim();

    // ---- check and rules, when a row is staged

    /// <summary>The first refusal of a check that holds for a row, or null; an expression that cannot be worked out does not hold (the action decides at the commit). Pure.</summary>
    public static TranslatableText? Refused(JsonObject check, IReadOnlyDictionary<string, object?> row, IReadOnlyDictionary<string, object?> values)
    {
        static Dictionary<string, object?> Shown(IReadOnlyDictionary<string, object?> given) => given.ToDictionary(x => x.Key, x => RecordValues.Shown(x.Value), StringComparer.Ordinal);
        var context = new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal) { ["row"] = Shown(row), ["values"] = Shown(values) }, DateTime.Now);
        foreach (var refusal in (check["refuse"] as JsonArray ?? []).OfType<JsonObject>())
        {
            try { if (ExpressionCompiler.Compile(EntityJson.Str(refusal["when"]) ?? "false", CheckRoots).EvaluateCondition(context)) return Filled(TextOf(refusal["message"]), row) ?? Msg("This row is refused.", "این ردیف پذیرفته نمی‌شود."); }
            catch (ExpressionException) { }
        }
        return null;
    }

    private static TranslatableText? Filled(TranslatableText? text, IReadOnlyDictionary<string, object?> row)
        => text is null ? null : TranslatableText.From(text.Texts.Select(t => KeyValuePair.Create(t.Key, (string?)RowsReadStep.Fill(t.Value, new Dictionary<string, object?>(row, StringComparer.Ordinal)))));

    /// <summary>What the checks and the rule set of the profile refuse of the rows that would be committed, by the 1-based position of the row; every problem of a row (SCRUM-1383): one for each check, then each broken rule at its field.</summary>
    internal static async Task<(IReadOnlyList<ImportStepError> Errors, TranslatableText? Refusal)> ProblemsAsync(IServiceProvider services, PEMSDbContext db, RecordType target, JsonObject p,
        IReadOnlyList<StagedImportClassifier.ClassifiedRow> rows, ActionInvocation invocation, CancellationToken ct)
    {
        var errors = new List<ImportStepError>();
        foreach (var check in (p[Check] as JsonArray ?? []).OfType<JsonObject>())
        {
            var match = (check["match"] as JsonObject ?? []).Select(m => (Column: m.Key, Field: EntityJson.Str(m.Value) ?? "")).ToList();
            var read = new Dictionary<string, Dictionary<string, Dictionary<string, object?>>>(StringComparer.Ordinal);   // the args, then the match values, to the row
            for (var i = 0; i < rows.Count; i++)
            {
                if (!rows[i].Include) continue;
                var values = rows[i].Values;
                var given = values.ToDictionary(v => v.Key, v => v.Value is null ? null : EntityJson.Show(RecordValues.Shown(v.Value)), StringComparer.Ordinal);
                if (RowsPipelineProvider.Filters(check["args"] as JsonObject, given) is not { } filters) continue;   // a required value is empty: nothing to ask
                var asked = string.Join('\n', filters.Select(f => f.Key + "=" + f.Value));
                if (!read.TryGetValue(asked, out var found))
                {
                    var (all, refused) = await RowsReadStep.RowsAsync(services, invocation with { Parameters = check, Values = given }, MaxRows, ct);
                    if (refused is not null) return ([], Reason(refused));
                    read[asked] = found = new(StringComparer.Ordinal);
                    foreach (var one in all) found.TryAdd(string.Join('\n', match.Select(m => Key(one.GetValueOrDefault(m.Column)))), one);
                }
                var row = found.GetValueOrDefault(string.Join('\n', match.Select(m => Key(values.GetValueOrDefault(m.Field))))) ?? new Dictionary<string, object?>(StringComparer.Ordinal);
                if (Refused(check, row, values) is { } refusal) errors.Add(Error(i + 1, rows[i].SourceRowNumber, null, refusal));
            }
        }
        if (EntityJson.Str(p[RecordRules.SetParameter]) is { } set)
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i].Outcome != StagedImportClassifier.Outcomes.New || !rows[i].Include) continue;
                var row = target.Fields.ToDictionary(f => f.Name, f => rows[i].Values.GetValueOrDefault(f.Name), StringComparer.Ordinal);   // a column the file does not have is empty, as on a form
                foreach (var broken in await RecordRules.CheckAsync(services, db, target, row, null, invocation.UserName, ct, set: set))
                    errors.Add(Error(i + 1, rows[i].SourceRowNumber, broken.Field, RecordRules.MessageOf(broken)));
            }
        return ([.. errors.OrderBy(e => e.StagedRowId)], null);
    }

    /// <summary>The rule set of the profile as the commit's own write takes it, or null.</summary>
    internal static JsonObject? RuleSet(JsonObject p) => EntityJson.Str(p[RecordRules.SetParameter]) is { } set ? new JsonObject { [RecordRules.SetParameter] = set } : null;

    // ---- the action of the commit

    /// <summary>The <c>commit.action</c> of a profile.</summary>
    public sealed record Run(string Key, JsonObject Values, string? Id, string? Done);

    /// <summary>One staged row that waits for its action: its id, its identity key, its number in the file and its staged values.</summary>
    internal sealed record Waiting(int StagedId, string Key, int RowNumber, JsonObject Payload);

    public static Run? ActionOf(JsonObject? p)
        => (p?["commit"] as JsonObject)?[Action] is JsonObject run && EntityJson.Str(run["key"]) is { Length: > 0 } key && run["values"] is JsonObject values
            ? new Run(key, values, EntityJson.Str(run["id"]), EntityJson.Str(run["done"])) : null;

    /// <summary>The values posted to the action for the rows of one run: each name takes the value of its field; the different values of several rows are joined by commas. Pure.</summary>
    public static Dictionary<string, string?> Posted(Run run, IReadOnlyList<JsonObject> rows)
        => run.Values.ToDictionary(v => v.Key, v =>
        {
            var given = rows.Select(r => r[EntityJson.Str(v.Value) ?? ""]?.ToString()).Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.Ordinal).ToList();
            return given.Count == 0 ? null : string.Join(",", given);
        }, StringComparer.Ordinal);

    /// <summary>Runs the action for one row or one group in the open transaction of the commit; the caller undoes a refused run (its savepoint).</summary>
    internal static async Task<(int Id, int Done, TranslatableText? Refusal)> RunAsync(IServiceProvider services, Run run, string? groupBy, IReadOnlyList<Waiting> rows, ActionInvocation invocation, CancellationToken ct)
    {
        using var joined = ActionScope.Join(services);
        var result = await services.GetRequiredService<ActionExecutor>().RunAsync(run.Key, invocation with { Values = Posted(run, rows.Select(r => r.Payload).ToList()), Parameters = null, Files = null }, "core", ct);
        if (result.Status != ActionStatus.Ok)
            return (0, 0, result.Outcome is { } outcome ? Reason(outcome) : Msg("The action is not available.", "کنش در دسترس نیست."));
        int? Returned(string? name) => name is not null && int.TryParse(result.Outcome?.Returned?.GetValueOrDefault(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;
        var id = Returned(run.Id) ?? (groupBy is not null && int.TryParse(rows[0].Payload[groupBy]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var grouped) ? grouped : 0);
        return (id, Math.Clamp(Returned(run.Done) ?? rows.Count, 0, rows.Count), null);
    }

    /// <summary>The reason of a refused write: its form error, then its field errors, each with its field.</summary>
    internal static TranslatableText Reason(ActionOutcome refused)
        => RefusalTexts.Join([refused.FormError, .. (refused.FieldErrors ?? new Dictionary<string, TranslatableText>())
            .Select(e => Msg(e.Key + ": " + e.Value.Resolve(CultureInfo.GetCultureInfo("en")), e.Key + ": " + e.Value.Resolve(CultureInfo.GetCultureInfo("fa"))))]) ?? Msg("The row was not written.", "ردیف ثبت نشد.");
}
