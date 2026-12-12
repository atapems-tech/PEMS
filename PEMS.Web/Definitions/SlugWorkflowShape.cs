using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1255, SCRUM-1259 (W2-B of SCRUM-1250, design §3.1, §3.4d): the workflow of the redesign, the status lifecycle of ONE model (key <c>module.model</c>, one workflow per model):
/// <code>{ "slug": "approval", "model": "order", "legacy": { ... },
///   "statuses": [ { "slug": "draft", "title": { "en", "fa" }, "initial": true }, { "slug": "done", "title": {...}, "final": true } ],
///   "transitions": [ { "slug": "finish", "title": {...}, "from": [ "draft" ], "to": "done", "roles": [ "Shop.Manager" ], "condition": "record.total &gt; 0", "forbidInitiator": true, "start": false,
///                      "effects": [ { "kind": "set-field", "field": "closed-at", "value": "now" }, { "kind": "notify", "roles": [...], "text": {...} },
///                                   { "kind": "create-record", "model": "shop.invoice" }, { "kind": "call", "function": "shop.close-order" } ] } ] }</code>
/// Statuses and transitions are named by slug, each unique within the workflow; a status may be retired, never removed once published. The old workflow document (module, context, stages)
/// stays valid through <see cref="WorkflowDefinitionKind"/>; a payload with <c>statuses</c>, <c>model</c> or <c>slug</c> is this shape.
/// </summary>
public static class SlugWorkflowShape
{
    public static readonly IReadOnlyList<string> EffectKinds = ["set-field", "create-record", "notify", "call"];

    /// <summary>The roots a transition condition may read: the record (its fields by slug, <c>record["due-date"]</c>) and the user.</summary>
    public static readonly string[] ConditionRoots = ["record", "user"];

    // SCRUM-1287: legacy is the map of a flow converted from an old workflow (its content is the cut-over's keyed check)
    private static readonly HashSet<string> Root = new(StringComparer.Ordinal) { "slug", "model", "statuses", "transitions", "legacy" };
    private static readonly HashSet<string> Status = new(StringComparer.Ordinal) { "slug", "title", "initial", "final", "retired" };
    // SCRUM-1287: forbidInitiator (separation of duties, the old ForbidInitiator) and start (the step starts the flow again; its actor becomes the initiator)
    private static readonly HashSet<string> Transition = new(StringComparer.Ordinal) { "slug", "title", "from", "to", "roles", "condition", "effects", "retired", "forbidInitiator", "start" };
    private static readonly HashSet<string> Effect = new(StringComparer.Ordinal) { "kind", "field", "value", "model", "roles", "text", "function" };
    private static readonly Regex FunctionName = new(@"^[a-z][a-z0-9]*(-[a-z0-9]+)*(\.[a-z][a-z0-9]*(-[a-z0-9]+)*){0,3}$", RegexOptions.Compiled);

    /// <summary>True for a payload of the redesign shape (it names statuses, its model or its own slug) rather than the old workflow document.</summary>
    public static bool IsSlugShape(JsonObject root) => root.ContainsKey("statuses") || root.ContainsKey("model") || root.ContainsKey("slug");

    public static IReadOnlyList<DefinitionFieldError> Validate(JsonObject root)
    {
        var errors = new List<DefinitionFieldError>();
        KindChecks.UnknownProperties(root, "", Root, errors);
        if (!Slug.IsValid(KindChecks.Str(root["slug"]))) errors.Add(new("/slug", "slug", "Def_Err_Type", "slug is the workflow's slug: lowercase letters, digits and single dashes, a letter first, at most 60 characters."));
        if (!Slug.IsValid(KindChecks.Str(root["model"]))) errors.Add(new("/model", "required", "Def_Err_Required", "model is the slug of the one model this workflow belongs to."));
        if (root["legacy"] is { } legacy && legacy is not JsonObject) errors.Add(new("/legacy", "wrong-type", "Def_Err_Type", "legacy is an object: the map of the old workflow this flow replaces."));

        var statuses = new HashSet<string>(StringComparer.Ordinal);
        if (root["statuses"] is not JsonArray statusList || statusList.Count == 0) errors.Add(new("/statuses", "required", "Def_Err_Required", "statuses lists the statuses of the model's records (one or more)."));
        else
        {
            var initial = 0;
            for (var i = 0; i < statusList.Count; i++)
            {
                var at = $"/statuses/{i}";
                if (statusList[i] is not JsonObject s) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A status is an object.")); continue; }
                KindChecks.UnknownProperties(s, at, Status, errors);
                Named(s, at, "statuses", statuses, errors);
                foreach (var flag in new[] { "initial", "final", "retired" })
                    if (s[flag] is { } v && !(v is JsonValue b && b.TryGetValue<bool>(out _))) errors.Add(new(at + "/" + flag, "wrong-type", "Def_Err_Type", flag + " is true or false."));
                if (s["initial"] is JsonValue iv && iv.TryGetValue<bool>(out var isInitial) && isInitial) initial++;
            }
            if (initial > 1) errors.Add(new("/statuses", "initial", "Def_Err_Type", "One status at most is the initial one (none: the first status)."));
        }

        var transitions = new HashSet<string>(StringComparer.Ordinal);
        if (root["transitions"] is { } transitionsNode)
        {
            if (transitionsNode is not JsonArray transitionList) errors.Add(new("/transitions", "wrong-type", "Def_Err_Type", "transitions is a list."));
            else
                for (var i = 0; i < transitionList.Count; i++)
                {
                    var at = $"/transitions/{i}";
                    if (transitionList[i] is not JsonObject t) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A transition is an object.")); continue; }
                    KindChecks.UnknownProperties(t, at, Transition, errors);
                    Named(t, at, "transitions", transitions, errors);
                    var from = t["from"] as JsonArray;
                    if (from is null || from.Count == 0) errors.Add(new(at + "/from", "required", "Def_Err_Required", "from lists the statuses the transition leaves (one or more)."));
                    else foreach (var f in from)
                            if (KindChecks.Str(f) is not { } name || !statuses.Contains(name)) errors.Add(new(at + "/from", "unknown-status", "Def_Err_UnknownField", $"'{f}' is not a status of the workflow."));
                    if (KindChecks.Str(t["to"]) is not { } to || !statuses.Contains(to)) errors.Add(new(at + "/to", "unknown-status", "Def_Err_UnknownField", "to is the slug of a status of the workflow."));
                    Roles(t["roles"], at + "/roles", errors);
                    if (t["condition"] is { } condition) Condition(condition, at + "/condition", errors);
                    if (t["effects"] is { } effects) Effects(effects, at + "/effects", errors);
                    foreach (var flag in new[] { "retired", "forbidInitiator", "start" })
                        if (t[flag] is { } v && !(v is JsonValue b && b.TryGetValue<bool>(out _))) errors.Add(new(at + "/" + flag, "wrong-type", "Def_Err_Type", flag + " is true or false."));
                }
        }
        return errors;
    }

