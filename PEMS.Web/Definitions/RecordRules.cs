using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1007 (ADR-0015, ADR-0017): save rules of a record type that read what a form rule cannot: thresholds the customer keeps as a settings row, and counts of other records.
//   "rules": [ { "when": "values.visits < settings.minVisits", "message": { "fa": "...", "en": "..." }, "field": "visits", "settings": "services-settings" },
//              { "when": "counts.open >= settings.maxOpen", "message": { ... }, "settings": "services-settings",
//                "counts": { "open": { "recordType": "services-visit", "match": { "unit": "unit" }, "where": { "status": "open" } } } } ]
// A rule refuses the save when "when" holds (like a deny rule). Roots: values (the record as it will be saved, after the computed fields), settings (the fields of the newest active row of
// the named settings record type; a rule whose settings row is missing does not apply, so a customer who has not set a threshold is not blocked) and counts (each named count is the number of
// rows of a record type with the fixed where, match (count field to this record's field) and parent (count lookup to this record's id; 0 while the record is new), the record itself left out).
// record.create, record.update and record.createFrom check the rules after the computed fields; the refusal names the rule's field on the form when the form maps it. The customer changes the
// settings row like any record, without a release.
// SCRUM-1027: "lookups": { "group": "personGroupId" } gives lookups.group.*, the fields of the row a lookup field of this record points to (a per-group quota, a category's limit);
// a rule whose looked-up row is missing (the field is empty, or the row is gone) does not apply.
// SCRUM-1350: "set": "content" names a rule set. A rule of a set is asked only by a write that names the set ("rules": "content" on record.create and record.update), after the rules without a set, so the
// full check of a form, of a later step (submit) and of an import is written once in the model while the other writers of the table keep their own checks. A write that names a set no rule has is refused.
// SCRUM-1260: a model [m].[x] declares the same rules; its settings, counts and lookups may name models (m.y) and its names are slugs (values['due-date']).

/// <summary>One named count of a rule.</summary>
public sealed record RecordRuleCount(string Name, string RecordType, string? Parent, JsonObject? Match, JsonObject? Where)
{
    /// <summary>SCRUM-1250 (wave 2d): the class name of a mapped platform entity the count reads instead of a record type (<c>match</c> and <c>where</c> then name its properties); null = a record type.</summary>
    public string? Entity { get; init; }

    /// <summary>SCRUM-1080: a field of this record that holds an employee id: the count is 1 when that employee is below the user who saves in the organization chart (directly or not), else 0.</summary>
    public string? Subordinate { get; init; }

    /// <summary>SCRUM-1080: <c>measure: "min" | "max"</c> with <c>of</c>, a field of the counted rows: that value instead of the number of rows; null when there is no row.
    /// SCRUM-1383: <c>"list"</c>: the different values of the field, for a text that names the rows ("lines 1, 3"); an empty list when there is none.</summary>
    public string? Measure { get; init; }
    public string? Of { get; init; }

    /// <summary>SCRUM-1080: <c>holder: { user, permission }</c>: 1 when the active user this record's field holds has a role with the permission, else 0.</summary>
    public string? HolderField { get; init; }
    public string? HolderRight { get; init; }
}

