using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The definition check of the rules of a model.</summary>
public static partial class RecordRules
{
    /// <summary>SCRUM-1350: whether <paramref name="name"/> can name a rule set: small letters, digits and -, a letter first.</summary>
    public static bool IsSetName(string? name) => name is not null && SetName.IsMatch(name);

    /// <summary>SCRUM-1350: the check of the parameter <see cref="SetParameter"/> of a write.</summary>
    public static void CheckSetParameter(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        if (parameters[SetParameter] is { } set && !IsSetName(Str(set)))
            errors.InvalidName("/" + SetParameter, "rules names a rule set of the model: small letters, digits and -.");
    }

    /// <summary>The definition check of <c>rules</c> (the names of other record types are checked at start, <see cref="Problems"/>).</summary>
    public static void Validate(JsonNode? node, RecordType type, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonArray rules || rules.Count == 0) { errors.WrongType("/rules", "rules is a list of { when, message, field, settings, counts }."); return; }
        if (rules.Count > MaxRules) errors.Add(new("/rules", "too-many", "Def_Err_Range", $"A record type has at most {MaxRules} rules."));
        for (var i = 0; i < rules.Count; i++)
        {
            var at = $"/rules/{i}";
            if (rules[i] is not JsonObject r) { errors.WrongType(at, "A rule is { when, message, field, settings, counts }."); continue; }
            errors.ExpectOnly(r, RuleProperties, at, "a property of a rule");
            var when = Str(r["when"]);
            if (string.IsNullOrWhiteSpace(when)) errors.Required($"{at}/when", "A rule needs a condition (when) over values, settings and counts.");
            else if (!ExpressionCompiler.TryCompile(when, out _, out var ex, Roots)) errors.Add(new($"{at}/when", ex!.Code, "Def_Err_Expression", ex.Message));
            MessageValues.Validate(r[MessageValues.Property], at, Roots, errors);   // SCRUM-1080
            if (r["message"] is null) errors.Required($"{at}/message", "A rule needs a message in fa and en.");
            else RefusalTexts.Check(r["message"], $"{at}/message", Roots, errors);
            errors.Expect(r["missing"], IsYesNo, $"{at}/missing", "missing is true or false: the rule holds when a lookup it names has a value without a row.");   // SCRUM-1250
            if (r["on"] is { } on && Str(on) is not ("create" or "update" or "delete"))   // SCRUM-1250 (wave 2, P13)
                errors.WrongType($"{at}/on", "on is \"create\", \"update\" or \"delete\": the kind of write the rule is checked on.");
            if (r[SetProperty] is { } set && (!IsSetName(Str(set)) || Str(r["on"]) == "delete"))
                errors.InvalidName($"{at}/{SetProperty}", "set names the rule set a create or an update asks for: small letters, digits and -; a rule on delete has none.");   // SCRUM-1350
            if (r["field"] is { } f && RecordFields.Of(type, Str(f)) is null)
                errors.UnknownField($"{at}/field", "field is a field of the record type.");
            if (r["settings"] is { } s && !RecordSql.IsTypeKey(Str(s)))   // SCRUM-1260
                errors.InvalidName($"{at}/settings", "settings is the key of the settings record type (or the address of a model, module.model).");
            if (ComputedSettings.Asked(when) && r["settings"] is null)
                errors.Required($"{at}/settings", "The rule reads settings, so it names the settings record type.");
            RecordRuleHolds.Validate(r[RecordRuleHolds.Root], type, when, at, errors);   // SCRUM-1250 (ERP round 1)
            // SCRUM-1027: lookups, name to a lookup field of this record type that points to a record type
            if (r["lookups"] is { } lookupsNode)
                ValidateLookups(lookupsNode, type, at, errors);
            else if (when is not null && when.Contains("lookups.", StringComparison.Ordinal))
                errors.Required($"{at}/lookups", "The rule reads lookups, so it declares them.");
            if (r["counts"] is null)
            {
                if (when is not null && when.Contains("counts.", StringComparison.Ordinal)) errors.Required($"{at}/counts", "The rule reads counts, so it declares them.");
                continue;
            }
            if (r["counts"] is not JsonObject counts || counts.Count == 0 || counts.Count > MaxCounts)
            {
                errors.WrongType($"{at}/counts", $"counts is an object of 1 to {MaxCounts} named counts {{ recordType, parent, match, where }}.");
                continue;
            }
            foreach (var (name, value) in counts)
            {
                var cat = $"{at}/counts/{name}";
                if (!CountName.IsMatch(name)) errors.InvalidName(cat, "A count name starts with a small letter and has letters and digits only.");
                ValidateCount(value, type, cat, errors);
            }
        }
    }

    private static void ValidateLookups(JsonNode lookupsNode, RecordType type, string at, List<DefinitionFieldError> errors)
    {
        if (lookupsNode is not JsonObject lookups || lookups.Count == 0 || lookups.Count > MaxCounts)
            errors.WrongType($"{at}/lookups", $"lookups is an object of 1 to {MaxCounts} names, each naming a lookup field of this record type.");
        else
            foreach (var (name, value) in lookups)
            {
                if (!CountName.IsMatch(name)) errors.InvalidName($"{at}/lookups/{name}", "A lookup name starts with a small letter and has letters and digits only.");
                // SCRUM-1260: a lookup of a model points to a model
                if (RecordFields.Of(type, Str(value)) is not { Type: "lookup" } lf || !RecordSql.IsTypeKey(lf.Target))
                    errors.UnknownField($"{at}/lookups/{name}", "A lookup names a lookup field of this record type that points to a record type.");
            }
    }

    private static void ValidateCount(JsonNode? value, RecordType type, string cat, List<DefinitionFieldError> errors)
    {
        if (value is not JsonObject c) { errors.WrongType(cat, "A count is { recordType, parent, match, where }."); return; }
        errors.ExpectOnly(c, CountProperties, cat, "a property of a count");
        if (c["subordinate"] is { } below)   // SCRUM-1080
        {
            if (c.Count != 1) errors.WrongType(cat, "A count of subordinates has only subordinate, a field of this record that holds an employee.");
            if (RecordFields.Of(type, Str(below)) is null)
                errors.UnknownField($"{cat}/subordinate", "subordinate names a field of this record that holds an employee.");
            return;
        }
        if (c["holder"] is { } holder)   // SCRUM-1080
        {
            var held = holder as JsonObject;
            var isRight = Str(held?["permission"])?.Split('.') is [{ Length: > 0 }, { Length: > 0 }];
            if (c.Count != 1 || held?.Count != 2 || RecordFields.Of(type, Str(held["user"])) is null || !isRight)
                errors.WrongType($"{cat}/holder", "holder is { user: a field of this record that holds a user id, permission }, alone in its count.");
            return;
        }
        if (c["measure"] is not null || c["of"] is not null)   // SCRUM-1080
        {
            if (Str(c["measure"]) is not ("min" or "max" or "list") || !RecordSql.IsName(Str(c["of"])) || c["entity"] is not null)
                errors.WrongType($"{cat}/measure", "measure is min, max or list, with of (a field of the counted record type).");
        }
        if (c["entity"] is not null)   // SCRUM-1250 (wave 2d): a mapped entity's table instead of a record type; the names are its property names
        {
            if (c["recordType"] is not null || c["parent"] is not null)
                errors.WrongType(cat, "A count of an entity names the entity and match / where: no recordType and no parent.");
            if (!EntityName.IsMatch(Str(c["entity"]) ?? ""))
                errors.InvalidName($"{cat}/entity", "entity is the class name of a mapped entity.");
        }
        else if (!RecordSql.IsTypeKey(Str(c["recordType"])))   // SCRUM-1260
            errors.Required($"{cat}/recordType", "A count names the record type (or the model, module.model) it counts.");
        if (c["parent"] is { } parent && !RecordSql.IsName(Str(parent)))
            errors.InvalidName($"{cat}/parent", "parent is the counted record type's lookup to this record.");
        foreach (var o in new[] { "match", "where" })
            if (c[o] is { } obj && obj is not JsonObject)
                errors.WrongType($"{cat}/{o}", $"{o} is an object: field to {(o == "match" ? "a field of this record" : "value")}.");
        if (c["match"] is JsonObject match)
            foreach (var (countField, own) in match)
                if (RecordFields.Of(type, Str(own)) is null)
                    errors.UnknownField($"{cat}/match/{countField}", "A match names a field of this record.");
    }

    /// <summary>The start check: the settings and counted record types exist and have the names the rules use.</summary>
    public static IEnumerable<string> Problems(RecordType type, IReadOnlyDictionary<string, RecordType> types)
    {
        foreach (var f in type.Fields.Where(f => f.ComputeSettings is not null && !types.ContainsKey(f.ComputeSettings.RecordType)))   // SCRUM-1027
            yield return $"record-type {type.Key}: the settings record type '{f.ComputeSettings!.RecordType}' of the computed field '{f.Name}' does not exist.";
        foreach (var rule in type.Rules ?? [])
        {
            if (rule.Settings is { } s && !types.ContainsKey(s))
                yield return $"record-type {type.Key}: the settings record type '{s}' of a rule does not exist.";
            foreach (var c in rule.Counts)
            {
                // a holder counts no record; an entity's names are checked against the model when the count is read
                if (c.Entity is not null || c.Subordinate is not null || c.HolderField is not null) continue;
                if (!types.TryGetValue(c.RecordType, out var counted)) { yield return $"record-type {type.Key}: the record type '{c.RecordType}' of the count '{c.Name}' does not exist."; continue; }
                var names = (c.Match?.Select(m => m.Key) ?? []).Concat(RecordWhere.FieldNames(c.Where)).ToList();
                if (c.Parent is not null) names.Add(c.Parent);
                if (c.Of is not null) names.Add(c.Of);
                foreach (var n in names.Where(n => RecordFields.Of(counted, n) is null).Distinct(StringComparer.Ordinal))
                    yield return $"record-type {type.Key}: '{n}' of the count '{c.Name}' is not a field of {counted.Key}.";
            }
        }
    }
}
