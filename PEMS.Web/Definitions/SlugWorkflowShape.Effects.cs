using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

/// <summary>The shape of the effects of a flow.</summary>
public static partial class SlugWorkflowShape
{
    private static void Effects(JsonNode node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonArray) { errors.WrongType(at, "effects is a list."); return; }
        foreach (var (effect, e) in errors.EachObject(node, at, "An effect is an object."))
        {
            KindChecks.UnknownProperties(effect, e, Effect, errors);
            EffectTexts.Check(effect, e, errors);   // SCRUM-1426
            if (effect["when"] is { } only && Str(effect["kind"]) != "notify")   // SCRUM-1080
            {
                if (Str(only) is not { Length: > 0 and <= 2000 } condition) errors.WrongType(e + "/when", "when is an expression over record, user, posted and step.");
                else errors.CheckExpression(condition, WhenRoots, e + "/when");
            }
            switch (Str(effect["kind"]))
            {
                case "set-field":
                    if (!IsSlug(effect["field"])) errors.Required(e + "/field", "A set-field effect names the field of the model by its slug.");
                    if (effect["value"] is { } value && Str(value) is not { Length: <= 2000 }) errors.WrongType(e + "/value", "value is a text of at most 2000 characters.");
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
                    if (effect["roles"] is null && effect["to"] is null) errors.Required(e + "/roles", "A notify effect names the roles it tells.");
                    RecordNotify.Check(effect, e, errors);   // SCRUM-1250 (wave 2, P21)
                    if (effect["text"] is { } text && !KindChecks.IsText(text)) errors.WrongType(e + "/text", "text is a text in fa and en.");
                    break;
                case "resolve-notifications":   // SCRUM-1250 (Tasks): marks the notifications linked to the record (these related types) as resolved
                    if (!RecordNotify.CheckTypes(effect["types"])) errors.Required(e + "/types", "types is a list of 1 to 5 related types of notifications.");
                    break;
                case RecordPosting.Kind:   // SCRUM-1250 (ERP round 1): a quantity posting, { kind: "post", post: { refuse, each, legs } }
                    RecordPosting.Check(effect[RecordPosting.Kind], e + "/" + RecordPosting.Kind, errors, action: false);
                    break;
                case RecordPersonalRules.Kind:   // SCRUM-1080
                    RecordPersonalRules.Check(effect, e, errors, (then, thenAt) => Effects(then, thenAt, errors));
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
        if (!IsModelName(effect["model"])) errors.Required(e + "/model", "A create-record effect names the model as module.model (slugs).");
        if (effect["values"] is { } values) Values(values, e + "/values", errors);
        var given = effect["values"] as JsonObject;
        errors.Expect(effect["key"], key => key is JsonArray { Count: > 0 and <= 5 } keys && keys.All(k => IsSlug(k) && given?.ContainsKey(Str(k)!) == true),
            e + "/key", "key is a list of 1 to 5 fields this effect gives a value to.");   // SCRUM-1069
        errors.Expect(effect["onExisting"], existing => Str(existing) == "keep" && effect["key"] is not null, e + "/onExisting", "onExisting is \"keep\", with a key: a row of the same key stays as it is.");   // SCRUM-1080
        if (effect["after"] is { } after)   // SCRUM-1080
        {
            var found = new List<DefinitionFieldError>();
            RecordEffects.Check(new JsonObject { ["after"] = after.DeepClone() }, found);
            errors.AddRange(found.Select(x => x with { Pointer = e + x.Pointer }));
        }
        if (effect["each"] is { } each)   // SCRUM-1080
        {
            if (each is not JsonObject source || CatalogInputs.Of("flow.effect.each").Unknown(source).Any()) errors.WrongType(e + "/each", "each is { model, match, where }: one new record for each matched row.");
            else
            {
                var matched = new JsonObject { ["transition"] = "each" };
                foreach (var name in new[] { "model", "match", "where" }) matched[name] = source[name]?.DeepClone();
                UpdateRecords(matched, e + "/each", errors);
            }
        }
        errors.Expect(effect["lookups"], lookups => lookups is JsonArray { Count: > 0 and <= 5 } list && list.All(IsNamedLookup), e + "/lookups",
            "lookups is a list of 1 to 5 { name, field, label }: a name this record's values may read as record.name, the label of the row its lookup field points to.");   // SCRUM-1250 (wave 2d)
    }

    private static bool IsNamedLookup(JsonNode? node)
        => node is JsonObject lookup && IsSlug(lookup["field"]) && RecordLookups.IsName(Str(lookup["name"])) && Str(lookup["label"]) is { Length: > 0 };

    /// <summary>SCRUM-1304 (E1-B4): the <c>values</c> of create-record, the target's field slug to an expression over record and user (the fields are checked against the target by the keyed check).</summary>
    private static void Values(JsonNode node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject values || values.Count == 0) { errors.WrongType(at, "An object: a field of the written record to an expression over record and user."); return; }
        foreach (var (slug, value) in values)
        {
            if (!Slug.IsValid(slug)) { errors.InvalidName($"{at}/{slug}", "A value names a field of the new record by its slug."); continue; }
            if (Str(value) is not { Length: > 0 and <= 2000 } text) { errors.WrongType($"{at}/{slug}", "A value is an expression of at most 2000 characters."); continue; }
            if (text.StartsWith(ModelFlows.PostedPrefix, StringComparison.Ordinal))   // SCRUM-1250 (wave 2b)
            {
                if (text.Length == ModelFlows.PostedPrefix.Length || !text[ModelFlows.PostedPrefix.Length..].All(char.IsAsciiLetterOrDigit))
                    errors.InvalidName($"{at}/{slug}", "param: names a value the step's request posts.");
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
        if (!IsModelName(effect["model"])) errors.Required(e + "/model", "An update-records effect names the model as module.model (slugs).");
        static string? NameOf(string? value) => value?.StartsWith(ModelFlows.PostedPrefix, StringComparison.Ordinal) == true ? value[ModelFlows.PostedPrefix.Length..] : value;
        if (effect["match"] is { } match && (match is not JsonObject m || m.Any(p => !Slug.IsValid(p.Key) || !Slug.IsValid(NameOf(Str(p.Value))))))
            errors.WrongType(e + "/match", "match is an object: a field of the matched model to a field of this record, both slugs; or to param:name, a value the step's request posts.");   // SCRUM-1250 (G4)
        if (effect["where"] is { } where && !RecordFilter.IsWhere(where)) errors.WrongType(e + "/where", RecordFilter.WhereShape);
        Flags(effect, e, errors, "exceptSelf");
        // SCRUM-1250 (wave 2d): only the first matched row, in an order
        errors.Expect(effect["first"], first => first is JsonObject order && !CatalogInputs.Of("flow.effect.first").Unknown(order).Any() && IsSlug(order["order"]) && (order["desc"] is null || IsYesNo(order["desc"])),
            e + "/first", "first is { order: a field of the matched model, desc: true or false }: only the first matched row is changed.");
        var hasSet = effect["set"] is not null;
        var hasTransition = effect["transition"] is not null;
        if (hasSet == hasTransition) errors.Required(e + (hasSet ? "/transition" : "/set"), "An update-records effect has either set or transition, not both.");
        if (hasSet) Values(effect["set"]!, e + "/set", errors);
        if (hasTransition && !IsSlug(effect["transition"])) errors.InvalidName(e + "/transition", "transition is the slug of a step of the matched model's workflow.");
    }

    /// <summary>SCRUM-1304 (E1-B9): clone-record, a copy of this record (<c>set</c> over the source, <c>link</c> back to it) with the child rows of <c>children</c> under the copy.</summary>
    private static void CloneRecord(JsonObject effect, string e, List<DefinitionFieldError> errors)
    {
        if (effect["link"] is { } link && !IsSlug(link)) errors.InvalidName(e + "/link", "link is the slug of this model's lookup to itself.");
        if (effect["set"] is { } set) Values(set, e + "/set", errors);
        if (effect["children"] is not { } node) return;
        if (node is not JsonArray children || children.Count is 0 or > 5) { errors.WrongType(e + "/children", "children is a list of 1 to 5 { model, parent }."); return; }
        for (var c = 0; c < children.Count; c++)
        {
            var at = $"{e}/children/{c}";
            if (children[c] is not JsonObject child || !IsModelName(child["model"]) || !IsSlug(child["parent"]))
                errors.WrongType(at, "A child is { model, parent, skip? }: the model as module.model, its lookup to this model and the fields a copy leaves empty.");
            else errors.Expect(child["skip"], skip => skip is JsonArray fields && fields.All(IsSlug), at + "/skip", "skip is a list of field slugs of the child model.");
        }
    }
}