/// <summary>One save rule: refuse with <see cref="Message"/> when <see cref="When"/> holds.</summary>
public sealed record RecordRule(string When, JsonNode? Message, string? Field, string? Settings, IReadOnlyList<RecordRuleCount> Counts)
{
    /// <summary>SCRUM-1027: name to a lookup field of this record; the root <c>lookups.{name}</c> is the row it points to.</summary>
    public IReadOnlyDictionary<string, string> Lookups { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>SCRUM-1250 (wave 2, P13): <c>create</c> or <c>update</c> = the rule is checked only on that kind of save; null = on both. SCRUM-1080: <c>delete</c> = the rule is checked by record.delete only.</summary>
    public string? On { get; init; }

    /// <summary>SCRUM-1250 (wave 2): <c>"missing": true</c> = the rule holds (refuses) when a lookup field it names holds a value whose row does not exist (the <c>when</c> is not read then).</summary>
    public bool Missing { get; init; }

    /// <summary>SCRUM-1080: the named values of the message (<see cref="MessageValues"/>).</summary>
    public IReadOnlyDictionary<string, string> Show { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>SCRUM-1250 (ERP round 1): the named role tests of the rule (root <c>holds</c>, <see cref="RecordRuleHolds"/>).</summary>
    public IReadOnlyList<RecordRuleHold> Holds { get; init; } = [];

    /// <summary>SCRUM-1350: the rule set the rule belongs to: it is checked only by a write that names the set; null = checked by every write.</summary>
    public string? Set { get; init; }
}

public static class RecordRules
{
    public const int MaxRules = 50;
    public const int MaxCounts = 5, MaxListed = 20;
    public static readonly IReadOnlyCollection<string> Roots = ["values", "settings", "counts", "lookups", "row", RecordRuleHolds.Root];   // SCRUM-1250 (wave 2, P13): row, the stored record before the save (empty on create)
    private static readonly Regex EntityName = new("^[A-Za-z][A-Za-z0-9]{0,63}$", RegexOptions.Compiled);
    private static readonly Regex CountName = new("^[a-z][A-Za-z0-9]{0,39}$", RegexOptions.Compiled);
    /// <summary>SCRUM-1350: the parameter of a write that names the rule set it asks, and the property of a rule that names its set.</summary>
    public const string SetParameter = "rules", SetProperty = "set";
    private static readonly Regex SetName = new("^[a-z][a-z0-9-]{0,39}$", RegexOptions.Compiled);
    private static readonly CatalogInputs RuleProperties = CatalogInputs.Of("rule");

    /// <summary>SCRUM-1350: whether <paramref name="name"/> can name a rule set: small letters, digits and -, a letter first.</summary>
    public static bool IsSetName(string? name) => name is not null && SetName.IsMatch(name);

    /// <summary>SCRUM-1350: the check of the parameter <see cref="SetParameter"/> of a write.</summary>
    public static void CheckSetParameter(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        if (parameters[SetParameter] is { } set && !IsSetName(EntityJson.Str(set))) errors.Add(new("/" + SetParameter, "invalid-name", "Def_Err_Key", "rules names a rule set of the model: small letters, digits and -."));
    }

    /// <summary>SCRUM-1350: the rules a write asks: those without a set, then those of the set it names (null = names none). Null when no rule has the named set.</summary>
    public static IReadOnlyList<RecordRule>? Asked(IReadOnlyList<RecordRule>? rules, string? set, bool deleting)
    {
        var kind = (rules ?? []).Where(r => r.On == "delete" == deleting).ToList();
        if (set is not null && kind.All(r => r.Set != set)) return null;
        return [.. kind.Where(r => r.Set is null), .. kind.Where(r => r.Set is not null && r.Set == set)];
    }
    private static readonly CatalogInputs CountProperties = CatalogInputs.Of("rule.count");

    public static IReadOnlyList<RecordRule>? Parse(JsonNode? node)
        => node is JsonArray rules
            ? rules.OfType<JsonObject>().Where(r => EntityJson.Str(r["when"]) is not null).Select(r => new RecordRule(EntityJson.Str(r["when"])!, r["message"]?.DeepClone(), EntityJson.Str(r["field"]), EntityJson.Str(r["settings"]),
                (r["counts"] as JsonObject ?? []).Where(c => c.Value is JsonObject).Select(c => new RecordRuleCount(c.Key, EntityJson.Str(c.Value!["recordType"]) ?? "", EntityJson.Str(c.Value!["parent"]),
                    c.Value!["match"] is JsonObject m ? (JsonObject)m.DeepClone() : null, c.Value!["where"] is JsonObject w ? (JsonObject)w.DeepClone() : null) { Entity = EntityJson.Str(c.Value!["entity"]), Subordinate = EntityJson.Str(c.Value!["subordinate"]),
                      Measure = EntityJson.Str(c.Value!["measure"]), Of = EntityJson.Str(c.Value!["of"]), HolderField = EntityJson.Str((c.Value!["holder"] as JsonObject)?["user"]), HolderRight = EntityJson.Str((c.Value!["holder"] as JsonObject)?["permission"]) }).ToList())
                { Lookups = (r["lookups"] as JsonObject ?? []).Where(l => EntityJson.Str(l.Value) is not null).ToDictionary(l => l.Key, l => EntityJson.Str(l.Value)!, StringComparer.Ordinal),
                  On = EntityJson.Str(r["on"]) is "create" or "update" or "delete" ? EntityJson.Str(r["on"]) : null,
                  Show = MessageValues.Parse(r[MessageValues.Property]),
                  Missing = r["missing"] is JsonValue mv && mv.TryGetValue<bool>(out var missing) && missing,
                  Holds = RecordRuleHolds.Parse(r[RecordRuleHolds.Root]), Set = EntityJson.Str(r[SetProperty]) }).ToList()
            : null;

    /// <summary>The definition check of <c>rules</c> (the names of other record types are checked at start, <see cref="Problems"/>).</summary>
    public static void Validate(JsonNode? node, RecordType type, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonArray rules || rules.Count == 0) { errors.Add(new("/rules", "wrong-type", "Def_Err_Type", "rules is a list of { when, message, field, settings, counts }.")); return; }
        if (rules.Count > MaxRules) errors.Add(new("/rules", "too-many", "Def_Err_Range", $"A record type has at most {MaxRules} rules."));
        for (var i = 0; i < rules.Count; i++)
        {
            var at = $"/rules/{i}";
            if (rules[i] is not JsonObject r) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A rule is { when, message, field, settings, counts }.")); continue; }
            foreach (var p in r) if (!RuleProperties.Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a rule."));
            var when = EntityJson.Str(r["when"]);
            if (string.IsNullOrWhiteSpace(when)) errors.Add(new($"{at}/when", "required", "Def_Err_Required", "A rule needs a condition (when) over values, settings and counts."));
            else if (!ExpressionCompiler.TryCompile(when, out _, out var ex, Roots)) errors.Add(new($"{at}/when", ex!.Code, "Def_Err_Expression", ex.Message));
            MessageValues.Validate(r[MessageValues.Property], at, Roots, errors);   // SCRUM-1080
            if (r["message"] is null) errors.Add(new($"{at}/message", "required", "Def_Err_Required", "A rule needs a message in fa and en."));
            else RefusalTexts.Check(r["message"], $"{at}/message", Roots, errors);
            if (r["missing"] is { } missingNode && !(missingNode is JsonValue missingValue && missingValue.TryGetValue<bool>(out _))) errors.Add(new($"{at}/missing", "wrong-type", "Def_Err_Type", "missing is true or false: the rule holds when a lookup it names has a value without a row."));   // SCRUM-1250
            if (r["on"] is { } on && EntityJson.Str(on) is not ("create" or "update" or "delete")) errors.Add(new($"{at}/on", "wrong-type", "Def_Err_Type", "on is \"create\", \"update\" or \"delete\": the kind of write the rule is checked on."));   // SCRUM-1250 (wave 2, P13)
            if (r[SetProperty] is { } set && (!IsSetName(EntityJson.Str(set)) || EntityJson.Str(r["on"]) == "delete"))
                errors.Add(new($"{at}/{SetProperty}", "invalid-name", "Def_Err_Key", "set names the rule set a create or an update asks for: small letters, digits and -; a rule on delete has none."));   // SCRUM-1350
            if (r["field"] is { } f && RecordFields.Of(type, EntityJson.Str(f)) is null) errors.Add(new($"{at}/field", "unknown-field", "Def_Err_UnknownField", "field is a field of the record type."));
            if (r["settings"] is { } s && !RecordSql.IsTypeKey(EntityJson.Str(s))) errors.Add(new($"{at}/settings", "invalid-name", "Def_Err_Key", "settings is the key of the settings record type (or the address of a model, module.model)."));   // SCRUM-1260
            if (ComputedSettings.Asked(when) && r["settings"] is null) errors.Add(new($"{at}/settings", "required", "Def_Err_Required", "The rule reads settings, so it names the settings record type."));
            RecordRuleHolds.Validate(r[RecordRuleHolds.Root], type, when, at, errors);   // SCRUM-1250 (ERP round 1)
            // SCRUM-1027: lookups, name to a lookup field of this record type that points to a record type
            if (r["lookups"] is { } lookupsNode)
            {
                if (lookupsNode is not JsonObject lookups || lookups.Count == 0 || lookups.Count > MaxCounts) errors.Add(new($"{at}/lookups", "wrong-type", "Def_Err_Type", $"lookups is an object of 1 to {MaxCounts} names, each naming a lookup field of this record type."));
                else
                    foreach (var (name, value) in lookups)
                    {
                        if (!CountName.IsMatch(name)) errors.Add(new($"{at}/lookups/{name}", "invalid-name", "Def_Err_Key", "A lookup name starts with a small letter and has letters and digits only."));
                        if (RecordFields.Of(type, EntityJson.Str(value)) is not { Type: "lookup" } lf || !RecordSql.IsTypeKey(lf.Target))   // SCRUM-1260: a lookup of a model points to a model
                            errors.Add(new($"{at}/lookups/{name}", "unknown-field", "Def_Err_UnknownField", "A lookup names a lookup field of this record type that points to a record type."));
                    }
            }
            else if (when is not null && when.Contains("lookups.", StringComparison.Ordinal)) errors.Add(new($"{at}/lookups", "required", "Def_Err_Required", "The rule reads lookups, so it declares them."));
            if (r["counts"] is null) { if (when is not null && when.Contains("counts.", StringComparison.Ordinal)) errors.Add(new($"{at}/counts", "required", "Def_Err_Required", "The rule reads counts, so it declares them.")); continue; }
            if (r["counts"] is not JsonObject counts || counts.Count == 0 || counts.Count > MaxCounts) { errors.Add(new($"{at}/counts", "wrong-type", "Def_Err_Type", $"counts is an object of 1 to {MaxCounts} named counts {{ recordType, parent, match, where }}.")); continue; }
            foreach (var (name, value) in counts)
            {
                var cat = $"{at}/counts/{name}";
                if (!CountName.IsMatch(name)) errors.Add(new(cat, "invalid-name", "Def_Err_Key", "A count name starts with a small letter and has letters and digits only."));
                if (value is not JsonObject c) { errors.Add(new(cat, "wrong-type", "Def_Err_Type", "A count is { recordType, parent, match, where }.")); continue; }
                foreach (var p in c) if (!CountProperties.Contains(p.Key)) errors.Add(new($"{cat}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a count."));
                if (c["subordinate"] is { } below)   // SCRUM-1080
                {
                    if (c.Count != 1) errors.Add(new(cat, "wrong-type", "Def_Err_Type", "A count of subordinates has only subordinate, a field of this record that holds an employee."));
                    if (RecordFields.Of(type, EntityJson.Str(below)) is null) errors.Add(new($"{cat}/subordinate", "unknown-field", "Def_Err_UnknownField", "subordinate names a field of this record that holds an employee."));
                    continue;
                }
                if (c["holder"] is { } holder)   // SCRUM-1080
                {
                    if (c.Count != 1 || holder is not JsonObject { Count: 2 } held || RecordFields.Of(type, EntityJson.Str(held["user"])) is null || EntityJson.Str(held["permission"])?.Split('.') is not [{ Length: > 0 }, { Length: > 0 }])
                        errors.Add(new($"{cat}/holder", "wrong-type", "Def_Err_Type", "holder is { user: a field of this record that holds a user id, permission }, alone in its count."));
                    continue;
                }
                if (c["measure"] is not null || c["of"] is not null)   // SCRUM-1080
                {
                    if (EntityJson.Str(c["measure"]) is not ("min" or "max" or "list") || !RecordSql.IsName(EntityJson.Str(c["of"])) || c["entity"] is not null)
                        errors.Add(new($"{cat}/measure", "wrong-type", "Def_Err_Type", "measure is min, max or list, with of (a field of the counted record type)."));
                }
                if (c["entity"] is not null)   // SCRUM-1250 (wave 2d): a mapped entity's table instead of a record type; the names are its property names
                {
                    if (c["recordType"] is not null || c["parent"] is not null) errors.Add(new(cat, "wrong-type", "Def_Err_Type", "A count of an entity names the entity and match / where: no recordType and no parent."));
                    if (!EntityName.IsMatch(EntityJson.Str(c["entity"]) ?? "")) errors.Add(new($"{cat}/entity", "invalid-name", "Def_Err_Key", "entity is the class name of a mapped entity."));
                }
                else if (!RecordSql.IsTypeKey(EntityJson.Str(c["recordType"]))) errors.Add(new($"{cat}/recordType", "required", "Def_Err_Required", "A count names the record type (or the model, module.model) it counts."));   // SCRUM-1260
                if (c["parent"] is { } parent && !RecordSql.IsName(EntityJson.Str(parent))) errors.Add(new($"{cat}/parent", "invalid-name", "Def_Err_Key", "parent is the counted record type's lookup to this record."));
                foreach (var o in new[] { "match", "where" })
                    if (c[o] is { } obj && obj is not JsonObject) errors.Add(new($"{cat}/{o}", "wrong-type", "Def_Err_Type", $"{o} is an object: field to {(o == "match" ? "a field of this record" : "value")}."));
                if (c["match"] is JsonObject match)
                    foreach (var (countField, own) in match)
                        if (RecordFields.Of(type, EntityJson.Str(own)) is null) errors.Add(new($"{cat}/match/{countField}", "unknown-field", "Def_Err_UnknownField", "A match names a field of this record."));
            }
        }
    }

    /// <summary>The start check: the settings and counted record types exist and have the names the rules use.</summary>
    public static IEnumerable<string> Problems(RecordType type, IReadOnlyDictionary<string, RecordType> types)
    {
        foreach (var f in type.Fields.Where(f => f.ComputeSettings is not null && !types.ContainsKey(f.ComputeSettings.RecordType)))   // SCRUM-1027
            yield return $"record-type {type.Key}: the settings record type '{f.ComputeSettings!.RecordType}' of the computed field '{f.Name}' does not exist.";
        foreach (var rule in type.Rules ?? [])
        {
            if (rule.Settings is { } s && !types.ContainsKey(s)) yield return $"record-type {type.Key}: the settings record type '{s}' of a rule does not exist.";
            foreach (var c in rule.Counts)
            {
                if (c.Entity is not null || c.Subordinate is not null || c.HolderField is not null) continue;   // a holder counts no record; an entity's names are checked against the model when the count is read
                if (!types.TryGetValue(c.RecordType, out var counted)) { yield return $"record-type {type.Key}: the record type '{c.RecordType}' of the count '{c.Name}' does not exist."; continue; }
                var names = (c.Match?.Select(m => m.Key) ?? []).Concat(RecordWhere.FieldNames(c.Where)).ToList();
                if (c.Parent is not null) names.Add(c.Parent);
                if (c.Of is not null) names.Add(c.Of);
                foreach (var n in names.Where(n => RecordFields.Of(counted, n) is null).Distinct(StringComparer.Ordinal))
                    yield return $"record-type {type.Key}: '{n}' of the count '{c.Name}' is not a field of {counted.Key}.";
            }
        }
    }

    /// <summary>The values of a row as the rules see them: dates as ISO text, numbers as numbers.</summary>
    public static Dictionary<string, object?> Shown(IReadOnlyDictionary<string, object?> row)
        => row.ToDictionary(r => r.Key, r => r.Value is DateTime d ? d.ToString("s", CultureInfo.InvariantCulture) : r.Value is DBNull ? null : r.Value, StringComparer.Ordinal);

    /// <summary>The first rule that holds for the given roots, or null, its message filled. A rule that names a settings row the caller could not find (<paramref name="settings"/> has no entry) does not apply.</summary>
    public static RecordRule? Broken(IReadOnlyList<RecordRule> rules, IReadOnlyDictionary<string, object?> values, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>> settings,
        IReadOnlyDictionary<RecordRule, IReadOnlyDictionary<string, object?>> counts, DateTime now, IReadOnlyDictionary<RecordRule, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>>? lookups = null,
        IReadOnlyDictionary<string, object?>? stored = null, IReadOnlyDictionary<RecordRule, IReadOnlyDictionary<string, object?>>? holds = null)
        => Held(rules, values, settings, counts, now, lookups, stored, holds).Select(h => Told(h.Rule, h.Roots, now)).FirstOrDefault();

    /// <summary>SCRUM-1383: the rule with its message filled (<see cref="RefusalTexts.Fill"/>), the names of its <c>show</c> beside the fields of the record; the rule itself when its message has no slot.</summary>
    private static RecordRule Told(RecordRule rule, Dictionary<string, object?> roots, DateTime now, Dictionary<string, IReadOnlySet<string>>? hidden = null, RecordType? type = null)
    {
        if (!RefusalTexts.HasSlots(MessageOf(rule))) return rule;
        var values = new Dictionary<string, object?>((Dictionary<string, object?>)roots["values"]!, StringComparer.Ordinal);
        foreach (var (name, value) in MessageValues.Of(rule.Show, roots, now, hidden)) values[name] = value;
        if (hidden is not null) hidden = new(hidden, StringComparer.Ordinal) { ["values"] = hidden["values"].Except(rule.Show.Keys).ToHashSet(StringComparer.Ordinal) };
        var text = RefusalTexts.Fill(MessageOf(rule), new Dictionary<string, object?>(roots, StringComparer.Ordinal) { ["values"] = values }, "values", hidden, type);
        return rule with { Message = JsonSerializer.SerializeToNode(text, PemsJson.Options) };
    }

    /// <summary>The rules that hold, in their order, one at a time, each with the roots its condition read.</summary>
    private static IEnumerable<(RecordRule Rule, Dictionary<string, object?> Roots)> Held(IReadOnlyList<RecordRule> rules, IReadOnlyDictionary<string, object?> values,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>> settings, IReadOnlyDictionary<RecordRule, IReadOnlyDictionary<string, object?>> counts, DateTime now,
        IReadOnlyDictionary<RecordRule, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>>? lookups,
        IReadOnlyDictionary<string, object?>? stored, IReadOnlyDictionary<RecordRule, IReadOnlyDictionary<string, object?>>? holds)
    {
        foreach (var rule in rules)
        {
            if (rule.On is "create" or "update" && rule.On == "update" != stored is not null) continue;   // SCRUM-1250 (wave 2, P13): a rule of the other kind of save
            if (rule.Settings is { } key && !settings.ContainsKey(key)) continue;
            // SCRUM-1027: a rule whose looked-up row is missing does not apply
            var looked = lookups?.GetValueOrDefault(rule);
            var roots = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["values"] = Shown(values),
                ["settings"] = rule.Settings is { } k ? Shown(settings[k]) : new Dictionary<string, object?>(),
                ["counts"] = counts.GetValueOrDefault(rule) is { } c ? c.ToDictionary(x => x.Key, x => x.Value) : new Dictionary<string, object?>(),
                ["lookups"] = looked is null ? new Dictionary<string, object?>() : looked.ToDictionary(x => x.Key, x => (object?)Shown(x.Value), StringComparer.Ordinal),
                ["row"] = stored is null ? new Dictionary<string, object?>() : Shown(stored),
                [RecordRuleHolds.Root] = holds?.GetValueOrDefault(rule) is { } h ? h.ToDictionary(x => x.Key, x => x.Value) : new Dictionary<string, object?>(),
            };
            if (rule.Missing && rule.Lookups.Count > 0 && looked is not null && rule.Lookups.Keys.All(looked.ContainsKey)) continue;   // SCRUM-1250 (wave 2): every named row is there: nothing is missing
            if (rule.Lookups.Count > 0 && (looked is null || rule.Lookups.Keys.Any(n => !looked.ContainsKey(n))))
            {
                // SCRUM-1250 (wave 2): "missing": a named lookup field holds a value but its row is not there: the rule holds
                if (rule.Missing && rule.Lookups.Any(l => looked?.ContainsKey(l.Key) != true && !string.IsNullOrEmpty(Convert.ToString(values.GetValueOrDefault(l.Value), CultureInfo.InvariantCulture)))) yield return (rule, roots);
                continue;
            }
            var held = false;
            try { held = ExpressionCompiler.Compile(rule.When, Roots).EvaluateCondition(new ExpressionContext(roots, now)); }
            catch (ExpressionException) { }   // a value the condition cannot compare (an empty setting): the rule does not hold
            if (held) yield return (rule, roots);
        }
    }

    public static TranslatableText MessageOf(RecordRule rule)
        => rule.Message?.Deserialize<TranslatableText>(PemsJson.Options) ?? TranslatableText.Of(("en", "This breaks a rule of the record."), ("fa", "این مقدار با قاعده‌ی رکورد جور نیست."));

    /// <summary>Reads the settings rows and counts the rules need and returns every rule the row breaks, in their order, each message filled for the signed-in user (SCRUM-1383). <paramref name="id"/> is the
    /// record's id (null while it is new).</summary>
    public static async Task<IReadOnlyList<RecordRule>> CheckAsync(IServiceProvider services, PEMSDbContext db, RecordType type, IReadOnlyDictionary<string, object?> row, int? id, string? userName, CancellationToken ct,
        IReadOnlyDictionary<string, object?>? stored = null, bool deleting = false, string? set = null)
    {
        var broken = new List<RecordRule>();
        // SCRUM-1302 (E1-A7, A11): a tree lookup's parent never sits under the record itself, and the chain stays within its depth
        foreach (var parent in type.Fields.Where(f => f.TreeDepth is not null && !deleting))
            if (await RecordTrees.CheckAsync(db, type, parent, row, id, ct) is { } untreed) broken.Add(untreed);
        if (!deleting && await RecordLinkTargets.CheckAsync(services, db, type, row, stored, ct) is { } unknownLink) broken.Add(unknownLink);   // SCRUM-1080: the ids of a link list with a target exist
        // SCRUM-1080: a rule "on": "delete" is asked by record.delete only, every other rule by the saves only
        // SCRUM-1350: and a rule of a set only by a write that names the set; a set no rule has is a mistake of the definition, never a write without its checks
        if (Asked(type.Rules, set, deleting) is not { } rules)
            return [new RecordRule("true", JsonSerializer.SerializeToNode(TranslatableText.Of(("en", "The action is not set up."), ("fa", "کنش درست تنظیم نشده است.")), PemsJson.Options), null, null, [])];
        if (rules.Count == 0) return broken;
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        var settings = await SettingsAsync(services, db, rules.Select(r => r.Settings), ct);
        // SCRUM-1027: the rows the lookup fields of this record point to, per rule
        var lookups = new Dictionary<RecordRule, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>>();
        foreach (var rule in rules.Where(r => r.Lookups.Count > 0))
        {
            var found = new Dictionary<string, IReadOnlyDictionary<string, object?>>(StringComparer.Ordinal);
            foreach (var (name, fieldName) in rule.Lookups)
                if (type.Field(fieldName)?.Target is { } target && await registry.GetAsync(target, ct) is { } targetType
                    && int.TryParse(Convert.ToString(row.GetValueOrDefault(fieldName), CultureInfo.InvariantCulture), NumberStyles.None, CultureInfo.InvariantCulture, out var targetId)
                    && await RecordFields.RowAsync(db, targetType, targetId, ct) is { } targetRow)
                    found[name] = targetRow;
            lookups[rule] = found;
        }
        var counts = new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>();
        foreach (var rule in rules.Where(r => r.Counts.Count > 0))
        {
            var named = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var c in rule.Counts)
            {
                if (c.Subordinate is not null) { named[c.Name] = await SubordinateAsync(services, db, RecordLookups.Id(row.GetValueOrDefault(c.Subordinate)), userName, ct) ? 1d : 0d; continue; }
                if (c.HolderField is not null) { named[c.Name] = await AllHoldAsync(db, type, c.HolderField, row.GetValueOrDefault(c.HolderField), c.HolderRight, ct) ? 1d : 0d; continue; }   // SCRUM-1080
                if (c.Entity is not null) { named[c.Name] = await EntityCountAsync(db, c, row, lookups.GetValueOrDefault(rule), ct); continue; }
                if (await registry.GetAsync(c.RecordType, ct) is not { } counted) { named[c.Name] = 0d; continue; }
                if (c.Parent is not null && id is null) { named[c.Name] = c.Measure == "list" ? new List<object?>() : 0d; continue; }   // a new record has no child rows yet
                var parameters = new List<object?>();
                var filter = new RecordFilter(counted, parameters);
                // SCRUM-1250 (ERP round 1): "param:field" in the where of a count is the value of that field of the record being saved ("param:field?" drops its condition when the field is empty;
                // an empty required one counts no row), so a count can compare a range of the counted rows with the saved one
                filter.Fixed(await RecordWhere.PrepareAsync(services, filter, counted, c.Where,
                    name => RecordValues.Shown(row.GetValueOrDefault(name)) is { } shown ? Convert.ToString(shown, CultureInfo.InvariantCulture) : null, ct), userName);
                foreach (var (countField, own) in c.Match ?? [])
                {
                    var value = row.GetValueOrDefault(EntityJson.Str(own) ?? "");
                    // SCRUM-1069: the counted field keeps its text normalized, so the value is compared as that field would keep it (as the match of record.read)
                    if (value is string text && FieldNormalize.Apply(counted.Field(countField)?.Normalize, text) is { } kept) value = kept;
                    filter.Add(value is null ? RecordSql.Column(counted, countField) + " IS NULL" : RecordSql.Column(counted, countField) + " = " + filter.Param(value));
                }
                if (c.Parent is not null) filter.Add(RecordSql.Column(counted, c.Parent) + " = " + filter.Param(id));
                if (id is not null && counted.Key == type.Key) filter.Add(RecordSql.Sys(counted, "id") + " <> " + filter.Param(id));   // the record itself is not counted
                if (c.Measure == "list") { named[c.Name] = await ListedAsync(services, db, counted, c.Of, filter, parameters, userName, ct); continue; }
                if (c.Measure is not null)   // SCRUM-1080
                {
                    var measured = counted.Field(c.Of) is null ? null : await RecordDb.ScalarAsync(db, $"SELECT {(c.Measure == "max" ? "MAX" : "MIN")}({RecordSql.Column(counted, c.Of!)}) FROM {RecordSql.Quoted(counted.Key)}{filter.Sql};", parameters, ct);
                    named[c.Name] = measured is null or DBNull ? null : RecordValues.Shown(measured);
                    continue;
                }
                named[c.Name] = Convert.ToDouble(await RecordDb.ScalarAsync(db, $"SELECT COUNT(*) FROM {RecordSql.Quoted(counted.Key)}{filter.Sql};", parameters, ct), CultureInfo.InvariantCulture);
            }
            counts[rule] = named;
        }
        // SCRUM-1250 (ERP round 1): the role tests of each rule (holds)
        var holds = new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>();
        foreach (var rule in rules.Where(r => r.Holds.Count > 0)) holds[rule] = await RecordRuleHolds.ReadAsync(services, db, rule.Holds, row, ct);
        var now = DateTime.Now;
        foreach (var (rule, roots) in Held(rules, row, settings, counts, now, lookups, id is null ? null : stored ?? new Dictionary<string, object?>(), holds))
            broken.Add(RefusalTexts.HasSlots(MessageOf(rule)) ? Told(rule, roots, now, await HiddenAsync(services, db, type, rule, row, userName, ct), await RefusalTexts.TitledAsync(services, type, ct)) : rule);
        return broken;
    }

