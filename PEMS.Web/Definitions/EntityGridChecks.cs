using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using static PEMS.Web.Definitions.EntityChecks;

namespace PEMS.Web.Definitions;

/// <summary>The check of the parameters of an entity grid when its definition is loaded, one method per input.</summary>
public sealed partial class EntityGridProvider
{
    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        if (catalog.Get(EntityJson.Str(parameters?["entity"])) is not { } entity) return [NoEntity(catalog)];
        var p = parameters!;
        var errors = new List<DefinitionFieldError>();
        var fields = EntityJson.Names(p["fields"]);
        CheckFields(p, entity, fields, errors);
        RecordAccess.CheckPermission(p[RecordAccess.Permission], "/permission", errors);   // SCRUM-1350
        PhaseColumns.Validate(p[PhaseColumns.Property], entity, fields, errors);   // SCRUM-1250 (ERP round 1): the phase access of the record a row belongs to
        var sortable = CheckComputed(p, entity, fields, errors);
        foreach (var s in EntityJson.Names(p["sort"]))
            if (!fields.Contains(s.TrimStart('-')) && !sortable.Contains(s.TrimStart('-')) && SortTarget(entity, s) is null)
                errors.Add(NotExposed("/sort", $"The default sort '{s}' must be one of the fields, a sortable computed column or a path Reference.Field to a readable field of a registered entity (Crew.Name)."));
        // SCRUM-1177 (3c): the fixed where speaks the shared EntityFilters grammar (operators, a path through a reference, the signed-in user's values, a computed comparison)
        if (p["where"] is JsonObject where) errors.AddRange(EntityFilters.Validate(entity, where, "/where", catalog, allowParams: true));   // SCRUM-1191: param:<name> from the url filter
        errors.AddRange(EntityWhereUnless.Validate(entity, p, catalog));   // SCRUM-1250 (ERP round 1): the conditions that hold while the request gives no value for a parameter
        if (EntityRows.CheckPurpose(entity, p["rows"]) is { } wrongRows) errors.Add(wrongRows);   // SCRUM-1184
        var presets = CheckPresets(p, entity, errors);
        // SCRUM-1076 (B2): a cap on the rows, the same range as the entity-options limit
        if (p["limit"] is { } limit && KindChecks.Int(limit) is not (>= 1 and <= EntityOptionsProvider.MaxRows))
            errors.Add(Wrong("/limit", $"parameters.limit is a whole number from 1 to {EntityOptionsProvider.MaxRows}."));
        foreach (var a in EntityJson.Names(p["apply"]))
            if (!presets.Contains(a)) errors.Add(new("/apply", "unknown-preset", "Def_Err_Unknown", $"'{a}' is not a preset of this data source."));
        CheckCounts(p, fields, errors);
        // SCRUM-1153: a column that joins the related child rows of each row into one text
        if (p["joins"] is not (null or JsonArray)) errors.Add(Wrong("/joins", "joins is a list of { name, entity, foreignKey, where, sort, text, lookups, separator, limit }."));
        foreach (var (join, at) in Objects(p["joins"], "/joins", "A join is an object.", errors)) CheckJoin(join, at, errors);
        CheckLookups(p, entity, errors);
        // SCRUM-1054 (E2): a composed text column, from the fields of the row only
        foreach (var (label, at) in Objects(p["labels"], "/labels", "A label column is an object { name, template }.", errors))
        {
            if (!IsNamed(label["name"])) errors.Add(Required($"{at}/name", "A label column needs a name (the column key)."));
            if (!EntityLabel.Reads(EntityJson.Str(label["template"]), fields.Contains)) errors.Add(NotExposed($"{at}/template", "The template names only fields of this data source ({FirstName} {LastName})."));
        }
        errors.AddRange(EntityGridColumns.Validate(p, fields, entity.KeyProperty));   // SCRUM-1250 (ERP round 1): overlaps
        // SCRUM-1146: text fields whose {{name}} tokens are filled from the definition's values (a template preview with sample values)
        if (p["template"] is { } template) TextTemplate.Validate(template, entity, fields, errors);
        return errors;
    }

    private static void CheckFields(JsonObject p, EntityRegistration entity, IReadOnlyList<string> fields, List<DefinitionFieldError> errors)
    {
        var search = EntityJson.Names(p["search"]);
        if (fields.Count == 0) errors.Add(Required("/fields", "A grid needs the list of fields it exposes."));
        foreach (var f in fields.Concat(search).Distinct())
            if (!entity.Readable.Contains(f)) errors.Add(NotReadable("/fields", $"'{f}' is not a readable property of {entity.Name}."));
        foreach (var s in search)
            if (entity.ClrType.GetProperty(s)?.PropertyType != typeof(string)) errors.Add(new("/search", "not-text", "Def_Err_Type", $"'{s}' is not a text property; only text properties are searched."));
    }

    /// <summary>SCRUM-1177 (B9): computed columns, an expression over the fields of this data source; a sortable one must be one the database can run. Returns the names a sort may use.</summary>
    private static HashSet<string> CheckComputed(JsonObject p, EntityRegistration entity, IReadOnlyList<string> fields, List<DefinitionFieldError> errors)
    {
        var sortable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (p["computed"] is not (null or JsonArray)) errors.Add(Wrong("/computed", "computed is a list of { name, expression, sortable }."));
        foreach (var (column, at) in Objects(p["computed"], "/computed", "A computed column is an object { name, expression, sortable }.", errors))
        {
            var name = EntityJson.Str(column["name"]);
            if (string.IsNullOrWhiteSpace(name)) errors.Add(Required($"{at}/name", "A computed column needs a name (the column key)."));
            else if (fields.Append(entity.KeyProperty).Any(f => string.Equals(EntityCatalog.Camel(f), name, StringComparison.OrdinalIgnoreCase)))
                errors.Add(new($"{at}/name", "duplicate", "Def_Err_Type", $"'{name}' is the key of a field; a computed column has a name of its own."));
            var expression = EntityJson.Str(column["expression"]);
            if (string.IsNullOrWhiteSpace(expression)) { errors.Add(Required($"{at}/expression", "A computed column needs an expression over the fields.")); continue; }
            try
            {
                if (!KindChecks.IsTrue(column["sortable"]))
                {
                    // SCRUM-1250 (ERP round 1): and the columns added to a page
                    ExpressionCompiler.Compile(expression, Roots(entity.ClrType, fields, EntityGridColumns.Names(p).Concat(PhaseColumns.Names(p[PhaseColumns.Property]))));
                    continue;
                }
                InDatabase(entity.ClrType, expression, fields);
                if (!string.IsNullOrWhiteSpace(name)) sortable.Add(name);
            }
            catch (ExpressionException e) { errors.Add(new($"{at}/expression", e.Code, "Def_Err_Expression", e.Message)); }
        }
        return sortable;
    }

    /// <summary>The presets (<c>{ left, op, right }</c>); returns their names.</summary>
    private static HashSet<string> CheckPresets(JsonObject p, EntityRegistration entity, List<DefinitionFieldError> errors)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, node) in p["presets"] as JsonObject ?? [])
        {
            names.Add(name);
            if (node is not JsonObject preset) { errors.Add(Wrong($"/presets/{name}", "A preset is an object { left, op, right }.")); continue; }
            foreach (var side in new[] { "left", "right" })
                if (!IsCompared(entity, EntityJson.Str(preset[side]) ?? "")) errors.Add(NotReadable($"/presets/{name}/{side}", $"preset {side} must be a readable number or date property of {entity.Name}."));
            if (EntityJson.Str(preset["op"]) is not ("lt" or "lte" or "gt" or "gte" or "eq" or "ne")) errors.Add(new($"/presets/{name}/op", "wrong-op", "Def_Err_Type", "op is lt, lte, gt, gte, eq or ne."));
        }
        return names;
    }

    private static bool IsCompared(EntityRegistration entity, string property)
    {
        if (!entity.Readable.Contains(property)) return false;
        var type = EntityExpressions.Plain(entity.ClrType.GetProperty(property)!.PropertyType);
        return type == typeof(int) || type == typeof(long) || type == typeof(decimal) || type == typeof(double) || type == typeof(DateTime);
    }

    private void CheckCounts(JsonObject p, IReadOnlyList<string> fields, List<DefinitionFieldError> errors)
    {
        foreach (var (count, at) in Objects(p["counts"], "/counts", "A count is an object.", errors))
        {
            var foreignKey = EntityJson.Str(count["foreignKey"]);
            if (!IsNamed(count["name"])) errors.Add(Required($"{at}/name", "A count needs a name (the column key)."));
            // SCRUM-1250 (wave 2g): "model": the count is over the rows of a model (its field "foreignKey", a record where), not of an entity; the read permission of this source is its access
            if (count["model"] is { } model)
            {
                if (count["entity"] is not null || !RecordSql.IsModelKey(EntityJson.Str(model) ?? "", out _, out _)) errors.Add(Wrong($"{at}/model", "A count names an entity or a model (module.model), not both."));
                if (foreignKey is null || !RecordSql.IsName(foreignKey)) errors.Add(new($"{at}/foreignKey", "invalid-name", "Def_Err_Key", "foreignKey is the name of a field of the model."));
                if (count["where"] is not null && !RecordFilter.IsWhere(count["where"])) errors.Add(Wrong($"{at}/where", RecordFilter.WhereShape));
                continue;
            }
            if (catalog.Get(EntityJson.Str(count["entity"])) is not { } related) { errors.Add(UnknownEntity($"{at}/entity", "The related entity is not registered.")); continue; }
            if (foreignKey is null || !related.Readable.Contains(foreignKey)) errors.Add(NotReadable($"{at}/foreignKey", $"'{foreignKey}' is not a readable property of {related.Name}."));
            if (count["parentKey"] is { } parentKey && (EntityJson.Str(parentKey) is not { } parent || !fields.Contains(parent))) errors.Add(NotReadable($"{at}/parentKey", "The parent key is one of the fields of this data source."));
            // SCRUM-1051 (B10): the where of a count has the grammar of the grid where (operators, "none", "$now", "$user.*", a path, "$expr"); no "param:" (a count has no request to bind it from)
            if (count["where"] is JsonObject where) errors.AddRange(EntityFilters.Validate(related, where, $"{at}/where", catalog));
        }
    }

    private void CheckLookups(JsonObject p, EntityRegistration entity, List<DefinitionFieldError> errors)
    {
        var earlier = new HashSet<string?>(StringComparer.Ordinal);
        foreach (var (lookup, at) in Objects(p["lookups"], "/lookups", "A lookup is an object.", errors))
        {
            // SCRUM-1250 (ERP round 1): "from" in place of foreignKey: the key is the text an earlier lookup of this list gave (a key the looked-up row holds), so a label is two rows away
            var follows = EntityJson.Str(lookup["from"]) is { } from && earlier.Contains(from);
            earlier.Add(EntityJson.Str(lookup["name"]));
            var foreignKey = EntityJson.Str(lookup["foreignKey"]);
            if (!IsNamed(lookup["name"])) errors.Add(Required($"{at}/name", "A lookup needs a name (the column key)."));
            if (catalog.Get(EntityJson.Str(lookup["entity"])) is not { } target) { errors.Add(UnknownEntity($"{at}/entity", "The looked-up entity is not registered.")); continue; }
            if (lookup["from"] is not null)
            {
                if (foreignKey is not null || !follows) errors.Add(UnknownField($"{at}/from", "from names an earlier lookup of this list (its text is the key of the row to label); it is given in place of foreignKey."));
            }
            else if (foreignKey is null || !entity.Readable.Contains(foreignKey)) errors.Add(NotReadable($"{at}/foreignKey", $"'{foreignKey}' is not a readable property of {entity.Name}."));
            var label = EntityJson.Str(lookup["label"]);
            if (!EntityLabel.Reads(label, target.Readable.Contains))
                errors.Add(NotReadable($"{at}/label", $"'{label}' is not a readable property of {target.Name} or a template of readable properties ({{Code}} - {{Name}})."));
            if (lookup["labelAccess"] is { } access && EntityJson.Str(access) != "grid") errors.Add(Wrong($"{at}/labelAccess", "labelAccess is \"grid\": the label is read under the grid's permission."));   // SCRUM-1155
            if (lookup["labelFallback"] is { } other && (EntityJson.Str(other) is not { } fallback || !target.Readable.Contains(fallback)))
                errors.Add(NotReadable($"{at}/labelFallback", $"labelFallback must be a readable property of {target.Name}."));
        }
    }

    /// <summary>SCRUM-1153: one entry of <c>joins</c> (see <see cref="JoinAsync"/>).</summary>
    private void CheckJoin(JsonObject join, string at, List<DefinitionFieldError> errors)
    {
        if (!IsNamed(join["name"])) errors.Add(Required($"{at}/name", "A join needs a name (the column key)."));
        if (catalog.Get(EntityJson.Str(join["entity"])) is not { } child) { errors.Add(UnknownEntity($"{at}/entity", "The child entity is not registered.")); return; }
        var foreignKey = EntityJson.Str(join["foreignKey"]);
        if (foreignKey is null || !child.Readable.Contains(foreignKey)) errors.Add(NotReadable($"{at}/foreignKey", $"'{foreignKey}' is not a readable property of {child.Name}."));
        if (join["where"] is JsonObject where) errors.AddRange(EntityFilters.Validate(child, where, $"{at}/where", catalog));
        if (join["sort"] is { } sort && !IsSort(sort, child)) errors.Add(NotReadable($"{at}/sort", $"sort is a readable property of {child.Name}, with - for descending."));
        if (join["separator"] is { } separator && EntityJson.Str(separator) is null) errors.Add(Wrong($"{at}/separator", "separator is a text."));
        if (join["limit"] is { } limit && KindChecks.Int(limit) is not (>= 1 and <= MaxJoined)) errors.Add(OutOfRange($"{at}/limit", $"limit is a whole number from 1 to {MaxJoined}."));
        if (join["lookups"] is not (null or JsonArray)) { errors.Add(Wrong($"{at}/lookups", "lookups is a list.")); return; }
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (lookup, la) in Objects(join["lookups"], $"{at}/lookups", "A lookup is an object.", errors))
        {
            if (EntityJson.Str(lookup["name"]) is { Length: > 0 } name) names.Add(name);
            else errors.Add(Required($"{la}/name", "A lookup needs a name (its token in the text)."));
            if (catalog.Get(EntityJson.Str(lookup["entity"])) is not { } target) { errors.Add(UnknownEntity($"{la}/entity", "The looked-up entity is not registered.")); continue; }
            if (EntityJson.Str(lookup["foreignKey"]) is not { } key || !child.Readable.Contains(key)) errors.Add(NotReadable($"{la}/foreignKey", $"The foreign key is a readable property of {child.Name}."));
            var label = EntityJson.Str(lookup["label"]);
            if (!EntityLabel.Reads(label, target.Readable.Contains)) errors.Add(NotReadable($"{la}/label", $"'{label}' is not a readable property of {target.Name} or a template of readable properties."));
        }
        if (!EntityLabel.Reads(EntityJson.Str(join["text"]), f => names.Contains(f) || child.Readable.Contains(f)))
            errors.Add(NotReadable($"{at}/text", $"text is a readable property of {child.Name} or a template of its readable properties and lookup names."));
    }
}
