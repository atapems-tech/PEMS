using Microsoft.EntityFrameworkCore;
using System.Text.Json.Nodes;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>What a row must meet before it is written: its links, its required fields, its rules, its unique values.</summary>
public static partial class RecordWrites
{
    /// <summary>SCRUM-1264: the status a workflow drives changes only through its transitions (posting the same value back is fine).</summary>
    private static async Task<ActionOutcome?> StatusGuardAsync(IServiceProvider services, RecordType type, IReadOnlyDictionary<string, object?> current, Dictionary<string, object?> changes, CancellationToken ct)
    {
        if (ModelFlow.StatusField(type) is not { } statusField || await ModelFlows.ForAsync(services, type, ct) is not { } flow) return null;
        var moved = changes.TryGetValue(statusField.Name, out var newStatus) && !Equals(newStatus, current.GetValueOrDefault(statusField.Name));
        // SCRUM-1250 (wave 2, P17): and the status row of a flow with rows
        var rowMoved = Str(flow.Rows?["field"]) is { } rowField && changes.TryGetValue(rowField, out var newRow)
            && !Equals(RecordLookups.Id(newRow), RecordLookups.Id(current.GetValueOrDefault(rowField)));
        return moved || rowMoved ? ActionOutcome.Refused(Msg("The status changes only through the steps of the workflow.", "وضعیت فقط با گام‌های گردش‌کار تغییر می‌کند.")) : null;
    }

    /// <summary>
    /// SCRUM-1302 (E1-A1, "parent exists and is active"): what is wrong with the value <paramref name="newValue"/> of the lookup <paramref name="field"/>, whose stored value is
    /// <paramref name="oldValue"/> (null on create), when <paramref name="targetRow"/> is the row it points to (null when there is none): a field without <c>requireActive</c>, an empty value
    /// (required's) and an unchanged one (a parent deactivated later is kept) have nothing wrong; a new value needs a row that exists and is active. Pure, so it is tested without a database.
    /// </summary>
    public static TranslatableText? LookupProblem(RecordField field, object? newValue, object? oldValue, IReadOnlyDictionary<string, object?>? targetRow)
    {
        if (!field.RequireActive || newValue is null or "" || RecordWriteAction.Same(newValue, oldValue)) return null;
        if (targetRow is null) return NoSuchRow(field);
        return targetRow.GetValueOrDefault("is-active") is false ? Msg($"The row chosen for '{field.Name}' is not active.", $"ردیف انتخاب‌شده برای «{field.Name}» فعال نیست.") : null;
    }

    private static TranslatableText NoSuchRow(RecordField field) => Msg($"The row chosen for '{field.Name}' does not exist.", $"ردیف انتخاب‌شده برای «{field.Name}» وجود ندارد.");