    /// <summary>The models a workflow's effects create records of.</summary>
    public static IReadOnlyList<DefinitionRef> References(JsonObject root)
        => (root["transitions"] as JsonArray ?? []).OfType<JsonObject>().SelectMany(t => (t["effects"] as JsonArray ?? []).OfType<JsonObject>())
            .Where(e => KindChecks.Str(e["kind"]) == "create-record" && KindChecks.Str(e["model"]) is not null)
            .Select(e => new DefinitionRef(SlugKinds.Model, KindChecks.Str(e["model"])!, "workflow-effect")).Distinct().ToList();

    private static void Named(JsonObject item, string at, string what, HashSet<string> seen, List<DefinitionFieldError> errors)
    {
        var slug = KindChecks.Str(item["slug"]);
        if (!Slug.IsValid(slug)) errors.Add(new(at + "/slug", "slug", "Def_Err_Type", "slug is lowercase letters, digits and single dashes, a letter first, at most 60 characters."));
        else if (!seen.Add(slug!)) errors.Add(new(at + "/slug", "duplicate", "Def_Err_Type", $"Two {what} of the workflow have the slug '{slug}'."));
        if (!KindChecks.IsText(item["title"])) errors.Add(new(at + "/title", "required", "Def_Err_Required", "title is a text in fa and en."));
    }

    private static void Roles(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonArray roles || roles.Count == 0 || roles.Any(r => KindChecks.Str(r) is not { Length: > 0 and <= 256 })) errors.Add(new(at, "wrong-type", "Def_Err_Type", "roles is a list of role names."));
    }

    private static void Condition(JsonNode node, string at, List<DefinitionFieldError> errors)
    {
        if (KindChecks.Str(node) is not { Length: > 0 and <= 2000 } text) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "condition is an expression of at most 2000 characters.")); return; }
        try { ExpressionCompiler.Compile(text, ConditionRoots); }
        catch (ExpressionException e) { errors.Add(new(at, "expression", "Def_Err_Expression", "The condition is not a valid expression over record and user: " + e.Message)); }
    }

    private static void Effects(JsonNode node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonArray effects) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "effects is a list.")); return; }
        for (var i = 0; i < effects.Count; i++)
        {
            var e = $"{at}/{i}";
            if (effects[i] is not JsonObject effect) { errors.Add(new(e, "wrong-type", "Def_Err_Type", "An effect is an object.")); continue; }
            KindChecks.UnknownProperties(effect, e, Effect, errors);
            switch (KindChecks.Str(effect["kind"]))
            {
                case "set-field":
                    if (!Slug.IsValid(KindChecks.Str(effect["field"]))) errors.Add(new(e + "/field", "required", "Def_Err_Required", "A set-field effect names the field of the model by its slug."));
                    if (effect["value"] is { } value && KindChecks.Str(value) is not { Length: <= 2000 }) errors.Add(new(e + "/value", "wrong-type", "Def_Err_Type", "value is a text of at most 2000 characters."));
                    break;
                case "create-record":
                    if (!Slug.TryParseKey(SlugKinds.Model, KindChecks.Str(effect["model"]), out _, out _, out _)) errors.Add(new(e + "/model", "required", "Def_Err_Required", "A create-record effect names the model as module.model (slugs)."));
                    break;
                case "notify":
                    Roles(effect["roles"], e + "/roles", errors);
                    if (effect["roles"] is null) errors.Add(new(e + "/roles", "required", "Def_Err_Required", "A notify effect names the roles it tells."));
                    if (effect["text"] is { } text && !KindChecks.IsText(text)) errors.Add(new(e + "/text", "wrong-type", "Def_Err_Type", "text is a text in fa and en."));
                    break;
                case "call":
                    if (KindChecks.Str(effect["function"]) is not { } fn || !FunctionName.IsMatch(fn)) errors.Add(new(e + "/function", "required", "Def_Err_Required", "A call effect names the function (lowercase slugs joined by dots, for example shop.close-order)."));
                    break;
                default:
                    errors.Add(new(e + "/kind", "unknown-kind", "Def_Err_Type", "kind is one of " + string.Join(", ", EffectKinds) + "."));
                    break;
            }
        }
    }
}