    /// <summary>
    /// SCRUM-1383: the names of each root the text of a held rule may not show the signed-in user: of the record, of the settings row, a looked-up row of which the user may not read all, and a least or
    /// greatest value of rows with an access rule of their own. The numbers of rows are shown.
    /// </summary>
    private static async Task<Dictionary<string, IReadOnlySet<string>>> HiddenAsync(IServiceProvider services, PEMSDbContext db, RecordType type, RecordRule rule, IReadOnlyDictionary<string, object?> row, string? userName,
        CancellationToken ct)
    {
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        async Task<IReadOnlySet<string>> Of(string? key, int? id)
            => await registry.GetAsync(key, ct) is { } other ? await RefusalTexts.HiddenOfAsync(services, db, other, id, userName, ct) : new HashSet<string>();
        var own = await RefusalTexts.HiddenAsync(services, type, ct);
        var hidden = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal) { ["values"] = own, ["row"] = own };
        if (rule.Settings is { } settings) hidden["settings"] = await Of(settings, null);
        var looked = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, field) in rule.Lookups)
            if ((await Of(type.Field(field)?.Target, RecordLookups.Id(row.GetValueOrDefault(field)))).Count > 0) looked.Add(name);
        hidden["lookups"] = looked;
        var measured = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in rule.Counts.Where(c => c.Measure is "min" or "max"))
            if (await registry.GetAsync(c.RecordType, ct) is not { RowAccess: null, RowGrant: null } || (await Of(c.RecordType, null)).Contains(c.Of!)) measured.Add(c.Name);
        hidden["counts"] = measured;
        return hidden;
    }

    /// <summary>SCRUM-1383: the different values of a field of the counted rows the signed-in user sees (at most <see cref="MaxListed"/>, then "..."): made for the text, a condition reads the number of rows.</summary>
    private static async Task<IReadOnlyList<object?>> ListedAsync(IServiceProvider services, PEMSDbContext db, RecordType counted, string? field, RecordFilter filter, List<object?> parameters, string? userName, CancellationToken ct)
    {
        var roles = services.GetService<PEMS.Application.Interfaces.ICurrentUserContext>()?.Roles ?? [];
        if (counted.Field(field) is not { } of || !of.CanRead(roles) || await RecordAccess.ReaderAsync(services, counted, null, roles, ct) is not { } reader) return [];
        RecordRowAccess.Apply(filter, reader, roles, userName);
        return await ListAsync(db, counted, of, filter, parameters, ct);
    }

    /// <summary>The different values of a field in the rows of <paramref name="filter"/>, in their order.</summary>
    internal static async Task<IReadOnlyList<object?>> ListAsync(PEMSDbContext db, RecordType counted, RecordField of, RecordFilter filter, List<object?> parameters, CancellationToken ct)
    {
        var column = RecordSql.Column(counted, of.Name);
        filter.Add($"{column} IS NOT NULL");
        var rows = await RecordDb.RowsAsync(db, $"SELECT DISTINCT TOP ({MaxListed + 1}) {column} AS [listed] FROM {RecordSql.Quoted(counted.Key)}{filter.Sql} ORDER BY {column};", parameters, ["listed"], ct);
        return [.. rows.Take(MaxListed).Select(r => RecordValues.Shown(r["listed"])), .. (rows.Count > MaxListed ? new object?[] { "..." } : Array.Empty<object?>())];
    }

    /// <summary>SCRUM-1080: whether the active user <paramref name="user"/> has a role that holds <paramref name="permission"/>.</summary>
    // a link list holds the right when every user of it does (an empty list has nobody who does not)
    private static async Task<bool> AllHoldAsync(PEMSDbContext db, RecordType type, string field, object? held, string? permission, CancellationToken ct)
    {
        if (type.Adopt?.Links.GetValueOrDefault(field) is not { } links) return await HoldsAsync(db, RecordLookups.Id(held), permission, ct);
        foreach (var user in links.Ids(RecordValues.Shown(held), 0)) if (!await HoldsAsync(db, user, permission, ct)) return false;
        return true;
    }

    private static async Task<bool> HoldsAsync(PEMSDbContext db, int? user, string? permission, CancellationToken ct)
        => user is { } id && await db.Users.AnyAsync(u => u.Id == id && u.IsActive && db.UserRoles.Any(ur => ur.UserId == u.Id && db.RolePermissionGrants.Any(g => g.IsActive && g.RoleId == ur.RoleId
            && db.Permissions.Any(p => p.PermissionId == g.PermissionId && p.IsActive && p.Name == permission))), ct);

    /// <summary>SCRUM-1080: whether <paramref name="employee"/> is below the employee of <paramref name="userName"/> in the organization chart; a user without an employee has nobody below.</summary>
    private static async Task<bool> SubordinateAsync(IServiceProvider services, PEMSDbContext db, int? employee, string? userName, CancellationToken ct)
    {
        if (employee is null || userName is null || services.GetService<PEMS.Application.Organization.IOrganizationSubordinateResolver>() is not { } chart) return false;
        var own = await db.Users.AsNoTracking().Where(u => u.UserName == userName).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct);
        return own is { } me && (await chart.GetSubordinatesAsync(me, ct: ct)).Any(s => s.EmployeeId == employee);
    }

    /// <summary>
    /// SCRUM-1250 (wave 2d): a count over a mapped entity's table. <c>match</c> is entity property to a field of this record; <c>where</c> is entity property to a plain value, or to
    /// <c>"lookups.name.field"</c>, a field of a row the rule's <c>lookups</c> found (a value that is empty or not found gives 0: nothing matches). An unmapped entity or property counts 0.
    /// </summary>
    private static async Task<double> EntityCountAsync(PEMSDbContext db, RecordRuleCount c, IReadOnlyDictionary<string, object?> row, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>? looked, CancellationToken ct)
    {
        if (RecordRowAccess.EntityTable(db.Model, c.Entity!) is not { } table) return 0d;
        var parameters = new List<object?>();
        string Param(object? v) { parameters.Add(v); return "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture); }
        var conditions = new List<string>();
        foreach (var (property, own) in c.Match ?? [])
        {
            var value = row.GetValueOrDefault(EntityJson.Str(own) ?? "");
            if (value is null or DBNull || table.Columns.GetValueOrDefault(property) is not { } column) return 0d;
            conditions.Add($"{column} = {Param(value)}");
        }
        foreach (var (property, given) in c.Where ?? [])
        {
            if (table.Columns.GetValueOrDefault(property) is not { } column) return 0d;
            object? value = given is JsonValue v ? (v.TryGetValue<bool>(out var b) ? b : v.TryGetValue<decimal>(out var d) ? d : EntityJson.Str(v)) : null;
            if (value is string word && word.StartsWith("lookups.", StringComparison.Ordinal))
            {
                var path = word.Split('.');
                var found = path.Length == 3 ? looked?.GetValueOrDefault(path[1])?.GetValueOrDefault(path[2]) : null;
                if (found is null or DBNull) return 0d;
                value = found;
            }
            conditions.Add(value is null ? $"{column} IS NULL" : $"{column} = {Param(value)}");
        }
        if (conditions.Count == 0) return 0d;
        return Convert.ToDouble(await RecordDb.ScalarAsync(db, $"SELECT COUNT(*) FROM {table.Table} WHERE {string.Join(" AND ", conditions)};", parameters, ct), CultureInfo.InvariantCulture);
    }

    /// <summary>The settings row of a <paramref name="type"/> nobody has saved yet: the defaults of its fields; null when no field has one. Pure.</summary>
    public static IReadOnlyDictionary<string, object?>? Unsaved(RecordType type) => type.Fields.All(f => f.Default is null) ? null
        : type.Fields.ToDictionary(f => f.Name, f => RecordValues.Default(f, f.Default, null) is var value and not EntityJson.NotConvertible ? value : null, StringComparer.Ordinal);

    /// <summary>
    /// The newest active row of each named settings record type (a key whose type or row is missing has no entry). Shared by the rules, the computed fields (SCRUM-1027) and the expressions of sources
    /// and actions. SCRUM-1420: a singleton that nobody has saved yet is read as the defaults of its fields, when it has any: the shipped limits stand in the model and need no row.
    /// </summary>
    internal static async Task<Dictionary<string, IReadOnlyDictionary<string, object?>>> SettingsAsync(IServiceProvider services, PEMSDbContext db, IEnumerable<string?> keys, CancellationToken ct)
    {
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        var settings = new Dictionary<string, IReadOnlyDictionary<string, object?>>(StringComparer.Ordinal);
        foreach (var key in keys.OfType<string>().Distinct(StringComparer.Ordinal))
        {
            if (await registry.GetAsync(key, ct) is not { } st) continue;
            var names = RecordFields.All(st);
            // without SQL Server there is no table of a model, so nobody has saved these settings
            var found = !db.Database.IsSqlServer() ? [] : await RecordDb.RowsAsync(db, $"SELECT TOP (1) {string.Join(", ", names.Select(n => RecordSql.Column(st, n)))} FROM {RecordSql.Quoted(st.Key)} WHERE {RecordSql.Sys(st, "isActive")} = 1 ORDER BY {RecordSql.Sys(st, "id")} DESC;", [], names, ct);
            if (found.Count == 1) settings[key] = found[0];
            else if (st.Singleton && Unsaved(st) is { } shipped) settings[key] = shipped;
        }
        return settings;
    }
}