    /// <summary>
    /// The <see cref="LookupsExist"/> step: each lookup of <paramref name="row"/> that requires an active row and changed from <paramref name="current"/> (null on create) is read from its target
    /// (<see cref="RecordFields.RowAsync"/>, as the rules' lookups); refused on the form field that carries it, else for the form.
    /// </summary>
    private static async Task<ActionOutcome?> LookupsExistAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject? parameters, IReadOnlyDictionary<string, object?> row,
        IReadOnlyDictionary<string, object?>? current, CancellationToken ct)
    {
        foreach (var field in type.Fields.Where(f => f.RequireActive && row.ContainsKey(f.Name)))
        {
            var value = row[field.Name];
            var old = current?.GetValueOrDefault(field.Name);
            if (LookupProblem(field, value, old, null) is null) continue;   // nothing to read: not set, or unchanged
            var target = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(field.Target, ct);
            var targetRow = target is not null && RecordLookups.Id(value) is { } targetId ? await RecordFields.RowAsync(db, target, targetId, ct) : null;
            if (LookupProblem(field, value, old, targetRow) is { } problem) return Refusal(parameters, field.Name, problem);
        }
        // SCRUM-1250 (wave 2): a lookup whose row must exist; its own message, for the form (as the check it replaces answered)
        foreach (var field in type.Fields.Where(f => f.MustExist is not null && row.ContainsKey(f.Name)))
            if (await MissingAsync(services, db, field, row[field.Name], current?.GetValueOrDefault(field.Name), ct) is { } missing)
                return ActionOutcome.Refused(missing);
        return null;
    }

    /// <summary>What is wrong with the new value of a <c>mustExist</c> lookup: nothing for an empty or unchanged value; else its message unless its row is there and holds the <c>where</c> values.</summary>
    private static async Task<TranslatableText?> MissingAsync(IServiceProvider services, PEMSDbContext db, RecordField field, object? newValue, object? oldValue, CancellationToken ct)
    {
        if (field.MustExist is not { } mustExist || newValue is null or "" || RecordWriteAction.Same(newValue, oldValue)) return null;
        var own = mustExist["message"] as JsonObject;
        var message = Str(own?["en"]) is { } en && Str(own?["fa"]) is { } fa ? Msg(en, fa) : NoSuchRow(field);
        if (RecordLookups.Id(newValue) is not { } id || await services.GetRequiredService<RecordTypeRegistry>().GetAsync(field.Target, ct) is not { } target) return message;
        return Holds(await RecordFields.RowAsync(db, target, id, ct), mustExist) ? null : message;
    }

    /// <summary>Whether a row is there and holds the <c>where</c> values of <paramref name="mustExist"/>; a field it does not have holds nothing. Pure.</summary>
    public static bool Holds(IReadOnlyDictionary<string, object?>? row, JsonObject mustExist)
        => row is not null && (mustExist["where"] as JsonObject ?? []).All(w => w.Value is JsonValue value && row.TryGetValue(w.Key, out var stored) && RecordWriteAction.Same(stored, ModelFlowRouting.Plain(value)));

    /// <summary>
    /// The required fields (of the record type and of the action) that have no value; refused on the form field that carries it, else for the form. A numbered field (filled at insert, SCRUM-35)
    /// and a rollup (the engine's) are not required of the post. <paramref name="onlyMapped"/>: only the fields the row carries (an update checks what it changes).
    /// </summary>
    public static ActionOutcome? CheckRequired(RecordType type, JsonObject? parameters, IReadOnlyDictionary<string, object?> row, bool onlyMapped)
    {
        // a numbered field is filled by the engine at insert (SCRUM-35), so it is not required of the form (SCRUM-1017: this comment once cut the statement off)
        var named = EntityJson.Names(parameters?["required"]).ToHashSet(StringComparer.Ordinal);
        var required = type.Fields.Where(f => f.Required && f.Numbering is null && f.Rollup is null).Select(f => f.Name).Concat(named).Distinct(StringComparer.Ordinal);
        var missing = new List<(string? Field, TranslatableText Text)>();   // SCRUM-1383: every one of them
        // SCRUM-1418: a field whose column is not in the adopted table yet takes no value, so none is asked for and one that is given is refused, not lost
        foreach (var f in type.Fields.Where(f => ModelAdoptions.Waits(type, f.Name) && f.Compute is null && f.Rollup is null))
            if (row.GetValueOrDefault(f.Name) is not (null or "" or false)) missing.Add((FormField(parameters, f.Name), NoColumnYet));
        foreach (var name in required.Where(n => !ModelAdoptions.Waits(type, n)))
        {
            // SCRUM-1250: an update checks the record's required fields only when it changes them, but a field the action itself names in "required" must be given, sent or not
            if (onlyMapped && !row.ContainsKey(name) && !named.Contains(name)) continue;
            if (row.GetValueOrDefault(name) is not (null or "")) continue;
            var formField = FormField(parameters, name);
            missing.Add((formField, formField is null ? Msg($"'{name}' is required.", $"«{name}» الزامی است.") : RefusalTexts.Required));
        }
        return ActionOutcome.RefusedAll(missing);
    }

    private static readonly TranslatableText NoColumnYet =
        Msg("This field cannot be saved yet: its column is not in the database. Ask the administrator.", "این فیلد هنوز ذخیره نمی‌شود: ستون آن در پایگاه داده نیست. از مدیر سامانه بخواهید.");

    /// <summary>SCRUM-35: works out the computed fields into <paramref name="row"/>; a refusal when one does not fit its field (a definition error, reported on the form).</summary>
    internal static async Task<ActionOutcome?> ComputeAsync(IServiceProvider services, PEMSDbContext db, RecordType type, Dictionary<string, object?> row, string? userName, CancellationToken ct)
    {
        var settings = await ComputedSettings.ReadAsync(services, db, type, row, ct);   // SCRUM-1027: computed fields that read settings
        return RecordComputed.Apply(type, row, userName, Clock.Today, settings) is { } field
            ? ActionOutcome.Refused(Msg($"The computed value '{field}' could not be worked out.", $"مقدار محاسبه‌ای «{field}» به دست نیامد."))
            : null;
    }

    /// <summary>SCRUM-1007, SCRUM-1383: every broken save rule, each refused on the form field that carries the rule's field when the action maps it.</summary>
    private static async Task<ActionOutcome?> RulesAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject? parameters, IReadOnlyDictionary<string, object?> row, int? id, string? userName, CancellationToken ct,
        IReadOnlyDictionary<string, object?>? stored = null)
        => Refusal(parameters, await RecordRules.CheckAsync(services, db, type, row, id, userName, ct, stored, set: Str(parameters?[RecordRules.SetParameter])));

    /// <summary>SCRUM-1007: the refusal of the broken rules, each on the form field that carries the rule's field when the form maps it, else for the form; null for none.</summary>
    public static ActionOutcome? Refusal(JsonObject? parameters, IReadOnlyList<RecordRule> broken)
        => ActionOutcome.RefusedAll(broken.Select(rule => (rule.Field is null ? null : FormField(parameters, rule.Field), RecordRules.MessageOf(rule))));

    /// <summary>The form field an action maps to a field of the record; null when it maps none.</summary>
    private static string? FormField(JsonObject? parameters, string field) => (parameters?["map"] as JsonObject ?? []).FirstOrDefault(m => Str(m.Value) == field).Key;

    /// <summary>A refusal on the form field that carries <paramref name="field"/>, else for the form.</summary>
    private static ActionOutcome Refusal(JsonObject? parameters, string field, TranslatableText text)
        => FormField(parameters, field) is { } formField ? ActionOutcome.Refused(formField, text) : ActionOutcome.Refused(text);

    /// <summary>SCRUM-1250 (wave 2, P22): the value orders a unique rule compares: the values, and for <c>"symmetric": true</c> over two fields also the two the other way round ((A, B) is (B, A)).</summary>
    public static IReadOnlyList<IReadOnlyList<object?>> UniqueOrders(JsonObject? rule, IReadOnlyList<object?> values)
        => On(rule?["symmetric"]) && values.Count == 2 ? [values, [values[1], values[0]]] : [values];

    /// <summary>The question "does another row hold these values in these fields" (text compared trimmed and without case), under the rule's where, leaving out the row itself.</summary>
    public static (string Sql, List<object?> Parameters) UniqueSql(RecordType type, IReadOnlyList<string> fields, IReadOnlyList<object?> values, JsonObject? where, int? self, string? userName)
    {
        var parameterValues = new List<object?>();
        var filter = new RecordFilter(type, parameterValues);
        for (var i = 0; i < fields.Count; i++)
        {
            var column = RecordSql.Column(type, fields[i]);
            filter.Add(values[i] switch
            {
                null => $"{column} IS NULL",
                string s => $"LOWER(LTRIM(RTRIM({column}))) = {filter.Param(s.Trim().ToLowerInvariant())}",
                var v => $"{column} = {filter.Param(v)}",
            });
        }
        filter.Fixed(where, userName);
        if (self is { } id) filter.Add($"{RecordSql.Sys(type, "id")} <> {filter.Param(id)}");
        return ($"SELECT CASE WHEN EXISTS (SELECT 1 FROM {RecordSql.Quoted(type.Key)}{filter.Sql}) THEN 1 ELSE 0 END;", parameterValues);
    }

    /// <summary>The unique fields of the record type, its unique rules and the action's: no other row may have the same values (text compared trimmed and without case).</summary>
    internal static async Task<ActionOutcome?> CheckUniqueAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject? parameters, IReadOnlyDictionary<string, object?> row,
        int? self, string? userName, CancellationToken ct, IReadOnlyDictionary<string, object?>? before = null)
    {
        var map = parameters?["map"] as JsonObject ?? [];
        var rules = type.Fields.Where(f => f.Unique).Select(f => (Fields: (IReadOnlyList<string>)new[] { f.Name }, Rule: (JsonObject?)null)).ToList();
        var actionRules = (parameters?["unique"] as JsonArray ?? []).OfType<JsonObject>();
        // SCRUM-1233: the record type's rules, then the action's
        rules.AddRange((type.UniqueRules ?? []).Concat(actionRules).Select(u => (EntityJson.Names(u["fields"]), (JsonObject?)u)));
        var taken = new List<(string? Field, TranslatableText Text)>();   // SCRUM-1383: every one of them
        foreach (var (fields, rule) in rules)
        {
            if (before is not null && On(rule?["whenChanged"]) && fields.All(f => Same(row, before, f))) continue;   // the row had these values already
            var values = fields.Select(f => row.GetValueOrDefault(f)).ToList();
            var ignoreEmpty = rule is null || On(rule["ignoreEmpty"]);
            if (ignoreEmpty && values.Any(v => v is null or "")) continue;
            if (!await TakenAsync(db, type, fields, values, rule, self, userName, ct)) continue;
            var message = rule?["message"]?.Deserialize<TranslatableText>(PemsJson.Options) ?? RefusalTexts.Exists;
            var formField = map.FirstOrDefault(m => fields.Contains(Str(m.Value) ?? "")).Key;
            var roots = new Dictionary<string, object?>(StringComparer.Ordinal) { ["values"] = row };
            taken.Add((formField, await RefusalTexts.FillAsync(services, type, message, roots, "values", ct)));   // SCRUM-1250 (wave 2): {field}
        }
        return ActionOutcome.RefusedAll(taken);
    }

    /// <summary>Whether another row holds the values of a unique rule: in the lists of a list rule (SCRUM-1398), else in one of the rule's <see cref="UniqueOrders"/>.</summary>
    private static async Task<bool> TakenAsync(PEMSDbContext db, RecordType type, IReadOnlyList<string> fields, IReadOnlyList<object?> values, JsonObject? rule, int? self, string? userName, CancellationToken ct)
    {
        if (RecordListUnique.Is(rule)) return await RecordListUnique.TakenAsync(db, type, rule!, values[0], self, userName, ct);
        foreach (var compared in UniqueOrders(rule, values))
        {
            var (sql, parameters) = UniqueSql(type, fields, compared, rule?["where"] as JsonObject, self, userName);
            if (await RecordDb.CountAsync(db, sql, parameters, ct) == 1) return true;
        }
        return false;
    }
}
