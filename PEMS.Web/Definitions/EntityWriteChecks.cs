using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using static PEMS.Web.Definitions.EntityChecks;
using static PEMS.Web.Definitions.EntityExpressions;

namespace PEMS.Web.Definitions;

/// <summary>The check of the parameters of a write when its definition is loaded, one method per input.</summary>
public abstract partial class EntityWriteAction
{
    /// <summary>SCRUM-1083: how many nested sources a copyFrom key may go through (a reading's point gives the equipment: one hop).</summary>
    private const int MaxSourceHops = 3;

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9]*(\.[A-Za-z][A-Za-z0-9]*)+$")]
    private static partial Regex PermissionName();

    public virtual IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        if (catalog.Get(EntityJson.Str(parameters?["entity"])) is not { } entity) return [NoEntity(catalog)];
        var p = parameters!;
        var errors = new List<DefinitionFieldError>();
        if (EntityRows.CheckPurpose(entity, p["rows"]) is { } wrongRows) errors.Add(wrongRows);   // SCRUM-1184: a named write gate of the entity
        if (p["permission"] is { } named && !(EntityJson.Str(named) is { Length: > 0 and <= 100 } permission && PermissionName().IsMatch(permission)))
            errors.Add(new("/permission", "invalid-name", "Def_Err_Key", "permission is the name of a permission, such as Module.Edit: the right that stands for the entity's own write right in this step."));
        if (NeedsMap)
        {
            var map = p["map"] as JsonObject ?? [];
            if (map.Count == 0) errors.Add(Required("/map", "map is required: form field to property."));
            foreach (var (field, node) in map)
                if (EntityJson.Str(node) is var name && (!entity.Writable.Contains(name ?? "") || Settable(entity, name!) is null))
                    errors.Add(NotWritable("/map/" + field, $"'{name}' is not a writable property of {entity.Name}."));
        }
        foreach (var r in EntityJson.Names(p["required"])) if (!entity.Writable.Contains(r)) errors.Add(NotWritable("/required", $"'{r}' is not a writable property."));
        foreach (var (name, value) in p["defaults"] as JsonObject ?? [])
        {
            if (Settable(entity, name) is not { } property) errors.Add(NotWritable("/defaults/" + name, $"'{name}' is not a settable property of {entity.Name}."));
            else if (!FitsValue(property, value)) errors.Add(Wrong("/defaults/" + name, $"The default of '{name}' does not fit its type."));
        }
        CheckTransform(p["transform"], entity, errors);
        foreach (var (rule, at) in Objects(p["unique"], "/unique", "A unique rule is an object.", errors)) CheckUnique(rule, at, entity, errors);
        errors.AddRange(EntityJson.CheckDeny(p["deny"], entity));
        CheckExists(p["exists"], entity, errors);
        CheckFallbacks(p["fallbacks"], entity, errors);
        if (p["tree"] is { } tree && !IsTree(tree, entity)) errors.Add(UnknownField("/tree/parent", $"tree is {{ parent }}: a nullable property of {entity.Name} holding the key of its parent row."));
        // SCRUM-1320: or { function, args } without a model: a named function of the home, called as function.call calls it (train 7: one action handler)
        if (p["validate"] is { } validate && !(validate is JsonObject v && (v["model"] is null ? IsNamed(v["function"]) : IsNamed(v["model"]) && IsNamed(v["action"]))))
            errors.Add(new("/validate", "wrong-validate", "Def_Err_Type", "validate is an object { model, action, args }: a service operation that runs before the write (or { function, args }: a named function)."));
        return errors;
    }

    /// <summary>Whether <paramref name="property"/> names a writable yes/no property of the entity of the parameters (true when the entity is unknown: the check above reports that).</summary>
    protected bool IsWritableFlag(JsonObject? parameters, JsonNode? property)
        => catalog.Get(EntityJson.Str(parameters?["entity"])) is not { } entity
            || EntityJson.Str(property) is { } name && entity.Writable.Contains(name) && entity.ClrType.GetProperty(name)?.PropertyType == typeof(bool);

    private static void CheckUnique(JsonObject rule, string at, EntityRegistration entity, List<DefinitionFieldError> errors)
    {
        bool IsText(string name) => entity.ClrType.GetProperty(name)?.PropertyType == typeof(string);
        var fields = EntityJson.Names(rule["fields"]);
        foreach (var f in fields) if (entity.ClrType.GetProperty(f) is null) errors.Add(UnknownField($"{at}/fields", $"'{f}' is not a property of {entity.Name}."));
        if (rule["symmetric"] is not null && fields.Count != 2) errors.Add(new($"{at}/symmetric", "wrong-fields", "Def_Err_Type", "symmetric needs exactly two fields."));
        if (rule["separator"] is { } separator)
        {
            // SCRUM-1093 (B5): a separated list: each item of the one field is compared with the against properties of the other rows
            if (EntityJson.Str(separator) is not { Length: > 0 } || fields.Count != 1 || !IsText(fields[0]))
                errors.Add(new($"{at}/separator", "wrong-fields", "Def_Err_Type", "separator is text, with exactly one text field (the list)."));
            var against = EntityJson.Names(rule["against"]);
            if (against.Count == 0 || !against.All(IsText)) errors.Add(UnknownField($"{at}/against", $"against lists text properties of {entity.Name}."));
        }
        else if (rule["against"] is not null) errors.Add(new($"{at}/against", "wrong-fields", "Def_Err_Type", "against needs a separator."));
        foreach (var (name, value) in rule["where"] as JsonObject ?? [])
            if (Settable(entity, name) is not { } property || EntityJson.Convert(property.PropertyType, value) is EntityJson.NotConvertible)
                errors.Add(Wrong($"{at}/where/{name}", $"The value of '{name}' does not fit its type."));
        DataSourceDefinitionKind.CheckLabel(rule["message"], $"{at}/message", errors);
    }

    /// <summary>
    /// SCRUM-1155: <c>"exists": [{ "field": "MaintenanceGroupId", "entity": "MaintenanceGroup", "active": "IsActive", "message": { "en": ..., "fa": ... } }]</c>: the referenced row must exist, and be
    /// active.
    /// </summary>
    private void CheckExists(JsonNode? exists, EntityRegistration entity, List<DefinitionFieldError> errors)
    {
        if (exists is not (null or JsonArray)) errors.Add(Wrong("/exists", "exists is a list of { field, entity, active, message }."));
        foreach (var (rule, at) in Objects(exists, "/exists", "An exists rule is an object { field, entity, active, message }.", errors))
        {
            if (catalog.Get(EntityJson.Str(rule["entity"])) is not { } target) { errors.Add(UnknownEntity($"{at}/entity", "The referenced entity is not registered.")); continue; }
            var field = entity.ClrType.GetProperty(EntityJson.Str(rule["field"]) ?? "");
            if (field is null || Plain(field.PropertyType) != KeyType(target)) errors.Add(UnknownField($"{at}/field", $"field is a property of {entity.Name} of the type of {target.Name}'s key."));
            if (rule["active"] is { } active && target.ClrType.GetProperty(EntityJson.Str(active) ?? "")?.PropertyType != typeof(bool))
                errors.Add(UnknownField($"{at}/active", $"active is a yes/no property of {target.Name}."));
            if (rule["message"] is { } message) DataSourceDefinitionKind.CheckLabel(message, $"{at}/message", errors);   // optional: a default fa/en message otherwise
        }
    }

    private static Type KeyType(EntityRegistration entity) => Plain(entity.ClrType.GetProperty(entity.KeyProperty)!.PropertyType);

    /// <summary>SCRUM-1155: <c>"tree": { "parent": "ParentMaintenanceGroupId" }</c>: the parent exists, is not the row itself and not one of its descendants.</summary>
    private static bool IsTree(JsonNode tree, EntityRegistration entity)
        => tree is JsonObject o && entity.ClrType.GetProperty(EntityJson.Str(o["parent"]) ?? "") is { } parent && Nullable.GetUnderlyingType(parent.PropertyType) == KeyType(entity);

    /// <summary>
    /// SCRUM-1155: <c>"fallbacks": { "EffectiveFrom": "$today", "Description": "-" }</c>: set only when the value is empty after the form; also <c>"$now"</c> and the user values of <c>defaults</c>.
    /// </summary>
    private static void CheckFallbacks(JsonNode? fallbacks, EntityRegistration entity, List<DefinitionFieldError> errors)
    {
        if (fallbacks is not (null or JsonObject)) errors.Add(Wrong("/fallbacks", "fallbacks is an object { property: value }."));
        foreach (var (name, value) in fallbacks as JsonObject ?? [])
        {
            if (!entity.Writable.Contains(name) || Settable(entity, name) is not { } property) errors.Add(NotWritable("/fallbacks/" + name, $"'{name}' is not a writable property of {entity.Name}."));
            else if (!(IsClock(value) && Plain(property.PropertyType) == typeof(DateTime)) && !FitsValue(property, value))
                errors.Add(Wrong("/fallbacks/" + name, $"The fallback of '{name}' does not fit its type."));
        }
    }

    /// <summary>SCRUM-1064: whether a value of <c>defaults</c> or of a transform step fits the property: a literal of its type, or a signed-in user value of its type (<see cref="EntityFilters.FitsUserValue"/>).</summary>
    private static bool FitsValue(PropertyInfo pi, JsonNode? value)
        => EntityFilters.IsUserValue(value) ? EntityFilters.FitsUserValue(Plain(pi.PropertyType), (string)value!) : EntityJson.Convert(pi.PropertyType, value) is not EntityJson.NotConvertible;

    /// <summary>SCRUM-1064: checks <c>transform</c>: an object of settable properties, each with a list of steps of a known kind.</summary>
    private void CheckTransform(JsonNode? transform, EntityRegistration entity, List<DefinitionFieldError> errors)
    {
        if (transform is not (null or JsonObject)) errors.Add(Wrong("/transform", "transform is an object: property to a list of steps."));
        foreach (var (name, steps) in transform as JsonObject ?? [])
        {
            var at = "/transform/" + name;
            if (Settable(entity, name) is not { } property) errors.Add(NotWritable(at, $"'{name}' is not a settable property of {entity.Name}."));
            else if (steps is not JsonArray) errors.Add(Wrong(at, "The steps of a property are a list."));
            else foreach (var (step, place) in Objects(steps, at, "A step is an object { kind, ... }.", errors)) CheckStep(step, place, property, errors);
        }
    }

    /// <summary>
    /// SCRUM-1064: one step of a <c>transform</c>. SCRUM-1093 (B5): <c>upper</c>, <c>lower</c> and <c>list</c> normalize a text property. SCRUM-1083 (B8): <c>compute</c> sets the value of an
    /// expression (W2) and <c>copyFrom</c> copies a property of a related row (W1).
    /// </summary>
    private void CheckStep(JsonObject step, string at, PropertyInfo property, List<DefinitionFieldError> errors)
    {
        var kind = EntityJson.Str(step["kind"]);
        switch (kind)
        {
            case "compute":
                // an expression of the existing engine over the roots of a deny rule, checked here so the error comes before any request does
                var expression = EntityJson.Str(step["expression"]);
                if (string.IsNullOrWhiteSpace(expression)) errors.Add(Required($"{at}/expression", "A compute step needs an expression."));
                else if (!ExpressionCompiler.TryCompile(expression, out _, out var wrong, EntityJson.RuleRoots)) errors.Add(new($"{at}/expression", wrong!.Code, "Def_Err_Expression", wrong.Message));
                CheckWhenBlank(step, at, errors);
                break;
            case "copyFrom":
                CheckSource(step, at, 0, errors);
                CheckWhenBlank(step, at, errors);
                break;
            case "upper" or "lower" or "list":
                if (property.PropertyType != typeof(string)) errors.Add(Wrong($"{at}/kind", $"A {kind} step is for a text property."));
                if (kind == "list" && EntityJson.Str(step["separator"]) is not { Length: > 0 }) errors.Add(Required($"{at}/separator", "A list step needs a separator."));
                if (kind == "list" && step["join"] is { } join && EntityJson.Str(join) is not { Length: > 0 }) errors.Add(Wrong($"{at}/join", "join is text."));
                break;
            case "default":
                if (step["value"] is not { } value) errors.Add(Required($"{at}/value", "A default step needs a value."));
                else if (!FitsValue(property, value)) errors.Add(Wrong($"{at}/value", $"The value of '{property.Name}' does not fit its type."));
                if (step["blankBelow"] is { } below && (!IsNumber(property.PropertyType) || below.GetValueKind() != JsonValueKind.Number)) errors.Add(Wrong($"{at}/blankBelow", "blankBelow is a number, on a number property."));
                break;
            default:
                errors.Add(new($"{at}/kind", "unknown-kind", "Def_Err_Type", "kind is one of: default, upper, lower, list, compute, copyFrom."));
                break;
        }
    }

    private static bool IsNumber(Type type)
        => Plain(type) is var t && (t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(decimal) || t == typeof(double) || t == typeof(float));

    private static void CheckWhenBlank(JsonObject step, string at, List<DefinitionFieldError> errors)
    {
        if (step["whenBlank"] is { } flag && flag.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False)) errors.Add(Wrong(at + "/whenBlank", "whenBlank is true or false."));
    }

    /// <summary>
    /// SCRUM-1083 (B8, W1): checks the source of a copyFrom step: <c>entity</c> is registered, <c>property</c> is a readable property of it, and <c>key</c> is the form field with the id of its row or a
    /// nested source <c>{ entity, key, property }</c> whose property gives that id (at most <see cref="MaxSourceHops"/> deep).
    /// </summary>
    private void CheckSource(JsonObject source, string at, int depth, List<DefinitionFieldError> errors)
    {
        if (catalog.Get(EntityJson.Str(source["entity"])) is not { } related) { errors.Add(UnknownEntity(at + "/entity", $"entity must be one of: {string.Join(", ", catalog.Names)}.")); return; }
        var property = EntityJson.Str(source["property"]);
        if (property is null || !related.Readable.Contains(property) || Settable(related, property) is null) errors.Add(NotReadable(at + "/property", $"'{property}' is not a readable property of {related.Name}."));
        if (source["key"] is JsonObject hop && depth < MaxSourceHops) CheckSource(hop, at + "/key", depth + 1, errors);
        else if (EntityJson.Str(source["key"]) is not { Length: > 0 })
            errors.Add(Required(at + "/key", $"key is the form field with the id of the {related.Name}, or a source {{ entity, key, property }} that gives it (at most {MaxSourceHops} deep)."));
    }
}
