using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

/// <summary>The shape of the effects of a flow.</summary>
public static partial class SlugWorkflowShape
{
    private static void Effects(JsonNode node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonArray effects) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "effects is a list.")); return; }
        for (var i = 0; i < effects.Count; i++)
        {
            var e = $"{at}/{i}";
            if (effects[i] is not JsonObject effect) { errors.Add(new(e, "wrong-type", "Def_Err_Type", "An effect is an object.")); continue; }
            KindChecks.UnknownProperties(effect, e, Effect, errors);
            if (effect["when"] is { } only && KindChecks.Str(effect["kind"]) != "notify")   // SCRUM-1080
            {
                if (KindChecks.Str(only) is not { Length: > 0 and <= 2000 } condition) errors.Add(new(e + "/when", "wrong-type", "Def_Err_Type", "when is an expression over record, user, posted and step."));
                else if (!ExpressionCompiler.TryCompile(condition, out _, out var problem, WhenRoots)) errors.Add(new(e + "/when", problem!.Code, "Def_Err_Expression", problem.Message));
            }
            switch (KindChecks.Str(effect["kind"]))
            {
                case "set-field":
                    if (!Slug.IsValid(KindChecks.Str(effect["field"]))) errors.Add(new(e + "/field", "required", "Def_Err_Required", "A set-field effect names the field of the model by its slug."));
                    if (effect["value"] is { } value && KindChecks.Str(value) is not { Length: <= 2000 }) errors.Add(new(e + "/value", "wrong-type", "Def_Err_Type", "value is a text of at most 2000 characters."));
                    break;
                case "create-record":
                    CreateRecord(effect, e, errors);
                    break;
                case "update-records":
                    UpdateRecords(effect, e, errors);
                    break;
                case "clone-record":
                    CloneRecord(effect, e, errors);
                    break;
                case "notify":
                    Roles(effect["roles"], e + "/roles", errors);
                    if (effect["roles"] is null && effect["to"] is null) errors.Add(new(e + "/roles", "required", "Def_Err_Required", "A notify effect names the roles it tells."));
                    RecordNotify.Check(effect, e, errors);   // SCRUM-1250 (wave 2, P21)
                    if (effect["text"] is { } text && !KindChecks.IsText(text)) errors.Add(new(e + "/text", "wrong-type", "Def_Err_Type", "text is a text in fa and en."));
                    break;
                case "resolve-notifications":   // SCRUM-1250 (Tasks): marks the notifications linked to the record (these related types) as resolved
                    if (!RecordNotify.CheckTypes(effect["types"])) errors.Add(new(e + "/types", "required", "Def_Err_Required", "types is a list of 1 to 5 related types of notifications."));
                    break;
                case RecordPosting.Kind:   // SCRUM-1250 (ERP round 1): a quantity posting, { kind: "post", post: { refuse, each, legs } }
                    RecordPosting.Check(effect[RecordPosting.Kind], e + "/" + RecordPosting.Kind, errors, action: false);
                    break;
                case RecordPersonalRules.Kind:   // SCRUM-1080
                    RecordPersonalRules.Check(effect, e, errors, (then, thenAt) => Effects(then, thenAt, errors));
                    break;
                case "call":
                    if (!IsFunction(effect["function"])) errors.Add(new(e + "/function", "required", "Def_Err_Required", "A call effect names the function (lowercase slugs joined by dots, for example shop.close-order)."));
                    break;
                case "allocate" or "consume" or "release" or "settle":   // SCRUM-1250 (ERP round 1)
                    RecordAllocations.Validate(effect, e, errors);
                    break;
                default:
                    errors.Add(new(e + "/kind", "unknown-kind", "Def_Err_Type", "kind is one of " + string.Join(", ", EffectKinds) + "."));
                    break;
            }
        }
    }

    private static void CreateRecord(JsonObject effect, string e, List<DefinitionFieldError> errors)
    {
        if (!Slug.TryParseKey(SlugKinds.Model, KindChecks.Str(effect["model"]), out _, out _, out _)) errors.Add(new(e + "/model", "required", "Def_Err_Required", "A create-record effect names the model as module.model (slugs)."));
        if (effect["values"] is { } values) Values(values, e + "/values", errors);
        if (effect["key"] is { } key && !(key is JsonArray { Count: > 0 and <= 5 } keys && keys.All(k => Slug.IsValid(KindChecks.Str(k)) && effect["values"] is JsonObject given && given.ContainsKey(KindChecks.Str(k)!))))
            errors.Add(new(e + "/key", "wrong-type", "Def_Err_Type", "key is a list of 1 to 5 fields this effect gives a value to."));   // SCRUM-1069
        if (effect["onExisting"] is { } existing && (KindChecks.Str(existing) != "keep" || effect["key"] is null)) errors.Add(new(e + "/onExisting", "wrong-type", "Def_Err_Type", "onExisting is \"keep\", with a key: a row of the same key stays as it is."));   // SCRUM-1080
        if (effect["after"] is { } after)   // SCRUM-1080
        {
            var found = new List<DefinitionFieldError>();
            RecordEffects.Check(new JsonObject { ["after"] = after.DeepClone() }, found);
            errors.AddRange(found.Select(x => x with { Pointer = e + x.Pointer }));
        }
        if (effect["each"] is { } each)   // SCRUM-1080
        {
            if (each is not JsonObject source || CatalogInputs.Of("flow.effect.each").Unknown(source).Any()) errors.Add(new(e + "/each", "wrong-type", "Def_Err_Type", "each is { model, match, where }: one new record for each matched row."));
            else UpdateRecords(new JsonObject { ["model"] = source["model"]?.DeepClone(), ["match"] = source["match"]?.DeepClone(), ["where"] = source["where"]?.DeepClone(), ["transition"] = "each" }, e + "/each", errors);
        }
        if (effect["lookups"] is { } lookups && !(lookups is JsonArray lookupList && lookupList.Count is > 0 and <= 5
                && lookupList.All(l => l is JsonObject lo && Slug.IsValid(KindChecks.Str(lo["field"])) && RecordLookups.IsName(KindChecks.Str(lo["name"])) && KindChecks.Str(lo["label"]) is { Length: > 0 })))
            errors.Add(new(e + "/lookups", "wrong-type", "Def_Err_Type", "lookups is a list of 1 to 5 { name, field, label }: a name this record's values may read as record.name, the label of the row its lookup field points to."));   // SCRUM-1250 (wave 2d)
    }

    /// <summary>SCRUM-1304 (E1-B4): the <c>values</c> of create-record, the target's field slug to an expression over record and user (the fields are checked against the target by the keyed check).</summary>
    private static void Values(JsonNode node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject values || values.Count == 0) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "An object: a field of the written record to an expression over record and user.")); return; }
        foreach (var (slug, value) in values)
        {
            if (!Slug.IsValid(slug)) { errors.Add(new($"{at}/{slug}", "invalid-name", "Def_Err_Key", "A value names a field of the new record by its slug.")); continue; }
            if (KindChecks.Str(value) is not { Length: > 0 and <= 2000 } text) { errors.Add(new($"{at}/{slug}", "wrong-type", "Def_Err_Type", "A value is an expression of at most 2000 characters.")); continue; }
            if (text.StartsWith(ModelFlows.PostedPrefix, StringComparison.Ordinal))   // SCRUM-1250 (wave 2b)
            {
                if (text.Length == ModelFlows.PostedPrefix.Length || !text[ModelFlows.PostedPrefix.Length..].All(char.IsAsciiLetterOrDigit))
                    errors.Add(new($"{at}/{slug}", "invalid-name", "Def_Err_Key", "param: names a value the step's request posts."));
                continue;
            }
            try { ExpressionCompiler.Compile(text, ValueRoots); }   // SCRUM-1250 (wave 2d): posted too
            catch (ExpressionException ex) { errors.Add(new($"{at}/{slug}", "expression", "Def_Err_Expression", "The value is not a valid expression over record, user and posted: " + ex.Message)); }
        }
    }

    /// <summary>
    /// SCRUM-1304 (E1-B8): update-records, the rows of a model matched to this record (<c>match</c>: their field to a field of this record, <c>where</c>: fixed values, <c>exceptSelf</c>), each
    /// either changed by <c>set</c> (their field to an expression over record and user) or moved by its own flow's <c>transition</c>, never both.
    /// </summary>
    private static void UpdateRecords(JsonObject effect, string e, List<DefinitionFieldError> errors)
    {
        if (!Slug.TryParseKey(SlugKinds.Model, KindChecks.Str(effect["model"]), out _, out _, out _)) errors.Add(new(e + "/model", "required", "Def_Err_Required", "An update-records effect names the model as module.model (slugs)."));
        static string? NameOf(string? value) => value?.StartsWith(ModelFlows.PostedPrefix, StringComparison.Ordinal) == true ? value[ModelFlows.PostedPrefix.Length..] : value;
        if (effect["match"] is { } match && (match is not JsonObject m || m.Any(p => !Slug.IsValid(p.Key) || !Slug.IsValid(NameOf(KindChecks.Str(p.Value))))))
            errors.Add(new(e + "/match", "wrong-type", "Def_Err_Type", "match is an object: a field of the matched model to a field of this record, both slugs; or to param:name, a value the step's request posts."));   // SCRUM-1250 (G4)
        if (effect["where"] is { } where && !RecordFilter.IsWhere(where)) errors.Add(new(e + "/where", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape));
        Flags(effect, e, errors, "exceptSelf");
        if (effect["first"] is { } first)   // SCRUM-1250 (wave 2d): only the first matched row, in an order
        {
            if (first is not JsonObject firstOrder || firstOrder.Any(p => !CatalogInputs.Of("flow.effect.first").Contains(p.Key)) || !Slug.IsValid(KindChecks.Str(firstOrder["order"]))
                || (firstOrder["desc"] is { } down && !(down is JsonValue dv && dv.TryGetValue<bool>(out _))))
                errors.Add(new(e + "/first", "wrong-type", "Def_Err_Type", "first is { order: a field of the matched model, desc: true or false }: only the first matched row is changed."));
        }
        var hasSet = effect["set"] is not null;
        var hasTransition = effect["transition"] is not null;
        if (hasSet == hasTransition) errors.Add(new(e + (hasSet ? "/transition" : "/set"), "required", "Def_Err_Required", "An update-records effect has either set or transition, not both."));
        if (hasSet) Values(effect["set"]!, e + "/set", errors);
        if (hasTransition && !Slug.IsValid(KindChecks.Str(effect["transition"]))) errors.Add(new(e + "/transition", "invalid-name", "Def_Err_Key", "transition is the slug of a step of the matched model's workflow."));
    }

    /// <summary>SCRUM-1304 (E1-B9): clone-record, a copy of this record (<c>set</c> over the source, <c>link</c> back to it) with the child rows of <c>children</c> under the copy.</summary>
    private static void CloneRecord(JsonObject effect, string e, List<DefinitionFieldError> errors)
    {
        if (effect["link"] is { } link && !Slug.IsValid(KindChecks.Str(link))) errors.Add(new(e + "/link", "invalid-name", "Def_Err_Key", "link is the slug of this model's lookup to itself."));
        if (effect["set"] is { } set) Values(set, e + "/set", errors);
        if (effect["children"] is not { } node) return;
        if (node is not JsonArray children || children.Count is 0 or > 5) { errors.Add(new(e + "/children", "wrong-type", "Def_Err_Type", "children is a list of 1 to 5 { model, parent }.")); return; }
        for (var c = 0; c < children.Count; c++)
            if (children[c] is not JsonObject child || !Slug.TryParseKey(SlugKinds.Model, KindChecks.Str(child["model"]), out _, out _, out _) || !Slug.IsValid(KindChecks.Str(child["parent"])))
                errors.Add(new($"{e}/children/{c}", "wrong-type", "Def_Err_Type", "A child is { model, parent, skip? }: the model as module.model, its lookup to this model and the fields a copy leaves empty."));
            else if (child["skip"] is { } skip && !(skip is JsonArray skipList && skipList.All(n => Slug.IsValid(KindChecks.Str(n)))))
                errors.Add(new($"{e}/children/{c}/skip", "wrong-type", "Def_Err_Type", "skip is a list of field slugs of the child model."));
    }
}
